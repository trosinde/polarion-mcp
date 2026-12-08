using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace PolarionMcp.TestShared;

/// <summary>
/// Starts <c>polarion-mcp.dll</c> as its own process and speaks JSON-RPC over stdin and stdout, as an
/// AI client does. Any stdout line that is not a JSON-RPC message fails the call (spec "No stdout
/// noise"). Stderr is collected for diagnostics and the secret scan.
/// </summary>
public sealed class StdioClient : IAsyncDisposable
{
    private readonly Process _process;
    private readonly StringBuilder _stderr = new();
    private readonly StringBuilder _stdout = new();
    private int _nextId;

    private StdioClient(Process process)
    {
        _process = process;
        _process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (_stderr)
                {
                    _stderr.AppendLine(e.Data);
                }
            }
        };
        _process.BeginErrorReadLine();
    }

    /// <summary>Everything the server wrote to stderr so far.</summary>
    public string Stderr
    {
        get
        {
            lock (_stderr)
            {
                return _stderr.ToString();
            }
        }
    }

    /// <summary>Every stdout line read so far.</summary>
    public string Stdout
    {
        get
        {
            lock (_stdout)
            {
                return _stdout.ToString();
            }
        }
    }

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Path of polarion-mcp.dll: the copy of the server's build output in server/ when there is one
    /// (integration tests), otherwise next to the test assembly.
    /// </summary>
    public static string ServerDll =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "server", "polarion-mcp.dll"))
            ? Path.Combine(AppContext.BaseDirectory, "server", "polarion-mcp.dll")
            : Path.Combine(AppContext.BaseDirectory, "polarion-mcp.dll");

    public static StdioClient Start(IReadOnlyDictionary<string, string> environment, params string[] args) =>
        new(Process.Start(StartInfo(environment, args))!);

    /// <summary>Runs the server with arguments to the end (for command-line use), returns exit code and output.</summary>
    public static async Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(IReadOnlyDictionary<string, string> environment, string? stdin, CancellationToken ct, params string[] args)
    {
        using var p = Process.Start(StartInfo(environment, args))!;
        var stdout = p.StandardOutput.ReadToEndAsync(ct);
        var stderr = p.StandardError.ReadToEndAsync(ct);
        if (stdin is not null)
        {
            await p.StandardInput.WriteLineAsync(stdin.AsMemory(), ct);
        }

        p.StandardInput.Close();
        await p.WaitForExitAsync(ct);
        return (p.ExitCode, await stdout, await stderr);
    }

    public static ProcessStartInfo StartInfo(IReadOnlyDictionary<string, string> environment, string[] args)
    {
        var psi = new ProcessStartInfo(DotnetHost(), ["exec", ServerDll, .. args])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var (k, v) in environment)
        {
            psi.Environment[k] = v;
        }

        return psi;
    }

    private static string DotnetHost() =>
        Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host ? host
        : Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet" ? Environment.ProcessPath!
        : "dotnet";

    /// <summary>initialize plus notifications/initialized; returns the initialize result.</summary>
    public async Task<JsonNode> InitializeAsync(string clientName, CancellationToken ct)
    {
        var init = await RequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = "2025-06-18",
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = clientName, ["version"] = "1" },
        }, ct);
        await NotifyAsync("notifications/initialized", null, ct);
        return init["result"] ?? throw new InvalidOperationException("initialize failed: " + init.ToJsonString());
    }

    /// <summary>tools/call; returns the result object (content, isError).</summary>
    public async Task<McpToolResult> CallToolAsync(string name, JsonObject? arguments, CancellationToken ct)
    {
        var msg = await RequestAsync("tools/call", new JsonObject { ["name"] = name, ["arguments"] = arguments ?? new JsonObject() }, ct);
        var result = msg["result"] ?? throw new InvalidOperationException($"tools/call {name} failed: {msg.ToJsonString()}");
        var text = string.Concat(result["content"]!.AsArray().Select(c => c!["text"]?.GetValue<string>() ?? ""));
        return new McpToolResult(result["isError"]?.GetValue<bool>() ?? false, text);
    }

    public async Task<JsonArray> ListToolsAsync(CancellationToken ct)
    {
        var msg = await RequestAsync("tools/list", new JsonObject(), ct);
        return msg["result"]!["tools"]!.AsArray();
    }

    public async Task NotifyAsync(string method, JsonObject? @params, CancellationToken ct)
    {
        var msg = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method };
        if (@params is not null)
        {
            msg["params"] = @params;
        }

        await _process.StandardInput.WriteLineAsync(msg.ToJsonString().AsMemory(), ct);
        await _process.StandardInput.FlushAsync(ct);
    }

    /// <summary>Sends a request and reads stdout until its answer; notifications in between are skipped.</summary>
    public async Task<JsonNode> RequestAsync(string method, JsonObject @params, CancellationToken ct)
    {
        var id = Interlocked.Increment(ref _nextId);
        await _process.StandardInput.WriteLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = @params }.ToJsonString().AsMemory(), ct);
        await _process.StandardInput.FlushAsync(ct);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        while (true)
        {
            string? line;
            try
            {
                line = await _process.StandardOutput.ReadLineAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException($"No answer to {method} within {Timeout.TotalSeconds:0} s. Stderr:\n{Stderr}");
            }

            if (line is null)
            {
                throw new EndOfStreamException($"Server ended during {method}. Stderr:\n{Stderr}");
            }

            lock (_stdout)
            {
                _stdout.AppendLine(line);
            }

            JsonNode msg;
            try
            {
                msg = JsonNode.Parse(line)!;
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new InvalidDataException($"Non-JSON line on stdout: {line}", ex);
            }

            if (msg["jsonrpc"]?.GetValue<string>() != "2.0")
            {
                throw new InvalidDataException($"Not a JSON-RPC 2.0 message on stdout: {line}");
            }

            if (msg["id"] is JsonValue v && v.TryGetValue<int>(out var got) && got == id)
            {
                return msg;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            _process.StandardInput.Close();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await _process.WaitForExitAsync(cts.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or IOException)
        {
            _process.Kill(entireProcessTree: true);
        }

        _process.Dispose();
    }
}

public sealed record McpToolResult(bool IsError, string Text)
{
    public JsonNode? Json
    {
        get
        {
            try
            {
                return JsonNode.Parse(Text);
            }
            catch (System.Text.Json.JsonException)
            {
                return null;
            }
        }
    }
}

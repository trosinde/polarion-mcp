using System.Net.Http;
using System.Security.Authentication;
using System.Text;
using System.Text.Json.Nodes;
using PolarionMcp.Core;
using PolarionMcp.Core.Connections;
using PolarionMcp.TestShared;
using PolarionSimulator;

namespace PolarionMcp.IntegrationTests;

/// <summary>
/// One end-to-end setup (spec integration-tests, "Tools called over stdio"): a simulator in one variant,
/// a data folder of its own with the connection and the DPAPI-encrypted token, the connection test
/// run as a user runs it, and <c>polarion-mcp --stdio</c> as an AI client starts it.
/// </summary>
public sealed class McpSession : IAsyncDisposable
{
    public const string ConnectionName = "SIM";

    public const string CertificateNotTrusted = "Run 'dotnet dev-certs https --trust' once to run the integration tests";

    public const string NeedsWindows = "The stdio tests run on Windows only: the token is stored with DPAPI";

    /// <summary>Default response budget of the server (settings.json is not written).</summary>
    public const int ResponseBudget = PolarionMcp.Core.Settings.ServerSettings.DefaultResponseBudget;

    private readonly List<string> _outputs = [];

    private McpSession(Sim sim, string dataRoot, string token, StdioClient client, JsonNode initialize)
    {
        Sim = sim;
        DataRoot = dataRoot;
        Token = token;
        Client = client;
        Initialize = initialize;
    }

    public Sim Sim { get; }

    public string DataRoot { get; }

    public string Token { get; }

    public StdioClient Client { get; }

    /// <summary>The result of <c>initialize</c>, with the server instructions.</summary>
    public JsonNode Initialize { get; }

    public string Instructions => Initialize["instructions"]?.GetValue<string>() ?? "";

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Starts everything, runs <paramref name="test"/>, then checks that no token leaked and that only
    /// GET requests reached the simulator (spec "Nothing secret, nothing written").
    /// </summary>
    public static async Task RunAsync(Func<McpSession, Task> test, SimVariants? variants = null, string token = SimTokens.Read)
    {
        await using var session = await StartAsync(variants, token);
        await test(session);
        await session.AssertNothingSecretNothingWrittenAsync();
    }

    public static async Task<McpSession> StartAsync(SimVariants? variants = null, string token = SimTokens.Read)
    {
        ISecretProtector protector;
        try
        {
            protector = SecretProtectors.CreateDefault();
        }
        catch (PlatformNotSupportedException)
        {
            Assert.Skip(NeedsWindows);
            throw;
        }

        // An expired token is switched on after the setup: the connection was set up while it was valid.
        variants ??= new SimVariants();
        var sim = await Sim.StartAsync(variants with { ExpiredToken = false });
        string? root = null;
        try
        {
            if (!await CertificateTrustedAsync(sim.Host.BaseUrl))
            {
                Assert.Skip(CertificateNotTrusted);
            }

            root = Directory.CreateTempSubdirectory("polarion-mcp-it-").FullName;
            new ConnectionStore(new AppPaths(root), protector).Add(ConnectionName, sim.Host.BaseUrl, token);
            var env = new Dictionary<string, string> { ["POLARIONMCP_DATA"] = root };

            var test = await StdioClient.RunAsync(env, null, Ct, "connection", "test", ConnectionName);
            if (test.ExitCode != 0)
            {
                throw new InvalidOperationException($"connection test failed ({test.ExitCode}):\n{test.Stdout}\n{test.Stderr}");
            }

            sim.Host.Options.Variants = variants;

            var before = sim.Host.Requests.Count;
            var client = StdioClient.Start(env, "--stdio");
            JsonNode init;
            try
            {
                init = await client.InitializeAsync("integration-tests", Ct);
                await WaitForStartDetectionAsync(sim.Host, before);
            }
            catch
            {
                await client.DisposeAsync();
                throw;
            }

            var session = new McpSession(sim, root, token, client, init);
            session._outputs.Add(test.Stdout);
            session._outputs.Add(test.Stderr);
            return session;
        }
        catch
        {
            await sim.DisposeAsync();
            TryDelete(root);
            throw;
        }
    }

    public Task<McpToolResult> CallAsync(string tool, JsonObject? arguments = null) => Client.CallToolAsync(tool, arguments, Ct);

    /// <summary>Calls a tool and fails with the result text unless it succeeded.</summary>
    public async Task<JsonNode> CallOkAsync(string tool, JsonObject? arguments = null)
    {
        var result = await CallAsync(tool, arguments);
        Assert.False(result.IsError, $"{tool} failed: {result.Text}");
        Assert.True(result.Text.Length <= ResponseBudget, $"{tool}: {result.Text.Length} chars exceed the response budget of {ResponseBudget}");
        return result.Json ?? throw new InvalidDataException($"{tool}: result is not JSON: {result.Text}");
    }

    /// <summary>Calls a tool and returns the error text; fails if the call succeeded.</summary>
    public async Task<string> CallErrorAsync(string tool, JsonObject? arguments = null)
    {
        var result = await CallAsync(tool, arguments);
        Assert.True(result.IsError, $"{tool} should have failed but returned: {result.Text}");
        return result.Text;
    }

    public async Task<List<string>> ToolNamesAsync() =>
        [.. (await Client.ListToolsAsync(Ct)).Select(t => t!["name"]!.GetValue<string>())];

    /// <summary>
    /// The token appears nowhere in stdout, stderr, the audit log or the data folder, and the simulator
    /// saw only GET requests.
    /// </summary>
    public async Task AssertNothingSecretNothingWrittenAsync()
    {
        var places = new List<(string Where, string Text)>
        {
            ("stdout", Client.Stdout),
            ("stderr", Client.Stderr),
        };
        places.AddRange(_outputs.Select(o => ("connection test output", o)));
        foreach (var file in Directory.EnumerateFiles(DataRoot, "*", SearchOption.AllDirectories))
        {
            var bytes = await File.ReadAllBytesAsync(file, Ct);
            places.Add((Path.GetRelativePath(DataRoot, file), Encoding.UTF8.GetString(bytes)));
            places.Add((Path.GetRelativePath(DataRoot, file) + " (UTF-16)", Encoding.Unicode.GetString(bytes)));
        }

        Assert.True(Directory.EnumerateFiles(Path.Combine(DataRoot, "logs"), "*", SearchOption.AllDirectories).Any(), "no audit log written");
        foreach (var (where, text) in places)
        {
            Assert.False(text.Contains(Token, StringComparison.Ordinal), $"token found in {where}");
        }

        var methods = Sim.Host.Requests.Where(r => !r.Path.StartsWith("/_sim", StringComparison.Ordinal)).Select(r => r.Method).Distinct().ToList();
        Assert.Equal(["GET"], methods);
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await Sim.DisposeAsync();
        TryDelete(DataRoot);
    }

    /// <summary>
    /// The server detects in the background after its start (design D5 of the server change). Faults set
    /// by a test must not hit that detection, so wait until it has sent its requests and gone quiet.
    /// </summary>
    internal static async Task WaitForStartDetectionAsync(SimulatorHost host, int before)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        var last = -1;
        var quietSince = DateTime.UtcNow;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(100, Ct);
            var count = host.Requests.Count;
            if (count != last)
            {
                last = count;
                quietSince = DateTime.UtcNow;
            }
            else if (count > before && DateTime.UtcNow - quietSince > TimeSpan.FromMilliseconds(600))
            {
                return;
            }
        }
    }

    internal static async Task<bool> CertificateTrustedAsync(string baseUrl)
    {
        // The server uses the default certificate check; the same check here decides whether to skip.
        using var http = new HttpClient();
        try
        {
            using var response = await http.GetAsync(baseUrl + "/rest/v1/projects", Ct);
            return true;
        }
        catch (HttpRequestException ex) when (ex.InnerException is AuthenticationException || ex.HttpRequestError == HttpRequestError.SecureConnectionError)
        {
            return false;
        }
    }

    private static void TryDelete(string? root)
    {
        if (root is null)
        {
            return;
        }

        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

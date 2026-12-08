using System.Diagnostics;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Server;
using PolarionMcp.Core.Audit;
using PolarionMcp.Core.Tools;
using PolarionMcp.Server;

namespace PolarionMcp.Tests;

/// <summary>Talks raw JSON-RPC to the server over in-memory streams, like a client over stdio.</summary>
// spec: mcp-server, "Stdio transport" and "Tool listing"
public sealed class ServerProtocolTests : IAsyncDisposable
{
    private readonly Harness _h = new();
    private readonly Pipe _toServer = new();
    private readonly Pipe _fromServer = new();
    private readonly CancellationTokenSource _cts = new(TimeSpan.FromSeconds(30));
    private readonly McpServer _server;
    private readonly Task _run;
    private readonly StreamReader _reader;
    private int _id;

    public ServerProtocolTests()
    {
        _h.AddConnection("POLARION", "XPR_FW", "LAB");
        var transport = new StreamServerTransport(_toServer.Reader.AsStream(), _fromServer.Writer.AsStream(), McpSetup.ServerName, NullLoggerFactory.Instance);
        _server = McpServer.Create(transport, McpSetup.CreateOptions(_h.Executor()), NullLoggerFactory.Instance);
        _run = _server.RunAsync(_cts.Token);
        _reader = new StreamReader(_fromServer.Reader.AsStream(), Encoding.UTF8);
    }

    private async Task Send(JsonObject message) =>
        await _toServer.Writer.WriteAsync(Encoding.UTF8.GetBytes(message.ToJsonString() + "\n"), _cts.Token);

    private async Task<JsonNode> Request(string method, JsonObject? @params = null)
    {
        var id = ++_id;
        await Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = @params ?? new JsonObject() });
        while (true)
        {
            var line = await _reader.ReadLineAsync(_cts.Token) ?? throw new EndOfStreamException();
            var msg = JsonNode.Parse(line)!; // every output line must be JSON-RPC
            Assert.Equal("2.0", msg["jsonrpc"]!.GetValue<string>());
            if (msg["id"]?.GetValue<int>() == id)
            {
                return msg;
            }
        }
    }

    private async Task<JsonNode> Initialize()
    {
        var init = await Request("initialize", new JsonObject
        {
            ["protocolVersion"] = "2025-06-18",
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "claude-code", ["version"] = "1.0" },
        });
        await Send(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" });
        return init;
    }

    [Fact] // Scenario: Initialize handshake
    public async Task Initialize_reports_name_tools_and_instructions()
    {
        var init = await Initialize();
        Assert.Equal("polarion-mcp", init["result"]!["serverInfo"]!["name"]!.GetValue<string>());
        Assert.True(init["result"]!["capabilities"]!["tools"]!["listChanged"]!.GetValue<bool>());
        Assert.Contains("XPR_FW = XPR_FW name (POLARION)", init["result"]!["instructions"]!.GetValue<string>());
    }

    [Fact] // Scenario: System tools listed
    public async Task Tools_list_holds_the_system_tools_with_schemas()
    {
        await Initialize();
        var tools = (await Request("tools/list"))["result"]!["tools"]!.AsArray();
        var names = tools.Select(t => t!["name"]!.GetValue<string>()).ToList();
        Assert.Contains("polarion_list_projects", names);
        Assert.Contains("polarion_ping", names);
        Assert.DoesNotContain("polarion_get_history", names); // not in the REST API, and not implemented yet
        Assert.All(tools, t =>
        {
            Assert.Equal("object", t!["inputSchema"]!["type"]!.GetValue<string>());
            Assert.True(t["annotations"]!["readOnlyHint"]!.GetValue<bool>());
        });
    }

    [Fact] // add-polarion-tools: the five read tools, history stays missing, a read call end to end
    public async Task Tools_list_has_the_read_tools_and_get_requirements_answers()
    {
        _h.EditProject("POLARION", "XPR_FW", p => PolarionMcp.Core.Detection.RequirementMapping.ApplyTypes(p, [new("sysReq", "System Requirement")], [], DateTimeOffset.UtcNow));
        _h.Polarion.Add("XPR_FW", "XPR-12", "sysReq", "Emergency stop", i => i.Description = "<p>Shall <b>stop</b></p>");
        await Initialize();
        var names = (await Request("tools/list"))["result"]!["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()).ToList();
        Assert.Equal(["polarion_list_projects", "polarion_ping", "polarion_list_documents", "polarion_list_fields", "polarion_list_requirement_ids", "polarion_get_requirements", "polarion_get_links"], names);

        var call = await Request("tools/call", new JsonObject
        {
            ["name"] = "polarion_get_requirements",
            ["arguments"] = new JsonObject { ["project"] = "XPR_FW", ["ids"] = new JsonArray("XPR-12"), ["fields"] = new JsonArray("title", "description") },
        });
        Assert.NotEqual(true, call["result"]!["isError"]?.GetValue<bool>());
        var answer = JsonNode.Parse(call["result"]!["content"]![0]!["text"]!.GetValue<string>())!;
        Assert.Equal("""{"id":"XPR-12","title":"Emergency stop","description":"Shall stop"}""", answer["requirements"]![0]!.ToJsonString());
        Assert.Equal(1, _h.Records().Single(r => r.Tool == "polarion_get_requirements").Items);
    }

    [Fact]
    public async Task Call_uses_client_name_from_initialize()
    {
        await Initialize();
        var call = await Request("tools/call", new JsonObject { ["name"] = "polarion_list_projects", ["arguments"] = new JsonObject() });
        Assert.NotEqual(true, call["result"]!["isError"]?.GetValue<bool>());
        Assert.Contains("XPR_FW", call["result"]!["content"]![0]!["text"]!.GetValue<string>());
        Assert.Equal("Claude Code", _h.Records().Single().Client);
    }

    [Fact] // Scenario: Error does not stop the server
    public async Task Tool_errors_are_results_not_protocol_errors()
    {
        await Initialize();
        var call = await Request("tools/call", new JsonObject { ["name"] = "polarion_ping", ["arguments"] = new JsonObject { ["connection"] = "NOPE" } });
        Assert.Null(call["error"]);
        Assert.True(call["result"]!["isError"]!.GetValue<bool>());
        Assert.Contains("Unknown connection “NOPE”", call["result"]!["content"]![0]!["text"]!.GetValue<string>());

        var again = await Request("tools/call", new JsonObject { ["name"] = "polarion_list_projects", ["arguments"] = new JsonObject() });
        Assert.NotEqual(true, again["result"]!["isError"]?.GetValue<bool>());
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();
        _toServer.Writer.Complete();
        try
        {
            await _run;
        }
        catch (OperationCanceledException)
        {
        }

        await _server.DisposeAsync();
        _h.Dispose();
        _cts.Dispose();
    }
}

// spec: mcp-server, "Project selection"
public sealed class ProjectSelectionTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    private Task<ToolResult> Read(string? project)
    {
        var args = project is null ? Args.Of() : Args.Of(("project", project));
        return _h.Executor(TestTools.Catalog(TestTools.Read())).ExecuteAsync("polarion_test_read", args, "Claude Code", TestContext.Current.CancellationToken);
    }

    [Fact] // Scenario: Known project
    public async Task Known_project_is_used_directly()
    {
        _h.AddConnection("POLARION", "XPR_FW", "LAB");
        var r = await Read("xpr_fw");
        Assert.False(r.IsError, r.Text);
        Assert.Contains("/projects/XPR_FW/workitems", _h.Polarion.Requests.Single().RequestUri!.AbsolutePath);
        Assert.Equal(("POLARION", "XPR_FW"), (_h.Records().Single().Connection, _h.Records().Single().Project));
    }

    [Fact] // Scenario: Unknown project
    public async Task Unknown_project_lists_the_available_ones()
    {
        _h.AddConnection("POLARION", "XPR_FW", "LAB");
        _h.EditProject("POLARION", "LAB", p => p.Visible = false);
        var r = await Read("NOPE");
        Assert.True(r.IsError);
        Assert.Equal("Unknown project “NOPE”. Available: XPR_FW", r.Text);
        Assert.Empty(_h.Polarion.Requests);
    }

    [Fact]
    public async Task Missing_project_lists_the_available_ones()
    {
        _h.AddConnection("POLARION", "XPR_FW", "LAB");
        var r = await Read(null);
        Assert.True(r.IsError);
        Assert.StartsWith("Parameter “project” is missing. Available: ", r.Text);
        Assert.Contains("LAB", r.Text);
    }

    [Fact] // Scenario: Same project ID in two connections
    public async Task Same_project_in_two_connections_needs_the_prefix()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        _h.AddConnection("TEST", "XPR_FW");
        var r = await Read("XPR_FW");
        Assert.True(r.IsError);
        Assert.Equal("Project “XPR_FW” exists in several connections. Use POLARION/XPR_FW or TEST/XPR_FW.", r.Text);

        var ok = await Read("test/XPR_FW");
        Assert.False(ok.IsError, ok.Text);
        Assert.Equal("TEST", _h.Records().Last().Connection);
    }
}

// spec: mcp-server, "Server instructions"
public sealed class ServerInstructionsTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact] // Scenario: Instructions list projects
    public void Instructions_list_projects_with_name_and_connection()
    {
        _h.AddConnection("POLARION", "XPR_FW", "LAB");
        var text = _h.Executor().Instructions();
        Assert.Contains("- LAB = LAB name (POLARION)", text);
        Assert.Contains("- XPR_FW = XPR_FW name (POLARION)", text);
        Assert.Contains("without asking", text);
    }

    [Fact] // Scenario: Hidden project left out
    public void Hidden_and_unreadable_projects_are_left_out()
    {
        _h.AddConnection("POLARION", "XPR_FW", "LAB", "OLD");
        _h.EditProject("POLARION", "LAB", p => p.Visible = false);
        _h.EditProject("POLARION", "OLD", p => p.Read = PolarionMcp.Core.Connections.Right.No);
        var text = _h.Executor().Instructions();
        Assert.Contains("XPR_FW", text);
        Assert.DoesNotContain("LAB", text);
        Assert.DoesNotContain("OLD", text);
    }

    [Fact] // Scenario: Requirement types named
    public void Requirement_types_end_the_project_line_and_staged_reading_is_explained()
    {
        _h.AddConnection("POLARION", "XPR_FW", "LAB");
        _h.EditProject("POLARION", "XPR_FW", p => PolarionMcp.Core.Detection.RequirementMapping.ApplyTypes(p,
            [new("sysReq", "System Requirement"), new("softwareRequirement", "Software Requirement"), new("testcase", "Test Case")], [], DateTimeOffset.UtcNow));
        var text = _h.Executor().Instructions();
        Assert.Contains("- XPR_FW = XPR_FW name (POLARION) – requirement types: softwareRequirement, sysReq\n", text.ReplaceLineEndings("\n"));
        Assert.Contains("- LAB = LAB name (POLARION) – no requirement types set (polarion-mcp project types POLARION/LAB --set <types>)", text);
        Assert.Contains("polarion_list_requirement_ids", text);
        Assert.Contains("polarion_get_requirements", text);
        Assert.Contains("polarion_get_links", text);
    }

    [Fact]
    public void Without_connection_the_instructions_say_how_to_add_one()
    {
        Assert.Contains("polarion-mcp connection add", _h.Executor().Instructions());
    }

    [Fact]
    public void Instructions_contain_no_url_or_token()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var text = _h.Executor().Instructions();
        Assert.DoesNotContain("example.local", text);
        Assert.DoesNotContain(Harness.Token, text);
    }
}

// spec: mcp-server, "Error reporting" ("Token not echoed"); tool-permissions, system group
public sealed class SystemToolTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public async Task List_projects_shows_rights_and_token_status_without_secrets()
    {
        _h.AddConnection("POLARION", "XPR_FW", "LAB");
        _h.EditConnection("POLARION", c => c.TokenExpires = DateOnly.FromDateTime(DateTime.Today).AddDays(5));
        _h.EditProject("POLARION", "LAB", p => p.Visible = false);
        var r = await _h.Executor().ExecuteAsync("polarion_list_projects", null, "Claude Code", TestContext.Current.CancellationToken);
        Assert.False(r.IsError, r.Text);
        var json = JsonNode.Parse(r.Text)!;
        Assert.Equal("1 project(s) in 1 connection(s).", json["summary"]!.GetValue<string>());
        var conn = json["connections"]![0]!;
        Assert.Equal("expires in 5 days", conn["token"]!.GetValue<string>());
        Assert.Equal("XPR_FW", conn["projects"]![0]!["id"]!.GetValue<string>());
        Assert.Equal("off", conn["projects"]![0]!["write"]!.GetValue<string>());
        Assert.DoesNotContain("example.local", r.Text);
        Assert.DoesNotContain(Harness.Token, r.Text);
        Assert.Empty(_h.Polarion.Requests);
    }

    [Fact]
    public async Task Ping_reports_state_and_features_without_secrets()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var r = await _h.Executor().ExecuteAsync("polarion_ping", null, "Claude Code", TestContext.Current.CancellationToken);
        Assert.False(r.IsError, r.Text);
        var conn = JsonNode.Parse(r.Text)!["connections"]![0]!;
        Assert.Equal("OK", conn["state"]!.GetValue<string>());
        Assert.Equal("REST API v1", conn["interface"]!.GetValue<string>());
        Assert.Equal("not in REST API · postponed", conn["features"]!["change history"]!.GetValue<string>());
        Assert.DoesNotContain("example.local", r.Text);
        Assert.DoesNotContain(Harness.Token, r.Text);
    }

    [Fact] // Scenario: Token not echoed
    public async Task Ping_error_from_polarion_does_not_echo_the_token()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        _h.Polarion.Override("/projects", System.Net.HttpStatusCode.Forbidden, $$"""{"errors":[{"detail":"token {{Harness.Token}} lacks rights"}]}""");
        var r = await _h.Executor().ExecuteAsync("polarion_ping", null, "Claude Code", TestContext.Current.CancellationToken);
        Assert.DoesNotContain(Harness.Token, r.Text);
        Assert.Contains("403 No access", r.Text);
        Assert.DoesNotContain(Harness.Token, _h.AllFileText());
    }

    [Fact]
    public async Task Unreadable_token_is_reported_briefly()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        _h.Protector.Broken = true;
        var r = await _h.Executor().ExecuteAsync("polarion_ping", null, "Claude Code", TestContext.Current.CancellationToken);
        Assert.Contains("Token not readable – please replace it", r.Text);
    }
}

// spec: mcp-server, "Configuration reload"
public sealed class ConfigReloadTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact] // Scenario: Connection added while running
    public async Task Connection_added_while_running_triggers_list_changed()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var executor = _h.Executor();
        var notified = 0;
        using var monitor = new ToolListMonitor(executor, _h.Paths, _ =>
        {
            Interlocked.Increment(ref notified);
            return Task.CompletedTask;
        });

        Assert.False(await monitor.CheckAsync(TestContext.Current.CancellationToken));

        // Another process (Manager, CLI) adds a connection: the file watcher picks it up.
        new PolarionMcp.Core.Connections.ConnectionStore(_h.Paths, _h.Protector).Add("TEST", Harness.Url, Harness.Token, configure: c =>
            c.Projects.Add(new PolarionMcp.Core.Connections.ProjectSettings { Id = "LAB", Name = "Lab" }));
        await Eventually.True(() => Volatile.Read(ref notified) == 1);

        var r = await executor.ExecuteAsync("polarion_list_projects", null, "Claude Code", TestContext.Current.CancellationToken);
        Assert.Contains("\"TEST\"", r.Text);
        Assert.Contains("LAB = Lab (TEST)", executor.Instructions());
    }

    [Fact]
    public async Task Unchanged_listing_sends_nothing()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var notified = 0;
        using var monitor = new ToolListMonitor(_h.Executor(), _h.Paths, _ =>
        {
            notified++;
            return Task.CompletedTask;
        });
        _h.EditConnection("POLARION", c => c.ReminderDays = 7); // no effect on the listing
        Assert.False(await monitor.CheckAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, notified);
    }
}

/// <summary>Starts the real executable over stdio (design: smoke test, task 8.1).</summary>
// spec: mcp-server, "Stdio transport"
public sealed class StdioSmokeTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    private Process Start(params string[] args)
    {
        var dll = Path.Combine(AppContext.BaseDirectory, "polarion-mcp.dll");
        var psi = new ProcessStartInfo(DotnetHost(), ["exec", dll, .. args])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
        };
        psi.Environment["POLARIONMCP_DATA"] = _h.Root;
        psi.Environment["POLARIONMCP_PIPE"] = "PolarionMcp-smoke-" + Guid.NewGuid().ToString("N");
        return Process.Start(psi)!;
    }

    private static string DotnetHost() =>
        Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host ? host
        : Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet" ? Environment.ProcessPath!
        : "dotnet";

    [Fact] // Scenario: Initialize handshake, No stdout noise
    public async Task Exe_answers_initialize_and_tools_call_with_json_rpc_only()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        using var p = Start("--stdio");
        var ct = TestContext.Current.CancellationToken;
        try
        {
            async Task<JsonNode> Ask(int id, string method, JsonObject @params)
            {
                await p.StandardInput.WriteLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = @params }.ToJsonString());
                await p.StandardInput.FlushAsync(ct);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                while (true)
                {
                    var line = await p.StandardOutput.ReadLineAsync(timeout.Token) ?? throw new EndOfStreamException(await p.StandardError.ReadToEndAsync(ct));
                    var msg = JsonNode.Parse(line)!; // throws on any non-JSON stdout noise
                    Assert.Equal("2.0", msg["jsonrpc"]!.GetValue<string>());
                    if (msg["id"]?.GetValue<int>() == id)
                    {
                        return msg;
                    }
                }
            }

            var init = await Ask(1, "initialize", new JsonObject
            {
                ["protocolVersion"] = "2025-06-18",
                ["capabilities"] = new JsonObject(),
                ["clientInfo"] = new JsonObject { ["name"] = "smoke", ["version"] = "1" },
            });
            Assert.Equal("polarion-mcp", init["result"]!["serverInfo"]!["name"]!.GetValue<string>());
            await p.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");

            var call = await Ask(2, "tools/call", new JsonObject { ["name"] = "polarion_list_projects", ["arguments"] = new JsonObject() });
            Assert.Contains("XPR_FW", call["result"]!["content"]![0]!["text"]!.GetValue<string>());
        }
        finally
        {
            p.StandardInput.Close();
            if (!p.WaitForExit(10_000))
            {
                p.Kill(entireProcessTree: true);
            }
        }

        Assert.Contains(new AuditLog(_h.Paths).Read(new AuditFilter()), r => r.Tool == "polarion_list_projects" && r.Client == "smoke");
    }

    [Fact] // Scenario: Unknown arguments
    public async Task Unknown_argument_prints_usage_to_stderr_and_exits_2()
    {
        using var p = Start("--bogus");
        var stdout = await p.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var stderr = await p.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await p.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, p.ExitCode);
        Assert.Equal("", stdout);
        Assert.Contains("Usage:", stderr);
    }
}

using System.Text.Json.Nodes;
using PolarionMcp.Core.Connections;
using PolarionMcp.TestShared;
using PolarionSimulator;

namespace PolarionMcp.IntegrationTests.Screenshots;

/// <summary>
/// The manual's screenshots (spec user-documentation, "Screenshots are reproducible"): real runs of
/// <c>polarion-mcp</c> against the simulator, mapped to the manual's placeholders and drawn as SVG.
/// A normal run compares them with <c>docs/manual/images/</c>; with
/// <c>POLARIONMCP_WRITE_SCREENSHOTS=1</c> it writes them.
/// </summary>
[Trait("Set", "Full")]
public sealed partial class ManualScreenshots
{
    public const string WriteVariable = "POLARIONMCP_WRITE_SCREENSHOTS";

    public const string RegenerateHint =
        "regenerate with: $env:POLARIONMCP_WRITE_SCREENSHOTS = '1'; dotnet test --project tests/PolarionMcp.IntegrationTests -c Release --filter-class \"*ManualScreenshots\"";

    private const string Server = "POLARION";

    private readonly Dictionary<string, string> _images = new(StringComparer.Ordinal);

    private Runner? _run;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Screenshots_match_what_the_server_shows()
    {
        try
        {
            SecretProtectors.CreateDefault();
        }
        catch (PlatformNotSupportedException)
        {
            Assert.Skip(McpSession.NeedsWindows);
        }

        await using var sim = await Sim.StartAsync();
        if (!await McpSession.CertificateTrustedAsync(sim.Host.BaseUrl))
        {
            Assert.Skip(McpSession.CertificateNotTrusted);
        }

        var root = Directory.CreateTempSubdirectory("polarion-mcp-doc-").FullName;
        try
        {
            var run = _run = new Runner(sim.Host.BaseUrl, root);
            await CommandLineAsync(run);
            await ToolsAsync(sim, run);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }

        Publish();
    }

    private async Task CommandLineAsync(Runner run)
    {
        var url = run.SimulatorUrl;
        Terminal("cli-version", "polarion-mcp --version", await run.CliAsync(null, "--version"));
        Terminal("cli-connection-add-wrong-token", "Adding a connection with a wrong token",
            await run.CliAsync("not-a-valid-token", "connection", "add", Server, "--url", url));
        Terminal("cli-connection-add", "Adding a connection",
            await run.CliAsync(SimTokens.Read, "connection", "add", Server, "--url", url));
        Terminal("cli-connection-test", "Testing a connection", await run.CliAsync(null, "connection", "test", Server));
        Terminal("cli-connection-list", "Listing the connections", await run.CliAsync(null, "connection", "list"));
        Terminal("cli-project-types", "Requirement types of a project",
            await run.CliAsync(null, "project", "types", $"{Server}/{SimData.Small}"));
        Terminal("cli-project-types-set", "Setting the requirement types by hand",
            await run.CliAsync(null, "project", "types", $"{Server}/{SimData.Small}", "--set", "sysReq"),
            await run.CliAsync(null, "project", "types", $"{Server}/{SimData.Small}", "--auto"));
    }

    private async Task ToolsAsync(Sim sim, Runner run)
    {
        var env = run.Environment;
        var before = sim.Host.Requests.Count;
        await using var client = StdioClient.Start(env, "--stdio");
        await client.InitializeAsync("ai-client", Ct);
        await McpSession.WaitForStartDetectionAsync(sim.Host, before);

        async Task<(ChatItem Call, ChatItem Result, JsonNode? Json)> CallAsync(string tool, JsonObject? args = null)
        {
            var result = await client.CallToolAsync(tool, args, Ct);
            var call = new ChatItem(ChatRole.ToolCall, (args ?? []).ToJsonString(), tool);
            return (call, new ChatItem(result.IsError ? ChatRole.ToolError : ChatRole.ToolResult, result.Text, tool), result.IsError ? null : result.Json);
        }

        var projects = await CallAsync("polarion_list_projects");
        var offered = projects.Json!["connections"]![0]!["projects"]!.AsArray().Count;
        Chat("chat-list-projects", "First question", [
            new(ChatRole.User, "Which Polarion projects can you read?"),
            projects.Call, projects.Result,
            new(ChatRole.Assistant, $"I can read {offered} projects on the connection {Server}, for example PROJ-X (Project X) and PROJ-Y (Project Y)."),
        ]);

        var small = SimData.Small;
        var ids = await CallAsync("polarion_list_requirement_ids", Args.Of(("project", small), ("type", "sysReq"), ("status", "draft")));
        var idList = Args.Strings(ids.Json!["ids"]);
        Chat("chat-requirement-ids", "Reading in stages – step 1: the IDs", [
            new(ChatRole.User, "Which system requirements of PROJ-X are still in draft?"),
            ids.Call, ids.Result,
            new(ChatRole.Assistant, $"{ids.Json["total"]} system requirements of PROJ-X are in draft. I'll read their titles next."),
        ]);

        var first = idList.Take(3).ToList();
        var reqs = await CallAsync("polarion_get_requirements", Args.Of(("project", small), ("ids", Args.Array(first)), ("fields", Args.Array(["title", "status"]))));
        Chat("chat-get-requirements", "Reading in stages – step 2: only the needed fields", [
            new(ChatRole.User, "Show me the titles of the first three."),
            reqs.Call, reqs.Result,
            new(ChatRole.Assistant, "Here are the first three draft system requirements with their titles."),
        ]);

        var links = await CallAsync("polarion_get_links", Args.Of(("project", small), ("ids", Args.Array(first.Take(1)))));
        Chat("chat-get-links", "Reading in stages – step 3: the links", [
            new(ChatRole.User, $"What is {first[0]} linked to?"),
            links.Call, links.Result,
            new(ChatRole.Assistant, $"These are the work items linked to {first[0]}, with the link role and direction."),
        ]);

        var ping = await CallAsync("polarion_ping");
        Chat("chat-ping", "Checking the connection from the AI client", [
            new(ChatRole.User, "Is the Polarion connection working?"),
            ping.Call, ping.Result,
            new(ChatRole.Assistant, $"Yes. {Server} answers and its token is accepted."),
        ]);

        // Example 3 of chapter 6: only PROJ-X; a call for another project is refused.
        var permissions = Path.Combine(run.DataRoot, "permissions.json");
        await File.WriteAllTextAsync(permissions, $$"""
            {
              "schema": 1,
              "global": { "groups": {}, "tools": {} },
              "connections": { "{{Server}}": { "groups": { "ReadStructure": "Blocked", "ReadRequirements": "Blocked" }, "tools": {} } },
              "projects": { "{{Server}}/{{small}}": { "groups": { "ReadStructure": "Allowed", "ReadRequirements": "Allowed" }, "tools": {} } }
            }
            """, Ct);
        var medium = SimData.Medium;
        var blocked = await CallAsync("polarion_list_requirement_ids", Args.Of(("project", medium)));
        File.Delete(permissions);
        Chat("chat-blocked", "A call the permissions block", [
            new(ChatRole.User, "List the requirements of PROJ-Y."),
            blocked.Call, blocked.Result,
            new(ChatRole.Assistant, "I may not read PROJ-Y: your Polarion MCP permissions block it. I can read PROJ-X."),
        ]);

        AuditLog(run);

        sim.Host.Options.Variants = new SimVariants { ExpiredToken = true };
        var expired = await CallAsync("polarion_list_requirement_ids", Args.Of(("project", small)));
        Chat("chat-token-expired", "An expired token", [
            new(ChatRole.User, "List the requirements of PROJ-X."),
            expired.Call, expired.Result,
            new(ChatRole.Assistant, $"Polarion refused the token of {Server}. Please create a new token and run: polarion-mcp connection set-token {Server}"),
        ]);
        Terminal("cli-connection-test-expired", "Testing a connection whose token expired",
            await run.CliAsync(null, "connection", "test", Server));
        sim.Host.Options.Variants = new SimVariants();
    }

    /// <summary>The last lines of the activity log, as <c>Get-Content</c> shows them.</summary>
    private void AuditLog(Runner run)
    {
        var file = Directory.GetFiles(Path.Combine(run.DataRoot, "logs"), "audit-*.jsonl").Single();
        var lines = File.ReadAllLines(file).TakeLast(3).Select(l => run.Map(AuditVolatile().Replace(l, m => m.Groups[1].Value switch
        {
            "time" => "\"time\":\"2026-12-01T09:15:03.120+01:00\"",
            "durationMs" => "\"durationMs\":412",
            "processId" => "\"processId\":4711",
            _ => m.Value,
        })));
        const string command = @"Get-Content ""$env:LOCALAPPDATA\PolarionMcpData\logs\audit-2026-12-01.jsonl"" -Tail 3";
        _images["cli-audit-log"] = SvgScreenshot.Terminal("The last three entries of the activity log",
            [new(LineKind.Command, command), .. lines.Select(l => new TerminalLine(LineKind.Output, l))]);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"""(time|durationMs|processId)"":(""[^""]*""|\d+)")]
    private static partial System.Text.RegularExpressions.Regex AuditVolatile();

    private void Terminal(string name, string title, params Runner.CliRun[] runs) =>
        _images[name] = SvgScreenshot.Terminal(title, [.. runs.SelectMany(r => r.Lines)]);

    private void Chat(string name, string title, IReadOnlyList<ChatItem> items) =>
        _images[name] = SvgScreenshot.Chat(title, [.. items.Select(i => i with { Text = _run!.Map(i.Text) })]);

    private void Publish()
    {
        var folder = Path.Combine(RepoRoot(), "docs", "manual", "images");
        var write = Environment.GetEnvironmentVariable(WriteVariable) == "1";
        var problems = new List<string>();
        foreach (var (name, raw) in _images.OrderBy(i => i.Key, StringComparer.Ordinal))
        {
            var file = Path.Combine(folder, name + ".svg");
            var findings = ManualPlaceholders.Findings(raw);
            if (findings.Count > 0)
            {
                problems.Add($"{name}.svg shows {string.Join(", ", findings)}");
                continue;
            }

            if (write)
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(file, raw);
            }
            else if (!File.Exists(file) || File.ReadAllText(file).ReplaceLineEndings("\n") != raw)
            {
                problems.Add($"{name}.svg is stale");
            }
        }

        Assert.True(problems.Count == 0, string.Join("\n", problems) + (write ? "" : "\n" + RegenerateHint));
    }

    internal static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PolarionMcp.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("PolarionMcp.slnx not found above " + AppContext.BaseDirectory);
    }

    /// <summary>Runs <c>polarion-mcp</c> commands in one data folder and maps their output to placeholders.</summary>
    private sealed class Runner(string simulatorUrl, string dataRoot)
    {
        public sealed record CliRun(IReadOnlyList<TerminalLine> Lines);

        public string SimulatorUrl { get; } = simulatorUrl;

        public string DataRoot { get; } = dataRoot;

        public Dictionary<string, string> Environment { get; } = new() { ["POLARIONMCP_DATA"] = dataRoot };

        public async Task<CliRun> CliAsync(string? token, params string[] args)
        {
            var (exit, stdout, stderr) = await StdioClient.RunAsync(Environment, token, Ct, args);
            var lines = new List<TerminalLine> { new(LineKind.Command, Map("polarion-mcp " + string.Join(' ', args))) };
            if (token is not null)
            {
                // What the console shows while the token is typed: the prompt and nothing after it.
                lines.Add(new(LineKind.Input, "Token (input hidden):"));
            }

            lines.AddRange(Split(stdout).Select(l => new TerminalLine(LineKind.Output, Map(l))));
            lines.AddRange(Split(stderr).Select(l => new TerminalLine(exit == 0 ? LineKind.Output : LineKind.Error, Map(l))));
            return new CliRun(lines);
        }

        public string Map(string text) => ManualPlaceholders.Map(text, SimulatorUrl, DataRoot);

        private static IEnumerable<string> Split(string text) =>
            text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n').Where(_ => text.Length > 0);
    }
}

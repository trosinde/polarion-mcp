using System.Net;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Polarion;
using PolarionMcp.Core.Settings;
using PolarionMcp.Server;

namespace PolarionMcp.Tests;

// spec: server-settings, "Settings file"
public sealed class ServerSettingsTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    private void Write(string json, DateTime stamp)
    {
        _h.Paths.EnsureCreated();
        File.WriteAllText(_h.Paths.SettingsFile, json);
        File.SetLastWriteTimeUtc(_h.Paths.SettingsFile, stamp);
    }

    [Fact] // Scenario: No settings file
    public void Missing_file_means_the_default_budget()
    {
        Assert.Equal(60_000, new SettingsStore(_h.Paths).Get().ResponseBudgetChars);
        Assert.False(File.Exists(_h.Paths.SettingsFile));
    }

    [Fact] // Scenario: Value out of range
    public void Value_out_of_range_uses_the_default_and_warns()
    {
        Write("""{ "schema": 1, "responseBudgetChars": 500 }""", DateTime.UtcNow);
        var err = new StringWriter();
        Assert.Equal(60_000, new SettingsStore(_h.Paths, err).Get().ResponseBudgetChars);
        Assert.Contains("settings.json: responseBudgetChars must be between 10000 and 500000 – using 60000", err.ToString());
    }

    [Fact]
    public void Unreadable_file_uses_the_default_and_warns()
    {
        Write("{ not json", DateTime.UtcNow);
        var err = new StringWriter();
        Assert.Equal(60_000, new SettingsStore(_h.Paths, err).Get().ResponseBudgetChars);
        Assert.Contains("settings.json is not readable", err.ToString());
    }

    [Fact] // Scenario: Changed while running
    public void Change_applies_on_the_next_call()
    {
        var store = new SettingsStore(_h.Paths);
        Write("""{ "schema": 1, "responseBudgetChars": 30000 }""", DateTime.UtcNow.AddMinutes(-1));
        Assert.Equal(30_000, store.Get().ResponseBudgetChars);
        Write("""{ "schema": 1, "responseBudgetChars": 20000 }""", DateTime.UtcNow);
        Assert.Equal(20_000, store.Get().ResponseBudgetChars);
    }

    [Fact]
    public async Task Executor_reads_the_budget_per_call()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var budgets = new List<int>();
        var tool = new PolarionMcp.Core.Tools.ToolDefinition("polarion_test_budget", PolarionMcp.Core.Permissions.ToolGroup.ReadRequirements, "Test.",
            ctx => PolarionMcp.Core.Tools.SchemaBuilder.Object(PolarionMcp.Core.Tools.SchemaBuilder.Project(ctx)), inv =>
            {
                budgets.Add(inv.ResponseBudget);
                return Task.FromResult(new PolarionMcp.Core.Tools.ToolOutput("{}"));
            });
        var executor = _h.Executor(TestTools.Catalog(tool));
        await executor.ExecuteAsync("polarion_test_budget", Args.Of(("project", "XPR_FW")), "Claude Code", TestContext.Current.CancellationToken);
        Write("""{ "schema": 1, "responseBudgetChars": 20000 }""", DateTime.UtcNow);
        await executor.ExecuteAsync("polarion_test_budget", Args.Of(("project", "XPR_FW")), "Claude Code", TestContext.Current.CancellationToken);
        Assert.Equal([60_000, 20_000], budgets);
    }
}

// spec: requirement-types, "Automatic requirement mapping"
public sealed class RequirementMappingTests
{
    private static NamedValue T(string id, string? name = null) => new(id, name ?? id);

    [Theory]
    [InlineData("sysReq", true)]
    [InlineData("softwareRequirement", true)]
    [InlineData("requirement", true)]
    [InlineData("sys_req", true)]
    [InlineData("SWReq", true)]
    [InlineData("requirements", true)]
    [InlineData("changeRequest", false)]
    [InlineData("testcase", false)]
    [InlineData("prerequisite", false)]
    [InlineData("frequency", false)]
    public void Type_id_words_decide(string id, bool expected) =>
        Assert.Equal(expected, RequirementMapping.IsRequirementType(T(id, "x")));

    [Fact]
    public void Type_name_counts_too()
    {
        Assert.True(RequirementMapping.IsRequirementType(T("sr", "System Requirement")));
        Assert.False(RequirementMapping.IsRequirementType(T("cr", "Change Request")));
    }

    [Fact] // Scenario: Project-specific names
    public void Project_specific_names_are_mapped()
    {
        var types = new[] { T("sysReq"), T("softwareRequirement"), T("changeRequest"), T("testcase") };
        Assert.Equal(["sysReq", "softwareRequirement"], RequirementMapping.Auto(types));
    }

    [Fact] // Scenario: Manual mapping kept
    public void Manual_mapping_is_kept()
    {
        var p = new ProjectSettings { Id = "XPR_FW", RequirementTypes = ["spec"], RequirementTypesSource = MappingSource.Manual };
        RequirementMapping.ApplyTypes(p, [T("spec"), T("sysReq")], [], DateTimeOffset.UtcNow);
        Assert.Equal(["spec"], p.RequirementTypes);
        Assert.Equal(MappingSource.Manual, p.RequirementTypesSource);
        Assert.Equal(2, p.WorkItemTypes!.Count);
    }

    [Fact]
    public void Auto_mapping_is_recomputed()
    {
        var p = new ProjectSettings { Id = "XPR_FW", RequirementTypes = ["old"], RequirementTypesSource = MappingSource.Auto };
        RequirementMapping.ApplyTypes(p, [T("sysReq"), T("testcase")], null, DateTimeOffset.UtcNow);
        Assert.Equal(["sysReq"], p.RequirementTypes);
        Assert.Null(p.LinkRoles); // null roles: keep what was stored
    }
}

// spec: requirement-types, "Type and link role detection"
public sealed class TypeDetectionTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact] // Scenario: Server start with many projects
    public async Task Base_detection_first_then_types_in_batches_with_get_only()
    {
        _h.Polarion.Projects.Clear();
        _h.Polarion.Projects.AddRange(Enumerable.Range(1, 300).Select(i => ($"P{i:000}", $"Project {i}")));
        _h.AddConnection("POLARION");
        var executor = _h.Executor();

        await executor.DetectAsync(null, TestContext.Current.CancellationToken);
        var projects = _h.Store.Find("POLARION")!.Projects;
        Assert.Equal(300, projects.Count);
        Assert.All(projects, p => Assert.Null(p.WorkItemTypes)); // the base detection reads no types

        var signatures = new List<string>();
        var saves = 0;
        var updated = await executor.DetectTypesAsync(null, staleOnly: true, _ =>
        {
            saves++;
            signatures.Add(executor.ListingSignature());
            return Task.CompletedTask;
        }, TestContext.Current.CancellationToken);

        Assert.Equal(300, updated);
        Assert.Equal(15, saves); // saved every 20 projects
        Assert.True(_h.Polarion.PeakParallel <= 4);
        Assert.All(_h.Store.Find("POLARION")!.Projects, p =>
        {
            Assert.Equal(["sysReq", "softwareRequirement"], p.RequirementTypes);
            Assert.Equal(MappingSource.Auto, p.RequirementTypesSource);
            Assert.Equal(3, p.LinkRoles!.Count);
        });
        Assert.Contains("sysReq", signatures[^1]); // the type enum reaches the schemas
        Assert.All(_h.Polarion.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));

        // Fresh types are not read again.
        var before = _h.Polarion.Requests.Count;
        Assert.Equal(0, await executor.DetectTypesAsync(null, staleOnly: true, null, TestContext.Current.CancellationToken));
        Assert.Equal(before, _h.Polarion.Requests.Count);
    }

    [Fact]
    public async Task Types_older_than_24_hours_are_refreshed()
    {
        _h.AddConnection("POLARION", "XPR_FW", "LAB");
        _h.EditProject("POLARION", "XPR_FW", p => RequirementMapping.ApplyTypes(p, [new("old", "Old")], [], DateTimeOffset.UtcNow.AddHours(-25)));
        _h.EditProject("POLARION", "LAB", p => RequirementMapping.ApplyTypes(p, [new("labReq", "Lab Req")], [], DateTimeOffset.UtcNow.AddHours(-1)));
        Assert.Equal(1, await _h.Executor().DetectTypesAsync(null, staleOnly: true, null, TestContext.Current.CancellationToken));
        Assert.Equal(["sysReq", "softwareRequirement"], _h.Store.Find("POLARION")!.FindProject("XPR_FW")!.RequirementTypes);
        Assert.Equal(["labReq"], _h.Store.Find("POLARION")!.FindProject("LAB")!.RequirementTypes);
    }

    [Fact] // Scenario: Link roles not detectable
    public async Task Roles_404_leave_no_roles_and_no_enum()
    {
        _h.Polarion.LinkRoles = null;
        _h.AddConnection("POLARION", "XPR_FW");
        await _h.Executor().DetectTypesAsync(null, staleOnly: false, null, TestContext.Current.CancellationToken);
        var p = _h.Store.Find("POLARION")!.FindProject("XPR_FW")!;
        Assert.Empty(p.LinkRoles!);
        Assert.Equal(["sysReq", "softwareRequirement"], p.RequirementTypes);

        var links = _h.Executor().VisibleTools().Single(t => t.Tool.Name == "polarion_get_links");
        Assert.Null(links.Schema["properties"]!["roles"]!["items"]!["enum"]);
    }

    [Fact]
    public async Task Failing_type_request_keeps_the_stored_types()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        _h.EditProject("POLARION", "XPR_FW", p => RequirementMapping.ApplyTypes(p, [new("specReq", "Spec")], [], DateTimeOffset.UtcNow.AddDays(-2)));
        _h.Polarion.Override("/fields/type/", HttpStatusCode.InternalServerError);
        await _h.Executor().DetectTypesAsync(null, staleOnly: true, null, TestContext.Current.CancellationToken);
        Assert.Equal(["specReq"], _h.Store.Find("POLARION")!.FindProject("XPR_FW")!.RequirementTypes);
    }

    [Fact]
    public async Task Connection_add_runs_the_full_type_pass()
    {
        var output = new StringWriter();
        var code = await new ConnectionCommand(_h.Store, _h.Clients, () => Harness.Token, output, new StringWriter())
            .RunAsync(["add", "POLARION", "--url", Harness.Url], TestContext.Current.CancellationToken);
        Assert.Equal(0, code);
        Assert.All(_h.Store.Find("POLARION")!.Projects, p => Assert.Equal(["sysReq", "softwareRequirement"], p.RequirementTypes));
        Assert.Contains("Requirement types set for 2 of 2 projects", output.ToString());
    }
}

// spec: connections – old files stay readable (design "Migration Plan")
public sealed class ConnectionStoreMigrationTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public void Change_1_file_without_the_new_fields_loads_and_saves()
    {
        _h.Paths.EnsureCreated();
        File.WriteAllText(_h.Paths.ConnectionsFile, """
            {
              "schema": 1,
              "connections": [
                {
                  "id": "c1", "shortName": "POLARION", "url": "https://polarion.example.local/polarion", "reminderDays": 14,
                  "projects": [ { "id": "XPR_FW", "name": "XPR Firmware", "visible": true, "writeEnabled": false, "read": "Yes", "write": "Unknown" } ]
                }
              ]
            }
            """);
        var p = _h.Store.Find("POLARION")!.FindProject("XPR_FW")!;
        Assert.Null(p.WorkItemTypes);
        Assert.Empty(p.RequirementTypeIds);
        Assert.Null(p.RequirementTypesSource);

        _h.EditProject("POLARION", "XPR_FW", x => RequirementMapping.ApplyTypes(x, [new("sysReq", "System Requirement")], [new("verifies", "verifies")], DateTimeOffset.UtcNow));
        var text = File.ReadAllText(_h.Paths.ConnectionsFile);
        Assert.Contains("\"requirementTypesSource\": \"auto\"", text);
        Assert.Contains("\"workItemTypes\"", text);
        Assert.Contains("\"schema\": 1", text);
        Assert.Equal(["sysReq"], new ConnectionStore(_h.Paths, _h.Protector).Find("POLARION")!.FindProject("XPR_FW")!.RequirementTypes);
    }
}

// spec: requirement-types, "Project types command"
public sealed class ProjectTypesCommandTests : IDisposable
{
    private readonly Harness _h = new();
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();

    public ProjectTypesCommandTests()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        _h.EditProject("POLARION", "XPR_FW", p => RequirementMapping.ApplyTypes(p,
            [new("sysReq", "System Requirement"), new("spec", "Specification"), new("testcase", "Test Case")], [new("verifies", "verifies")], DateTimeOffset.UtcNow));
    }

    public void Dispose() => _h.Dispose();

    private int Run(params string[] args) => new ProjectCommand(_h.Store, _out, _err).Run(args);

    private ProjectSettings Project => _h.Store.Find("POLARION")!.FindProject("XPR_FW")!;

    [Fact]
    public void Show_lists_types_roles_and_mapping()
    {
        Assert.Equal(0, Run("types", "POLARION/XPR_FW"));
        var text = _out.ToString();
        Assert.Contains("sysReq (System Requirement), spec (Specification), testcase (Test Case)", text);
        Assert.Contains("Link roles        verifies", text);
        Assert.Contains("Requirement types sysReq (automatic)", text);
    }

    [Fact] // Scenario: Set the mapping
    public async Task Set_stores_a_manual_mapping_and_servers_notice()
    {
        var executor = _h.Executor();
        var notified = 0;
        using var monitor = new ToolListMonitor(executor, _h.Paths, _ =>
        {
            Interlocked.Increment(ref notified);
            return Task.CompletedTask;
        });

        Assert.Equal(0, Run("types", "POLARION/XPR_FW", "--set", "spec,sysReq"));
        Assert.Equal(["spec", "sysReq"], Project.RequirementTypes);
        Assert.Equal(MappingSource.Manual, Project.RequirementTypesSource);
        Assert.Contains("Requirement types spec, sysReq (manual)", _out.ToString());
        await Eventually.True(() => Volatile.Read(ref notified) >= 1);

        // The detection keeps a manual mapping.
        await executor.DetectTypesAsync(null, staleOnly: false, null, TestContext.Current.CancellationToken);
        Assert.Equal(["spec", "sysReq"], Project.RequirementTypes);
    }

    [Fact] // Scenario: Unknown type
    public void Unknown_type_is_rejected_and_nothing_changes()
    {
        Assert.Equal(1, Run("types", "POLARION/XPR_FW", "--set", "foo"));
        Assert.Contains("Unknown type “foo” in XPR_FW. Types: sysReq, spec, testcase", _err.ToString());
        Assert.Equal(["sysReq"], Project.RequirementTypes);
        Assert.Equal(MappingSource.Auto, Project.RequirementTypesSource);
    }

    [Fact]
    public void Auto_returns_to_the_automatic_mapping()
    {
        Run("types", "POLARION/XPR_FW", "--set", "spec");
        Assert.Equal(0, Run("types", "POLARION/XPR_FW", "--auto"));
        Assert.Equal(["sysReq"], Project.RequirementTypes);
        Assert.Equal(MappingSource.Auto, Project.RequirementTypesSource);
    }

    [Fact]
    public void Bad_arguments_print_usage()
    {
        Assert.Equal(2, Run("types"));
        Assert.Contains("Usage:", _err.ToString());
        Assert.Equal(1, Run("types", "XPR_FW"));
        Assert.Equal(1, Run("types", "POLARION/NOPE"));
    }
}

// spec: capability-detection, "Detection runs without configuration" (new features)
public sealed class FeatureDetectionTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<DetectionResult> Detect()
    {
        var c = new Connection { ShortName = "POLARION", Url = Harness.Url };
        return (await new CapabilityDetector().DetectAsync(_h.Clients.Create(c, Harness.Token), TestContext.Current.CancellationToken)).Result;
    }

    [Fact] // Scenario: Instance before Polarion 2512
    public async Task Fields_metadata_404_is_no_and_list_fields_stays_listed()
    {
        var d = await Detect();
        Assert.Equal(FeatureState.No, d[Feature.FieldsMetadata]);
        Assert.Null(d.FieldsMetadataScope);

        _h.AddConnection("POLARION", "XPR_FW");
        _h.EditConnection("POLARION", c => c.Detection = d);
        Assert.Contains(_h.Executor().VisibleTools(), t => t.Tool.Name == "polarion_list_fields");
    }

    [Fact]
    public async Task Fields_metadata_answer_is_yes_with_its_scope()
    {
        _h.Polarion.FieldsMetadata = true;
        var d = await Detect();
        Assert.Equal(FeatureState.Yes, d[Feature.FieldsMetadata]);
        Assert.Equal("project", d.FieldsMetadataScope);
    }

    [Fact]
    public async Task Document_list_yes()
    {
        var d = await Detect();
        Assert.Equal(FeatureState.Yes, d[Feature.DocumentList]);
        Assert.Equal("project", d.DocumentListScope);
    }

    [Fact]
    public async Task Document_list_no_hides_tool_and_parameter()
    {
        _h.Polarion.DocumentsSupported = false;
        var d = await Detect();
        Assert.Equal(FeatureState.No, d[Feature.DocumentList]);

        _h.AddConnection("POLARION", "XPR_FW");
        _h.EditConnection("POLARION", c => c.Detection = d);
        var tools = _h.Executor().VisibleTools();
        Assert.DoesNotContain(tools, t => t.Tool.Name == "polarion_list_documents");
        Assert.Null(tools.Single(t => t.Tool.Name == "polarion_list_requirement_ids").Schema["properties"]!["document"]);
    }

    [Fact]
    public async Task Changed_since_no_hides_the_parameter()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        _h.EditConnection("POLARION", c => c.Detection!.Features[Feature.ChangedSince] = FeatureState.No);
        var schema = _h.Executor().VisibleTools().Single(t => t.Tool.Name == "polarion_list_requirement_ids").Schema;
        Assert.Null(schema["properties"]!["changedSince"]);
        Assert.NotNull(schema["properties"]!["document"]);
        await Task.CompletedTask;
    }
}

// spec: capability-detection, "Probe command" (new endpoints)
public sealed class ProbeEndpointTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public async Task Probe_covers_the_new_endpoints_anonymised_and_get_only()
    {
        var c = _h.AddConnection("POLARION", "XPR_FW");
        _h.Polarion.Documents["XPR_FW"] = [new FakeDocument("Specs", "Secret Spec", "Secret document title", ["XPR-1"])];
        _h.Polarion.Override("/spaces/_default/documents", HttpStatusCode.OK,
            """{"data":[{"type":"documents","id":"XPR_FW/Specs/Secret Spec","attributes":{"title":"Secret document title"}}]}""");
        var outDir = Path.Combine(_h.Root, "probe-results");
        var console = new StringWriter();
        await new Probe(_h.Clients.Create(c, Harness.Token), console).RunAsync(outDir, TestContext.Current.CancellationToken);

        var text = console.ToString();
        foreach (var decides in new[] { "incoming links query", "work item types", "link roles", "fields metadata, project path", "fields metadata, global path", "document list: all documents of the project", "document list: documents of the default space", "document filter: work items of a document" })
        {
            Assert.Contains("→ " + decides, text);
        }

        Assert.Contains("GET /projects/{project}/spaces/{space}/documents/{document}/parts", text);
        Assert.Contains("query={link query}", text);
        var all = string.Join("\n", Directory.GetFiles(outDir, "*.json").Select(File.ReadAllText));
        foreach (var secret in new[] { "XPR_FW", "Secret Spec", "Secret document title", "XPR-1", "sysReq" })
        {
            Assert.DoesNotContain(secret, all);
            Assert.DoesNotContain(secret, text);
        }

        Assert.All(_h.Polarion.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }
}

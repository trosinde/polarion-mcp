using System.Text.Json.Nodes;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Settings;
using PolarionMcp.Server;

namespace PolarionMcp.Tests;

// spec: server-settings, "Settings file"
public sealed class ServerSettingsTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact] // Scenario: No settings file
    public void Missing_file_means_the_default_budget()
    {
        Assert.False(File.Exists(_h.Paths.SettingsFile));
        Assert.Equal(60_000, _h.Settings.Get().ResponseBudgetChars);
        Assert.Equal("", _h.SettingsWarnings.ToString());
    }

    [Fact] // Scenario: Value out of range
    public void Value_out_of_range_uses_the_default_and_warns()
    {
        Directory.CreateDirectory(_h.Root);
        File.WriteAllText(_h.Paths.SettingsFile, """{ "schema": 1, "responseBudgetChars": 500 }""");
        Assert.Equal(60_000, _h.Settings.Get().ResponseBudgetChars);
        Assert.Contains("settings.json: responseBudgetChars must be between 10000 and 500000 – using 60000", _h.SettingsWarnings.ToString());
    }

    [Fact]
    public void Unreadable_file_uses_defaults_and_warns()
    {
        Directory.CreateDirectory(_h.Root);
        File.WriteAllText(_h.Paths.SettingsFile, "{ not json");
        Assert.Equal(60_000, _h.Settings.Get().ResponseBudgetChars);
        Assert.Contains("settings.json is not readable", _h.SettingsWarnings.ToString());
    }

    [Fact] // Scenario: Changed while running
    public void Changed_value_applies_on_the_next_read()
    {
        Assert.Equal(60_000, _h.Settings.Get().ResponseBudgetChars);
        new SettingsStore(_h.Paths, TextWriter.Null).Save(new ServerSettings { ResponseBudgetChars = 20_000 });
        Assert.Equal(20_000, _h.Settings.Get().ResponseBudgetChars);
        File.WriteAllText(_h.Paths.SettingsFile, """{ "schema": 1, "responseBudgetChars": 250000 }""");
        Assert.Equal(250_000, _h.Settings.Get().ResponseBudgetChars);
    }
}

// spec: requirement-types (design D1: old files stay valid)
public sealed class ConnectionStoreCompatibilityTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public void File_of_change_1_without_type_fields_loads_and_saves()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var json = JsonNode.Parse(File.ReadAllText(_h.Paths.ConnectionsFile))!;
        foreach (var p in json["connections"]![0]!["projects"]!.AsArray())
        {
            foreach (var key in new[] { "workItemTypes", "linkRoles", "requirementTypes", "requirementTypesSource", "typesDetectedAt" })
            {
                p!.AsObject().Remove(key);
            }
        }

        File.WriteAllText(_h.Paths.ConnectionsFile, json.ToJsonString());
        var store = new ConnectionStore(_h.Paths, _h.Protector);
        var project = store.Find("POLARION")!.FindProject("XPR_FW")!;
        Assert.Null(project.WorkItemTypes);
        Assert.Null(project.RequirementTypes);
        Assert.Equal(MappingSource.Auto, project.RequirementTypesSource);

        store.Update(doc => ConnectionStore.Require(doc, "POLARION").FindProject("XPR_FW")!.Name = "Renamed");
        Assert.Equal("Renamed", new ConnectionStore(_h.Paths, _h.Protector).Find("POLARION")!.FindProject("XPR_FW")!.Name);
    }
}

// spec: requirement-types, "Automatic requirement mapping"
public sealed class RequirementMappingTests
{
    [Theory] // Scenario: Project-specific names
    [InlineData("sysReq", "Sys Req", true)]
    [InlineData("softwareRequirement", "Software Requirement", true)]
    [InlineData("spec", "System Requirement", true)]
    [InlineData("REQ_HW", "Hardware", true)]
    [InlineData("user-requirements", "User requirements", true)]
    [InlineData("changeRequest", "Change Request", false)]
    [InlineData("testcase", "Test Case", false)]
    [InlineData("requestForQuote", "RFQ", false)]
    public void Words_req_and_requirement_mark_requirement_types(string id, string name, bool expected) =>
        Assert.Equal(expected, RequirementMapping.LooksLikeRequirement(new NamedValue(id, name)));

    [Fact]
    public void Propose_keeps_the_type_order()
    {
        var types = new[] { new NamedValue("sysReq", "System Requirement"), new NamedValue("softwareRequirement", "Software Requirement"), new NamedValue("changeRequest", "Change Request"), new NamedValue("testcase", "Test Case") };
        Assert.Equal(["sysReq", "softwareRequirement"], RequirementMapping.Propose(types));
    }

    [Fact] // Scenario: Manual mapping kept
    public void Manual_mapping_is_kept_when_the_detection_runs_again()
    {
        var p = new ProjectSettings { Id = "XPR_FW", RequirementTypes = ["spec"], RequirementTypesSource = MappingSource.Manual };
        RequirementMapping.ApplyDetected(p, [new NamedValue("spec", "Spec"), new NamedValue("sysReq", "System Requirement")], [], DateTimeOffset.UtcNow);
        Assert.Equal(["spec"], p.RequirementTypes);
        Assert.Equal(2, p.WorkItemTypes!.Count);
    }

    [Fact]
    public void Automatic_mapping_is_recomputed()
    {
        var p = new ProjectSettings { Id = "XPR_FW", RequirementTypes = ["old"] };
        RequirementMapping.ApplyDetected(p, [new NamedValue("sysReq", "System Requirement")], null, DateTimeOffset.UtcNow);
        Assert.Equal(["sysReq"], p.RequirementTypes);
        Assert.Null(p.LinkRoles); // roles not answered: stay unknown
    }
}

// spec: requirement-types, "Type and link role detection"
public sealed class TypeDetectionTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    private void ClearTypes() => _h.Store.Update(doc =>
    {
        foreach (var p in doc.Connections.SelectMany(c => c.Projects))
        {
            p.WorkItemTypes = null;
            p.LinkRoles = null;
            p.RequirementTypes = null;
            p.TypesDetectedAt = null;
        }
    });

    [Fact] // Scenario: Server start with many projects
    public async Task Types_of_300_projects_follow_the_base_detection()
    {
        _h.Polarion.Projects.Clear();
        _h.Polarion.Projects.AddRange(Enumerable.Range(1, 300).Select(i => ($"P{i:000}", $"Project {i}")));
        _h.AddConnection("POLARION");
        ClearTypes();

        var executor = _h.Executor();
        await executor.DetectAsync(null, TestContext.Current.CancellationToken);
        Assert.Equal(300, _h.Store.Find("POLARION")!.Projects.Count(p => p.IsOffered));
        Assert.Equal(0, _h.Polarion.Count("/fields/type/"));          // the base detection reads no types
        var before = executor.ListingSignature();

        var updated = await new TypeDetector(_h.Store, _h.Clients).RefreshAsync(null, full: false, TestContext.Current.CancellationToken);

        Assert.Equal(300, updated);
        Assert.Equal(300, _h.Polarion.Count("/fields/type/"));
        Assert.True(_h.Polarion.PeakParallel <= 4, $"peak {_h.Polarion.PeakParallel}");
        Assert.All(_h.Store.Find("POLARION")!.Projects, p =>
        {
            Assert.Equal(["sysReq", "softwareRequirement"], p.RequirementTypes);
            Assert.Equal(3, p.LinkRoles!.Count);
        });
        Assert.NotEqual(before, executor.ListingSignature()); // the type enum changed → tools/list_changed
        Assert.All(_h.Polarion.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task Fresh_types_are_not_read_again_within_24_hours()
    {
        _h.AddConnection("POLARION", "XPR_FW", "LAB");
        _h.EditProject("POLARION", "LAB", p => p.TypesDetectedAt = DateTimeOffset.UtcNow.AddHours(-25));
        var updated = await new TypeDetector(_h.Store, _h.Clients).RefreshAsync(null, full: false, TestContext.Current.CancellationToken);
        Assert.Equal(1, updated);
        Assert.Equal(1, _h.Polarion.Count("/projects/LAB/workitems/fields/type/"));
        Assert.Equal(0, _h.Polarion.Count("/projects/XPR_FW/workitems/fields/type/"));
    }

    [Fact] // Scenario: Link roles not detectable
    public async Task Missing_role_endpoint_leaves_no_roles_and_no_enum()
    {
        _h.Polarion.RolesAvailable = false;
        _h.AddConnection("POLARION", "XPR_FW");
        ClearTypes();
        await new TypeDetector(_h.Store, _h.Clients).RefreshAsync(null, full: true, TestContext.Current.CancellationToken);

        var p = _h.Store.Find("POLARION")!.FindProject("XPR_FW")!;
        Assert.Empty(p.LinkRoles!);
        Assert.Equal(["sysReq", "softwareRequirement"], p.RequirementTypes);
        var schema = _h.Executor().VisibleTools().Single(t => t.Tool.Name == "polarion_get_links").Schema;
        Assert.Null(schema["properties"]!["roles"]!["items"]!["enum"]);
    }

    [Fact]
    public async Task Connection_test_runs_the_full_type_pass()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        ClearTypes();
        var output = new StringWriter();
        var code = await new ConnectionCommand(_h.Store, _h.Clients, () => null, output, new StringWriter()).RunAsync(["test", "POLARION"], TestContext.Current.CancellationToken);
        Assert.Equal(0, code);
        Assert.Equal(["sysReq", "softwareRequirement"], _h.Store.Find("POLARION")!.FindProject("XPR_FW")!.RequirementTypes);
        Assert.Contains("Requirement types set for 2 of 2 projects", output.ToString());
    }
}

// spec: requirement-types, "Project types command"
public sealed class ProjectTypesCommandTests : IDisposable
{
    private readonly Harness _h = new();
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();

    public ProjectTypesCommandTests() => _h.AddConnection("POLARION", "XPR_FW", "LAB");

    public void Dispose() => _h.Dispose();

    private Task<int> Run(params string[] args) =>
        new ProjectCommand(_h.Store, _h.Clients, _out, _err).RunAsync(args, TestContext.Current.CancellationToken);

    private ProjectSettings Project => _h.Store.Find("POLARION")!.FindProject("XPR_FW")!;

    [Fact]
    public async Task Show_lists_types_roles_and_mapping()
    {
        Assert.Equal(0, await Run("types", "POLARION/XPR_FW"));
        var text = _out.ToString();
        Assert.Contains("sysReq (System Requirement)", text);
        Assert.Contains("verifies", text);
        Assert.Contains("Requirement types  sysReq, softwareRequirement (automatic)", text);
    }

    [Fact] // Scenario: Set the mapping
    public async Task Set_marks_the_mapping_manual()
    {
        _h.EditProject("POLARION", "XPR_FW", p => p.WorkItemTypes!.Add(new NamedValue("spec", "Specification")));
        var before = _h.Executor().ListingSignature();
        Assert.Equal(0, await Run("types", "POLARION/XPR_FW", "--set", "spec,sysReq"));
        Assert.Equal(["spec", "sysReq"], Project.RequirementTypes);
        Assert.Equal(MappingSource.Manual, Project.RequirementTypesSource);
        Assert.Contains("(manual)", _out.ToString());
        Assert.NotEqual(before, _h.Executor().ListingSignature()); // running servers see a changed schema
    }

    [Fact] // Scenario: Unknown type
    public async Task Unknown_type_is_rejected_and_nothing_changes()
    {
        Assert.Equal(1, await Run("types", "POLARION/XPR_FW", "--set", "foo"));
        Assert.Contains("Unknown type “foo” in XPR_FW. Types: sysReq, softwareRequirement, changeRequest, testcase", _err.ToString());
        Assert.Equal(["sysReq", "softwareRequirement"], Project.RequirementTypes);
        Assert.Equal(MappingSource.Auto, Project.RequirementTypesSource);
    }

    [Fact]
    public async Task Auto_returns_to_the_automatic_mapping()
    {
        await Run("types", "POLARION/XPR_FW", "--set", "testcase");
        Assert.Equal(["testcase"], Project.RequirementTypes);
        Assert.Equal(0, await Run("types", "POLARION/XPR_FW", "--auto"));
        Assert.Equal(["sysReq", "softwareRequirement"], Project.RequirementTypes);
        Assert.Equal(MappingSource.Auto, Project.RequirementTypesSource);
    }

    [Fact]
    public async Task Types_not_detected_yet_are_read_first()
    {
        _h.EditProject("POLARION", "XPR_FW", p => p.WorkItemTypes = null);
        Assert.Equal(0, await Run("types", "XPR_FW"));
        Assert.Equal(4, Project.WorkItemTypes!.Count);
        Assert.Equal(1, _h.Polarion.Count("/projects/XPR_FW/workitems/fields/type/"));
    }

    [Theory]
    [InlineData("types")]
    [InlineData("list", "POLARION/XPR_FW")]
    [InlineData("types", "POLARION/XPR_FW", "--set")]
    [InlineData("types", "POLARION/XPR_FW", "--set", "a", "--auto")]
    public async Task Wrong_arguments_print_the_usage(params string[] args)
    {
        Assert.Equal(2, await Run(args));
        Assert.Contains("Usage:", _err.ToString());
    }

    [Fact]
    public async Task Unknown_project_is_named()
    {
        Assert.Equal(1, await Run("types", "POLARION/NOPE"));
        Assert.Contains("Unknown project “NOPE” in POLARION", _err.ToString());
    }
}

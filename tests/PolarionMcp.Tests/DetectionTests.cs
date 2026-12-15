using System.Net;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Permissions;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Tests;

// spec: capability-detection
public sealed class CapabilityDetectionTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    private Task<DetectionOutcome> Detect(Connection c) =>
        new CapabilityDetector().DetectAsync(_h.Clients.Create(c, Harness.Token), TestContext.Current.CancellationToken);

    [Fact] // Scenario: Fresh connection
    public async Task Fresh_connection_detects_interface_limit_projects_and_features()
    {
        var c = new Connection { ShortName = "POLARION", Url = Harness.Url };
        _h.Polarion.PageCap = 100;
        var outcome = await Detect(c);
        CapabilityDetector.Apply(c, outcome);

        Assert.Null(outcome.Result.Error);
        Assert.Equal("REST API v1", c.Detection!.Interface);
        Assert.Equal(1000, c.Detection.PageSizeLimit); // 2 projects < cap: no capping visible
        Assert.Equal(["XPR_FW", "LAB"], c.Projects.Select(p => p.Id));
        Assert.Equal(FeatureState.Yes, c.Detection[Feature.BulkRead]);
        Assert.Equal(FeatureState.Yes, c.Detection[Feature.ChangedSince]);
        Assert.Equal(FeatureState.Yes, c.Detection[Feature.Links]);
        Assert.Equal(FeatureState.Yes, c.Detection[Feature.FieldList]);
        Assert.Equal(FeatureState.No, c.Detection[Feature.History]);
    }

    [Fact]
    public async Task Silent_page_cap_is_detected()
    {
        _h.Polarion.Projects.Clear();
        _h.Polarion.Projects.AddRange(Enumerable.Range(1, 150).Select(i => ($"P{i}", $"Project {i}")));
        _h.Polarion.PageCap = 100;
        var outcome = await Detect(new Connection { ShortName = "POLARION", Url = Harness.Url });
        Assert.Equal(100, outcome.Result.PageSizeLimit);
        Assert.Equal(150, outcome.Projects!.Count);
    }

    [Fact] // Scenario: REST API not available
    public async Task Missing_rest_api_offers_only_ping()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        _h.Polarion.Override("/rest/v1/projects", HttpStatusCode.NotFound, "<html>Not here</html>");
        var outcomes = await _h.Executor(TestTools.Catalog(TestTools.Read())).DetectAsync(null, TestContext.Current.CancellationToken);

        Assert.Equal("Polarion REST API not available on this server", outcomes["POLARION"].Result.Error);
        var names = _h.Executor(TestTools.Catalog(TestTools.Read())).VisibleTools().Select(t => t.Tool.Name).ToList();
        Assert.DoesNotContain("polarion_test_read", names);
        Assert.Contains("polarion_ping", names);
    }

    [Fact] // Scenario: History not offered
    public void Tool_needing_a_missing_feature_is_not_listed()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var tools = _h.Executor(TestTools.Catalog(TestTools.Read("polarion_test_history", ToolGroup.ReadHistory, Feature.History))).VisibleTools();
        Assert.DoesNotContain(tools, t => t.Tool.Name == "polarion_test_history");
    }

    [Fact]
    public async Task Call_against_connection_without_feature_does_not_reach_polarion()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        _h.AddConnection("OTHER", "LAB");
        _h.EditConnection("OTHER", c => c.Detection!.Features[Feature.Links] = FeatureState.No);
        var executor = _h.Executor(TestTools.Catalog(TestTools.Read("polarion_test_links", feature: Feature.Links)));

        var listed = executor.VisibleTools().Single(t => t.Tool.Name == "polarion_test_links");
        Assert.Contains("Not supported by connection: OTHER", listed.Description);

        var r = await executor.ExecuteAsync("polarion_test_links", Args.Of(("project", "LAB")), "Claude Code", TestContext.Current.CancellationToken);
        Assert.True(r.IsError);
        Assert.Equal("Not supported by OTHER: links & link types", r.Text);
        Assert.Empty(_h.Polarion.Requests);
    }

    [Fact] // Scenario: Detection result changes
    public async Task New_feature_changes_the_listing_signature()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        _h.EditConnection("POLARION", c => c.Detection!.Features[Feature.Links] = FeatureState.No);
        var executor = _h.Executor(TestTools.Catalog(TestTools.Read("polarion_test_links", feature: Feature.Links)));
        var before = executor.ListingSignature();
        Assert.DoesNotContain("polarion_test_links", before);

        await executor.DetectAsync(null, TestContext.Current.CancellationToken);
        Assert.Contains("polarion_test_links", executor.ListingSignature());
    }

    [Fact]
    public async Task Unauthorized_detection_marks_the_connection_red()
    {
        var c = new Connection { ShortName = "POLARION", Url = Harness.Url };
        var outcome = await new CapabilityDetector().DetectAsync(_h.Clients.Create(c, "wrong-token-value"), TestContext.Current.CancellationToken);
        CapabilityDetector.Apply(c, outcome);
        Assert.True(outcome.Unauthorized);
        Assert.NotNull(c.Unauthorized);
        Assert.Equal("401 Token expired or invalid", c.Detection!.Error);
    }

    // Found by the stdio integration tests: a 401 at server start replaced the last good result, and
    // every tool then said "REST API not available" instead of the token error.
    [Fact]
    public async Task Token_expired_after_a_good_detection_keeps_the_result_and_marks_the_connection_red()
    {
        var c = new Connection { ShortName = "POLARION", Url = Harness.Url };
        CapabilityDetector.Apply(c, await Detect(c));
        var outcome = await new CapabilityDetector().DetectAsync(_h.Clients.Create(c, "wrong-token-value"), TestContext.Current.CancellationToken);
        CapabilityDetector.Apply(c, outcome);

        Assert.True(c.Detection!.RestAvailable);
        Assert.Equal(FeatureState.Yes, c.Detection[Feature.Links]);
        Assert.Equal("401 Token expired or invalid", c.Detection.Error);
        Assert.NotNull(c.Unauthorized);
    }

    [Fact]
    public async Task Call_without_a_good_detection_names_the_detection_error()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        _h.EditConnection("POLARION", c => c.Detection = new DetectionResult { Error = "401 Token expired or invalid" });
        var executor = _h.Executor(TestTools.Catalog(TestTools.Read("polarion_test_read")));

        var r = await executor.ExecuteAsync("polarion_test_read", Args.Of(("project", "XPR_FW")), "Claude Code", TestContext.Current.CancellationToken);
        Assert.True(r.IsError);
        Assert.Equal("POLARION: 401 Token expired or invalid", r.Text);
        Assert.Empty(_h.Polarion.Requests);
    }
}

// spec: capability-detection, "Project discovery" and "Effective rights per project"
public sealed class ProjectDiscoveryTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact] // Scenario: New project appears
    public async Task New_project_appears_with_defaults()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        await _h.Executor().DetectAsync(null, TestContext.Current.CancellationToken);
        var lab = _h.Store.Find("POLARION")!.FindProject("LAB")!;
        Assert.True(lab.Visible);
        Assert.False(lab.WriteEnabled);
        Assert.Equal(Right.Yes, lab.Read);
        Assert.Equal(Right.Unknown, lab.Write);
        Assert.Contains("LAB = Lab (POLARION)", _h.Executor().Instructions());
    }

    [Fact] // Scenario: Settings kept
    public async Task Settings_of_known_projects_are_kept()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        _h.EditProject("POLARION", "XPR_FW", p => { p.Visible = false; p.WriteEnabled = true; });
        await _h.Executor().DetectAsync(null, TestContext.Current.CancellationToken);
        var p = _h.Store.Find("POLARION")!.FindProject("XPR_FW")!;
        Assert.False(p.Visible);
        Assert.True(p.WriteEnabled);
        Assert.Equal("XPR Firmware", p.Name);
    }

    [Fact] // Scenario: Project lost
    public async Task Lost_project_gets_read_no_and_is_refused()
    {
        _h.AddConnection("POLARION", "XPR_FW", "LAB");
        _h.Polarion.Projects.RemoveAll(p => p.Id == "LAB");
        var executor = _h.Executor();
        await executor.DetectAsync(null, TestContext.Current.CancellationToken);
        Assert.Equal(Right.No, _h.Store.Find("POLARION")!.FindProject("LAB")!.Read);

        var r = await _h.Executor(TestTools.Catalog(TestTools.Read())).ExecuteAsync("polarion_test_read", Args.Of(("project", "LAB")), "Claude Code", TestContext.Current.CancellationToken);
        Assert.Equal("No read access to LAB", r.Text);
    }
}

// spec: polarion-adapter, "Read-only by construction"; capability-detection, "Probe writes nothing"
public sealed class ReadOnlyGuardTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact] // Scenario: Detection sends only GET
    public async Task Detection_and_probe_send_only_get()
    {
        var c = _h.AddConnection("POLARION", "XPR_FW");
        await _h.Executor().DetectAsync(null, TestContext.Current.CancellationToken);
        await new Probe(_h.Clients.Create(c, Harness.Token), TextWriter.Null).RunAsync(null, TestContext.Current.CancellationToken);
        Assert.NotEmpty(_h.Observer.Requests);
        Assert.All(_h.Observer.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
        Assert.All(_h.Polarion.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public void Read_client_has_no_method_that_changes_data()
    {
        var names = typeof(PolarionClient).GetMethods().Select(m => m.Name).ToList();
        Assert.DoesNotContain(names, n => n.StartsWith("Post", StringComparison.Ordinal) || n.StartsWith("Patch", StringComparison.Ordinal) || n.StartsWith("Put", StringComparison.Ordinal) || n.StartsWith("Delete", StringComparison.Ordinal));
    }
}

// spec: capability-detection, "Probe command"
public sealed class ProbeCommandTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact] // Scenario: Probe against the company instance
    public async Task Probe_prints_one_line_per_endpoint_and_writes_anonymised_files()
    {
        var c = _h.AddConnection("POLARION", "XPR_FW");
        var outDir = Path.Combine(_h.Root, "probe-results");
        var console = new StringWriter();
        var ok = await new Probe(_h.Clients.Create(c, Harness.Token), console).RunAsync(outDir, TestContext.Current.CancellationToken);

        var text = console.ToString();
        Assert.True(ok >= 8, text);
        Assert.Contains("GET /projects?page%5Bsize%5D=5", text);
        Assert.Contains("200", text);
        Assert.Contains("→ links", text);

        var files = Directory.GetFiles(outDir, "*.json");
        Assert.NotEmpty(files);
        var all = string.Join("\n", files.Select(File.ReadAllText));
        foreach (var secret in new[] { "XPR_FW", "XPR Firmware", "Secret requirement text", "polarion.example.local", "XPR-1", Harness.Token })
        {
            Assert.DoesNotContain(secret, all);
        }

        Assert.Contains("ID-1", all);
        Assert.DoesNotContain("XPR_FW", text); // console shows path templates only
    }
}

public sealed class DetectionFallbackTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact] // design D5: the stored result serves when the detection fails for a moment
    public async Task Unreachable_server_keeps_the_last_good_result()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        _h.Polarion.Override("/rest/v1/projects", HttpStatusCode.ServiceUnavailable);
        await _h.Executor().DetectAsync(null, TestContext.Current.CancellationToken);
        var d = _h.Store.Find("POLARION")!.Detection!;
        Assert.True(d.RestAvailable);
        Assert.Equal("503 Polarion unavailable – try again later", d.Error);
        Assert.Contains(_h.Executor(TestTools.Catalog(TestTools.Read())).VisibleTools(), t => t.Tool.Name == "polarion_test_read");
    }
}

// A token that may read projects but not list them (403 on GET /projects)
public sealed class ExplicitProjectTests : IDisposable
{
    private readonly Harness _h = new();

    public ExplicitProjectTests()
    {
        _h.Polarion.Override("/rest/v1/projects?", HttpStatusCode.Forbidden, """{"errors":[{"status":"403","detail":"Forbidden"}]}""");
        _h.Polarion.Add("XPR_FW", "XPR-1", "sysReq", "Stop");
    }

    public void Dispose() => _h.Dispose();

    private ConnectionService Service => new(_h.Store, _h.Clients);

    [Fact]
    public async Task Project_from_a_pasted_project_url_is_read_alone()
    {
        var r = await Service.AddAsync("POLARION", Harness.Url + "/#/project/XPR_FW/home", Harness.Token, null, TestContext.Current.CancellationToken);

        Assert.True(r.Ok, string.Join(" | ", r.Errors));
        Assert.Equal(["XPR_FW"], r.Connection!.Projects.Select(p => p.Id));
        Assert.Equal(Right.Yes, r.Connection.Projects[0].Read);
        Assert.Equal(CapabilityDetector.ExplicitProjects, r.Connection.Detection!.ProjectListScope);
        Assert.Equal(FeatureState.Yes, r.Connection.Detection[Feature.BulkRead]);
        var ping = await _h.Executor().ExecuteAsync("polarion_ping", Args.Of(), "test", TestContext.Current.CancellationToken);
        Assert.Contains("\"state\":\"OK\"", ping.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_named_project_nothing_is_saved()
    {
        var r = await Service.AddAsync("POLARION", Harness.Url, Harness.Token, null, TestContext.Current.CancellationToken);

        Assert.False(r.Ok);
        Assert.Equal(CapabilityDetector.ProjectListForbidden, r.Errors[0]);
        Assert.Empty(_h.Store.Connections);
    }

    [Fact]
    public async Task Unreadable_named_project_is_reported()
    {
        _h.Polarion.Forbidden.Add("LAB");
        var r = await Service.AddAsync("POLARION", Harness.Url, Harness.Token, null, TestContext.Current.CancellationToken, ["LAB"]);

        Assert.False(r.Ok);
        Assert.Equal("403 No access to project(s) LAB", r.Errors[0]);
    }

    [Fact]
    public async Task Several_projects_share_one_connection()
    {
        var ct = TestContext.Current.CancellationToken;
        var r = await Service.AddAsync("POLARION", Harness.Url + "/#/project/XPR_FW/home", Harness.Token, null, ct,
            [Harness.Url + "/#/project/LAB/workitems"]);

        Assert.True(r.Ok, string.Join(" | ", r.Errors));
        Assert.Single(_h.Store.Connections);
        Assert.Equal(["LAB", "XPR_FW"], r.Connection!.Projects.Where(p => p.Read == Right.Yes).Select(p => p.Id).Order());
    }

    [Fact]
    public async Task Add_project_reads_one_more_project()
    {
        var ct = TestContext.Current.CancellationToken;
        await Service.AddAsync("POLARION", Harness.Url, Harness.Token, null, ct, ["XPR_FW"]);

        var r = await Service.AddProjectAsync("POLARION", Harness.Url + "/#/project/LAB/home", ct);

        Assert.True(r.Ok, string.Join(" | ", r.Errors));
        Assert.Equal(["XPR_FW", "LAB"], r.Connection!.Projects.Where(p => p.Read == Right.Yes).Select(p => p.Id));
        var missing = await Service.AddProjectAsync("POLARION", "NOPE", ct);
        Assert.False(missing.Ok);
        Assert.Contains("Project “NOPE” is not readable with this token", missing.Errors);
        Assert.Null(_h.Store.Find("POLARION")!.FindProject("NOPE"));
    }

    [Fact] // Scenario: Remove in the Manager (same rule as the command line)
    public async Task Remove_project_drops_it_with_its_settings()
    {
        var ct = TestContext.Current.CancellationToken;
        _h.Polarion.Add("LAB", "LAB-1", "sysReq", "Lab");
        await Service.AddAsync("POLARION", Harness.Url, Harness.Token, null, ct, ["XPR_FW", "LAB"]);

        Service.RemoveProject("POLARION", "LAB");

        Assert.Equal(["XPR_FW"], _h.Store.Find("POLARION")!.Projects.Select(p => p.Id));
    }

    [Fact] // Scenario: Last project kept
    public async Task Last_project_of_a_restricted_token_is_kept()
    {
        var ct = TestContext.Current.CancellationToken;
        await Service.AddAsync("POLARION", Harness.Url, Harness.Token, null, ct, ["XPR_FW"]);

        var ex = Assert.Throws<ConfigurationException>(() => Service.RemoveProject("POLARION", "XPR_FW"));

        Assert.Equal(ConnectionService.LastProjectKept, ex.Message);
        Assert.NotNull(_h.Store.Find("POLARION")!.FindProject("XPR_FW"));
    }

    [Fact] // Scenario: Token replaced
    public async Task New_token_resets_learned_rights()
    {
        var ct = TestContext.Current.CancellationToken;
        await Service.AddAsync("POLARION", Harness.Url, Harness.Token, null, ct, ["XPR_FW"]);
        _h.Store.Update(doc =>
        {
            var p = ConnectionStore.Require(doc, "POLARION").FindProject("XPR_FW")!;
            p.Write = Right.No;
            p.Links = Right.Yes;
        });

        var r = await Service.SetTokenAsync("POLARION", Harness.Token, null, ct);

        Assert.True(r.Ok, string.Join(" | ", r.Errors));
        var project = _h.Store.Find("POLARION")!.FindProject("XPR_FW")!;
        Assert.Equal(Right.Unknown, project.Write);
        Assert.Equal(Right.Unknown, project.Links);
    }
}

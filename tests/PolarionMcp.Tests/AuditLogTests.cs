using PolarionMcp.Core;
using PolarionMcp.Core.Audit;

namespace PolarionMcp.Tests;

// spec: audit-log
public sealed class AuditLogTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    private static AuditRecord Rec(string tool, string conn = "POLARION", string? project = "XPR_FW", int pid = 1) => new()
    {
        Time = DateTimeOffset.UtcNow,
        Client = "Claude Code",
        Tool = tool,
        Connection = conn,
        Project = project,
        DurationMs = 200,
        Outcome = AuditOutcome.Ok,
        Result = "OK",
        Items = 12,
        ProcessId = pid,
    };

    [Fact] // Scenario: Successful call logged
    public async Task Successful_call_is_logged_with_all_columns()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        await _h.Executor(TestTools.Catalog(TestTools.Read())).ExecuteAsync("polarion_test_read", Args.Of(("project", "XPR_FW")), "Claude Code", TestContext.Current.CancellationToken);
        var r = _h.Records().Single();
        Assert.Equal(("Claude Code", "polarion_test_read", "POLARION", "XPR_FW", 2, AuditOutcome.Ok, "OK"), (r.Client, r.Tool, r.Connection, r.Project, r.Items, r.Outcome, r.Result));
        Assert.True(r.DurationMs >= 0);
        Assert.Single(Directory.EnumerateFiles(_h.Paths.LogsDirectory, "audit-*.jsonl"));
    }

    [Fact] // Scenario: Concurrent instances
    public async Task Concurrent_writers_do_not_interleave()
    {
        var a = new AuditLog(_h.Paths);
        var b = new AuditLog(_h.Paths);
        await Task.WhenAll(
            Task.Run(() => Parallel.For(0, 200, i => a.Append(Rec("tool_a_" + i, pid: 1))), TestContext.Current.CancellationToken),
            Task.Run(() => Parallel.For(0, 200, i => b.Append(Rec("tool_b_" + i, pid: 2))), TestContext.Current.CancellationToken));

        var lines = File.ReadAllLines(Directory.EnumerateFiles(_h.Paths.LogsDirectory).Single());
        Assert.Equal(400, lines.Length);
        Assert.Equal(400, a.Read(new AuditFilter()).Count);
    }

    [Fact] // Scenario: Only IDs
    public async Task Log_holds_no_texts_urls_or_tokens()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        _h.Polarion.Override("/workitems", System.Net.HttpStatusCode.Forbidden, $$"""{"errors":[{"detail":"Secret requirement text {{Harness.Token}}"}]}""");
        await _h.Executor(TestTools.Catalog(TestTools.Read())).ExecuteAsync("polarion_test_read", Args.Of(("project", "XPR_FW")), "Claude Code", TestContext.Current.CancellationToken);
        await _h.Executor().ExecuteAsync("polarion_list_projects", null, "Claude Code", TestContext.Current.CancellationToken);
        var log = string.Join("\n", Directory.EnumerateFiles(_h.Paths.LogsDirectory).Select(File.ReadAllText));
        Assert.Contains("polarion_test_read", log);
        Assert.DoesNotContain("Secret requirement text", log);
        Assert.DoesNotContain("example.local", log);
        Assert.DoesNotContain(Harness.Token, log);
        Assert.DoesNotContain("XPR_FW name", log);
    }

    [Fact] // Scenario: Old file removed
    public void Files_older_than_30_days_are_deleted()
    {
        var log = new AuditLog(_h.Paths);
        Directory.CreateDirectory(_h.Paths.LogsDirectory);
        var today = DateOnly.FromDateTime(DateTime.Now);
        File.WriteAllText(log.FileFor(today.AddDays(-31)), "");
        File.WriteAllText(log.FileFor(today.AddDays(-30)), "");
        File.WriteAllText(log.FileFor(today), "");

        Assert.Equal(1, log.Cleanup());
        Assert.False(File.Exists(log.FileFor(today.AddDays(-31))));
        Assert.True(File.Exists(log.FileFor(today.AddDays(-30))));
    }

    [Fact] // Scenario: Export filtered
    public void Csv_export_contains_only_filtered_records()
    {
        var log = new AuditLog(_h.Paths);
        log.Append(Rec("polarion_get_requirements", "POLARION", "XPR_FW"));
        log.Append(Rec("polarion_get_links", "POLARION", "LAB"));
        log.Append(Rec("polarion_ping", "TEST", null));
        var filtered = log.Read(new AuditFilter { Connection = "POLARION", Project = "XPR_FW" });
        var csv = Path.Combine(_h.Root, "export.csv");
        AuditLog.ExportCsv(filtered, csv);

        var lines = File.ReadAllLines(csv);
        Assert.Equal("Time;Client;Tool;Connection;Project;Duration (s);Items;Result", lines[0].TrimStart('﻿'));
        Assert.Equal(2, lines.Length);
        Assert.Contains(";polarion_get_requirements;POLARION;XPR_FW;0.2;12;OK", lines[1]);
    }

    [Fact]
    public void Csv_neutralises_formulas()
    {
        var csv = Path.Combine(_h.Root, "x.csv");
        Directory.CreateDirectory(_h.Root);
        AuditLog.ExportCsv([Rec("=cmd()")], csv);
        Assert.Contains(";'=cmd();", File.ReadAllText(csv));
    }
}

using PolarionMcp.Core.Ipc;
using PolarionMcp.Manager.Core.Ipc;
using PolarionMcp.Manager.Core.Services;
using PolarionMcp.Manager.Core.ViewModels;

namespace PolarionMcp.Tests;

// spec: write-fields ("Write switch", "Approval with the changes", "Undo")
public sealed class ManagerWriteTests : IAsyncDisposable
{
    private readonly Harness _h = RequirementFixture.Create();
    private readonly InMemoryPipeHub _hub = new();
    private readonly ManagerHost _host;
    private readonly RecordingShell _shell = new();
    private readonly ManagerContext _ctx;

    public ManagerWriteTests()
    {
        _host = new ManagerHost(_hub);
        _host.Start();
        var setup = new ClientSetupService(@"C:\Users\max.muster\AppData\Local\PolarionMcp\current\polarion-mcp.exe",
            new ClientLocations(Path.Join(_h.Root, "clients"), Path.Join(_h.Root, "clients", "Roaming"), Path.Join(_h.Root, "clients", "Local")));
        _ctx = new ManagerContext(_h.Paths, _h.Store, _h.Clients, _host, setup, new MemoryAutostart(), _shell);
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        _h.Dispose();
    }

    [Fact] // Scenario: Write switch in the Manager
    public void Write_switch_is_saved_per_project()
    {
        var vm = new ProjectsViewModel(_ctx);
        vm.Load();
        vm.Selected = vm.Items.Single(i => i.Id == "XPR_FW");
        Assert.False(vm.WriteEnabled);
        Assert.StartsWith("Off", vm.WriteText, StringComparison.Ordinal);
        vm.WriteEnabled = true;
        Assert.True(_h.Store.Find("POLARION")!.FindProject("XPR_FW")!.WriteEnabled);
        Assert.False(_h.Store.Find("POLARION")!.FindProject("LAB")!.WriteEnabled);
    }

    [Fact] // Scenario: Approval with the changes
    public void Approval_window_lists_every_change()
    {
        var vm = new ApprovalsViewModel(_ctx);
        var request = new ApprovalRequest
        {
            Title = "Claude Code wants to change 1 requirement in XPR_FW",
            Changes = [ApprovalChange.Of("XPR-12", "status", "open", "done"), ApprovalChange.Of("XPR-12", "title", null, "New")],
        };
        typeof(ApprovalsViewModel).GetProperty(nameof(ApprovalsViewModel.Current))!.SetValue(vm, request);
        Assert.True(vm.HasChanges);
        Assert.Equal(["XPR-12 · status: open → done", "XPR-12 · title: (empty) → New"], vm.Changes);
    }

    [Fact] // Scenario: Undo from the log
    public async Task Log_undoes_a_write_job_after_confirming()
    {
        _h.Polarion.Options["status"] = [("open", "Open"), ("done", "Done")];
        _h.EditProject("POLARION", "XPR_FW", p => p.WriteEnabled = true);
        var (r, json) = await _h.Call("polarion_update_fields", ("project", "XPR_FW"),
            ("changes", new[] { new { id = "XPR-12", updated = "2026-09-01T08:00:00.000Z", fields = new { status = "done" } } }));
        Assert.False(r.IsError, r.Text);
        var jobId = json!["jobId"]!.GetValue<string>();

        var log = new LogViewModel(_ctx);
        log.Refresh();
        var row = Assert.Single(log.Rows, x => x.CanUndo);
        Assert.Equal(jobId, row.JobId);
        Assert.False(log.UndoCommand.CanExecute(null));
        log.Selected = row;

        _shell.ConfirmAnswer = false;
        await log.UndoCommand.ExecuteAsync();
        Assert.Contains("XPR-12 · status: done → open", Assert.Single(_shell.Questions), StringComparison.Ordinal);
        Assert.Equal("done", _h.Polarion.Items.Single(i => i.Id == "XPR-12").Status);

        _shell.ConfirmAnswer = true;
        await log.UndoCommand.ExecuteAsync();
        Assert.Equal("open", _h.Polarion.Items.Single(i => i.Id == "XPR-12").Status);
        Assert.Contains("1 undone", log.Message, StringComparison.Ordinal);
        Assert.Contains(log.Rows, x => x.Tool == "undo");
    }
}

using System.Buffers.Binary;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using PolarionMcp.Core.Audit;
using PolarionMcp.Core.Ipc;
using PolarionMcp.Core.Permissions;
using PolarionMcp.Core.Tools;
using PolarionMcp.Manager.Core.Ipc;

namespace PolarionMcp.Tests;

public class PipeFramingTests
{
    [Fact]
    public async Task Round_trip()
    {
        var ms = new MemoryStream();
        var request = new ApprovalRequest { Client = "Claude Code", Tool = "polarion_get_requirements", Project = "XPR_FW", Title = "Claude Code wants to read data in XPR_FW" };
        await new IpcWriter(ms).SendAsync(new IpcMessage { Type = MessageTypes.ApproveRequest, RequestId = request.RequestId, Request = request }, TestContext.Current.CancellationToken);
        await new IpcWriter(ms).SendAsync(new IpcMessage { Type = MessageTypes.Pause }, TestContext.Current.CancellationToken);
        ms.Position = 0;

        var first = await IpcFraming.ReadAsync(ms, TestContext.Current.CancellationToken);
        Assert.Equal(MessageTypes.ApproveRequest, first!.Type);
        Assert.Equal("XPR_FW", first.Request!.Project);
        Assert.Equal(MessageTypes.Pause, (await IpcFraming.ReadAsync(ms, TestContext.Current.CancellationToken))!.Type);
        Assert.Null(await IpcFraming.ReadAsync(ms, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Oversized_length_is_rejected()
    {
        var frame = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(frame, IpcFraming.MaxMessageBytes + 1);
        await Assert.ThrowsAsync<InvalidDataException>(() => IpcFraming.ReadAsync(new MemoryStream(frame), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Truncated_message_is_an_error()
    {
        var frame = IpcFraming.Encode(new IpcMessage { Type = MessageTypes.Reload });
        await Assert.ThrowsAsync<EndOfStreamException>(() => IpcFraming.ReadAsync(new MemoryStream(frame[..^2]), TestContext.Current.CancellationToken));
    }
}

// spec: approval-flow, "Instance registration" and "Local user-only channel"
public sealed class InstanceRegistryTests : IAsyncDisposable
{
    private readonly InMemoryPipeHub _hub = new();
    private readonly ManagerHost _host;
    private readonly List<ManagerChannel> _channels = [];

    public InstanceRegistryTests()
    {
        _host = new ManagerHost(_hub);
    }

    private ManagerChannel Channel(string client)
    {
        var c = new ManagerChannel(_hub, retryInterval: TimeSpan.FromMilliseconds(100));
        c.SetClientName(client);
        c.Start();
        _channels.Add(c);
        return c;
    }

    [Fact]
    public async Task Two_instances_are_listed_with_client_names()
    {
        _host.Start();
        Channel("Claude Code");
        Channel("OpenCode");
        await Eventually.True(() => _host.Instances.Count == 2);
        Assert.Equal(["Claude Code", "OpenCode"], _host.Instances.Select(i => i.ClientName).Order());
        Assert.All(_host.Instances, i => Assert.Equal(Environment.ProcessId, i.ProcessId));
    }

    [Fact] // Scenario: Manager started after the client
    public async Task Manager_started_after_client_sees_it_within_10_seconds()
    {
        _hub.Available = false;
        var c = Channel("Claude Code");
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.False(c.IsConnected);

        _hub.Available = true;
        _host.Start();
        await Eventually.True(() => _host.Instances.Count == 1, 10_000);
    }

    [Fact]
    public async Task Ended_instance_is_removed()
    {
        _host.Start();
        var c = Channel("Claude Code");
        await Eventually.True(() => _host.Instances.Count == 1);
        _channels.Remove(c);
        await c.DisposeAsync();
        await Eventually.True(() => _host.Instances.Count == 0);
    }

    [Fact]
    public async Task Named_pipe_round_trip_for_current_user()
    {
        var name = "PolarionMcp-test-" + Guid.NewGuid().ToString("N");
        await using var host = new ManagerHost(new NamedPipeServerTransport(name));
        host.Start();
        await using var c = new ManagerChannel(new NamedPipeClientTransport(name), retryInterval: TimeSpan.FromMilliseconds(100));
        c.SetClientName("Claude Code");
        c.Start();
        await Eventually.True(() => host.Instances.Count == 1);
        Assert.Equal("Claude Code", host.Instances[0].ClientName);
    }

    [Fact]
    public void Pipe_name_contains_user_identity()
    {
        var name = PipeNames.ForCurrentUser();
        Assert.StartsWith("PolarionMcp-", name);
        if (OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("POLARIONMCP_PIPE") is null)
        {
            Assert.StartsWith("PolarionMcp-S-1-", name);
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var c in _channels)
        {
            await c.DisposeAsync();
        }

        await _host.DisposeAsync();
    }
}

// spec: approval-flow, "Local user-only channel" – Scenario: Other user cannot connect
public sealed class PipeAclTests
{
    [Fact]
    public async Task Pipe_grants_access_to_the_current_user_only()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Named pipe ACLs exist only on Windows");
        var name = "PolarionMcp-acl-" + Guid.NewGuid().ToString("N");
        await using var host = new ManagerHost(new NamedPipeServerTransport(name));
        host.Start();
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(5000, TestContext.Current.CancellationToken);
        if (OperatingSystem.IsWindows())
        {
            AssertOnlyCurrentUser(client);
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void AssertOnlyCurrentUser(NamedPipeClientStream client)
    {
        var me = WindowsIdentity.GetCurrent().User!;
        var rules = client.GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
        Assert.NotEmpty(rules);
        Assert.All(rules.Where(r => r.AccessControlType == AccessControlType.Allow), r => Assert.Equal(me, r.IdentityReference));
    }
}

/// <summary>Executor + real ManagerChannel + ManagerHost over the in-memory pipe.</summary>
// spec: approval-flow
public sealed class ApprovalFlowTests : IAsyncDisposable
{
    private readonly InMemoryPipeHub _hub = new();
    private readonly ManagerHost _host;
    private readonly ManagerChannel _channel;
    private readonly Harness _h = new();
    private readonly ToolExecutor _executor;

    public ApprovalFlowTests()
    {
        _h.AddConnection("POLARION", "XPR_FW");
        var s = new PermissionSettings();
        s.Projects["POLARION/XPR_FW"] = new LevelModes { Groups = { [ToolGroup.ReadRequirements] = PermissionMode.Ask } };
        _h.Permissions.Save(s);
        _host = new ManagerHost(_hub);
        _host.Start();
        // Long enough for a slow CI runner to answer; the timeout test uses its own short channel.
        _channel = new ManagerChannel(_hub, approvalTimeout: TimeSpan.FromSeconds(60), retryInterval: TimeSpan.FromMilliseconds(100));
        _channel.Start();
        _executor = _h.Executor(TestTools.Catalog(TestTools.Read()), _channel);
    }

    private Task<ToolResult> Read() =>
        _executor.ExecuteAsync("polarion_test_read", Args.Of(("project", "XPR_FW")), "Claude Code", TestContext.Current.CancellationToken);

    private async Task<ApprovalRequest> NextRequest()
    {
        await Eventually.True(() => _host.PendingApprovals.Count == 1);
        return _host.PendingApprovals[0];
    }

    [Fact] // Scenario: Approved
    public async Task Approved_call_is_executed_with_pending_record()
    {
        await Eventually.True(() => _channel.IsConnected);
        var call = Read();
        var req = await NextRequest();
        Assert.Equal("Claude Code wants to read data in XPR_FW", req.Title);
        Assert.Equal(("POLARION", "XPR_FW"), (req.Connection, req.Project));
        Assert.Contains(_h.Records(), r => r.Result == "waiting for approval" && r.RequestId == req.RequestId);
        Assert.Empty(_h.Polarion.Requests);

        Assert.True(await _host.RespondAsync(req.RequestId, approved: true));
        var result = await call;
        Assert.False(result.IsError, result.Text);
        Assert.NotEmpty(_h.Polarion.Requests);
        var final = _h.Records()[^1];
        Assert.Equal(AuditOutcome.Ok, final.Outcome);
        Assert.Equal(req.RequestId, final.RequestId);
        Assert.Empty(_host.PendingApprovals);
    }

    [Fact] // Scenario: Denied
    public async Task Denied_call_is_not_executed()
    {
        await Eventually.True(() => _channel.IsConnected);
        var call = Read();
        var req = await NextRequest();
        await _host.RespondAsync(req.RequestId, approved: false);
        var result = await call;
        Assert.True(result.IsError);
        Assert.Equal("Denied by the user", result.Text);
        Assert.Empty(_h.Polarion.Requests);
        Assert.Equal("denied", _h.Records()[^1].Result);
    }

    [Fact] // Scenario: No answer
    public async Task No_answer_is_denied_after_timeout_and_withdrawn()
    {
        await using var shortChannel = new ManagerChannel(_hub, approvalTimeout: TimeSpan.FromMilliseconds(400), retryInterval: TimeSpan.FromMilliseconds(100));
        shortChannel.Start();
        var executor = _h.Executor(TestTools.Catalog(TestTools.Read()), shortChannel);
        await Eventually.True(() => shortChannel.IsConnected);
        // Raised on the host's reader thread, after the request left PendingApprovals.
        var closed = new System.Collections.Concurrent.ConcurrentQueue<string>();
        _host.ApprovalClosed += (_, id) => closed.Enqueue(id);
        var call = executor.ExecuteAsync("polarion_test_read", Args.Of(("project", "XPR_FW")), "Claude Code", TestContext.Current.CancellationToken);
        var req = await NextRequest();
        var result = await call;
        Assert.Equal("No answer – denied", result.Text);
        await Eventually.True(() => _host.PendingApprovals.Count == 0);
        await Eventually.True(() => closed.Contains(req.RequestId));
        Assert.Equal(TimeSpan.FromMilliseconds(400), req.ExpiresAt - req.CreatedAt);
        Assert.Empty(_h.Polarion.Requests);
    }

    [Fact]
    public async Task Default_timeout_is_two_minutes()
    {
        await using var c = new ManagerChannel(_hub);
        Assert.Equal(TimeSpan.FromMinutes(2), c.ApprovalTimeout);
    }

    [Fact] // Scenario: Manager closed
    public async Task Manager_not_running_denies_immediately()
    {
        var hub = new InMemoryPipeHub { Available = false };
        await using var channel = new ManagerChannel(hub, retryInterval: TimeSpan.FromMilliseconds(100));
        channel.Start();
        var executor = _h.Executor(TestTools.Catalog(TestTools.Read()), channel);

        var started = DateTime.UtcNow;
        var r = await executor.ExecuteAsync("polarion_test_read", Args.Of(("project", "XPR_FW")), "Claude Code", TestContext.Current.CancellationToken);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));
        Assert.Equal("Polarion MCP Manager not running – approval not possible", r.Text);
        Assert.Empty(_h.Polarion.Requests);
    }

    [Fact]
    public async Task Manager_ending_mid_request_denies()
    {
        await Eventually.True(() => _channel.IsConnected);
        var call = Read();
        await NextRequest();
        await _host.DisposeAsync();
        Assert.True((await call).IsError);
        Assert.Empty(_h.Polarion.Requests);
    }

    [Fact] // Scenario: Paused
    public async Task Pause_rejects_calls_until_resume()
    {
        await Eventually.True(() => _channel.IsConnected);
        await _host.PauseAsync();
        await Eventually.True(() => _channel.IsPaused);

        var paused = await _executor.ExecuteAsync("polarion_list_projects", null, "Claude Code", TestContext.Current.CancellationToken);
        Assert.Equal("Paused by the user", paused.Text);
        Assert.Equal("paused", _h.Records()[^1].Result);

        await _host.ResumeAsync();
        await Eventually.True(() => !_channel.IsPaused);
        Assert.False((await _executor.ExecuteAsync("polarion_list_projects", null, "Claude Code", TestContext.Current.CancellationToken)).IsError);
    }

    [Fact]
    public async Task New_server_starts_paused_when_manager_is_paused()
    {
        await Eventually.True(() => _channel.IsConnected);
        await _host.PauseAsync();
        await using var late = new ManagerChannel(_hub, retryInterval: TimeSpan.FromMilliseconds(100));
        late.Start();
        await Eventually.True(() => late.IsPaused);
    }

    [Fact]
    public async Task Reload_reaches_servers()
    {
        var reloaded = 0;
        _channel.ReloadRequested += () => Interlocked.Increment(ref reloaded);
        await Eventually.True(() => _channel.IsConnected);
        // The client counts as connected before the host has registered its session.
        await Eventually.True(() => _host.Instances.Count == 1);
        await _host.ReloadAsync();
        await Eventually.True(() => Volatile.Read(ref reloaded) == 1);
    }

    public async ValueTask DisposeAsync()
    {
        await _channel.DisposeAsync();
        await _host.DisposeAsync();
        _h.Dispose();
    }
}

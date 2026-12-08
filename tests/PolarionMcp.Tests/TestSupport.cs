using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using PolarionMcp.Core;
using PolarionMcp.Core.Audit;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Ipc;
using PolarionMcp.Core.Permissions;
using PolarionMcp.Core.Polarion;
using PolarionMcp.Core.Tools;

namespace PolarionMcp.Tests;

/// <summary>A temporary data folder with store, audit log, permissions and a fake Polarion.</summary>
internal sealed class Harness : IDisposable
{
    public const string Token = "pat-SECRET-0123456789abcdef";
    public const string Url = "https://polarion.example.local/polarion";

    public Harness()
    {
        Root = Path.Combine(Path.GetTempPath(), "polarion-mcp-tests", Guid.NewGuid().ToString("N"));
        Paths = new AppPaths(Root);
        Store = new ConnectionStore(Paths, Protector);
        Audit = new AuditLog(Paths);
        Permissions = new PermissionStore(Paths);
        Clients = new PolarionClientFactory(Observer, () => Polarion);
    }

    public string Root { get; }

    public AppPaths Paths { get; }

    public FakeProtector Protector { get; } = new();

    public ConnectionStore Store { get; }

    public AuditLog Audit { get; }

    public PermissionStore Permissions { get; }

    public FakePolarion Polarion { get; } = new();

    public RecordingObserver Observer { get; } = new();

    public PolarionClientFactory Clients { get; }

    public FakeManager Manager { get; } = new();

    /// <summary>Warnings of <see cref="Settings"/> (stands in for stderr).</summary>
    public StringWriter SettingsWarnings { get; } = new();

    public PolarionMcp.Core.Settings.SettingsStore Settings => _settings ??= new(Paths, SettingsWarnings);

    private PolarionMcp.Core.Settings.SettingsStore? _settings;

    public ToolExecutor Executor(IReadOnlyList<ToolDefinition>? catalog = null, IManagerChannel? manager = null) =>
        new(Store, Clients, Audit, Permissions, manager ?? Manager, catalog: catalog, settings: Settings);

    /// <summary>Runs a tool of the real catalog as "Claude Code".</summary>
    public Task<ToolResult> Call(string tool, params (string Name, object Value)[] args) =>
        Executor().ExecuteAsync(tool, Args.Of(args), "Claude Code", TestContext.Current.CancellationToken);

    /// <summary>Allows every tool everywhere (the read tools ask by default).</summary>
    public void AllowAll() => Permissions.Save(new PolarionMcp.Core.Permissions.PermissionSettings
    {
        Global = { Groups = Enum.GetValues<PolarionMcp.Core.Permissions.ToolGroup>().ToDictionary(g => g, _ => PolarionMcp.Core.Permissions.PermissionMode.Allowed) },
    });

    /// <summary>Adds a connection with detected projects (no Polarion call).</summary>
    public Connection AddConnection(string shortName = "POLARION", params string[] projects)
    {
        var c = Store.Add(shortName, Url, Token, configure: c =>
        {
            c.Detection = new DetectionResult
            {
                At = DateTimeOffset.UtcNow,
                Interface = DetectionResult.RestInterface,
                Features = Enum.GetValues<Feature>().ToDictionary(f => f, f => f == Feature.History ? FeatureState.No : FeatureState.Yes),
            };
            var types = Polarion.Types.Select(t => new NamedValue(t.Id, t.Name)).ToList();
            c.Projects.AddRange(projects.Select(p => new ProjectSettings
            {
                Id = p,
                Name = p + " name",
                WorkItemTypes = types,
                LinkRoles = Polarion.Roles.Select(r => new NamedValue(r.Id, r.Name)).ToList(),
                RequirementTypes = RequirementMapping.Propose(types),
                TypesDetectedAt = DateTimeOffset.UtcNow,
            }));
        });
        return c;
    }

    public void EditProject(string connection, string project, Action<ProjectSettings> change) =>
        Store.Update(doc => change(ConnectionStore.Require(doc, connection).FindProject(project)!));

    public void EditConnection(string connection, Action<Connection> change) =>
        Store.Update(doc => change(ConnectionStore.Require(doc, connection)));

    public IReadOnlyList<AuditRecord> Records() => Audit.Read(new AuditFilter());

    /// <summary>Every file below the data folder as text (to scan for secrets).</summary>
    public string AllFileText() => string.Join("\n", Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)
        .Select(f => Encoding.UTF8.GetString(File.ReadAllBytes(f))));

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>Reversible stand-in for DPAPI: the plain text never appears in the blob.</summary>
internal sealed class FakeProtector : ISecretProtector
{
    public bool Broken { get; set; }

    public byte[] Protect(byte[] plain) => [.. "FAKE"u8, .. plain.Select(b => (byte)(b ^ 0x5A))];

    public byte[] Unprotect(byte[] blob)
    {
        if (Broken || blob.Length < 4 || Encoding.ASCII.GetString(blob, 0, 4) != "FAKE")
        {
            throw new System.Security.Cryptography.CryptographicException("Key not valid for use in specified state.");
        }

        return blob.Skip(4).Select(b => (byte)(b ^ 0x5A)).ToArray();
    }
}

internal sealed class RecordingObserver : IRequestObserver
{
    public ConcurrentQueue<(HttpMethod Method, Uri Uri)> Requests { get; } = new();

    public void Observe(HttpMethod method, Uri uri) => Requests.Enqueue((method, uri));
}

internal sealed class FakeManager : IManagerChannel
{
    public ApprovalOutcome Outcome { get; set; } = ApprovalOutcome.Approved;

    public bool IsPaused { get; set; }

    public TimeSpan ApprovalTimeout { get; set; } = TimeSpan.FromMinutes(2);

    public List<ApprovalRequest> Requests { get; } = [];

    public void SetClientName(string clientName)
    {
    }

    public void NotifyCall()
    {
    }

    public Task<ApprovalOutcome> RequestApprovalAsync(ApprovalRequest request, CancellationToken ct)
    {
        Requests.Add(request);
        return Task.FromResult(Outcome);
    }
}

internal static class Eventually
{
    public static async Task True(Func<bool> condition, int timeoutMs = 5000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > until)
            {
                Assert.Fail("Condition not met in time.");
            }

            await Task.Delay(20);
        }
    }
}

internal static class Args
{
    public static IReadOnlyDictionary<string, JsonElement> Of(params (string Name, object Value)[] values) =>
        values.ToDictionary(v => v.Name, v => JsonSerializer.SerializeToElement(v.Value));
}

/// <summary>A project tool with a handler, for pipeline tests (the real ones arrive in Change 2).</summary>
internal static class TestTools
{
    public static int Calls;

    public static ToolDefinition Read(string name = "polarion_test_read", PolarionMcp.Core.Permissions.ToolGroup group = PolarionMcp.Core.Permissions.ToolGroup.ReadRequirements, Feature? feature = null) =>
        new(name, group, "Test tool.", ctx => SchemaBuilder.Object(SchemaBuilder.Project(ctx)), async inv =>
        {
            Interlocked.Increment(ref Calls);
            var page = await inv.Polarion.GetPageAsync($"/projects/{inv.Project!.Project.Id}/workitems", 1, 10, inv.CancellationToken);
            return new ToolOutput($$"""{"count":{{page.Items.Count}}}""", page.Items.Count);
        }, RequiredFeature: feature);

    public static IReadOnlyList<ToolDefinition> Catalog(params ToolDefinition[] extra) => [.. ToolCatalog.All, .. extra];
}

/// <summary>In-memory stand-in for the named pipe; Available = false simulates "Manager not running".</summary>
internal sealed class InMemoryPipeHub : PolarionMcp.Manager.Core.Ipc.IPipeServerTransport, IPipeClientTransport
{
    private readonly System.Threading.Channels.Channel<Stream> _incoming = System.Threading.Channels.Channel.CreateUnbounded<Stream>();

    public bool Available { get; set; } = true;

    public Task<Stream?> ConnectAsync(TimeSpan timeout, CancellationToken ct)
    {
        if (!Available)
        {
            return Task.FromResult<Stream?>(null);
        }

        var a = new System.IO.Pipelines.Pipe();
        var b = new System.IO.Pipelines.Pipe();
        _incoming.Writer.TryWrite(new DuplexStream(b.Reader.AsStream(), a.Writer.AsStream()));
        return Task.FromResult<Stream?>(new DuplexStream(a.Reader.AsStream(), b.Writer.AsStream()));
    }

    public async Task<Stream> AcceptAsync(CancellationToken ct) => await _incoming.Reader.ReadAsync(ct);
}

internal sealed class DuplexStream(Stream read, Stream write) : Stream
{
    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override void Flush() => write.Flush();

    public override Task FlushAsync(CancellationToken cancellationToken) => write.FlushAsync(cancellationToken);

    public override int Read(byte[] buffer, int offset, int count) => read.Read(buffer, offset, count);

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => read.ReadAsync(buffer, cancellationToken);

    public override void Write(byte[] buffer, int offset, int count) => write.Write(buffer, offset, count);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => write.WriteAsync(buffer, cancellationToken);

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            write.Dispose();
            read.Dispose();
        }

        base.Dispose(disposing);
    }
}

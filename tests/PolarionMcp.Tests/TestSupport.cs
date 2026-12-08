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

    public ToolExecutor Executor(IReadOnlyList<ToolDefinition>? catalog = null, IManagerChannel? manager = null) =>
        new(Store, Clients, Audit, Permissions, manager ?? Manager, catalog: catalog);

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
            c.Projects.AddRange(projects.Select(p => new ProjectSettings { Id = p, Name = p + " name" }));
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

/// <summary>
/// Fake Polarion REST API following the JSON:API shapes of the Siemens OpenAPI spec. Routes are
/// matched on the path below /rest/v1 (without query); <see cref="Override"/> replaces an answer.
/// </summary>
internal sealed class FakePolarion : HttpMessageHandler
{
    public List<(string Id, string Name)> Projects { get; } = [("XPR_FW", "XPR Firmware"), ("LAB", "Lab")];

    public List<string> WorkItems { get; } = ["XPR-1", "XPR-2"];

    /// <summary>Server-side page size cap (Polarion's configurable limit).</summary>
    public int PageCap { get; set; } = 1000;

    public ConcurrentQueue<HttpRequestMessage> Requests { get; } = new();

    /// <summary>Path prefix → answer; checked before the built-in routes.</summary>
    public List<(Func<HttpRequestMessage, bool> Match, Func<HttpRequestMessage, HttpResponseMessage> Answer)> Overrides { get; } = [];

    public TimeSpan Delay { get; set; }

    /// <summary>Highest number of requests that were open at the same time.</summary>
    public int PeakParallel { get; private set; }

    private int _open;

    public void Override(string pathContains, HttpStatusCode status, string body = "", Action<HttpResponseMessage>? configure = null) =>
        Overrides.Insert(0, (r => r.RequestUri!.PathAndQuery.Contains(pathContains, StringComparison.Ordinal), _ =>
        {
            var m = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            configure?.Invoke(m);
            return m;
        }));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Enqueue(request);
        var open = Interlocked.Increment(ref _open);
        lock (Requests)
        {
            PeakParallel = Math.Max(PeakParallel, open);
        }

        try
        {
            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, ct);
            }
        }
        finally
        {
            Interlocked.Decrement(ref _open);
        }

        foreach (var (match, answer) in Overrides)
        {
            if (match(request))
            {
                return answer(request);
            }
        }

        if (request.Headers.Authorization?.Parameter != Harness.Token)
        {
            return Json(HttpStatusCode.Unauthorized, """{"errors":[{"status":"401","title":"Unauthorized"}]}""");
        }

        var path = request.RequestUri!.AbsolutePath;
        var prefix = new Uri(Harness.Url).AbsolutePath.TrimEnd('/') + "/rest/v1";
        if (!path.StartsWith(prefix, StringComparison.Ordinal))
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("<html>not found</html>") };
        }

        var rest = path[prefix.Length..];
        var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
        var size = Math.Min(int.TryParse(query["page[size]"], out var s) ? s : 100, PageCap);
        var number = int.TryParse(query["page[number]"], out var n) ? n : 1;

        if (rest == "/projects")
        {
            return List(Projects.Select(p => (object)new { type = "projects", id = p.Id, attributes = new { name = p.Name } }).ToList(), size, number);
        }

        var parts = rest.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts is ["projects", var project, "workitems"] && Projects.Any(p => p.Id == project))
        {
            return List(WorkItems.Select(w => (object)new { type = "workitems", id = $"{project}/{w}", attributes = new { title = "Secret requirement text " + w } }).ToList(), size, number);
        }

        if (parts is ["projects", _, "workitems", _, "linkedworkitems"])
        {
            return List([new { type = "linkedworkitems", id = "XPR/XPR-1/parent/XPR/XPR-2" }], size, number);
        }

        if (parts is ["projects", _, "workitems", "fields", _, "actions", "getAvailableOptions"])
        {
            return List([new { id = "open", name = "Open" }, new { id = "done", name = "Done" }], size, number);
        }

        return Json(HttpStatusCode.NotFound, """{"errors":[{"status":"404","detail":"Resource not found"}]}""");
    }

    private static HttpResponseMessage List(IReadOnlyList<object> all, int size, int number)
    {
        var page = all.Skip((number - 1) * size).Take(size).ToList();
        var body = JsonSerializer.Serialize(new { meta = new { totalCount = all.Count }, data = page });
        return Json(HttpStatusCode.OK, body);
    }

    public static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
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

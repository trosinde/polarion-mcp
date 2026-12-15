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

    /// <param name="handler">Answers the REST calls instead of <see cref="Polarion"/> (contract tests).</param>
    public Harness(HttpMessageHandler? handler = null)
    {
        Root = Path.Combine(Path.GetTempPath(), "polarion-mcp-tests", Guid.NewGuid().ToString("N"));
        Paths = new AppPaths(Root);
        Store = new ConnectionStore(Paths, Protector);
        Audit = new AuditLog(Paths);
        Permissions = new PermissionStore(Paths);
        Clients = new PolarionClientFactory(Observer, () => handler ?? Polarion);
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

/// <summary>A work item of the fake with the fields the tools read.</summary>
internal sealed class FakeWorkItem(string project, string id, string type, string title)
{
    public string Project { get; } = project;

    public string Id { get; } = id;

    public string Type { get; set; } = type;

    public string Title { get; set; } = title;

    public string Status { get; set; } = "open";

    public DateTimeOffset Updated { get; set; } = new(2026, 9, 1, 8, 0, 0, TimeSpan.Zero);

    /// <summary>Rich text (text/html).</summary>
    public string? Description { get; set; }

    public Dictionary<string, object?> Custom { get; } = [];

    public string Author { get; set; } = "mmuster";

    /// <summary>Outgoing links: role and target.</summary>
    public List<(string Role, string Project, string Id)> Links { get; } = [];
}

internal sealed record FakeDocument(string Space, string Id, string Title, List<string> WorkItemIds);

/// <summary>
/// Fake Polarion REST API following the JSON:API shapes of the Siemens OpenAPI spec. Routes are
/// matched on the path below /rest/v1 (without query); <see cref="Override"/> replaces an answer.
/// Projects without <see cref="Items"/> answer with the simple <see cref="WorkItems"/> list.
/// </summary>
internal sealed class FakePolarion : HttpMessageHandler
{
    public List<(string Id, string Name)> Projects { get; } = [("XPR_FW", "XPR Firmware"), ("LAB", "Lab")];

    public List<string> WorkItems { get; } = ["XPR-1", "XPR-2"];

    /// <summary>Rich work items; a project with items answers queries, sparse fields and links from them.</summary>
    public List<FakeWorkItem> Items { get; } = [];

    /// <summary>Work item types per project; projects not listed get <see cref="DefaultTypes"/>.</summary>
    public Dictionary<string, List<(string Id, string Name)>> Types { get; } = [];

    public List<(string Id, string Name)> DefaultTypes { get; } =
        [("sysReq", "System Requirement"), ("softwareRequirement", "Software Requirement"), ("changeRequest", "Change Request"), ("testcase", "Test Case")];

    /// <summary>Link roles; null → the instance answers 404 (roles not detectable).</summary>
    public List<(string Id, string Name)>? LinkRoles { get; set; } = [("verifies", "verifies"), ("parent", "has parent"), ("relates_to", "relates to")];

    /// <summary>Options of other enum fields (status, priority, custom); unknown fields answer open/done.</summary>
    public Dictionary<string, List<(string Id, string Name)>> Options { get; } = [];

    /// <summary>getFieldsMetadata (Polarion 2512 and later) at the project path; off → 404.</summary>
    public bool FieldsMetadata { get; set; }

    /// <summary>Fields the metadata reports: ID, name, type, custom, required.</summary>
    public List<(string Id, string Name, string Type, bool Custom, bool Required)> MetadataFields { get; } =
    [
        ("id", "ID", "string", false, true), ("title", "Title", "string", false, true), ("type", "Type", "enum", false, true),
        ("status", "Status", "enum", false, true), ("description", "Description", "text/html", false, false),
        ("updated", "Updated", "datetime", false, false), ("asil", "ASIL", "enum", true, false),
    ];

    /// <summary>Documents per project.</summary>
    public Dictionary<string, List<FakeDocument>> Documents { get; } = [];

    /// <summary>Off → spaces and documents answer 404 (no document list).</summary>
    public bool DocumentsSupported { get; set; } = true;

    /// <summary>On → queries with "id:(" answer 400 (no bulk read).</summary>
    public bool RefuseBulk { get; set; }

    /// <summary>On → queries with "linkedWorkItems:" answer 400 (incoming links not supported).</summary>
    public bool RefuseIncoming { get; set; }

    /// <summary>Projects that answer 403 for everything below them.</summary>
    public HashSet<string> Forbidden { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Server-side page size cap (Polarion's configurable limit).</summary>
    public int PageCap { get; set; } = 1000;

    public ConcurrentQueue<HttpRequestMessage> Requests { get; } = new();

    /// <summary>Path prefix → answer; checked before the built-in routes.</summary>
    public List<(Func<HttpRequestMessage, bool> Match, Func<HttpRequestMessage, HttpResponseMessage> Answer)> Overrides { get; } = [];

    public TimeSpan Delay { get; set; }

    /// <summary>Highest number of requests that were open at the same time.</summary>
    public int PeakParallel { get; private set; }

    private int _open;

    public FakeWorkItem Add(string project, string id, string type, string title, Action<FakeWorkItem>? configure = null)
    {
        var item = new FakeWorkItem(project, id, type, title);
        configure?.Invoke(item);
        Items.Add(item);
        return item;
    }

    public void Override(string pathContains, HttpStatusCode status, string body = "", Action<HttpResponseMessage>? configure = null) =>
        Overrides.Insert(0, (r => r.RequestUri!.PathAndQuery.Contains(pathContains, StringComparison.Ordinal), _ =>
        {
            var m = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            configure?.Invoke(m);
            return m;
        }));

    /// <summary>Paths (with query) of the requests sent, decoded.</summary>
    public List<string> Paths() => Requests.Select(r => Uri.UnescapeDataString(r.RequestUri!.PathAndQuery)).ToList();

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

        var parts = rest.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();
        if (parts is ["actions", "getFieldsMetadata"])
        {
            return NotFound();
        }

        if (parts is ["projects", var forbidden, ..] && Forbidden.Contains(forbidden))
        {
            return Json(HttpStatusCode.Forbidden, """{"errors":[{"status":"403","detail":"Forbidden"}]}""");
        }

        if (parts is ["projects", var single] && request.Method == HttpMethod.Get)
        {
            return Projects.FirstOrDefault(p => p.Id == single) is { Id: not null } p
                ? Json(HttpStatusCode.OK, JsonSerializer.Serialize(new { data = new { type = "projects", id = p.Id, attributes = new { id = p.Id, name = p.Name } } }))
                : NotFound();
        }

        if (request.Method != HttpMethod.Get)
        {
            return await WriteAsync(request, parts, ct);
        }

        var rich = parts.Length > 1 && Items.Any(i => i.Project == parts[1]);
        var q = query["query"];
        if (parts is ["projects", var project, "workitems"] && Projects.Any(p => p.Id == project))
        {
            if (q is not null && ((RefuseBulk && q.Contains("id:(", StringComparison.Ordinal)) || (RefuseIncoming && q.Contains("linkedWorkItems:", StringComparison.Ordinal))))
            {
                return Json(HttpStatusCode.BadRequest, """{"errors":[{"status":"400","detail":"Unsupported query"}]}""");
            }

            if (!rich)
            {
                return List(WorkItems.Select(w => (object)new { type = "workitems", id = $"{project}/{w}", attributes = new { title = "Secret requirement text " + w, type = "sysReq" } }).ToList(), size, number);
            }

            var filter = q is null ? (_ => true) : FakeQuery.Parse(q);
            var fields = query["fields[workitems]"];
            return List(Items.Where(i => i.Project == project && filter(i)).Select(i => Resource(i, fields)).ToList(), size, number);
        }

        if (parts is ["projects", var p1, "workitems", var wid] && wid != "fields" && rich)
        {
            var item = Items.FirstOrDefault(i => i.Project == p1 && i.Id == wid);
            return item is null ? NotFound() : Json(HttpStatusCode.OK, JsonSerializer.Serialize(new { data = Resource(item, query["fields[workitems]"]) }));
        }

        if (parts is ["projects", var p2, "workitems", var lid, "linkedworkitems"])
        {
            if (!rich)
            {
                return List([new { type = "linkedworkitems", id = "XPR/XPR-1/parent/XPR/XPR-2" }], size, number);
            }

            var item = Items.FirstOrDefault(i => i.Project == p2 && i.Id == lid);
            return item is null ? NotFound() : List(item.Links.Select(l => (object)new { type = "linkedworkitems", id = $"{p2}/{lid}/{l.Role}/{l.Project}/{l.Id}" }).ToList(), size, number);
        }

        if (parts is ["projects", var p3, "workitems", "fields", var field, "actions", "getAvailableOptions"])
        {
            var options = field switch
            {
                "type" => Types.GetValueOrDefault(p3) ?? DefaultTypes,
                "linkedWorkItems" => LinkRoles,
                _ => Options.GetValueOrDefault(field) ?? [("open", "Open"), ("done", "Done")],
            };
            return options is null ? NotFound() : List(options.Select(o => (object)new { id = o.Id, name = o.Name }).ToList(), size, number);
        }

        if (parts is ["projects", _, "actions", "getFieldsMetadata"])
        {
            // Siemens specification: attributes as a map from field ID to label and type.
            return !FieldsMetadata ? NotFound() : Json(HttpStatusCode.OK, JsonSerializer.Serialize(new
            {
                data = new
                {
                    type = "fieldsmetadata",
                    attributes = MetadataFields.ToDictionary(f => f.Id, f => (object)new { label = f.Name, type = new { kind = f.Type }, custom = f.Custom, required = f.Required }),
                },
            }));
        }

        if (parts is ["projects", _, "spaces", ..] or ["projects", _, "documents"] && !DocumentsSupported)
        {
            return NotFound();
        }

        var docs = parts.Length > 1 ? Documents.GetValueOrDefault(parts[1]) ?? [] : [];
        if (parts is ["projects", var p5, "documents"])
        {
            return List(docs.Select(d => (object)new { type = "documents", id = $"{p5}/{d.Space}/{d.Id}", attributes = new { title = d.Title } }).ToList(), size, number);
        }

        if (parts is ["projects", var p6, "spaces", var space, "documents"])
        {
            return List(docs.Where(d => d.Space == space).Select(d => (object)new { type = "documents", id = $"{p6}/{space}/{d.Id}", attributes = new { title = d.Title } }).ToList(), size, number);
        }

        if (parts is ["projects", var p7, "spaces", var space2, "documents", var docId, "parts"])
        {
            var doc = docs.FirstOrDefault(d => d.Space == space2 && d.Id == docId);
            return doc is null ? NotFound() : List(doc.WorkItemIds.Select(w => w.StartsWith('#') ? HeadingPart(p7, space2, docId, w) : (object)new
            {
                type = "document_parts",
                id = $"{p7}/{space2}/{docId}/workitem_{w}",
                attributes = new { type = "workitem" },
                relationships = new { workItem = new { data = new { type = "workitems", id = $"{p7}/{w}" } } },
            }).ToList(), size, number);
        }

        return NotFound();
    }

    /// <summary>A "#2 Title" entry of <see cref="FakeDocument.WorkItemIds"/> is a chapter heading of level 2, as Polarion sends it: with the work item of the chapter and the level only in the HTML.</summary>
    private static object HeadingPart(string project, string space, string doc, string entry)
    {
        var level = entry[1] - '0';
        var title = entry[3..];
        return new
        {
            type = "document_parts",
            id = $"{project}/{space}/{doc}/heading_{title}",
            attributes = new { type = "heading", content = $"<h{level} id=\"polarion_wiki macro name=module-workitem;params=id=H-{level}\">{title}</h{level}>" },
            relationships = new { workItem = new { data = new { type = "workitems", id = $"{project}/H-{level}" } } },
        };
    }

    /// <summary>Projects whose token may read but not write: changes answer 403.</summary>
    public HashSet<string> WriteForbidden { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every change request: method, path below /rest/v1 and body.</summary>
    public ConcurrentQueue<(HttpMethod Method, string Path, string? Body)> Writes { get; } = new();

    /// <summary>Work items whose PATCH fails with 400 (e.g. a workflow refuses the status).</summary>
    public HashSet<string> RefusePatch { get; } = new(StringComparer.Ordinal);

    private async Task<HttpResponseMessage> WriteAsync(HttpRequestMessage request, string[] parts, CancellationToken ct)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        Writes.Enqueue((request.Method, "/" + string.Join('/', parts), body));
        if (parts is ["projects", var wp, ..] && WriteForbidden.Contains(wp))
        {
            return Json(HttpStatusCode.Forbidden, """{"errors":[{"status":"403","detail":"You are not permitted to modify this work item"}]}""");
        }

        if (request.Method == HttpMethod.Patch && parts is ["projects", var p, "workitems", var id])
        {
            var item = Items.FirstOrDefault(i => i.Project == p && i.Id == id);
            if (item is null)
            {
                return NotFound();
            }

            if (RefusePatch.Contains(id))
            {
                return Json(HttpStatusCode.BadRequest, """{"errors":[{"status":"400","detail":"Workflow does not allow this status"}]}""");
            }

            using var doc = JsonDocument.Parse(body ?? "{}");
            foreach (var a in doc.RootElement.GetProperty("data").GetProperty("attributes").EnumerateObject())
            {
                object? value = a.Value.ValueKind switch
                {
                    JsonValueKind.Null => null,
                    JsonValueKind.String => a.Value.GetString(),
                    JsonValueKind.True or JsonValueKind.False => a.Value.GetBoolean(),
                    JsonValueKind.Number => a.Value.TryGetInt64(out var l) ? l : a.Value.GetDouble(),
                    JsonValueKind.Object => a.Value.GetProperty("value").GetString(),
                    _ => a.Value.GetRawText(),
                };
                switch (a.Name)
                {
                    case "title": item.Title = (string?)value ?? ""; break;
                    case "status": item.Status = (string?)value ?? ""; break;
                    case "description": item.Description = (string?)value; break;
                    default: item.Custom[a.Name] = value; break;
                }
            }

            item.Updated = item.Updated.AddMinutes(5);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        if (request.Method == HttpMethod.Post && parts is ["projects", var cp, "workitems"])
        {
            using var doc = JsonDocument.Parse(body ?? "{}");
            var attrs = doc.RootElement.GetProperty("data")[0].GetProperty("attributes");
            var newId = $"{cp.Split('_')[0]}-{100 + Items.Count}";
            var created = new FakeWorkItem(cp, newId, attrs.GetProperty("type").GetString()!, "");
            foreach (var a in attrs.EnumerateObject().Where(a => a.Name != "type"))
            {
                var value = a.Value.ValueKind == JsonValueKind.Object ? a.Value.GetProperty("value").GetString() : a.Value.ValueKind == JsonValueKind.String ? a.Value.GetString() : a.Value.GetRawText();
                switch (a.Name)
                {
                    case "title": created.Title = value ?? ""; break;
                    case "status": created.Status = value ?? ""; break;
                    case "description": created.Description = value; break;
                    default: created.Custom[a.Name] = value; break;
                }
            }

            Items.Add(created);
            return Json(HttpStatusCode.Created, $$"""{"data":[{"type":"workitems","id":"{{cp}}/{{newId}}"}]}""");
        }

        if (request.Method == HttpMethod.Delete && parts is ["projects", var xp, "workitems"])
        {
            using var del = JsonDocument.Parse(body ?? "{}");
            var xid = del.RootElement.GetProperty("data")[0].GetProperty("id").GetString()!.Split('/')[1];
            return Items.RemoveAll(i => i.Project == xp && i.Id == xid) == 0 ? NotFound() : new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        if (request.Method == HttpMethod.Post && parts is ["projects", var lp, "workitems", var lid, "linkedworkitems"])
        {
            var item = Items.FirstOrDefault(i => i.Project == lp && i.Id == lid);
            if (item is null)
            {
                return NotFound();
            }

            using var doc = JsonDocument.Parse(body ?? "{}");
            foreach (var link in doc.RootElement.GetProperty("data").EnumerateArray())
            {
                var role = link.GetProperty("attributes").GetProperty("role").GetString()!;
                var target = link.GetProperty("relationships").GetProperty("workItem").GetProperty("data").GetProperty("id").GetString()!.Split('/');
                item.Links.Add((role, target[0], target[1]));
            }

            item.Updated = item.Updated.AddMinutes(5);
            return Json(HttpStatusCode.Created, """{"data":[]}""");
        }

        if (request.Method == HttpMethod.Delete && parts is ["projects", var dp, "workitems", var did, "linkedworkitems", var role2, var tp, var tid])
        {
            var item = Items.FirstOrDefault(i => i.Project == dp && i.Id == did);
            if (item is null || item.Links.RemoveAll(l => l.Role == role2 && l.Project == tp && l.Id == tid) == 0)
            {
                return NotFound();
            }

            item.Updated = item.Updated.AddMinutes(5);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        return Json(HttpStatusCode.MethodNotAllowed, """{"errors":[{"status":"405","detail":"Method not allowed"}]}""");
    }

    /// <summary>A work item as JSON:API resource with sparse fields (null, "@all", "@basic" or a list).</summary>
    private static object Resource(FakeWorkItem i, string? fields)
    {
        var all = new Dictionary<string, object?>
        {
            ["title"] = i.Title,
            ["type"] = i.Type,
            ["status"] = i.Status,
            ["updated"] = i.Updated.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture),
            ["description"] = i.Description is null ? null : new { type = "text/html", value = i.Description },
        };
        foreach (var (k, v) in i.Custom)
        {
            all[k] = v;
        }

        var relations = new Dictionary<string, object>
        {
            ["author"] = new { data = new { type = "users", id = i.Author } },
            ["linkedWorkItems"] = new { data = i.Links.Select(l => new { type = "linkedworkitems", id = $"{i.Project}/{i.Id}/{l.Role}/{l.Project}/{l.Id}" }).ToList() },
        };

        IEnumerable<string> wanted = fields switch
        {
            null or "@basic" => ["title", "type", "status", "updated"],
            "@all" => [.. all.Keys, .. relations.Keys],
            _ => fields.Split(',', StringSplitOptions.RemoveEmptyEntries),
        };
        var set = wanted.ToHashSet();
        var attributes = all.Where(kv => set.Contains(kv.Key) && kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value);
        var rels = relations.Where(kv => set.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        return rels.Count == 0
            ? new { type = "workitems", id = $"{i.Project}/{i.Id}", attributes }
            : new { type = "workitems", id = $"{i.Project}/{i.Id}", attributes, relationships = rels };
    }

    private static HttpResponseMessage NotFound() => Json(HttpStatusCode.NotFound, """{"errors":[{"status":"404","detail":"Resource not found"}]}""");

    private static HttpResponseMessage List(List<object> all, int size, int number)
    {
        var page = all.Skip((number - 1) * size).Take(size).ToList();
        var body = JsonSerializer.Serialize(new { meta = new { totalCount = all.Count }, data = page });
        return Json(HttpStatusCode.OK, body);
    }

    public static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}

/// <summary>
/// The subset of Polarion's Lucene query syntax the tools send: terms joined with AND, "(…)",
/// field:value, field:(a b), field:[from TO to].
/// </summary>
internal static class FakeQuery
{
    public static Func<FakeWorkItem, bool> Parse(string query)
    {
        var pos = 0;
        var f = Expr(query, ref pos);
        return f;
    }

    private static Func<FakeWorkItem, bool> Expr(string q, ref int pos)
    {
        var terms = new List<Func<FakeWorkItem, bool>> { Term(q, ref pos) };
        while (true)
        {
            Skip(q, ref pos);
            if (pos + 3 <= q.Length && q.AsSpan(pos, 3).SequenceEqual("AND"))
            {
                pos += 3;
                terms.Add(Term(q, ref pos));
                continue;
            }

            return i => terms.All(t => t(i));
        }
    }

    private static Func<FakeWorkItem, bool> Term(string q, ref int pos)
    {
        Skip(q, ref pos);
        if (q[pos] == '(')
        {
            pos++;
            var inner = Expr(q, ref pos);
            Skip(q, ref pos);
            pos++; // ')'
            return inner;
        }

        var colon = q.IndexOf(':', pos);
        var field = q[pos..colon].Trim();
        pos = colon + 1;
        if (q[pos] == '[')
        {
            var close = q.IndexOf(']', pos);
            var range = q[(pos + 1)..close].Split(" TO ");
            pos = close + 1;
            return i => Compare(Value(i, field), range[0], range[1]);
        }

        List<string> values;
        if (q[pos] == '(')
        {
            var close = q.IndexOf(')', pos);
            values = Tokens(q[(pos + 1)..close]);
            pos = close + 1;
        }
        else
        {
            var start = pos;
            while (pos < q.Length && q[pos] != ' ' && q[pos] != ')')
            {
                pos++;
            }

            values = Tokens(q[start..pos]);
        }

        return field == "linkedWorkItems"
            ? i => i.Links.Any(l => values.Contains(l.Id))
            : i => values.Contains(Value(i, field) ?? "\u0000");
    }

    private static List<string> Tokens(string s) =>
        System.Text.RegularExpressions.Regex.Matches(s, "\"((?:\\\\.|[^\"])*)\"|(\\S+)").Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).ToList();

    private static string? Value(FakeWorkItem i, string field) => field switch
    {
        "id" => i.Id,
        "type" => i.Type,
        "status" => i.Status,
        "title" => i.Title,
        "updated" => i.Updated.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture),
        _ => i.Custom.GetValueOrDefault(field)?.ToString(),
    };

    private static bool Compare(string? value, string from, string to) =>
        value is not null && string.CompareOrdinal(value, from) >= 0 && (to == "*" || string.CompareOrdinal(value, to) <= 0);

    private static void Skip(string q, ref int pos)
    {
        while (pos < q.Length && q[pos] == ' ')
        {
            pos++;
        }
    }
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

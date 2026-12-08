using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PolarionMcp.Tests;

/// <summary>A work item of the fake. <see cref="Project"/> null = present in every project.</summary>
internal sealed class FakeWorkItem
{
    public string? Project { get; set; }

    public string Type { get; set; } = "sysReq";

    public string? Title { get; set; }

    public string Status { get; set; } = "open";

    public DateTime Updated { get; set; } = new(2026, 1, 15, 10, 0, 0, DateTimeKind.Utc);

    public string? Description { get; set; } = "<p>Secret requirement text</p>";

    /// <summary>Further attributes (custom fields), as they appear in the JSON.</summary>
    public Dictionary<string, object?> Fields { get; } = [];

    /// <summary>Outgoing links: role, target project, target ID.</summary>
    public List<(string Role, string Project, string Target)> Links { get; } = [];
}

/// <summary>
/// Fake Polarion REST API following the JSON:API shapes of the Siemens OpenAPI spec. Routes are
/// matched on the path below /rest/v1; <see cref="Override"/> replaces an answer. Shapes that are not
/// confirmed yet (fields metadata, document parts) follow the assumptions of design add-polarion-tools.
/// </summary>
internal sealed partial class FakePolarion : HttpMessageHandler
{
    public List<(string Id, string Name)> Projects { get; } = [("XPR_FW", "XPR Firmware"), ("LAB", "Lab")];

    /// <summary>Work item IDs; details in <see cref="Details"/>, defaults otherwise.</summary>
    public List<string> WorkItems { get; } = ["XPR-1", "XPR-2"];

    public Dictionary<string, FakeWorkItem> Details { get; } = [];

    public List<(string Id, string Name)> Types { get; } =
        [("sysReq", "System Requirement"), ("softwareRequirement", "Software Requirement"), ("changeRequest", "Change Request"), ("testcase", "Test Case")];

    public List<(string Id, string Name)> Roles { get; } = [("verifies", "verifies"), ("parent", "has parent"), ("depends_on", "depends on")];

    /// <summary>Space → documents (ID, title, work item IDs in the document).</summary>
    public Dictionary<string, List<(string Id, string Title, List<string> Items)>> Spaces { get; } = new()
    {
        ["_default"] = [("SRS", "Secret Software Requirements", ["XPR-1"])],
    };

    /// <summary>Allowed values of choice fields (besides type, status and link roles).</summary>
    public Dictionary<string, List<(string Id, string Name)>> Options { get; } = new()
    {
        ["status"] = [("open", "Open"), ("done", "Done")],
        ["priority"] = [("high", "High"), ("low", "Low")],
    };

    public bool RolesAvailable { get; set; } = true;

    public bool DocumentsAvailable { get; set; } = true;

    public bool FieldsMetadataAvailable { get; set; }

    public bool BulkQueries { get; set; } = true;

    public bool IncomingQuery { get; set; } = true;

    /// <summary>Projects that answer 403 for everything below them.</summary>
    public HashSet<string> Forbidden { get; } = [];

    /// <summary>Server-side page size cap (Polarion's configurable limit).</summary>
    public int PageCap { get; set; } = 1000;

    public ConcurrentQueue<HttpRequestMessage> Requests { get; } = new();

    public List<(Func<HttpRequestMessage, bool> Match, Func<HttpRequestMessage, HttpResponseMessage> Answer)> Overrides { get; } = [];

    public TimeSpan Delay { get; set; }

    /// <summary>Highest number of requests that were open at the same time.</summary>
    public int PeakParallel { get; private set; }

    private int _open;

    public FakeWorkItem Item(string id) => Details.TryGetValue(id, out var d) ? d : Details[id] = new FakeWorkItem();

    public void Override(string pathContains, HttpStatusCode status, string body = "", Action<HttpResponseMessage>? configure = null) =>
        Overrides.Insert(0, (r => r.RequestUri!.PathAndQuery.Contains(pathContains, StringComparison.Ordinal), _ =>
        {
            var m = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            configure?.Invoke(m);
            return m;
        }));

    /// <summary>Requests whose path (and query) contains the text.</summary>
    public int Count(string contains) => Requests.Count(r => Uri.UnescapeDataString(r.RequestUri!.PathAndQuery).Contains(contains, StringComparison.Ordinal));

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

        var q = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
        var size = Math.Min(int.TryParse(q["page[size]"], out var s) ? s : 100, PageCap);
        var number = int.TryParse(q["page[number]"], out var n) ? n : 1;
        var parts = path[prefix.Length..].Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();

        if (parts is ["projects"])
        {
            return List(Projects.Select(p => (object)new { type = "projects", id = p.Id, attributes = new { name = p.Name } }).ToList(), size, number);
        }

        if (parts is ["actions", "getFieldsMetadata"])
        {
            return FieldsMetadataAvailable ? FieldsMetadata(q["targetType"], size, number) : NotFound();
        }

        if (parts.Length < 2 || parts[0] != "projects" || Projects.All(p => p.Id != parts[1]))
        {
            return NotFound();
        }

        var project = parts[1];
        if (Forbidden.Contains(project))
        {
            return Json(HttpStatusCode.Forbidden, """{"errors":[{"status":"403","detail":"No permission"}]}""");
        }

        return parts[2..] switch
        {
            [] => Json(HttpStatusCode.OK, JsonSerializer.Serialize(new { data = new { type = "projects", id = project, attributes = new { name = Projects.First(p => p.Id == project).Name } } })),
            ["workitems"] => WorkItemList(project, q, size, number),
            ["workitems", "actions", "getFieldsMetadata"] => FieldsMetadataAvailable ? FieldsMetadata(q["targetType"], size, number) : NotFound(),
            ["workitems", "fields", var field, "actions", "getAvailableOptions"] => FieldOptions(field, size, number),
            ["workitems", var id] => SingleWorkItem(project, id, q),
            ["workitems", var id, "linkedworkitems"] => LinkedWorkItems(project, id, size, number),
            ["spaces"] when DocumentsAvailable => List(Spaces.Keys.Select(sp => (object)new { type = "spaces", id = $"{project}/{sp}" }).ToList(), size, number),
            ["spaces", var space, "documents"] when DocumentsAvailable && Spaces.ContainsKey(space) =>
                List(Spaces[space].Select(d => (object)new { type = "documents", id = $"{project}/{space}/{d.Id}", attributes = new { title = d.Title } }).ToList(), size, number),
            ["spaces", var space, "documents", var doc, "parts"] when DocumentsAvailable && Spaces.TryGetValue(space, out var docs) && docs.Any(d => d.Id == doc) =>
                List(docs.First(d => d.Id == doc).Items.Select(w => (object)new
                {
                    type = "document_parts",
                    id = $"{project}/{space}/{doc}/workitem_{w}",
                    relationships = new { workItem = new { data = new { type = "workitems", id = $"{project}/{w}" } } },
                }).ToList(), size, number),
            _ => NotFound(),
        };
    }

    // ------------------------------------------------------------------ work items

    private IEnumerable<(string Id, FakeWorkItem Item)> ItemsOf(string project) =>
        WorkItems.Select(id => (id, Details.GetValueOrDefault(id) ?? new FakeWorkItem()))
            .Where(x => x.Item2.Project is null || x.Item2.Project == project);

    private HttpResponseMessage WorkItemList(string project, System.Collections.Specialized.NameValueCollection q, int size, int number)
    {
        var items = ItemsOf(project);
        if (q["query"] is { Length: > 0 } query)
        {
            if (!BulkQueries && query.Contains("id:(", StringComparison.Ordinal))
            {
                return Json(HttpStatusCode.BadRequest, """{"errors":[{"status":"400","detail":"Query not supported"}]}""");
            }

            if (!IncomingQuery && query.Contains("linkedWorkItems:", StringComparison.Ordinal))
            {
                return Json(HttpStatusCode.BadRequest, """{"errors":[{"status":"400","detail":"Unknown field linkedWorkItems"}]}""");
            }

            try
            {
                var filter = QueryFilter.Parse(query);
                items = items.Where(x => filter(x.Id, x.Item)).ToList();
            }
            catch (FormatException)
            {
                return Json(HttpStatusCode.BadRequest, """{"errors":[{"status":"400","detail":"Invalid query"}]}""");
            }
        }

        var fields = q["fields[workitems]"];
        return List(items.Select(x => Resource(project, x.Id, x.Item, fields)).ToList(), size, number);
    }

    private HttpResponseMessage SingleWorkItem(string project, string id, System.Collections.Specialized.NameValueCollection q)
    {
        var found = ItemsOf(project).FirstOrDefault(x => x.Id == id);
        return found.Id is null
            ? NotFound()
            : Json(HttpStatusCode.OK, JsonSerializer.Serialize(new { data = Resource(project, id, found.Item, q["fields[workitems]"]) }));
    }

    private static object Resource(string project, string id, FakeWorkItem w, string? fields)
    {
        var all = new Dictionary<string, object?>
        {
            ["id"] = id,
            ["title"] = w.Title ?? "Secret requirement text " + id,
            ["type"] = w.Type,
            ["status"] = w.Status,
            ["updated"] = w.Updated.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
            ["description"] = w.Description is null ? null : new { type = "text/html", value = w.Description },
        };
        foreach (var (k, v) in w.Fields)
        {
            all[k] = v;
        }

        var wanted = fields switch
        {
            null or "" or "@basic" => ["title", "type", "status", "updated"],
            "@all" => all.Keys.Append("linkedWorkItems").ToList(),
            _ => fields.Split(',').ToList(),
        };
        var attributes = all.Where(kv => wanted.Contains(kv.Key) && kv.Key != "id" && kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value);
        var resource = new Dictionary<string, object> { ["type"] = "workitems", ["id"] = $"{project}/{id}", ["attributes"] = attributes };
        if (wanted.Contains("linkedWorkItems"))
        {
            resource["relationships"] = new
            {
                linkedWorkItems = new
                {
                    data = w.Links.Select(l => new { type = "linkedworkitems", id = $"{project}/{id}/{l.Role}/{l.Project}/{l.Target}" }).ToList(),
                },
            };
        }

        return resource;
    }

    private HttpResponseMessage LinkedWorkItems(string project, string id, int size, int number)
    {
        var found = ItemsOf(project).FirstOrDefault(x => x.Id == id);
        if (found.Id is null)
        {
            return NotFound();
        }

        return List(found.Item.Links.Select(l => (object)new
        {
            type = "linkedworkitems",
            id = $"{project}/{id}/{l.Role}/{l.Project}/{l.Target}",
            attributes = new { role = l.Role },
        }).ToList(), size, number);
    }

    private HttpResponseMessage FieldOptions(string field, int size, int number)
    {
        List<(string Id, string Name)>? options = field switch
        {
            "type" => Types,
            "linkedWorkItems" => RolesAvailable ? Roles : null,
            _ => Options.GetValueOrDefault(field),
        };
        return options is null
            ? NotFound()
            : List(options.Select(o => (object)new { id = o.Id, name = o.Name }).ToList(), size, number);
    }

    private HttpResponseMessage FieldsMetadata(string? type, int size, int number)
    {
        var fields = new List<object>
        {
            new { id = "title", attributes = new { label = "Title", type = "string", custom = false, required = true } },
            new { id = "description", attributes = new { label = "Description", type = "text", custom = false, required = false } },
            new { id = "status", attributes = new { label = "Status", type = "enum", custom = false, required = true } },
            new { id = "updated", attributes = new { label = "Updated", type = "date-time", custom = false, required = false } },
            new { id = "priority", attributes = new { label = "Priority", type = "enum", custom = true, required = false } },
            new { id = "asil", attributes = new { label = $"ASIL ({type ?? "all"})", type = "string", custom = true, required = false } },
        };
        return List(fields, size, number);
    }

    private static HttpResponseMessage NotFound() => Json(HttpStatusCode.NotFound, """{"errors":[{"status":"404","detail":"Resource not found"}]}""");

    private static HttpResponseMessage List(IReadOnlyList<object> all, int size, int number)
    {
        var page = all.Skip((number - 1) * size).Take(size).ToList();
        var body = JsonSerializer.Serialize(new { meta = new { totalCount = all.Count }, data = page });
        return Json(HttpStatusCode.OK, body);
    }

    public static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary>
    /// The subset of Polarion's query syntax the server sends: terms joined with AND, each
    /// <c>field:value</c>, <c>field:(a b)</c> or <c>field:[from TO to]</c>, optionally in parentheses.
    /// </summary>
    internal static partial class QueryFilter
    {
        public static Func<string, FakeWorkItem, bool> Parse(string query)
        {
            var terms = SplitAnd(Unwrap(query.Trim()));
            var filters = terms.Select(Term).ToList();
            return (id, w) => filters.All(f => f(id, w));
        }

        private static Func<string, FakeWorkItem, bool> Term(string term)
        {
            term = Unwrap(term.Trim());
            if (term.Contains(" AND ", StringComparison.Ordinal))
            {
                return Parse(term);
            }

            var m = TermPattern().Match(term);
            if (!m.Success)
            {
                throw new FormatException(term);
            }

            var field = m.Groups["f"].Value;
            if (m.Groups["from"].Success)
            {
                var from = m.Groups["from"].Value;
                var to = m.Groups["to"].Value;
                return (_, w) =>
                {
                    var v = w.Updated.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                    return field == "updated" && string.CompareOrdinal(v, from) >= 0 && (to == "*" || string.CompareOrdinal(v, to) <= 0);
                };
            }

            var values = m.Groups["list"].Success
                ? m.Groups["list"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                : [m.Groups["v"].Value];
            values = values.Select(v => v.Trim('"')).ToArray();
            return (id, w) => field switch
            {
                "id" => values.Contains(id),
                "type" => values.Contains(w.Type),
                "status" => values.Contains(w.Status),
                "linkedWorkItems" => w.Links.Any(l => values.Contains(l.Target) || values.Contains($"{l.Project}/{l.Target}")),
                _ => w.Fields.TryGetValue(field, out var fv) && values.Contains(Convert.ToString(fv, CultureInfo.InvariantCulture)),
            };
        }

        private static string Unwrap(string s)
        {
            while (s.StartsWith('(') && s.EndsWith(')') && Balanced(s[1..^1]))
            {
                s = s[1..^1].Trim();
            }

            return s;
        }

        private static bool Balanced(string s)
        {
            var depth = 0;
            foreach (var c in s)
            {
                depth += c switch { '(' or '[' => 1, ')' or ']' => -1, _ => 0 };
                if (depth < 0)
                {
                    return false;
                }
            }

            return depth == 0;
        }

        private static List<string> SplitAnd(string s)
        {
            var result = new List<string>();
            var depth = 0;
            var start = 0;
            for (var i = 0; i < s.Length; i++)
            {
                depth += s[i] switch { '(' or '[' => 1, ')' or ']' => -1, _ => 0 };
                if (depth == 0 && string.CompareOrdinal(s, i, " AND ", 0, 5) == 0)
                {
                    result.Add(s[start..i]);
                    start = i + 5;
                    i += 4;
                }
            }

            result.Add(s[start..]);
            return result;
        }

        [GeneratedRegex("""^(?<f>[A-Za-z_][\w.]*):(?:\((?<list>[^)]*)\)|\[(?<from>\S+) TO (?<to>\S+)\]|(?<v>"[^"]*"|\S+))$""")]
        private static partial Regex TermPattern();
    }
}

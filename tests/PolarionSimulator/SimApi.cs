using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PolarionSimulator;

/// <summary>
/// The read endpoints of phase 1 (spec "Simulated read endpoints"), shaped after the Siemens OpenAPI
/// specification: JSON:API documents, sparse fieldsets, paging with meta.totalCount, error bodies.
/// </summary>
internal sealed class SimApi(SimulatorHost host)
{
    /// <summary>Attributes returned for "@basic" and when no field list is given.</summary>
    public static readonly string[] BasicFields = ["id", "title", "type", "status", "updated"];

    private static readonly JsonSerializerOptions Output = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private SimData Data => host.Data;

    private SimVariants Variants => host.Variants;

    public async Task HandleAsync(HttpContext ctx, string? rest)
    {
        if (rest is null)
        {
            await WriteError(ctx, 404, "Not found").ConfigureAwait(false);
            return;
        }

        var token = Token(ctx);
        if (Variants.ExpiredToken || token is not (SimTokens.Read or SimTokens.Restricted or SimTokens.Write))
        {
            await WriteError(ctx, 401, "Token expired or invalid").ConfigureAwait(false);
            return;
        }

        if (!HttpMethods.IsGet(ctx.Request.Method))
        {
            await ChangeAsync(ctx, rest, token).ConfigureAwait(false);
            return;
        }

        ctx.Response.Headers["X-Polarion-Version"] = Variants.Version;
        var restricted = token == SimTokens.Restricted;
        var parts = rest.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();
        var q = ctx.Request.Query;
        var paging = Paging(q);

        if (parts is ["projects", var pid, ..] && restricted && pid == SimData.Hidden)
        {
            await WriteError(ctx, 403, "You do not have permission to read this project").ConfigureAwait(false);
            return;
        }

        try
        {
            var result = parts switch
            {
                ["projects"] => List(SimData.ProjectIds.Where(p => !(restricted && p == SimData.Hidden)).Select(ProjectResource), paging),
                ["projects", var p] => Single(Project(p), ProjectResource(p)),
                ["projects", var p, "workitems"] => WorkItems(Project(p), q, paging),
                ["projects", var p, "workitems", var id] => Single(Project(p), WorkItemResource(Item(Project(p), id), q["fields[workitems]"])),
                ["projects", var p, "workitems", var id, "linkedworkitems"] => LinkedWorkItems(Item(Project(p), id), paging),
                ["projects", var p, "workitems", "fields", var field, "actions", "getAvailableOptions"] => Options(Project(p), field, paging),
                ["projects", var p, "actions", "getFieldsMetadata"] => FieldsMetadata(Project(p), q),
                ["actions", "getFieldsMetadata"] => FieldsMetadata(null, q),
                ["projects", var p, "documents"] => Documents(Project(p), null, paging),
                ["projects", var p, "spaces", var space, "documents"] => Documents(Project(p), space, paging),
                ["projects", var p, "spaces", var space, "documents", var doc, "parts"] => Parts(Project(p), space, doc, paging),
                _ => throw new SimHttpException(404, "Resource not found"),
            };
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync(result.ToJsonString(Output), ctx.RequestAborted).ConfigureAwait(false);
        }
        catch (SimHttpException ex)
        {
            await WriteError(ctx, ex.Status, ex.Message).ConfigureAwait(false);
        }
        catch (SimQueryException ex)
        {
            await WriteError(ctx, 400, "Invalid query: " + ex.Message).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Phase 2 writes: PATCH of a work item, POST and DELETE of links. Only <see cref="SimTokens.Write"/> may
    /// change data; the other tokens get 403 like a Polarion user without write permission.
    /// </summary>
    private async Task ChangeAsync(HttpContext ctx, string rest, string? token)
    {
        var parts = rest.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();
        var method = ctx.Request.Method;
        var known = parts switch
        {
            ["projects", _, "workitems"] => HttpMethods.IsPost(method) || HttpMethods.IsDelete(method),
            ["projects", _, "workitems", _] => HttpMethods.IsPatch(method),
            ["projects", _, "workitems", _, "linkedworkitems"] => HttpMethods.IsPost(method),
            ["projects", _, "workitems", _, "linkedworkitems", _, _, _] => HttpMethods.IsDelete(method),
            _ => false,
        };
        if (!known)
        {
            await WriteError(ctx, 405, "Method not allowed on this resource").ConfigureAwait(false);
            return;
        }

        if (token != SimTokens.Write)
        {
            await WriteError(ctx, 403, "You are not permitted to modify this work item").ConfigureAwait(false);
            return;
        }

        try
        {
            var project = Project(parts[1]);
            if (parts.Length == 3 && HttpMethods.IsPost(method))
            {
                await CreateAsync(ctx, project).ConfigureAwait(false);
                return;
            }

            if (parts.Length == 3)
            {
                using var del = await System.Text.Json.JsonDocument.ParseAsync(ctx.Request.Body).ConfigureAwait(false);
                var shortId = del.RootElement.GetProperty("data")[0].GetProperty("id").GetString()!.Split('/')[1];
                var target = Item(project, shortId);
                lock (project)
                {
                    project.Items.Remove(target);
                    project.ById.Remove(target.Id);
                }

                ctx.Response.StatusCode = 204;
                return;
            }

            var item = Item(project, parts[3]);
            JsonNode? body = null;
            if (!HttpMethods.IsDelete(method))
            {
                try
                {
                    body = await JsonNode.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted).ConfigureAwait(false);
                }
                catch (System.Text.Json.JsonException)
                {
                    throw new SimHttpException(400, "Body is not JSON");
                }
            }

            lock (item)
            {
                if (HttpMethods.IsPatch(method))
                {
                    Patch(project, item, body?["data"]?["attributes"] as JsonObject ?? throw new SimHttpException(400, "data.attributes missing"));
                }
                else if (HttpMethods.IsPost(method))
                {
                    foreach (var link in body?["data"]?.AsArray() ?? throw new SimHttpException(400, "data missing"))
                    {
                        var role = link?["attributes"]?["role"]?.GetValue<string>() ?? throw new SimHttpException(400, "role missing");
                        var target = link["relationships"]?["workItem"]?["data"]?["id"]?.GetValue<string>()?.Split('/') ?? throw new SimHttpException(400, "workItem missing");
                        if (!SimData.LinkRoles.Any(r => r.Id == role))
                        {
                            throw new SimHttpException(400, $"Unknown link role {role}");
                        }

                        var targetItem = Item(Project(target[0]), target[1]);
                        if (item.Links.Any(l => l.Role == role && l.Project == target[0] && l.Id == targetItem.Id))
                        {
                            throw new SimHttpException(409, "Link exists already");
                        }

                        item.Links.Add(new SimLink(role, target[0], targetItem.Id));
                    }
                }
                else if (item.Links.RemoveAll(l => l.Role == parts[5] && l.Project == parts[6] && l.Id == parts[7]) == 0)
                {
                    throw new SimHttpException(404, "Link not found");
                }

                item.Updated = DateTimeOffset.UtcNow;
            }

            ctx.Response.StatusCode = HttpMethods.IsPost(method) ? 201 : 204;
            if (HttpMethods.IsPost(method))
            {
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("{\"data\":[]}", ctx.RequestAborted).ConfigureAwait(false);
            }
        }
        catch (SimHttpException ex)
        {
            await WriteError(ctx, ex.Status, ex.Message).ConfigureAwait(false);
        }
    }

    private static async Task CreateAsync(HttpContext ctx, SimProject project)
    {
        JsonNode? body;
        try
        {
            body = await JsonNode.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted).ConfigureAwait(false);
        }
        catch (System.Text.Json.JsonException)
        {
            throw new SimHttpException(400, "Body is not JSON");
        }

        var attributes = body?["data"]?[0]?["attributes"] as JsonObject ?? throw new SimHttpException(400, "data[0].attributes missing");
        var type = attributes["type"]?.GetValue<string>() ?? throw new SimHttpException(400, "type missing");
        if (!project.Types.Any(t => t.Id == type))
        {
            throw new SimHttpException(400, $"Unknown work item type {type}");
        }

        SimWorkItem item;
        lock (project)
        {
            var next = project.Items.Select(i => int.TryParse(i.Id[(i.Id.LastIndexOf('-') + 1)..], out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;
            item = new SimWorkItem(project.Id, $"{project.Prefix}-{next}", type) { Created = DateTimeOffset.UtcNow, Updated = DateTimeOffset.UtcNow };
            attributes.Remove("type");
            Patch(project, item, attributes);
            project.Items.Add(item);
            project.ById[item.Id] = item;
        }

        ctx.Response.StatusCode = 201;
        ctx.Response.ContentType = "application/json";
        await ctx.Response.WriteAsync($"{{\"data\":[{{\"type\":\"workitems\",\"id\":\"{project.Id}/{item.Id}\"}}]}}", ctx.RequestAborted).ConfigureAwait(false);
    }

    private static void Patch(SimProject project, SimWorkItem item, JsonObject attributes)
    {
        foreach (var (name, value) in attributes)
        {
            string? text = value switch
            {
                null => null,
                JsonObject o => o["value"]?.GetValue<string>(),
                JsonValue v when v.TryGetValue<string>(out var s) => s,
                _ => value.ToJsonString(),
            };
            if (project.Options.TryGetValue(name, out var allowed) && text is not null && !allowed.Any(o => o.Id == text))
            {
                throw new SimHttpException(400, $"Value {text} is not allowed for {name}");
            }

            switch (name)
            {
                case "id" or "type" or "created" or "updated" or "author":
                    throw new SimHttpException(400, $"Field {name} is read-only");
                case "title":
                    item.Title = text ?? "";
                    break;
                case "status":
                    item.Status = text ?? "";
                    break;
                case "priority":
                    item.Priority = text ?? "";
                    break;
                case "description":
                    item.Description = text ?? "";
                    break;
                default:
                    if (value is JsonValue jv && jv.TryGetValue<bool>(out var b))
                    {
                        item.Custom[name] = b;
                    }
                    else if (text is null)
                    {
                        item.Custom.Remove(name);
                    }
                    else
                    {
                        item.Custom[name] = text;
                    }

                    break;
            }
        }
    }

    public static Task WriteError(HttpContext ctx, int status, string detail)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json";
        var body = new JsonObject
        {
            ["errors"] = new JsonArray(new JsonObject
            {
                ["status"] = status.ToString(CultureInfo.InvariantCulture),
                ["title"] = Title(status),
                ["detail"] = detail,
            }),
        };
        return ctx.Response.WriteAsync(body.ToJsonString(), ctx.RequestAborted);
    }

    private static string Title(int status) => status switch
    {
        400 => "Bad Request",
        401 => "Unauthorized",
        403 => "Forbidden",
        404 => "Not Found",
        405 => "Method Not Allowed",
        409 => "Conflict",
        429 => "Too Many Requests",
        500 => "Internal Server Error",
        503 => "Service Unavailable",
        _ => "Error",
    };

    private static string? Token(HttpContext ctx)
    {
        var header = ctx.Request.Headers.Authorization.ToString();
        return header.StartsWith("Bearer ", StringComparison.Ordinal) ? header[7..] : null;
    }

    private (int Size, int Number) Paging(IQueryCollection q)
    {
        var size = int.TryParse(q["page[size]"], CultureInfo.InvariantCulture, out var s) && s > 0 ? s : 100;
        var number = int.TryParse(q["page[number]"], CultureInfo.InvariantCulture, out var n) && n > 0 ? n : 1;
        return (Math.Min(size, host.Options.PageSizeLimit), number);
    }

    private SimProject Project(string id) => Data.Project(id) ?? throw new SimHttpException(404, $"Project {id} not found");

    private static SimWorkItem Item(SimProject p, string id) =>
        p.ById.GetValueOrDefault(id) ?? throw new SimHttpException(404, $"Work item {id} not found in {p.Id}");

    private string Link(string path) => host.BaseUrl + "/rest/v1" + path;

    private static JsonObject List(IEnumerable<JsonNode> all, (int Size, int Number) paging)
    {
        var items = all.ToList();
        var page = items.Skip((paging.Number - 1) * paging.Size).Take(paging.Size).Select(n => n.DeepClone()).ToArray();
        return new JsonObject
        {
            ["meta"] = new JsonObject { ["totalCount"] = items.Count },
            ["data"] = new JsonArray(page),
        };
    }

    private static JsonObject Single(SimProject _, JsonNode resource) => new() { ["data"] = resource };

    private JsonNode ProjectResource(string id) => new JsonObject
    {
        ["type"] = "projects",
        ["id"] = id,
        ["attributes"] = new JsonObject { ["id"] = id, ["name"] = SimData.NameOf(id), ["active"] = true },
        ["links"] = new JsonObject { ["self"] = Link($"/projects/{id}") },
    };

    private JsonObject WorkItems(SimProject p, IQueryCollection q, (int Size, int Number) paging)
    {
        var query = q["query"].ToString();
        var filter = string.IsNullOrWhiteSpace(query) ? (_ => true) : SimQuery.Parse(query);
        if (!Variants.BulkRead && CountIds(query) > 1)
        {
            throw new SimHttpException(400, "Invalid query: more than one ID is not supported by this instance");
        }

        var fields = q["fields[workitems]"].ToString();
        return List(p.Items.Where(filter).Select(i => WorkItemResource(i, fields)), paging);
    }

    /// <summary>Number of IDs named in id:(…) terms (bulk read variant).</summary>
    private static int CountIds(string query)
    {
        var count = 0;
        var at = 0;
        while ((at = query.IndexOf("id:", at, StringComparison.Ordinal)) >= 0)
        {
            var isField = at == 0 || !char.IsLetterOrDigit(query[at - 1]);
            at += 3;
            if (!isField)
            {
                continue;
            }

            if (at < query.Length && query[at] == '(')
            {
                var close = query.IndexOf(')', at);
                count += query[(at + 1)..(close < 0 ? query.Length : close)].Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            }
            else
            {
                count++;
            }
        }

        return count;
    }

    private JsonObject WorkItemResource(SimWorkItem i, string? fields)
    {
        var attributes = new Dictionary<string, Func<JsonNode?>>
        {
            ["id"] = () => i.Id,
            ["title"] = () => i.Title,
            ["type"] = () => i.Type,
            ["status"] = () => i.Status,
            ["priority"] = () => i.Priority,
            ["created"] = () => Date(i.Created),
            ["updated"] = () => Date(i.Updated),
            ["description"] = () => new JsonObject { ["type"] = "text/html", ["value"] = i.Description },
        };
        foreach (var (k, v) in i.Custom)
        {
            attributes[k] = () => v switch
            {
                bool b => b,
                _ => Convert.ToString(v, CultureInfo.InvariantCulture),
            };
        }

        var relationships = new Dictionary<string, Func<JsonNode>>
        {
            ["author"] = () => new JsonObject { ["data"] = new JsonObject { ["type"] = "users", ["id"] = i.Author } },
            ["linkedWorkItems"] = () => new JsonObject
            {
                ["data"] = new JsonArray(i.Links.Select(l => (JsonNode)new JsonObject { ["type"] = "linkedworkitems", ["id"] = LinkId(i, l) }).ToArray()),
                ["meta"] = new JsonObject { ["totalCount"] = i.Links.Count },
            },
        };

        IEnumerable<string> wanted = string.IsNullOrWhiteSpace(fields) || fields == "@basic"
            ? BasicFields
            : fields == "@all" ? [.. attributes.Keys, .. relationships.Keys] : fields.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var set = wanted.ToHashSet(StringComparer.Ordinal);

        var resource = new JsonObject { ["type"] = "workitems", ["id"] = $"{i.Project}/{i.Id}" };
        var attrs = new JsonObject();
        foreach (var (k, f) in attributes.Where(a => set.Contains(a.Key)))
        {
            attrs[k] = f();
        }

        if (attrs.Count > 0)
        {
            resource["attributes"] = attrs;
        }

        var rels = new JsonObject();
        foreach (var (k, f) in relationships.Where(r => set.Contains(r.Key)))
        {
            rels[k] = f();
        }

        if (rels.Count > 0)
        {
            resource["relationships"] = rels;
        }

        resource["links"] = new JsonObject { ["self"] = Link($"/projects/{i.Project}/workitems/{i.Id}") };
        return resource;
    }

    private static string LinkId(SimWorkItem from, SimLink l) => $"{from.Project}/{from.Id}/{l.Role}/{l.Project}/{l.Id}";

    private static string Date(DateTimeOffset d) => d.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static JsonObject LinkedWorkItems(SimWorkItem i, (int Size, int Number) paging) =>
        List(i.Links.Select(l => (JsonNode)new JsonObject
        {
            ["type"] = "linkedworkitems",
            ["id"] = LinkId(i, l),
            ["attributes"] = new JsonObject { ["role"] = l.Role, ["suspect"] = false },
            ["relationships"] = new JsonObject
            {
                ["workItem"] = new JsonObject { ["data"] = new JsonObject { ["type"] = "workitems", ["id"] = $"{l.Project}/{l.Id}" } },
            },
        }), paging);

    private static JsonObject Options(SimProject p, string field, (int Size, int Number) paging)
    {
        IEnumerable<SimOption> options = field switch
        {
            "type" => p.Types,
            "linkedWorkItems" => SimData.LinkRoles,
            _ => p.Options.GetValueOrDefault(field) ?? throw new SimHttpException(400, $"Field {field} has no options"),
        };
        return List(options.Select(o => (JsonNode)new JsonObject { ["id"] = o.Id, ["name"] = o.Name }), paging);
    }

    /// <summary>
    /// getFieldsMetadata (Polarion 2512 and later): attributes and relationships as maps from field ID
    /// to label and type, as in the Siemens specification.
    /// </summary>
    private JsonObject FieldsMetadata(SimProject? p, IQueryCollection q)
    {
        if (Variants.Version != "2512")
        {
            throw new SimHttpException(404, "Resource not found");
        }

        if (q["resourceType"] != "workitems")
        {
            throw new SimHttpException(400, "resourceType must be workitems");
        }

        var target = q["targetType"].ToString();
        if (p is not null && target.Length > 0 && p.Types.All(t => t.Id != target))
        {
            throw new SimHttpException(400, $"Unknown targetType {target}");
        }

        var fields = p?.Fields ?? Data.Project(SimData.Small)!.Fields.Where(f => !f.Custom);
        var attributes = new JsonObject();
        foreach (var f in fields)
        {
            var type = new JsonObject { ["kind"] = f.Kind };
            if (f.EnumName is not null)
            {
                type["enumName"] = f.EnumName;
            }

            attributes[f.Id] = new JsonObject { ["label"] = f.Label, ["type"] = type };
        }

        return new JsonObject
        {
            ["data"] = new JsonObject
            {
                ["type"] = "fieldsmetadata",
                ["attributes"] = attributes,
                ["relationships"] = new JsonObject
                {
                    ["author"] = new JsonObject { ["label"] = "Author", ["type"] = new JsonObject { ["kind"] = "relationship", ["targetResourceTypes"] = new JsonArray("users") } },
                    ["linkedWorkItems"] = new JsonObject { ["label"] = "Linked Work Items", ["type"] = new JsonObject { ["kind"] = "relationship", ["targetResourceTypes"] = new JsonArray("linkedworkitems") } },
                },
            },
        };
    }

    private JsonObject Documents(SimProject p, string? space, (int Size, int Number) paging)
    {
        if (!Variants.DocumentList)
        {
            throw new SimHttpException(404, "Resource not found");
        }

        var docs = p.Documents.Where(d => space is null || d.Space == space).ToList();
        if (space is not null && docs.Count == 0 && space != "_default")
        {
            throw new SimHttpException(404, $"Space {space} not found");
        }

        return List(docs.Select(d => (JsonNode)new JsonObject
        {
            ["type"] = "documents",
            ["id"] = $"{p.Id}/{d.Space}/{d.Id}",
            ["attributes"] = new JsonObject { ["moduleName"] = d.Id, ["title"] = d.Title, ["type"] = "req_specification" },
            ["links"] = new JsonObject { ["self"] = Link($"/projects/{p.Id}/spaces/{d.Space}/documents/{d.Id}") },
        }), paging);
    }

    private JsonObject Parts(SimProject p, string space, string docId, (int Size, int Number) paging)
    {
        if (!Variants.DocumentList)
        {
            throw new SimHttpException(404, "Resource not found");
        }

        var doc = p.Documents.FirstOrDefault(d => d.Space == space && d.Id == docId) ?? throw new SimHttpException(404, $"Document {space}/{docId} not found");
        var parts = new List<JsonNode>
        {
            HeadingPart(p, space, docId, "heading_1", 1, doc.Title),
        };
        var chapter = 0;
        foreach (var (w, index) in doc.WorkItemIds.Select((w, i) => (w, i)))
        {
            // A second-level chapter before every tenth requirement, so documents hold several levels.
            if (index % 10 == 0)
            {
                parts.Add(HeadingPart(p, space, docId, $"heading_{++chapter + 1}", 2, $"Chapter {chapter}"));
            }

            parts.Add(new JsonObject
            {
                ["type"] = "document_parts",
                ["id"] = $"{p.Id}/{space}/{docId}/workitem_{w}",
                ["attributes"] = new JsonObject { ["id"] = $"workitem_{w}", ["type"] = "workitem" },
                ["relationships"] = new JsonObject
                {
                    ["workItem"] = new JsonObject { ["data"] = new JsonObject { ["type"] = "workitems", ["id"] = $"{p.Id}/{w}" } },
                },
            });
        }

        return List(parts, paging);
    }

    /// <summary>A chapter as Polarion sends it: the level only in the HTML tag of the content.</summary>
    private static JsonObject HeadingPart(SimProject p, string space, string docId, string id, int level, string title) => new()
    {
        ["type"] = "document_parts",
        ["id"] = $"{p.Id}/{space}/{docId}/{id}",
        ["attributes"] = new JsonObject { ["id"] = id, ["type"] = "heading", ["content"] = $"<h{level}>{title}</h{level}>" },
    };
}

internal sealed class SimHttpException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PolarionMcp.TestShared;

public sealed class ContractSchemaException(string message) : Exception(message);

/// <summary>
/// The contract schema in <c>tests/fixtures/contract-schema.json</c> (design Decisions 2 and 3): per
/// endpoint template the answer bodies the server reads, as a JSON Schema subset. The validator knows
/// only the keywords in <see cref="Keywords"/>; any other keyword fails, so no rule is silently skipped.
/// </summary>
public sealed partial class ContractSchema
{
    public const string FileName = "contract-schema.json";

    /// <summary>Validation keywords and annotations the validator understands.</summary>
    public static readonly IReadOnlySet<string> Keywords = new HashSet<string>(StringComparer.Ordinal)
    {
        "type", "properties", "required", "items", "enum", "const", "$ref", "anyOf", "additionalProperties", "minItems",
        "description", "$comment", "title",
    };

    private readonly JsonObject _root;

    public ContractSchema(JsonObject root)
    {
        _root = root;
        Endpoints = (root["endpoints"] as JsonObject ?? throw new ContractSchemaException("contract schema has no 'endpoints'"))
            .ToDictionary(e => e.Key, e => (JsonObject)e.Value!, StringComparer.Ordinal);
        foreach (var (name, entry) in Endpoints)
        {
            foreach (var (status, schema) in entry)
            {
                CheckKeywords(schema!, $"endpoints.{name}.{status}");
            }
        }

        if (root["$defs"] is JsonObject defs)
        {
            foreach (var (name, schema) in defs)
            {
                CheckKeywords(schema!, $"$defs.{name}");
            }
        }
    }

    /// <summary>Endpoint template → (status "200" or "error") → schema.</summary>
    public IReadOnlyDictionary<string, JsonObject> Endpoints { get; }

    public JsonObject Info => _root["info"] as JsonObject ?? [];

    /// <summary>The fixtures folder next to the test assembly.</summary>
    public static string FixturesFolder => Path.Combine(AppContext.BaseDirectory, "fixtures");

    public static ContractSchema Load(string? folder = null) =>
        new(JsonNode.Parse(File.ReadAllText(Path.Combine(folder ?? FixturesFolder, FileName)))!.AsObject());

    /// <summary>
    /// The endpoint template of a REST path below /rest/v1, with or without query, with real IDs or
    /// with the probe's placeholders. Null for a path the server does not call.
    /// </summary>
    public static string? EndpointOf(string pathAndQuery)
    {
        var path = pathAndQuery.Split('?')[0];
        path = Uri.UnescapeDataString(path).TrimEnd('/');
        foreach (var (regex, template) in Templates)
        {
            if (regex.IsMatch(path))
            {
                return template;
            }
        }

        return null;
    }

    private static readonly (Regex Regex, string Template)[] Templates =
    [
        (new("^/projects$"), "/projects"),
        (new("^/projects/[^/]+$"), "/projects/{project}"),
        (new("^/projects/[^/]+/workitems$"), "/projects/{project}/workitems"),
        (new("^/projects/[^/]+/workitems/fields/[^/]+/actions/getAvailableOptions$"), "/projects/{project}/workitems/fields/{field}/actions/getAvailableOptions"),
        (new("^/projects/[^/]+/workitems/[^/]+$"), "/projects/{project}/workitems/{workItem}"),
        (new("^/projects/[^/]+/workitems/[^/]+/linkedworkitems$"), "/projects/{project}/workitems/{workItem}/linkedworkitems"),
        (new("^/projects/[^/]+/actions/getFieldsMetadata$"), "/projects/{project}/actions/getFieldsMetadata"),
        (new("^/actions/getFieldsMetadata$"), "/actions/getFieldsMetadata"),
        (new("^/projects/[^/]+/documents$"), "/projects/{project}/documents"),
        (new("^/projects/[^/]+/spaces/[^/]+/documents$"), "/projects/{project}/spaces/{space}/documents"),
        (new("^/projects/[^/]+/spaces/[^/]+/documents/[^/]+/parts$"), "/projects/{project}/spaces/{space}/documents/{document}/parts"),
    ];

    /// <summary>Validates a body for an endpoint; 2xx uses "200", every other status "error".</summary>
    public IReadOnlyList<string> Validate(string endpoint, int status, JsonNode? body)
    {
        if (!Endpoints.TryGetValue(endpoint, out var entry))
        {
            return [$"no schema for endpoint {endpoint}"];
        }

        var key = status is >= 200 and < 300 ? "200" : "error";
        if (entry[key] is not JsonObject schema)
        {
            return [$"no schema for {endpoint} with status {status}"];
        }

        var errors = new List<string>();
        Check(schema, body, "$", errors);
        return errors;
    }

    private static void CheckKeywords(JsonNode schema, string where)
    {
        if (schema is not JsonObject obj)
        {
            throw new ContractSchemaException($"{where}: a schema must be an object");
        }

        foreach (var (k, v) in obj)
        {
            if (!Keywords.Contains(k))
            {
                throw new ContractSchemaException($"{where}: keyword '{k}' is not supported by the contract validator");
            }

            switch (k)
            {
                case "properties":
                    foreach (var (name, sub) in v!.AsObject())
                    {
                        CheckKeywords(sub!, $"{where}.properties.{name}");
                    }

                    break;
                case "items":
                    CheckKeywords(v!, $"{where}.items");
                    break;
                case "additionalProperties" when v is JsonObject:
                    CheckKeywords(v, $"{where}.additionalProperties");
                    break;
                case "anyOf":
                    var i = 0;
                    foreach (var sub in v!.AsArray())
                    {
                        CheckKeywords(sub!, $"{where}.anyOf[{i++}]");
                    }

                    break;
            }
        }
    }

    private void Check(JsonObject schema, JsonNode? value, string path, List<string> errors)
    {
        if (schema["$ref"] is JsonValue r)
        {
            Check(Resolve(r.GetValue<string>()), value, path, errors);
        }

        if (schema["anyOf"] is JsonArray anyOf)
        {
            var matched = anyOf.Any(s =>
            {
                var sub = new List<string>();
                Check(s!.AsObject(), value, path, sub);
                return sub.Count == 0;
            });
            if (!matched)
            {
                errors.Add($"{path}: matches none of the allowed shapes");
            }
        }

        if (schema["type"] is { } type)
        {
            var allowed = type is JsonArray a ? a.Select(t => t!.GetValue<string>()).ToArray() : [type.GetValue<string>()];
            var actual = TypeOf(value);
            if (!allowed.Contains(actual) && !(actual == "integer" && allowed.Contains("number")))
            {
                errors.Add($"{path}: expected {string.Join(" or ", allowed)}, found {actual}");
                return;
            }
        }

        if (schema["const"] is { } c && !JsonNode.DeepEquals(c, value))
        {
            errors.Add($"{path}: must be {c.ToJsonString()}");
        }

        if (schema["enum"] is JsonArray e && !e.Any(x => JsonNode.DeepEquals(x, value)))
        {
            errors.Add($"{path}: {value?.ToJsonString() ?? "null"} is not one of {e.ToJsonString()}");
        }

        if (value is JsonObject obj)
        {
            if (schema["required"] is JsonArray required)
            {
                foreach (var name in required.Select(n => n!.GetValue<string>()))
                {
                    if (!obj.ContainsKey(name))
                    {
                        errors.Add($"{path}.{name}: required member missing");
                    }
                }
            }

            var properties = schema["properties"] as JsonObject;
            foreach (var (name, member) in obj)
            {
                if (properties?[name] is JsonObject sub)
                {
                    Check(sub, member, $"{path}.{name}", errors);
                }
                else if (schema["additionalProperties"] is JsonObject extra)
                {
                    Check(extra, member, $"{path}.{name}", errors);
                }
                else if (schema["additionalProperties"] is JsonValue no && !no.GetValue<bool>())
                {
                    errors.Add($"{path}.{name}: member not allowed");
                }
            }
        }

        if (value is JsonArray arr)
        {
            if (schema["minItems"] is JsonValue min && arr.Count < min.GetValue<int>())
            {
                errors.Add($"{path}: needs at least {min} items");
            }

            if (schema["items"] is JsonObject items)
            {
                for (var i = 0; i < arr.Count; i++)
                {
                    Check(items, arr[i], $"{path}[{i}]", errors);
                }
            }
        }
    }

    private JsonObject Resolve(string reference)
    {
        if (!reference.StartsWith("#/$defs/", StringComparison.Ordinal))
        {
            throw new ContractSchemaException($"Only #/$defs/ references are supported, not {reference}");
        }

        return _root["$defs"]?[reference["#/$defs/".Length..]] as JsonObject
            ?? throw new ContractSchemaException($"Unknown reference {reference}");
    }

    private static string TypeOf(JsonNode? node) => node switch
    {
        null => "null",
        JsonObject => "object",
        JsonArray => "array",
        JsonValue v => v.GetValueKind() switch
        {
            JsonValueKind.String => "string",
            JsonValueKind.True or JsonValueKind.False => "boolean",
            JsonValueKind.Number => v.TryGetValue<long>(out _) || (v.TryGetValue<double>(out var d) && d == Math.Floor(d)) ? "integer" : "number",
            _ => "null",
        },
        _ => "unknown",
    };
}

/// <summary>An example response in the probe's format: {status, path, headers, body}.</summary>
public sealed record ContractExample(string File, int Status, string Path, JsonNode? Body)
{
    public static IReadOnlyList<ContractExample> LoadAll(string? folder = null) =>
        Directory.GetFiles(folder ?? ContractSchema.FixturesFolder, "*.json")
            .Where(f => System.IO.Path.GetFileName(f) != ContractSchema.FileName)
            .Order(StringComparer.Ordinal)
            .Select(Load)
            .ToList();

    public static ContractExample Load(string file)
    {
        var node = JsonNode.Parse(System.IO.File.ReadAllText(file))!.AsObject();
        return new ContractExample(System.IO.Path.GetFileName(file),
            node["status"]?.GetValue<int>() ?? throw new ContractSchemaException($"{file}: no status"),
            node["path"]?.GetValue<string>() ?? throw new ContractSchemaException($"{file}: no path"),
            node["body"]);
    }

    public string? Endpoint => ContractSchema.EndpointOf(Path);
}

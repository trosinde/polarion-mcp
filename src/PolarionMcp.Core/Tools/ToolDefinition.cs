using System.Text.Json;
using System.Text.Json.Nodes;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Permissions;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Core.Tools;

/// <summary>Invalid arguments; the message goes to the AI as is.</summary>
public sealed class ToolArgumentException(string message) : Exception(message);

/// <summary>A tool of the catalogue. Tools without <see cref="Handler"/> are defined but not offered yet.</summary>
public sealed record ToolDefinition(
    string Name,
    ToolGroup Group,
    string Description,
    Func<SchemaContext, JsonObject> Schema,
    Func<ToolInvocation, Task<ToolOutput>>? Handler = null,
    bool NeedsProject = true,
    Feature? RequiredFeature = null)
{
    public bool IsWrite => Group.IsWrite();

    public bool IsImplemented => Handler is not null;
}

/// <summary>What a schema may list: the project IDs the AI can pass, the connection short names.</summary>
public sealed record SchemaContext(IReadOnlyList<string> ProjectValues, IReadOnlyList<string> ConnectionNames);

/// <summary>Result of a handler: JSON text and the number of items for the audit record.</summary>
public sealed record ToolOutput(string Text, int? Items = null);

/// <summary>Context of one call after all guardrails passed.</summary>
public sealed class ToolInvocation
{
    public required ToolArgs Args { get; init; }

    public required ConnectionStore Store { get; init; }

    public required IPolarionClientFactory Clients { get; init; }

    public required TimeProvider Time { get; init; }

    /// <summary>Resolved project; null for tools without project.</summary>
    public ProjectContext? Project { get; init; }

    /// <summary>Client of the project's connection; null for tools without project.</summary>
    public PolarionClient? Client { get; init; }

    public CancellationToken CancellationToken { get; init; }

    public PolarionClient Polarion => Client ?? throw new InvalidOperationException("Tool needs a project.");
}

/// <summary>A project resolved from the <c>project</c> argument.</summary>
public sealed record ProjectContext(Connection Connection, ProjectSettings Project)
{
    public string Display => Project.Id;
}

/// <summary>Typed access to tool arguments.</summary>
public sealed class ToolArgs(IReadOnlyDictionary<string, JsonElement>? values)
{
    private readonly IReadOnlyDictionary<string, JsonElement> _values = values ?? new Dictionary<string, JsonElement>();

    public bool Has(string name) => _values.TryGetValue(name, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);

    public string? String(string name)
    {
        if (!_values.TryGetValue(name, out var v) || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        return v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText();
    }

    public string RequiredString(string name) =>
        String(name) is { Length: > 0 } s ? s : throw new ToolArgumentException($"Parameter “{name}” is missing.");
}

/// <summary>Helpers to build JSON input schemas.</summary>
public static class SchemaBuilder
{
    public static JsonObject Object(params (string Name, JsonObject Schema, bool Required)[] properties)
    {
        var props = new JsonObject();
        var required = new JsonArray();
        foreach (var (name, schema, req) in properties)
        {
            props[name] = schema;
            if (req)
            {
                required.Add(name);
            }
        }

        var o = new JsonObject { ["type"] = "object", ["properties"] = props, ["additionalProperties"] = false };
        if (required.Count > 0)
        {
            o["required"] = required;
        }

        return o;
    }

    public static JsonObject String(string description, IEnumerable<string>? allowed = null)
    {
        var o = new JsonObject { ["type"] = "string", ["description"] = description };
        var values = allowed?.ToList();
        if (values is { Count: > 0 })
        {
            o["enum"] = new JsonArray(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());
        }

        return o;
    }

    public static (string, JsonObject, bool) Project(SchemaContext ctx) =>
        ("project", String("Polarion project ID. Allowed: " + (ctx.ProjectValues.Count == 0 ? "none set up" : string.Join(", ", ctx.ProjectValues)) + ".", ctx.ProjectValues), true);
}

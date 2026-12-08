using System.Text.Json;
using System.Text.Json.Nodes;
using PolarionMcp.Core.Infrastructure;

namespace PolarionMcp.Core.Tools;

/// <summary>
/// Builds the answers of the requirement tools (spec "Response format and budget", design D8):
/// compact JSON with summary, total, more and the items, no empty fields, within the budget.
/// </summary>
public sealed class ResponseBuilder
{
    public const string Truncated = "… [truncated]";

    /// <summary>Room kept free for summary, cursor and notes.</summary>
    private const int EnvelopeReserve = 1500;

    private readonly int _budget;
    private readonly JsonArray _items = [];
    private readonly List<string> _notes = [];
    private int _used;

    public ResponseBuilder(int budget, int extraReserve = 0)
    {
        _budget = budget;
        _used = EnvelopeReserve + extraReserve;
    }

    public int Count => _items.Count;

    public IReadOnlyList<string> Notes => _notes;

    /// <summary>Adds the item if it fits; the first item is cut to fit instead of being refused.</summary>
    public bool TryAdd(JsonNode item, string? label = null)
    {
        if (item is JsonObject obj)
        {
            RemoveEmpty(obj);
        }

        var size = Size(item);
        if (_used + size > _budget)
        {
            if (_items.Count > 0 || item is not JsonObject big)
            {
                return false;
            }

            Shorten(big, size - (_budget - _used));
            Note($"{label ?? "item"}: text cut to fit the response budget");
            size = Size(item);
        }

        _items.Add(item);
        _used += size + 1;
        return true;
    }

    public void Note(string note)
    {
        if (!_notes.Contains(note))
        {
            _notes.Add(note);
        }
    }

    /// <summary>The final answer. Properties in <paramref name="extra"/> come before the items.</summary>
    public string Build(string summary, int? total, bool more, string? nextCursor = null, IReadOnlyList<string>? remainingIds = null, JsonObject? extra = null)
    {
        var o = new JsonObject { ["summary"] = summary };
        if (total is not null)
        {
            o["total"] = total;
        }

        o["more"] = more;
        if (nextCursor is not null)
        {
            o["nextCursor"] = nextCursor;
        }

        if (extra is not null)
        {
            foreach (var (k, v) in extra.ToList())
            {
                extra.Remove(k);
                o[k] = v;
            }
        }

        o["items"] = _items;
        if (remainingIds is { Count: > 0 })
        {
            o["remainingIds"] = new JsonArray(remainingIds.Select(id => (JsonNode?)id).ToArray());
        }

        if (_notes.Count > 0)
        {
            o["notes"] = new JsonArray(_notes.Select(n => (JsonNode?)n).ToArray());
        }

        RemoveEmpty(o, keepItems: true);
        return o.ToJsonString(Json.Compact);
    }

    public static int Size(JsonNode node) => node.ToJsonString(Json.Compact).Length;

    /// <summary>Drops null, empty strings, empty arrays and empty objects (recursively).</summary>
    public static void RemoveEmpty(JsonObject o, bool keepItems = false)
    {
        foreach (var (k, v) in o.ToList())
        {
            if (keepItems && k == "items")
            {
                continue;
            }

            if (v is JsonObject child)
            {
                RemoveEmpty(child);
            }

            if (v is null
                || (v is JsonValue jv && jv.TryGetValue<string>(out var s) && string.IsNullOrWhiteSpace(s))
                || (v is JsonArray { Count: 0 })
                || (v is JsonObject { Count: 0 }))
            {
                o.Remove(k);
            }
        }
    }

    /// <summary>Cuts the longest string value by about <paramref name="excess"/> characters.</summary>
    private static void Shorten(JsonObject item, int excess)
    {
        var (parent, key, text) = Longest(item);
        if (parent is null || text is null)
        {
            return;
        }

        // JSON escaping can make the serialised text longer than the string; cut a little more.
        var keep = Math.Max(0, text.Length - excess - Truncated.Length - 64);
        parent[key!] = text[..keep] + Truncated;
    }

    private static (JsonObject? Parent, string? Key, string? Text) Longest(JsonObject o)
    {
        (JsonObject? Parent, string? Key, string? Text) best = (null, null, null);
        foreach (var (k, v) in o)
        {
            var candidate = v switch
            {
                JsonValue jv when jv.TryGetValue<string>(out var s) => (o, k, s),
                JsonObject child => Longest(child),
                _ => (null, null, null),
            };
            if (candidate.Item3 is not null && (best.Text is null || candidate.Item3.Length > best.Text.Length))
            {
                best = candidate;
            }
        }

        return best;
    }
}

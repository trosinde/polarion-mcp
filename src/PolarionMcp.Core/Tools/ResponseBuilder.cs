using System.Text.Json.Nodes;
using PolarionMcp.Core.Infrastructure;

namespace PolarionMcp.Core.Tools;

/// <summary>
/// Builds every answer of the requirement tools (design D8): compact JSON with a one-line
/// <c>summary</c>, <c>total</c>, <c>more</c> and the items, without empty fields, inside the response
/// budget. The size is checked before each item; when the next item does not fit, list tools stop
/// with a <c>nextCursor</c> and package tools return the rest in <c>remainingIds</c>.
/// </summary>
public sealed class ResponseBuilder(int budget, string itemsName)
{
    public const string TruncatedMark = "… [truncated]";

    /// <summary>Room kept for summary, total, more, cursor and small notes.</summary>
    private const int Slack = 400;

    private readonly List<JsonNode> _items = [];
    private int _itemChars;
    private int _reserve;

    public int Budget { get; } = budget;

    public List<string> Notes { get; } = [];

    public int Count => _items.Count;

    /// <summary>Keeps room for parts written after the items (for example the remaining IDs).</summary>
    public void Reserve(int chars) => _reserve += Math.Max(0, chars);

    /// <summary>
    /// Adds an item if it fits. The first item that alone exceeds the budget gets its longest text
    /// cut and a note naming <paramref name="label"/>; later ones are refused.
    /// </summary>
    public bool TryAdd(JsonNode item, string label)
    {
        if (item is JsonObject obj)
        {
            Clean(obj);
        }

        var room = Budget - Slack - _reserve - NotesChars() - _itemChars;
        var size = Size(item) + 1;
        if (size <= room)
        {
            Append(item, size);
            return true;
        }

        if (_items.Count > 0 || item is not JsonObject big)
        {
            return false;
        }

        // A single item larger than the budget: cut its longest text field.
        var note = $"{label}: text truncated to fit the response budget";
        room -= note.Length + 4;
        if (!Truncate(big, Math.Max(0, room)))
        {
            return false;
        }

        Notes.Add(note);
        Append(big, Size(big) + 1);
        return true;
    }

    /// <summary>Takes back items added just before (headings whose ID did not fit).</summary>
    public void Remove(IEnumerable<JsonNode> items)
    {
        foreach (var item in items)
        {
            if (_items.Remove(item))
            {
                _itemChars -= Size(item) + 1;
            }
        }
    }

    /// <summary>The answer as compact JSON. Empty values are left out.</summary>
    public string Build(string summary, int? total, bool more, string? nextCursor = null, IReadOnlyCollection<string>? remainingIds = null, JsonObject? extra = null)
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

        if (remainingIds is { Count: > 0 })
        {
            o["remainingIds"] = new JsonArray(remainingIds.Select(id => (JsonNode?)JsonValue.Create(id)).ToArray());
        }

        if (Notes.Count > 0)
        {
            o["notes"] = new JsonArray(Notes.Select(n => (JsonNode?)JsonValue.Create(n)).ToArray());
        }

        if (extra is not null)
        {
            foreach (var (k, v) in extra.ToList())
            {
                extra.Remove(k);
                o[k] = v;
            }
        }

        o[itemsName] = new JsonArray([.. _items]);
        Clean(o, keepEmptyArrays: true);
        return o.ToJsonString(Json.Compact);
    }

    public static int Size(JsonNode node) => node.ToJsonString(Json.Compact).Length;

    /// <summary>Removes nulls, empty strings, empty arrays and empty objects (recursively).</summary>
    public static void Clean(JsonObject o, bool keepEmptyArrays = false)
    {
        foreach (var (k, v) in o.ToList())
        {
            switch (v)
            {
                case null:
                    o.Remove(k);
                    break;
                case JsonValue jv when jv.TryGetValue<string>(out var s) && s.Length == 0:
                    o.Remove(k);
                    break;
                case JsonArray a:
                    foreach (var child in a.OfType<JsonObject>())
                    {
                        Clean(child);
                    }

                    if (a.Count == 0 && !keepEmptyArrays)
                    {
                        o.Remove(k);
                    }

                    break;
                case JsonObject child:
                    Clean(child);
                    if (child.Count == 0)
                    {
                        o.Remove(k);
                    }

                    break;
            }
        }
    }

    private void Append(JsonNode item, int size)
    {
        _items.Add(item);
        _itemChars += size;
    }

    private int NotesChars() => Notes.Sum(n => n.Length + 4);

    /// <summary>Cuts the longest string of the item until the item fits into <paramref name="room"/>.</summary>
    private static bool Truncate(JsonObject item, int room)
    {
        for (var round = 0; round < 8; round++)
        {
            var over = Size(item) + 1 - room;
            if (over <= 0)
            {
                return true;
            }

            var longest = Strings(item).OrderByDescending(x => x.Value.Length).FirstOrDefault();
            if (longest.Owner is null || longest.Value.Length <= TruncatedMark.Length)
            {
                return false;
            }

            // JSON escaping can make the serialised text longer than the string: cut generously.
            var keep = Math.Max(0, longest.Value.Length - over - TruncatedMark.Length - 8 - (round * 64));
            longest.Owner[longest.Key] = longest.Value[..keep].TrimEnd() + TruncatedMark;
        }

        return Size(item) + 1 <= room;
    }

    private static IEnumerable<(JsonObject Owner, string Key, string Value)> Strings(JsonObject o)
    {
        foreach (var (k, v) in o)
        {
            switch (v)
            {
                case JsonValue jv when jv.TryGetValue<string>(out var s):
                    yield return (o, k, s);
                    break;
                case JsonObject child:
                    foreach (var x in Strings(child))
                    {
                        yield return x;
                    }

                    break;
            }
        }
    }
}

using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PolarionMcp.IntegrationTests.Screenshots;

public enum LineKind
{
    /// <summary>A command typed at the prompt.</summary>
    Command,

    /// <summary>Standard output.</summary>
    Output,

    /// <summary>Standard error: errors and hints.</summary>
    Error,

    /// <summary>A prompt the program shows for input, such as the hidden token entry.</summary>
    Input,
}

public enum ChatRole
{
    User,
    ToolCall,
    ToolResult,
    ToolError,
    Assistant,
}

public sealed record TerminalLine(LineKind Kind, string Text);

public sealed record ChatItem(ChatRole Role, string Text, string? Tool = null);

/// <summary>
/// Draws the manual's screenshots as SVG (design "SVG drawn from captured text"): a terminal window
/// for command-line runs and a neutral chat view for MCP tool calls. The output depends only on the
/// input, so a second run gives the same bytes.
/// </summary>
public static class SvgScreenshot
{
    public const string ChatCaption = PolarionMcp.TestShared.ManualPlaceholders.ChatCaption;

    private const double MonoCharWidth = 7.8;
    private const double SansCharWidth = 7.4;
    private const int TerminalWrap = 116;
    private const int ChatWidth = 780;
    private const int ChatTextWrap = 92;
    private const int ChatCodeWrap = 94;
    private const int ChatCodeMaxLines = 22;

    private static readonly JsonSerializerOptions ScalarJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Terminal(string title, IReadOnlyList<TerminalLine> lines)
    {
        var rows = new List<(LineKind Kind, string Text)>();
        foreach (var line in lines)
        {
            var text = line.Kind == LineKind.Command ? "PS> " + line.Text : line.Text;
            rows.AddRange(Wrap(text, TerminalWrap).Select(t => (line.Kind, t)));
        }

        var maxChars = rows.Count == 0 ? 0 : rows.Max(r => r.Text.Length);
        var width = Math.Max(640, (int)Math.Ceiling(32 + (maxChars * MonoCharWidth)));
        const int lineHeight = 19;
        const int top = 30;
        var height = top + 16 + (rows.Count * lineHeight) + 8;

        var svg = Begin(width, height, title);
        svg.Append(CultureInfo.InvariantCulture, $"""
              <rect width="{width}" height="{height}" rx="8" fill="#1f2328"/>
              <rect width="{width}" height="{top}" rx="8" fill="#3a3f46"/>
              <rect y="{top - 8}" width="{width}" height="8" fill="#3a3f46"/>
              <circle cx="16" cy="15" r="5" fill="#6e7681"/><circle cx="32" cy="15" r="5" fill="#6e7681"/><circle cx="48" cy="15" r="5" fill="#6e7681"/>
              <text x="{width / 2}" y="19" text-anchor="middle" class="t">{Escape(title)}</text>

            """);
        var y = top + 20;
        foreach (var (kind, text) in rows)
        {
            if (kind == LineKind.Command && text.StartsWith("PS> ", StringComparison.Ordinal))
            {
                svg.Append(CultureInfo.InvariantCulture, $"""  <text x="16" y="{y}" class="m"><tspan class="p">PS&gt; </tspan><tspan class="c">{Escape(text[4..])}</tspan></text>""").Append('\n');
            }
            else
            {
                var cls = kind switch { LineKind.Command => "c", LineKind.Error => "e", LineKind.Input => "i", _ => "o" };
                svg.Append(CultureInfo.InvariantCulture, $"""  <text x="16" y="{y}" class="m {cls}">{Escape(text)}</text>""").Append('\n');
            }

            y += lineHeight;
        }

        return End(svg);
    }

    public static string Chat(string title, IReadOnlyList<ChatItem> items)
    {
        var body = new StringBuilder();
        var y = 46;
        foreach (var item in items)
        {
            var code = item.Role is ChatRole.ToolCall or ChatRole.ToolResult or ChatRole.ToolError;
            var lines = code ? CodeLines(item.Text) : item.Text.Split('\n').SelectMany(l => Wrap(l, ChatTextWrap)).ToList();
            var lineHeight = code ? 16 : 20;
            var (label, fill, stroke, x, w) = item.Role switch
            {
                ChatRole.User => ("You", "#dbe9ff", "#b6d1f7", 180, ChatWidth - 196),
                ChatRole.ToolCall => ($"Tool call · {item.Tool}", "#eef0f3", "#d0d5dc", 16, ChatWidth - 32),
                ChatRole.ToolResult => ($"Tool result · {item.Tool}", "#eef0f3", "#d0d5dc", 16, ChatWidth - 32),
                ChatRole.ToolError => ($"Tool result (error) · {item.Tool}", "#fdecec", "#f2b8b8", 16, ChatWidth - 32),
                _ => ("AI", "#ffffff", "#d0d5dc", 16, ChatWidth - 196),
            };

            if (item.Role == ChatRole.User)
            {
                // A user's question is right-aligned and only as wide as it needs.
                var need = (int)Math.Ceiling(32 + (lines.Max(l => l.Length) * SansCharWidth));
                w = Math.Min(w, Math.Max(160, need));
                x = ChatWidth - 16 - w;
            }

            var h = 30 + (lines.Count * lineHeight);
            body.Append(CultureInfo.InvariantCulture, $"""  <rect x="{x}" y="{y}" width="{w}" height="{h}" rx="10" fill="{fill}" stroke="{stroke}"/>""").Append('\n');
            body.Append(CultureInfo.InvariantCulture, $"""  <text x="{x + 14}" y="{y + 18}" class="l">{Escape(label)}</text>""").Append('\n');
            var ly = y + 18 + lineHeight + (code ? 2 : 0);
            foreach (var line in lines)
            {
                body.Append(CultureInfo.InvariantCulture, $"""  <text x="{x + 14}" y="{ly}" class="{(code ? "k" : "s")}">{Escape(line)}</text>""").Append('\n');
                ly += lineHeight;
            }

            y += h + 12;
        }

        var height = y + 26;
        var svg = Begin(ChatWidth, height, title);
        svg.Append(CultureInfo.InvariantCulture, $"""
              <rect width="{ChatWidth}" height="{height}" rx="8" fill="#f6f7f9" stroke="#d0d5dc"/>
              <text x="16" y="26" class="h">{Escape(title)}</text>
              <line x1="0" y1="36" x2="{ChatWidth}" y2="36" stroke="#d0d5dc"/>

            """);
        svg.Append(body);
        svg.Append(CultureInfo.InvariantCulture, $"""  <text x="16" y="{height - 12}" class="f">{Escape(ChatCaption)}</text>""").Append('\n');
        return End(svg);
    }

    /// <summary>
    /// JSON as the manual shows it: objects one member per line, arrays of values on one line, long
    /// lines cut with "…", at most <see cref="ChatCodeMaxLines"/> lines.
    /// </summary>
    public static List<string> CodeLines(string text)
    {
        List<string> lines;
        try
        {
            var node = JsonNode.Parse(text);
            lines = node is null ? [text] : [.. Format(node, 0, "").Split('\n')];
        }
        catch (JsonException)
        {
            lines = [.. text.Split('\n').SelectMany(l => Wrap(l, ChatCodeWrap))];
        }

        lines = [.. lines.Select(l => l.Length > ChatCodeWrap ? l[..(ChatCodeWrap - 1)] + "…" : l)];
        if (lines.Count > ChatCodeMaxLines)
        {
            lines = [.. lines.Take(ChatCodeMaxLines - 1), "  …"];
        }

        return lines;
    }

    private static string Format(JsonNode? node, int indent, string prefix)
    {
        var pad = new string(' ', indent * 2);
        switch (node)
        {
            case JsonObject o when o.Count == 0:
                return pad + prefix + "{}";
            case JsonObject o:
                {
                    var members = o.Select(p => Format(p.Value, indent + 1, JsonSerializer.Serialize(p.Key, ScalarJson) + ": "));
                    return $"{pad}{prefix}{{\n{string.Join(",\n", members)}\n{pad}}}";
                }

            case JsonArray a when a.All(x => x is not (JsonObject or JsonArray)):
                return pad + prefix + "[" + string.Join(", ", a.Select(Scalar)) + "]";
            case JsonArray a:
                {
                    var elements = a.Select(x => Format(x, indent + 1, ""));
                    return $"{pad}{prefix}[\n{string.Join(",\n", elements)}\n{pad}]";
                }

            default:
                return pad + prefix + Scalar(node);
        }
    }

    private static string Scalar(JsonNode? node) => node is null ? "null" : node.ToJsonString(ScalarJson);

    private static IEnumerable<string> Wrap(string text, int max)
    {
        if (text.Length <= max)
        {
            yield return text;
            yield break;
        }

        var rest = text;
        var first = true;
        while (rest.Length > 0)
        {
            var room = first ? max : max - 2;
            if (rest.Length <= room)
            {
                yield return first ? rest : "  " + rest;
                yield break;
            }

            // Break after a space or a comma, so JSON lines break between members.
            var cut = Math.Max(rest.LastIndexOf(' ', room), rest.LastIndexOf(',', room - 1) + 1);
            if (cut <= room / 2)
            {
                cut = room;
            }

            yield return first ? rest[..cut] : "  " + rest[..cut];
            rest = rest[cut..].TrimStart();
            first = false;
        }
    }

    private static StringBuilder Begin(int width, int height, string title)
    {
        var svg = new StringBuilder();
        svg.Append(CultureInfo.InvariantCulture, $$"""
            <svg xmlns="http://www.w3.org/2000/svg" xml:space="preserve" width="{{width}}" height="{{height}}" viewBox="0 0 {{width}} {{height}}" role="img">
              <title>{{Escape(title)}}</title>
              <style>
                .m { font: 13px Consolas, 'Cascadia Mono', 'DejaVu Sans Mono', monospace; white-space: pre; }
                .o { fill: #d6dde5; } .c { fill: #ffffff; } .p { fill: #7ee787; } .e { fill: #ff9b8f; } .i { fill: #9aa4af; }
                .t { font: 12px 'Segoe UI', Arial, sans-serif; fill: #c9d1d9; }
                .h { font: bold 14px 'Segoe UI', Arial, sans-serif; fill: #24292f; }
                .l { font: bold 12px 'Segoe UI', Arial, sans-serif; fill: #57606a; }
                .s { font: 14px 'Segoe UI', Arial, sans-serif; fill: #24292f; white-space: pre; }
                .k { font: 12px Consolas, 'Cascadia Mono', 'DejaVu Sans Mono', monospace; fill: #24292f; white-space: pre; }
                .f { font: italic 12px 'Segoe UI', Arial, sans-serif; fill: #57606a; }
              </style>

            """);
        return svg;
    }

    private static string End(StringBuilder svg) => svg.Append("</svg>\n").ToString().ReplaceLineEndings("\n");

    private static string Escape(string text) => text
        .Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal);
}

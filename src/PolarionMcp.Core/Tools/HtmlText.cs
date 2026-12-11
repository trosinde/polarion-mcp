using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace PolarionMcp.Core.Tools;

/// <summary>
/// Converts Polarion rich text (text/html) to plain text (design D9), written in-house: block tags
/// and &lt;br&gt; become line breaks, &lt;li&gt; becomes "- ", table cells " | ", images "[image]",
/// work item links "[ID]"; other tags are dropped, entities decoded, blank lines collapsed.
/// </summary>
public static partial class HtmlText
{
    private static readonly HashSet<string> BlockTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "div", "h1", "h2", "h3", "h4", "h5", "h6", "ul", "ol", "table", "tr", "thead", "tbody", "tfoot",
        "blockquote", "pre", "section", "article", "header", "footer", "hr", "dl", "dt", "dd",
    };

    /// <summary>
    /// Plain text from the AI as Polarion rich text (phase 2): characters escaped, blank lines separate
    /// paragraphs, single line breaks become &lt;br/&gt;. Empty text gives an empty value.
    /// </summary>
    public static string FromText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "";
        }

        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim('\n');
        var paragraphs = ParagraphBreak().Split(normalized)
            .Where(p => p.Trim().Length > 0)
            .Select(p => "<p>" + string.Join("<br/>", p.Split('\n').Select(WebUtility.HtmlEncode)) + "</p>");
        return string.Concat(paragraphs);
    }

    [GeneratedRegex("\n[ \t]*\n+")]
    private static partial Regex ParagraphBreak();

    public static string ToText(string? html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return "";
        }

        var sb = new StringBuilder(html.Length);
        var pos = 0;
        var skipDepth = 0; // inside <script>/<style>
        var cellInRow = 0;
        foreach (Match m in Tag().Matches(html))
        {
            if (skipDepth == 0)
            {
                sb.Append(Decode(html[pos..m.Index]));
            }

            pos = m.Index + m.Length;
            var closing = m.Groups["close"].Success;
            var name = m.Groups["name"].Value.ToLowerInvariant();
            var attrs = m.Groups["attrs"].Value;
            if (name is "script" or "style")
            {
                skipDepth = closing ? Math.Max(0, skipDepth - 1) : skipDepth + 1;
                continue;
            }

            if (skipDepth > 0)
            {
                continue;
            }

            switch (name)
            {
                case "br":
                    sb.Append('\n');
                    break;
                case "li" when !closing:
                    NewLine(sb);
                    sb.Append("- ");
                    break;
                case "li":
                    NewLine(sb);
                    break;
                case "tr":
                    NewLine(sb);
                    cellInRow = 0;
                    break;
                case "td" or "th" when !closing:
                    if (cellInRow++ > 0)
                    {
                        sb.Append(" | ");
                    }

                    break;
                case "img":
                    sb.Append("[image]");
                    break;
                case "span" or "a" when !closing && ItemId().Match(attrs) is { Success: true } item:
                    sb.Append('[').Append(WebUtility.HtmlDecode(item.Groups["id"].Value)).Append(']');
                    break;
                default:
                    if (BlockTags.Contains(name))
                    {
                        NewLine(sb);
                    }

                    break;
            }
        }

        if (skipDepth == 0 && pos < html.Length)
        {
            sb.Append(Decode(html[pos..]));
        }

        return Normalize(sb.ToString());
    }

    private static string Decode(string text) => Whitespace().Replace(WebUtility.HtmlDecode(text), " ");

    private static void NewLine(StringBuilder sb)
    {
        if (sb.Length > 0 && sb[^1] != '\n')
        {
            sb.Append('\n');
        }
    }

    private static string Normalize(string text)
    {
        var lines = text.Replace(" ", " ").Split('\n').Select(l => l.Trim());
        var sb = new StringBuilder();
        var blank = false;
        foreach (var line in lines)
        {
            if (line.Length == 0)
            {
                blank = sb.Length > 0;
                continue;
            }

            if (sb.Length > 0)
            {
                sb.Append(blank ? "\n\n" : "\n");
            }

            sb.Append(line);
            blank = false;
        }

        return sb.ToString();
    }

    [GeneratedRegex(@"<(?<close>/)?(?<name>[A-Za-z][A-Za-z0-9]*)(?<attrs>[^>]*)>|<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex Tag();

    [GeneratedRegex(@"data-item-id\s*=\s*[""'](?<id>[^""']+)[""']", RegexOptions.IgnoreCase)]
    private static partial Regex ItemId();

    [GeneratedRegex(@"[ \t\r\n]+")]
    private static partial Regex Whitespace();
}

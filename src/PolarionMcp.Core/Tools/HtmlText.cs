using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace PolarionMcp.Core.Tools;

/// <summary>Turns Polarion rich text (HTML) into plain text (design D9), without a package.</summary>
public static partial class HtmlText
{
    public static string ToText(string? html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return "";
        }

        var s = Comments().Replace(html, "");
        s = ScriptOrStyle().Replace(s, "");
        // Polarion work item links: <span … data-item-id="XPR-2" …>…</span> → [XPR-2]
        s = WorkItemLink().Replace(s, m => $"[{m.Groups["id"].Value}]");
        s = Image().Replace(s, "[image]");
        s = LineBreak().Replace(s, "\n");
        s = ListItem().Replace(s, "\n- ");
        s = CellEnd().Replace(s, " | ");
        s = BlockEnd().Replace(s, "\n");
        s = AnyTag().Replace(s, "");
        s = WebUtility.HtmlDecode(s).Replace('\u00a0', ' ');

        // Blank lines are collapsed: block boundaries become one line break (smaller answers).
        var sb = new StringBuilder();
        foreach (var raw in s.Split('\n'))
        {
            var line = Spaces().Replace(raw, " ").Trim();
            if (line.EndsWith(" |", StringComparison.Ordinal))
            {
                line = line[..^2].TrimEnd();
            }

            if (line.Length == 0)
            {
                continue;
            }

            if (sb.Length > 0)
            {
                sb.Append('\n');
            }

            sb.Append(line);
        }

        return sb.ToString();
    }

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex Comments();

    [GeneratedRegex("<(script|style)\\b.*?</\\1\\s*>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ScriptOrStyle();

    [GeneratedRegex("<(?<tag>span|a)\\b[^>]*\\bdata-item-id\\s*=\\s*\"(?<id>[^\"]+)\"[^>]*>.*?</\\k<tag>\\s*>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex WorkItemLink();

    [GeneratedRegex("<img\\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex Image();

    [GeneratedRegex("<br\\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreak();

    [GeneratedRegex("<li\\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ListItem();

    [GeneratedRegex("</t[dh]\\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex CellEnd();

    [GeneratedRegex("</?(p|div|tr|table|ul|ol|li|h[1-6]|blockquote|pre)\\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockEnd();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex AnyTag();

    [GeneratedRegex("[ \\t\\r]+")]
    private static partial Regex Spaces();
}

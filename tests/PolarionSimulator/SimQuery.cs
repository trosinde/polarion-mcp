using System.Globalization;
using System.Text;

namespace PolarionSimulator;

public sealed class SimQueryException(string message) : Exception(message);

/// <summary>
/// The subset of Polarion's Lucene query syntax that the server sends or a user is likely to pass:
/// <c>field:value</c>, <c>field:(a b)</c>, <c>field:[from TO to]</c> (with <c>*</c> as open end),
/// quoted values, <c>AND</c>, <c>OR</c>, <c>NOT</c> and parentheses. Anything else throws
/// <see cref="SimQueryException"/>, which the simulator answers with 400.
/// </summary>
public static class SimQuery
{
    public static Func<SimWorkItem, bool> Parse(string query)
    {
        var tokens = Tokenize(query);
        var pos = 0;
        var result = Or(tokens, ref pos);
        if (pos != tokens.Count)
        {
            throw new SimQueryException($"Unexpected '{tokens[pos].Text}'");
        }

        return result;
    }

    private sealed record Token(string Text, bool Quoted);

    private static Func<SimWorkItem, bool> Or(List<Token> t, ref int pos)
    {
        var parts = new List<Func<SimWorkItem, bool>> { And(t, ref pos) };
        while (pos < t.Count && Is(t[pos], "OR"))
        {
            pos++;
            parts.Add(And(t, ref pos));
        }

        return parts.Count == 1 ? parts[0] : i => parts.Any(p => p(i));
    }

    private static Func<SimWorkItem, bool> And(List<Token> t, ref int pos)
    {
        var parts = new List<Func<SimWorkItem, bool>> { Unary(t, ref pos) };
        while (pos < t.Count && !Is(t[pos], "OR") && t[pos].Text != ")")
        {
            if (Is(t[pos], "AND"))
            {
                pos++;
            }

            parts.Add(Unary(t, ref pos));
        }

        return parts.Count == 1 ? parts[0] : i => parts.All(p => p(i));
    }

    private static Func<SimWorkItem, bool> Unary(List<Token> t, ref int pos)
    {
        if (pos < t.Count && Is(t[pos], "NOT"))
        {
            pos++;
            var inner = Unary(t, ref pos);
            return i => !inner(i);
        }

        return Primary(t, ref pos);
    }

    private static Func<SimWorkItem, bool> Primary(List<Token> t, ref int pos)
    {
        if (pos >= t.Count)
        {
            throw new SimQueryException("Unexpected end of query");
        }

        if (t[pos].Text == "(" && !t[pos].Quoted)
        {
            pos++;
            var inner = Or(t, ref pos);
            Expect(t, ref pos, ")");
            return inner;
        }

        var token = t[pos++];
        var colon = token.Quoted ? -1 : token.Text.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0)
        {
            throw new SimQueryException($"Unsupported term '{token.Text}' – use field:value");
        }

        var field = token.Text[..colon];
        var rest = token.Text[(colon + 1)..];
        if (rest.Length > 0)
        {
            return Match(field, [rest]);
        }

        if (pos < t.Count && t[pos].Text == "(" && !t[pos].Quoted)
        {
            pos++;
            var values = new List<string>();
            while (pos < t.Count && !(t[pos].Text == ")" && !t[pos].Quoted))
            {
                values.Add(t[pos++].Text);
            }

            Expect(t, ref pos, ")");
            return Match(field, values);
        }

        if (pos < t.Count && t[pos].Text == "[" && !t[pos].Quoted)
        {
            pos++;
            var from = Next(t, ref pos);
            if (!Is(Next(t, ref pos), "TO"))
            {
                throw new SimQueryException("Range needs 'TO'");
            }

            var to = Next(t, ref pos);
            Expect(t, ref pos, "]");
            return Range(field, from.Text, to.Text);
        }

        if (pos < t.Count)
        {
            return Match(field, [t[pos++].Text]);
        }

        throw new SimQueryException($"No value for '{field}'");
    }

    private static Func<SimWorkItem, bool> Match(string field, List<string> values)
    {
        if (values.Any(v => v.Contains('*', StringComparison.Ordinal) || v.Contains('?', StringComparison.Ordinal) || v.Contains('~', StringComparison.Ordinal)))
        {
            throw new SimQueryException("Wildcards and fuzzy terms are not simulated");
        }

        if (field == "linkedWorkItems")
        {
            return i => i.Links.Any(l => values.Contains(l.Id, StringComparer.Ordinal) || values.Contains($"{l.Project}/{l.Id}", StringComparer.Ordinal));
        }

        return i => Value(i, field) is { } v && values.Contains(v, StringComparer.OrdinalIgnoreCase);
    }

    private static Func<SimWorkItem, bool> Range(string field, string from, string to)
    {
        if (field is not ("updated" or "created"))
        {
            throw new SimQueryException($"Ranges are simulated for updated and created only, not '{field}'");
        }

        return i => Value(i, field) is { } v && (from == "*" || string.CompareOrdinal(v, from) >= 0) && (to == "*" || string.CompareOrdinal(v, to) <= 0);
    }

    internal static string? Value(SimWorkItem i, string field) => field switch
    {
        "id" => i.Id,
        "type" => i.Type,
        "status" => i.Status,
        "priority" => i.Priority,
        "title" => i.Title,
        "author" => i.Author,
        "updated" => i.Updated.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
        "created" => i.Created.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
        _ => i.Custom.TryGetValue(field, out var v) ? v is bool b ? (b ? "true" : "false") : Convert.ToString(v, CultureInfo.InvariantCulture) : null,
    };

    private static Token Next(List<Token> t, ref int pos) =>
        pos < t.Count ? t[pos++] : throw new SimQueryException("Unexpected end of query");

    private static void Expect(List<Token> t, ref int pos, string text)
    {
        if (pos >= t.Count || t[pos].Text != text || t[pos].Quoted)
        {
            throw new SimQueryException($"Expected '{text}'");
        }

        pos++;
    }

    private static bool Is(Token t, string keyword) => !t.Quoted && t.Text == keyword;

    /// <summary>Splits into words, quoted strings and the brackets ( ) [ ].</summary>
    private static List<Token> Tokenize(string q)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (i < q.Length)
        {
            var c = q[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c is '(' or ')' or '[' or ']')
            {
                tokens.Add(new(c.ToString(), false));
                i++;
            }
            else if (c == '"')
            {
                var sb = new StringBuilder();
                i++;
                while (i < q.Length && q[i] != '"')
                {
                    if (q[i] == '\\' && i + 1 < q.Length)
                    {
                        i++;
                    }

                    sb.Append(q[i++]);
                }

                if (i >= q.Length)
                {
                    throw new SimQueryException("Unclosed quote");
                }

                i++;
                tokens.Add(new(sb.ToString(), true));
            }
            else
            {
                var start = i;
                while (i < q.Length && !char.IsWhiteSpace(q[i]) && q[i] is not ('(' or ')' or '[' or ']'))
                {
                    if (q[i] == '"')
                    {
                        break;
                    }

                    i++;
                }

                tokens.Add(new(q[start..i], false));

                // field:"quoted value" → one token "field:value"
                if (i < q.Length && q[i] == '"' && tokens[^1].Text.EndsWith(':'))
                {
                    var field = tokens[^1].Text;
                    tokens.RemoveAt(tokens.Count - 1);
                    var sb = new StringBuilder();
                    i++;
                    while (i < q.Length && q[i] != '"')
                    {
                        if (q[i] == '\\' && i + 1 < q.Length)
                        {
                            i++;
                        }

                        sb.Append(q[i++]);
                    }

                    if (i >= q.Length)
                    {
                        throw new SimQueryException("Unclosed quote");
                    }

                    i++;
                    tokens.Add(new(field + sb, false));
                }
            }
        }

        return tokens;
    }
}

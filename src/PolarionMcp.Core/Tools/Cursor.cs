using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PolarionMcp.Core.Tools;

/// <summary>
/// Opaque paging cursor (design D5): base64url JSON with a hash of project and filters and the next
/// page number. The server stores nothing; a cursor is valid only for the same query.
/// </summary>
public static class Cursor
{
    public const string Mismatch = "Cursor does not match this query – start again without cursor";
    public const string Invalid = "Invalid cursor – start again without cursor";

    public static string Create(string query, int page)
    {
        var json = JsonSerializer.Serialize(new Payload(1, Hash(query), page));
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>The page the cursor points to; 1 without cursor.</summary>
    public static int Read(string? cursor, string query)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return 1;
        }

        Payload? p;
        try
        {
            var b64 = cursor.Trim().Replace('-', '+').Replace('_', '/');
            b64 = b64.PadRight(b64.Length + ((4 - (b64.Length % 4)) % 4), '=');
            p = JsonSerializer.Deserialize<Payload>(Convert.FromBase64String(b64));
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            throw new ToolArgumentException(Invalid);
        }

        if (p is null || p.V != 1 || p.P < 1)
        {
            throw new ToolArgumentException(Invalid);
        }

        return p.H == Hash(query) ? p.P : throw new ToolArgumentException(Mismatch);
    }

    private static string Hash(string query) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(query)), 0, 8);

    private sealed record Payload(int V, string H, int P);
}

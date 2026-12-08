using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PolarionMcp.Core.Tools;

/// <summary>
/// Opaque paging cursor (design D5): base64url JSON <c>{v:1, h, p, o}</c>. <c>h</c> is a hash of the
/// project and filters, <c>p</c> the next page number, <c>o</c> the offset within that page when an
/// answer stopped inside a page because of the response budget. The server stores no cursors.
/// </summary>
public sealed record Cursor(int Page, int Offset = 0)
{
    public const string Mismatch = "Cursor does not match this query – start again without cursor";
    public const string Invalid = "Cursor is not valid – start again without cursor";

    private sealed record Payload(
        [property: JsonPropertyName("v")] int V,
        [property: JsonPropertyName("h")] string H,
        [property: JsonPropertyName("p")] int P,
        [property: JsonPropertyName("o")][property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int O);

    /// <summary>Hash of the query parts (project, filters); order matters, case does.</summary>
    public static string Hash(params string?[] parts)
    {
        var text = string.Join("\u001f", parts.Select(p => p ?? "\u0000"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0, 8).ToLowerInvariant();
    }

    public string Encode(string hash) =>
        Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new Payload(1, hash, Page, Offset)));

    /// <summary>Decodes a cursor; null input means the first page.</summary>
    /// <exception cref="ToolArgumentException">Garbage or a cursor of another query.</exception>
    public static Cursor Decode(string? text, string hash)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new Cursor(1);
        }

        Payload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<Payload>(Base64Url.DecodeFromChars(text.Trim()));
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            throw new ToolArgumentException(Invalid);
        }

        if (payload is null || payload.V != 1 || payload.P < 1 || payload.O < 0)
        {
            throw new ToolArgumentException(Invalid);
        }

        if (payload.H != hash)
        {
            throw new ToolArgumentException(Mismatch);
        }

        return new Cursor(payload.P, payload.O);
    }
}

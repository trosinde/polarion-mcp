using System.Text.RegularExpressions;

namespace PolarionMcp.Core.Polarion;

/// <summary>
/// Removes tokens, Authorization values and DPAPI blobs from text that may reach the AI, logs or the UI
/// (design D8 of add-core-and-adapter).
/// </summary>
public static partial class SecretScrubber
{
    public const string Mask = "***";

    public static string Scrub(string text, string? token = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        if (!string.IsNullOrEmpty(token))
        {
            text = text.Replace(token, Mask, StringComparison.Ordinal);
        }

        text = AuthHeader().Replace(text, "${1}" + Mask);
        return DpapiBlob().Replace(text, Mask);
    }

    [GeneratedRegex(@"((?:Authorization|Basic|Bearer)\s*[:=]?\s*)[A-Za-z0-9+/=._\-]{8,}", RegexOptions.IgnoreCase)]
    private static partial Regex AuthHeader();

    // DPAPI blobs start with the provider GUID df9d8cd0-1501-11d1-8c7a-00c04fc297eb, Base64 "AQAAANCMnd8BFdERjHoAwE/Cl+s".
    [GeneratedRegex(@"AQAAANCMnd8BFdERjHoAwE/Cl\+s[A-Za-z0-9+/=]*")]
    private static partial Regex DpapiBlob();
}

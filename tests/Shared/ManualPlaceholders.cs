using System.Text.RegularExpressions;

namespace PolarionMcp.TestShared;

/// <summary>
/// The manual shows only placeholders (spec user-documentation, "Documentation contains no real data").
/// Screenshots are made against the simulator; <see cref="Map"/> turns its names into the manual's
/// placeholders and <see cref="Findings"/> lists what must never reach a chapter or an image.
/// </summary>
public static partial class ManualPlaceholders
{
    public const string Url = "https://polarion.example.local/polarion";

    public const string DataFolder = @"%LOCALAPPDATA%\PolarionMcpData";

    /// <summary>The caption under every chat view, in the image and in the chapter.</summary>
    public const string ChatCaption = "Illustration: real tool call and result against a test server; the AI's wording varies.";

    /// <summary>Simulator value → placeholder, applied in this order.</summary>
    private static readonly (string From, string To)[] Names =
    [
        ("SIM_SMALL", "PROJ-X"),
        ("SIM_MEDIUM", "PROJ-Y"),
        ("SIM_LARGE", "PROJ-Z"),
        ("SIM_HIDDEN", "PROJ-ARCHIVE"),
        ("Simulated small project", "Project X"),
        ("Simulated medium project", "Project Y"),
        ("Simulated large project", "Project Z"),
        ("Simulated hidden project", "Archive"),
    ];

    private static readonly (Regex Pattern, string To)[] Volatile =
    [
        // Work item IDs: the simulator's prefixes become the placeholders' prefixes.
        (new Regex(@"\bSIMS-(\d+)"), "PX-$1"),
        (new Regex(@"\bSIMM-(\d+)"), "PY-$1"),
        (new Regex(@"\bSIML-(\d+)"), "PZ-$1"),
        (new Regex(@"\bSIMH-(\d+)"), "PA-$1"),

        // Values that change from run to run.
        (new Regex(@"reachable · \d+\.\d s"), "reachable · 0.4 s"),
        (new Regex(@"(Detected\s+)\d{4}-\d\d-\d\d \d\d:\d\d"), "${1}2026-12-01 09:15"),
        (new Regex(@"""seconds"":\s*[\d.]+"), @"""seconds"": 0.4"),
    ];

    /// <summary>Values that the documentation must not contain, with the reason shown when found.</summary>
    private static readonly (Regex Pattern, string What)[] Forbidden =
    [
        (new Regex(@"SIM_[A-Z]+"), "simulator project ID"),
        (new Regex(@"\bSIM[SMLH]-\d+"), "simulator work item ID"),
        (new Regex(@"Simulated \w+ project"), "simulator project name"),
        (new Regex(@"127\.0\.0\.1|\blocalhost\b|\[::1\]"), "local address"),
        (new Regex(@"sim-token"), "simulator token"),
        (new Regex(@"[A-Za-z]:\\\\?Users\\\\?(?!max\.muster\b)[^\\%\s""]+"), "user profile path"),
        (new Regex(@"/home/\w+|/tmp/|/Users/\w+"), "local path"),
        (new Regex(@"polarion-mcp-(it|doc)-\w+"), "temporary test folder"),
        (new Regex(@"AppData\\\\?Local\\\\?Temp", RegexOptions.IgnoreCase), "temporary folder"),
    ];

    /// <summary>Replaces simulator names, the simulator URL and the data folder with placeholders.</summary>
    public static string Map(string text, string simulatorUrl, string dataRoot)
    {
        text = text.Replace(simulatorUrl, Url, StringComparison.Ordinal);
        if (dataRoot.Contains('\\', StringComparison.Ordinal))
        {
            // The same folder inside JSON, where each backslash is doubled.
            text = text.Replace(dataRoot.Replace(@"\", @"\\", StringComparison.Ordinal), DataFolder.Replace(@"\", @"\\", StringComparison.Ordinal), StringComparison.Ordinal);
        }

        text = text.Replace(dataRoot, DataFolder, StringComparison.Ordinal);
        foreach (var (from, to) in Names)
        {
            text = text.Replace(from, to, StringComparison.Ordinal);
        }

        foreach (var (pattern, to) in Volatile)
        {
            text = pattern.Replace(text, to);
        }

        return text;
    }

    /// <summary>What in <paramref name="text"/> must not be in the documentation; empty when clean.</summary>
    public static List<string> Findings(string text) =>
        [.. Forbidden.SelectMany(f => f.Pattern.Matches(text).Select(m => $"{f.What} “{m.Value}”")).Distinct()];
}

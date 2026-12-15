using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;

namespace PolarionMcp.Manager.Core.ViewModels;

/// <summary>A detected feature with its state ("yes", "no", "?", or why it is not offered).</summary>
public sealed record FeatureRow(string Name, string State)
{
    public bool Available => State == "yes";
}

/// <summary>One connection as the Overview and "Connections &amp; tokens" list it.</summary>
public sealed record ConnectionRow(
    string ShortName,
    string Url,
    string Host,
    string Interface,
    string Version,
    string TokenText,
    ExpiryLevel TokenLevel,
    int Projects,
    string Status,
    bool Ok,
    IReadOnlyList<FeatureRow> Features)
{
    /// <summary>The projects of the connection with their rights (spec connections, "Projects of a connection in the Manager").</summary>
    public IReadOnlyList<ProjectRow> ProjectList { get; init; } = [];

    public static ConnectionRow From(Connection c, DateOnly today)
    {
        var d = c.Detection;
        var expiry = ExpiryStatus.For(c, today);
        var features = d is null ? [] : Enum.GetValues<Feature>().Select(f => new FeatureRow(f.Display(), ConnectionService.FeatureText(d, f))).ToList();
        var host = Uri.TryCreate(c.Url, UriKind.Absolute, out var uri) ? uri.Host : c.Url;
        var ok = d is not null && d.Error is null && c.Unauthorized is null;
        var status = d is null ? "not tested" : d.Error ?? (c.Unauthorized is not null ? "401 Token expired or invalid" : "OK");
        return new(c.ShortName, c.Url, host, d?.Interface ?? "–", d?.Version ?? "unknown", expiry.Text, expiry.Level,
            c.Projects.Count(p => p.IsOffered), status, ok, features)
        {
            ProjectList = [.. c.Projects.Select(p => ProjectRow.From(c.ShortName, p))],
        };
    }
}

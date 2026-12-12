using System.Net;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Tests;

// spec: connections – whatever URL the user pastes must end up at <host>/polarion/rest/v1
public sealed class UrlNormalizationTests
{
    private const string Host = "https://polarion.example.local";

    private static string[] Variants(string host, string project) =>
    [
        $"{host}",
        $"{host}/",
        $"{host}/polarion",
        $"{host}/polarion/",
        $"{host}/polarion/#/project/{project}/home",
        $"{host}/polarion/#/project/{project}/workitems?query=type:requirement",
        $"{host}/polarion/polarion/",
        $"{host}/polarion/rest/v1/projects",
        $"{host}/rest/v1",
        $"  {host}/polarion/#/home  ",
    ];

    public static TheoryData<string> PastedUrls => new(Variants(Host, "PROJ-X"));

    [Theory]
    [MemberData(nameof(PastedUrls))]
    public void Any_pasted_url_becomes_the_polarion_context_path(string pasted)
    {
        var c = new Connection { Url = ConnectionRules.NormalizeUrl(pasted) };
        Assert.Equal($"{Host}/polarion/rest/v1", new PolarionClient(c, "t", new HttpClient()).RestBase);
    }

    [Fact]
    public void Custom_context_path_is_kept_and_http_is_refused()
    {
        Assert.Equal("https://h/custom/polarion", ConnectionRules.NormalizeUrl("https://h/custom/polarion/#/x"));
        Assert.Throws<ConfigurationException>(() => ConnectionRules.NormalizeUrl("http://h/polarion"));
        Assert.Equal("PROJ-X", ConnectionRules.ProjectFromUrl($"{Host}/polarion/#/project/PROJ-X/home"));
        Assert.Null(ConnectionRules.ProjectFromUrl($"{Host}/polarion/"));
    }

    private sealed class GetOnly : IRequestObserver
    {
        public List<string> Calls { get; } = [];

        public void Observe(HttpMethod method, Uri uri)
        {
            Assert.Equal(HttpMethod.Get, method);
            Calls.Add(uri.ToString());
        }
    }

    /// <summary>
    /// Optional live check against a real server, read-only. Opt in with POLARION_SPIKE_URL,
    /// POLARION_SPIKE_TOKEN and POLARION_SPIKE_PROJECT; every pasted variant must reach the REST API
    /// with GET calls only.
    /// </summary>
    [Fact]
    public async Task Live_every_pasted_url_reaches_the_rest_api()
    {
        var token = LiveSettings.Token;
        Assert.SkipWhen(token is null || LiveSettings.Url is null || LiveSettings.Project is null, LiveSettings.SkipReason);
        var host = new Uri(LiveSettings.Url!.Trim()).GetLeftPart(UriPartial.Authority);
        var ct = TestContext.Current.CancellationToken;

        foreach (var pasted in Variants(host, LiveSettings.Project!))
        {
            var observer = new GetOnly();
            var c = new Connection { ShortName = "LIVE", Url = ConnectionRules.NormalizeUrl(pasted) };
            var client = new PolarionClientFactory(observer).Create(c, token!);

            var one = await client.GetRawAsync($"/projects/{Uri.EscapeDataString(LiveSettings.Project!)}", ct);
            Assert.Equal(HttpStatusCode.OK, one.Status);

            var outcome = await new CapabilityDetector().DetectAsync(client, ct);
            Assert.NotEqual(CapabilityDetector.NotAvailable, outcome.Result.Error);
            Assert.All(observer.Calls, u => Assert.Contains("/rest/v1/", u));
        }
    }
}

/// <summary>Opt-in settings for the live tests; nothing about a real server is in the code.</summary>
internal static class LiveSettings
{
    public const string SkipReason = "POLARION_SPIKE_URL, POLARION_SPIKE_TOKEN and POLARION_SPIKE_PROJECT not set";

    public static string? Url => Value("POLARION_SPIKE_URL");

    public static string? Token => Value("POLARION_SPIKE_TOKEN");

    public static string? Project => Value("POLARION_SPIKE_PROJECT");

    private static string? Value(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;
}

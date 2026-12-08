using System.Net;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Tests;

// spec: polarion-adapter
public sealed class PolarionClientTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    private PolarionClient Client(Func<TimeSpan, CancellationToken, Task>? delay = null, int? pageLimit = null)
    {
        var c = _h.AddConnection("POLARION", "XPR_FW");
        if (pageLimit is { } l)
        {
            c.Detection!.PageSizeLimit = l;
        }

        return new PolarionClient(c, Harness.Token, new HttpClient(_h.Polarion), _h.Observer, delay);
    }

    [Fact] // Requirement: REST access
    public async Task Uses_rest_v1_and_bearer_token()
    {
        using var doc = await Client().GetAsync("/projects", TestContext.Current.CancellationToken);
        var request = _h.Polarion.Requests.Single();
        Assert.Equal("https://polarion.example.local/polarion/rest/v1/projects", request.RequestUri!.GetLeftPart(UriPartial.Path));
        Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
        Assert.Equal(HttpMethod.Get, request.Method);
    }

    [Fact] // Scenario: Limit respected
    public async Task Pages_never_exceed_the_detected_limit()
    {
        _h.Polarion.WorkItems.Clear();
        _h.Polarion.WorkItems.AddRange(Enumerable.Range(1, 230).Select(i => $"XPR-{i}"));
        var page = await Client(pageLimit: 50).GetAllAsync("/projects/XPR_FW/workitems", 200, TestContext.Current.CancellationToken);
        Assert.Equal(200, page.Items.Count);
        Assert.Equal(230, page.TotalCount);
        var sizes = _h.Polarion.Requests.Select(r => System.Web.HttpUtility.ParseQueryString(r.RequestUri!.Query)["page[size]"]).ToList();
        Assert.Equal(4, sizes.Count);
        Assert.All(sizes, s => Assert.Equal("50", s));
    }

    [Fact] // Scenario: Redirect to HTTP refused
    public async Task Redirect_to_http_is_refused()
    {
        _h.Polarion.Override("/projects", HttpStatusCode.Found, configure: m => m.Headers.Location = new Uri("http://polarion.example.local/polarion/rest/v1/projects"));
        var ex = await Assert.ThrowsAsync<PolarionException>(() => Client().GetAsync("/projects", TestContext.Current.CancellationToken));
        Assert.Equal("Redirect to HTTP refused", ex.Message);
    }

    [Fact]
    public async Task Redirect_to_https_is_followed()
    {
        var first = true;
        _h.Polarion.Overrides.Insert(0, (r => first && r.RequestUri!.AbsolutePath.EndsWith("/projects"), _ =>
        {
            first = false;
            var m = new HttpResponseMessage(HttpStatusCode.TemporaryRedirect);
            m.Headers.Location = new Uri("https://polarion.example.local/polarion/rest/v1/projects?again=1");
            return m;
        }));
        using var doc = await Client().GetAsync("/projects", TestContext.Current.CancellationToken);
        Assert.Equal(2, _h.Polarion.Requests.Count);
    }

    [Fact] // Requirement: REST access, "Company certificate"
    public void Default_handler_validates_certificates_with_the_operating_system()
    {
        // No custom validation callback: on Windows the OS checks against the Windows certificate store,
        // which includes company CAs. Verified manually at the acceptance test (task 8.3).
        var handler = (SocketsHttpHandler)PolarionClientFactory.DefaultHandler();
        Assert.Null(handler.SslOptions.RemoteCertificateValidationCallback);
        Assert.False(handler.AllowAutoRedirect);
    }
}

// spec: polarion-adapter, "Load limits"
public sealed class PolarionClientLimitTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact] // Scenario: Retry after 429
    public async Task Waits_for_retry_after_and_retries_once()
    {
        var c = _h.AddConnection("POLARION", "XPR_FW");
        var calls = 0;
        _h.Polarion.Overrides.Insert(0, (_ => Interlocked.Increment(ref calls) == 1, _ =>
        {
            var m = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            m.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(3));
            return m;
        }));
        var waits = new List<TimeSpan>();
        var client = new PolarionClient(c, Harness.Token, new HttpClient(_h.Polarion), delay: (t, _) => { waits.Add(t); return Task.CompletedTask; });
        using var doc = await client.GetAsync("/projects", TestContext.Current.CancellationToken);
        Assert.Equal([TimeSpan.FromSeconds(3)], waits);
        Assert.Equal(2, _h.Polarion.Requests.Count);
    }

    [Fact] // Scenario: Second 503
    public async Task Second_503_fails()
    {
        var c = _h.AddConnection("POLARION", "XPR_FW");
        _h.Polarion.Override("/projects", HttpStatusCode.ServiceUnavailable);
        var waits = new List<TimeSpan>();
        var client = new PolarionClient(c, Harness.Token, new HttpClient(_h.Polarion), delay: (t, _) => { waits.Add(t); return Task.CompletedTask; });
        var ex = await Assert.ThrowsAsync<PolarionException>(() => client.GetAsync("/projects", TestContext.Current.CancellationToken));
        Assert.Equal("503 Polarion unavailable – try again later", ex.Message);
        Assert.Equal([PolarionClient.DefaultRetryWait], waits);
        Assert.Equal(2, _h.Polarion.Requests.Count);
    }

    [Fact] // Scenario: Parallel limit
    public async Task At_most_four_requests_are_open()
    {
        var c = _h.AddConnection("POLARION", "XPR_FW");
        _h.Polarion.Delay = TimeSpan.FromMilliseconds(100);
        var client = new PolarionClient(c, Harness.Token, new HttpClient(_h.Polarion));
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => client.GetAsync("/projects", TestContext.Current.CancellationToken)));
        Assert.Equal(10, _h.Polarion.Requests.Count);
        Assert.Equal(PolarionClient.MaxParallel, _h.Polarion.PeakParallel);
    }
}

// spec: polarion-adapter, "Error mapping"
public sealed class PolarionClientErrorTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    private PolarionClient Client(HttpMessageHandler? handler = null) =>
        new(_h.AddConnection("POLARION", "XPR_FW"), Harness.Token, new HttpClient(handler ?? _h.Polarion));

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "401 Token expired or invalid")]
    [InlineData(HttpStatusCode.Forbidden, "403 No access: Not allowed")]
    [InlineData(HttpStatusCode.NotFound, "404 Not found: Not allowed")]
    public async Task Http_errors_are_mapped(HttpStatusCode status, string expected)
    {
        _h.Polarion.Override("/projects", status, """{"errors":[{"detail":"Not allowed"}]}""");
        var ex = await Assert.ThrowsAsync<PolarionException>(() => Client().GetAsync("/projects", TestContext.Current.CancellationToken));
        Assert.Equal(expected, ex.Message);
    }

    [Fact] // Scenario: Token not echoed (mcp-server)
    public async Task Error_detail_is_scrubbed()
    {
        _h.Polarion.Override("/projects", HttpStatusCode.Forbidden, $$"""{"errors":[{"detail":"Authorization: Bearer {{Harness.Token}} refused"}]}""");
        var ex = await Assert.ThrowsAsync<PolarionException>(() => Client().GetAsync("/projects", TestContext.Current.CancellationToken));
        Assert.DoesNotContain(Harness.Token, ex.Message);
        Assert.Contains("***", ex.Message);
    }

    [Fact]
    public async Task Timeout_is_reported()
    {
        var ex = await Assert.ThrowsAsync<PolarionException>(() => Client(new ThrowingHandler(new TaskCanceledException())).GetAsync("/projects", TestContext.Current.CancellationToken));
        Assert.Equal("Polarion did not answer within 30 s", ex.Message);
    }

    [Fact]
    public async Task Unreachable_server_is_reported()
    {
        var ex = await Assert.ThrowsAsync<PolarionException>(() => Client(new ThrowingHandler(new HttpRequestException("No such host"))).GetAsync("/projects", TestContext.Current.CancellationToken));
        Assert.Equal("Server unreachable", ex.Message);
    }

    private sealed class ThrowingHandler(Exception ex) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromException<HttpResponseMessage>(ex);
    }
}

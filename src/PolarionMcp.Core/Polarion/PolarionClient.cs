using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using PolarionMcp.Core.Connections;

namespace PolarionMcp.Core.Polarion;

/// <summary>A Polarion call failed; <see cref="Exception.Message"/> is the short English text for the AI.</summary>
public sealed class PolarionException(string message, HttpStatusCode? status = null, Exception? inner = null, string? shortText = null)
    : Exception(message, inner)
{
    public HttpStatusCode? Status { get; } = status;

    /// <summary>The message without Polarion's error detail: safe for the audit log (metadata only).</summary>
    public string ShortText { get; } = shortText ?? message;

    public bool IsUnauthorized => Status == HttpStatusCode.Unauthorized;
}

/// <summary>One page of a JSON:API list.</summary>
public sealed record PolarionPage(IReadOnlyList<JsonElement> Items, int? TotalCount);

/// <summary>Records every request (method and path) for the read-only guard and tests.</summary>
public interface IRequestObserver
{
    void Observe(HttpMethod method, Uri uri);
}

/// <summary>
/// Read access to the Polarion REST API of one connection (spec polarion-adapter). Only GET:
/// methods that change data come with the write tools of phase 2, in their own class.
/// </summary>
public sealed class PolarionClient
{
    public const int DefaultPageSize = 100;
    public const int MaxParallel = 4;
    public static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan MaxRetryWait = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan DefaultRetryWait = TimeSpan.FromSeconds(2);

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new();

    private readonly HttpClient _http;
    private readonly string _token;
    private readonly SemaphoreSlim _gate;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly IRequestObserver? _observer;

    public PolarionClient(Connection connection, string token, HttpClient http, IRequestObserver? observer = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        Connection = connection;
        _token = token;
        _http = http;
        _observer = observer;
        _delay = delay ?? Task.Delay;
        // Limit per server instance and connection (spec "Load limits").
        _gate = Gates.GetOrAdd(connection.Id, _ => new SemaphoreSlim(MaxParallel, MaxParallel));
        PageSizeLimit = connection.Detection?.PageSizeLimit is > 0 and var limit ? limit : DefaultPageSize;
    }

    public Connection Connection { get; }

    public int PageSizeLimit { get; set; }

    public string RestBase => Connection.BaseUrl + "/rest/v1";

    /// <summary>GET of a path below /rest/v1 (starting with "/"), returns the parsed JSON body.</summary>
    public async Task<JsonDocument> GetAsync(string pathAndQuery, CancellationToken ct)
    {
        var (status, body, _) = await SendAsync(HttpMethod.Get, pathAndQuery, null, ct).ConfigureAwait(false);
        if (status != HttpStatusCode.OK)
        {
            throw Map(status, body);
        }

        try
        {
            return JsonDocument.Parse(body);
        }
        catch (JsonException ex)
        {
            throw new PolarionException("Polarion REST API not available on this server (answer is not JSON)", status, ex);
        }
    }

    /// <summary>GET returning status and body without mapping errors (detection, probe).</summary>
    public async Task<RawResponse> GetRawAsync(string pathAndQuery, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var (status, body, headers) = await SendAsync(HttpMethod.Get, pathAndQuery, null, ct).ConfigureAwait(false);
        return new RawResponse(status, body, headers, sw.Elapsed);
    }

    /// <summary>
    /// A request that changes data (PATCH, POST, DELETE) with a JSON:API body. Internal on purpose: only
    /// <see cref="PolarionWriter"/> calls it, so the read tools and the detection cannot (spec polarion-adapter,
    /// "Read-only by construction"). A write is retried only after 429, which Polarion did not process.
    /// </summary>
    internal async Task<RawResponse> SendWriteAsync(HttpMethod method, string pathAndQuery, string? jsonBody, CancellationToken ct)
    {
        if (method == HttpMethod.Get)
        {
            throw new ArgumentException("Use GetRawAsync for GET", nameof(method));
        }

        var sw = Stopwatch.StartNew();
        var (status, body, headers) = await SendAsync(method, pathAndQuery, jsonBody, ct).ConfigureAwait(false);
        return new RawResponse(status, body, headers, sw.Elapsed);
    }

    /// <summary>One page of a list. <paramref name="pageSize"/> is capped at the detected limit.</summary>
    public async Task<PolarionPage> GetPageAsync(string path, int pageNumber, int pageSize, CancellationToken ct, string? extraQuery = null)
    {
        var size = Math.Clamp(pageSize, 1, PageSizeLimit);
        var sep = path.Contains('?') ? '&' : '?';
        var url = $"{path}{sep}page%5Bsize%5D={size}&page%5Bnumber%5D={pageNumber}" + (extraQuery is null ? "" : "&" + extraQuery);
        using var doc = await GetAsync(url, ct).ConfigureAwait(false);
        var items = new List<JsonElement>();
        if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            items.AddRange(data.EnumerateArray().Select(e => e.Clone()));
        }

        int? total = null;
        if (doc.RootElement.TryGetProperty("meta", out var meta) && meta.TryGetProperty("totalCount", out var tc) && tc.TryGetInt32(out var t))
        {
            total = t;
        }

        return new PolarionPage(items, total);
    }

    /// <summary>Reads up to <paramref name="max"/> items page by page (never more than the limit per page).</summary>
    public async Task<PolarionPage> GetAllAsync(string path, int max, CancellationToken ct, string? extraQuery = null)
    {
        var items = new List<JsonElement>();
        int? total = null;
        for (var page = 1; items.Count < max; page++)
        {
            var size = Math.Min(PageSizeLimit, max - items.Count);
            var p = await GetPageAsync(path, page, size, ct, extraQuery).ConfigureAwait(false);
            total ??= p.TotalCount;
            items.AddRange(p.Items);
            if (p.Items.Count < size || (total is { } tt && items.Count >= tt))
            {
                break;
            }
        }

        return new PolarionPage(items, total ?? items.Count);
    }

    private async Task<(HttpStatusCode Status, string Body, HttpResponseHeaders? Headers)> SendAsync(HttpMethod method, string pathAndQuery, string? jsonBody, CancellationToken ct)
    {
        if (!pathAndQuery.StartsWith('/'))
        {
            throw new ArgumentException("Path must start with /", nameof(pathAndQuery));
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                var (status, body, headers, retryAfter) = await SendOnceAsync(method, new Uri(RestBase + pathAndQuery), jsonBody, ct).ConfigureAwait(false);
                var retry = status == HttpStatusCode.TooManyRequests || (status == HttpStatusCode.ServiceUnavailable && method == HttpMethod.Get);
                if (attempt == 1 && retry)
                {
                    var wait = retryAfter ?? DefaultRetryWait;
                    await _delay(wait > MaxRetryWait ? MaxRetryWait : wait, ct).ConfigureAwait(false);
                    continue;
                }

                return (status, body, headers);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<(HttpStatusCode, string, HttpResponseHeaders?, TimeSpan?)> SendOnceAsync(HttpMethod method, Uri uri, string? jsonBody, CancellationToken ct)
    {
        // Follow at most 3 redirects ourselves: only to HTTPS (spec "Redirect to HTTP refused").
        for (var hop = 0; ; hop++)
        {
            using var request = new HttpRequestMessage(method, uri);
            if (jsonBody is not null)
            {
                request.Content = new StringContent(jsonBody, System.Text.Encoding.UTF8, "application/json");
            }

            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            _observer?.Observe(request.Method, uri);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(CallTimeout);
            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new PolarionException("Polarion did not answer within 30 s");
            }
            catch (HttpRequestException ex)
            {
                throw new PolarionException("Server unreachable", null, new HttpRequestException(SecretScrubber.Scrub(ex.Message, _token)));
            }

            using (response)
            {
                var status = response.StatusCode;
                if ((int)status is >= 300 and < 400 && response.Headers.Location is { } location)
                {
                    if (method != HttpMethod.Get)
                    {
                        // A redirected change may arrive as a GET or twice: never follow it.
                        throw new PolarionException("Polarion redirected a change – not followed; check the server address", status);
                    }

                    var next = location.IsAbsoluteUri ? location : new Uri(uri, location);
                    if (next.Scheme != Uri.UriSchemeHttps)
                    {
                        throw new PolarionException("Redirect to HTTP refused", status);
                    }

                    if (hop >= 3)
                    {
                        throw new PolarionException("Too many redirects", status);
                    }

                    uri = next;
                    continue;
                }

                var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                TimeSpan? retryAfter = response.Headers.RetryAfter?.Delta
                    ?? (response.Headers.RetryAfter?.Date is { } d ? d - DateTimeOffset.UtcNow : null);
                return (status, body, response.Headers, retryAfter);
            }
        }
    }

    /// <summary>Maps an HTTP error to the short English text of the spec ("Error mapping").</summary>
    public PolarionException Map(HttpStatusCode status, string body)
    {
        var shortText = status switch
        {
            HttpStatusCode.Unauthorized => "401 Token expired or invalid",
            HttpStatusCode.Forbidden => "403 No access",
            HttpStatusCode.NotFound => "404 Not found",
            HttpStatusCode.TooManyRequests => "429 Polarion is busy – try again later",
            HttpStatusCode.ServiceUnavailable => "503 Polarion unavailable – try again later",
            _ => $"{(int)status} Polarion error",
        };
        var text = shortText;
        if (status is not (HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            && ErrorDetail(body) is { Length: > 0 } detail)
        {
            text += ": " + SecretScrubber.Scrub(detail, _token);
        }

        return new PolarionException(text, status, shortText: shortText);
    }

    private static string? ErrorDetail(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array)
            {
                var first = errors.EnumerateArray().FirstOrDefault();
                if (first.ValueKind == JsonValueKind.Object && first.TryGetProperty("detail", out var detail))
                {
                    var s = detail.GetString() ?? "";
                    return s.Length > 300 ? s[..300] + "…" : s;
                }
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }
}

public sealed record RawResponse(HttpStatusCode Status, string Body, HttpResponseHeaders? Headers, TimeSpan Elapsed);

/// <summary>Creates clients; one HttpClient per connection (design: "HttpClient pro Verbindung").</summary>
public interface IPolarionClientFactory
{
    PolarionClient Create(Connection connection, string token);
}

public sealed class PolarionClientFactory(IRequestObserver? observer = null, Func<HttpMessageHandler>? handlerFactory = null)
    : IPolarionClientFactory
{
    private readonly ConcurrentDictionary<string, HttpClient> _clients = new();

    public PolarionClient Create(Connection connection, string token)
    {
        var http = _clients.GetOrAdd(connection.Id, _ => new HttpClient(handlerFactory?.Invoke() ?? DefaultHandler())
        {
            Timeout = Timeout.InfiniteTimeSpan, // per call via CancellationToken (30 s)
        });
        return new PolarionClient(connection, token, http, observer);
    }

    /// <summary>
    /// Default handler: certificates are validated by the OS (Windows certificate store incl. company CAs);
    /// redirects are followed by <see cref="PolarionClient"/> itself so that HTTP targets can be refused.
    /// </summary>
    public static HttpMessageHandler DefaultHandler() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    };
}

using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace PolarionSimulator;

/// <summary>Instance variants, fixed per start (design Decision 6).</summary>
public sealed record SimVariants
{
    /// <summary>"2512" (default) or "2410"; 2410 answers 404 to getFieldsMetadata.</summary>
    public string Version { get; init; } = "2512";

    /// <summary>Off: a query naming more than one ID answers 400.</summary>
    public bool BulkRead { get; init; } = true;

    /// <summary>Off: the document endpoints answer 404.</summary>
    public bool DocumentList { get; init; } = true;

    /// <summary>On: every token answers 401.</summary>
    public bool ExpiredToken { get; init; }

    public static SimVariants Parse(IEnumerable<string> assignments)
    {
        var v = new SimVariants();
        foreach (var a in assignments)
        {
            var eq = a.IndexOf('=', StringComparison.Ordinal);
            var (name, value) = eq > 0 ? (a[..eq].Trim(), a[(eq + 1)..].Trim()) : (a.Trim(), "on");
            v = name switch
            {
                "version" when value is "2410" or "2512" => v with { Version = value },
                "bulkRead" => v with { BulkRead = OnOff(name, value) },
                "documentList" => v with { DocumentList = OnOff(name, value) },
                "expiredToken" => v with { ExpiredToken = OnOff(name, value) },
                _ => throw new ArgumentException($"Unknown variant '{a}'. Variants: version=2410|2512, bulkRead=on|off, documentList=on|off, expiredToken=on|off"),
            };
        }

        return v;
    }

    private static bool OnOff(string name, string value) => value switch
    {
        "on" or "true" => true,
        "off" or "false" => false,
        _ => throw new ArgumentException($"Variant {name} takes on or off"),
    };
}

public sealed class SimulatorOptions
{
    /// <summary>0 picks a free port.</summary>
    public int Port { get; set; }

    public int Seed { get; set; } = 4711;

    /// <summary>Key for /_sim; null picks a random one.</summary>
    public string? ControlKey { get; set; }

    public SimVariants Variants { get; set; } = new();

    /// <summary>Server-side page size cap.</summary>
    public int PageSizeLimit { get; set; } = 1000;

    /// <summary>Null: the ASP.NET Core development certificate, or a temporary one if there is none.</summary>
    public X509Certificate2? Certificate { get; set; }
}

/// <summary>Fixed simulator tokens. They are not secrets, but tests treat them as such (design Decision 6).</summary>
public static class SimTokens
{
    public const string Read = "sim-token-read";
    public const string Restricted = "sim-token-restricted";

    /// <summary>Reads like <see cref="Read"/> and may also change data (phase 2).</summary>
    public const string Write = "sim-token-write";
}

public sealed record SimRequest(string Method, string Path, string Query);

/// <summary>A fault set through /_sim/faults (spec "Faults on demand").</summary>
public sealed record SimFault
{
    public string PathPattern { get; init; } = "*";

    public int Count { get; init; } = 1;

    public int? Status { get; init; }

    public int? RetryAfter { get; init; }

    public int? DelayMs { get; init; }

    public bool Drop { get; init; }
}

/// <summary>The simulator: Kestrel on 127.0.0.1 over HTTPS, the REST API below /polarion/rest/v1 and /_sim.</summary>
public sealed class SimulatorHost : IAsyncDisposable
{
    public const string BasePath = "/polarion";
    public const string RestPath = BasePath + "/rest/v1";
    public const string ControlHeader = "X-Sim-Control-Key";

    private readonly WebApplication _app;
    private readonly List<(SimFault Fault, int Left)> _faults = [];
    private readonly ConcurrentQueue<SimRequest> _requests = new();

    private SimulatorHost(WebApplication app, SimulatorOptions options, string controlKey, X509Certificate2 certificate)
    {
        _app = app;
        Options = options;
        ControlKey = controlKey;
        Certificate = certificate;
        Data = new SimData(options.Seed);
        Api = new SimApi(this);
    }

    public SimulatorOptions Options { get; }

    public SimVariants Variants => Options.Variants;

    public string ControlKey { get; }

    public X509Certificate2 Certificate { get; }

    public SimData Data { get; }

    internal SimApi Api { get; }

    /// <summary>"https://127.0.0.1:port/polarion".</summary>
    public string BaseUrl { get; private set; } = "";

    public string ControlUrl => BaseUrl[..^BasePath.Length] + "/_sim";

    public IReadOnlyList<SimRequest> Requests => [.. _requests];

    public static async Task<SimulatorHost> StartAsync(SimulatorOptions? options = null, CancellationToken ct = default)
    {
        options ??= new SimulatorOptions();
        var certificate = options.Certificate ?? DevelopmentCertificate() ?? TemporaryCertificate();
        var controlKey = options.ControlKey ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ApplicationName = typeof(SimulatorHost).Assembly.GetName().Name });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Listen(IPAddress.Loopback, options.Port, listen => listen.UseHttps(certificate));
        });

        var app = builder.Build();
        var host = new SimulatorHost(app, options, controlKey, certificate);
        app.Run(host.HandleAsync);
        await app.StartAsync(ct).ConfigureAwait(false);

        var address = app.Services.GetService(typeof(IServer)) is IServer server
            ? server.Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault()
            : null;
        var port = address is null ? options.Port : new Uri(address).Port;
        host.BaseUrl = $"https://127.0.0.1:{port}{BasePath}";
        return host;
    }

    public void SetFault(SimFault fault)
    {
        lock (_faults)
        {
            _faults.Add((fault, fault.Count));
        }
    }

    public void ClearFaults()
    {
        lock (_faults)
        {
            _faults.Clear();
        }
    }

    public void ClearRequests() => _requests.Clear();

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync().ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
    }

    private SimFault? TakeFault(string path)
    {
        lock (_faults)
        {
            for (var i = 0; i < _faults.Count; i++)
            {
                var (fault, left) = _faults[i];
                if (left > 0 && Glob(fault.PathPattern, path))
                {
                    _faults[i] = (fault, left - 1);
                    return fault;
                }
            }
        }

        return null;
    }

    internal static bool Glob(string pattern, string text)
    {
        var regex = "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*", StringComparison.Ordinal) + "$";
        return System.Text.RegularExpressions.Regex.IsMatch(text, regex);
    }

    private async Task HandleAsync(HttpContext ctx)
    {
        var path = ctx.Request.Path.Value ?? "/";
        if (path.StartsWith("/_sim", StringComparison.Ordinal))
        {
            await SimControl.HandleAsync(this, ctx).ConfigureAwait(false);
            return;
        }

        var rest = path.StartsWith(RestPath, StringComparison.Ordinal) ? path[RestPath.Length..] : null;
        var query = Uri.UnescapeDataString(ctx.Request.QueryString.Value?.TrimStart('?') ?? "");
        _requests.Enqueue(new SimRequest(ctx.Request.Method, rest ?? path, query));

        if (rest is not null && TakeFault(rest.Length == 0 ? "/" : rest) is { } fault)
        {
            if (fault.DelayMs is { } delay)
            {
                try
                {
                    await Task.Delay(delay, ctx.RequestAborted).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }

            if (fault.Drop)
            {
                ctx.Abort();
                return;
            }

            if (fault.Status is { } status)
            {
                if (fault.RetryAfter is { } wait)
                {
                    ctx.Response.Headers.RetryAfter = wait.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                await SimApi.WriteError(ctx, status, "Simulated fault").ConfigureAwait(false);
                return;
            }
        }

        await Api.HandleAsync(ctx, rest).ConfigureAwait(false);
    }

    /// <summary>The ASP.NET Core development certificate of the current user, if there is a valid one.</summary>
    private static X509Certificate2? DevelopmentCertificate()
    {
        const string DevCertOid = "1.3.6.1.4.1.311.84.1.1";
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        try
        {
            store.Open(OpenFlags.ReadOnly);
        }
        catch (CryptographicException)
        {
            return null;
        }

        var now = DateTime.Now;
        return store.Certificates
            .Where(c => c.Extensions.Any(e => e.Oid?.Value == DevCertOid) && c.HasPrivateKey && c.NotBefore <= now && c.NotAfter > now)
            .OrderByDescending(c => c.NotAfter)
            .FirstOrDefault();
    }

    /// <summary>A self-signed certificate for 127.0.0.1, used when no development certificate exists.</summary>
    private static X509Certificate2 TemporaryCertificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Polarion simulator", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(IPAddress.Loopback);
        san.AddDnsName("localhost");
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
        return X509CertificateLoader.LoadPkcs12(cert.Export(X509ContentType.Pkcs12), null);
    }
}

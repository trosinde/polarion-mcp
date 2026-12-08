using System.Globalization;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Server;

/// <summary>
/// <c>polarion-mcp connection add|set-token|remove|list|test</c> (spec connections, "Connection command").
/// The token is read from stdin only, never from the command line.
/// </summary>
internal sealed class ConnectionCommand(ConnectionStore store, IPolarionClientFactory clients, Func<string?> readToken, TextWriter output, TextWriter error, TimeProvider? time = null)
{
    public const string Usage = """
        Usage:  polarion-mcp connection add <short name> --url <https url> [--expires <yyyy-mm-dd>]
                polarion-mcp connection set-token <short name> [--expires <yyyy-mm-dd>]
                polarion-mcp connection remove <short name>
                polarion-mcp connection list
                polarion-mcp connection test <short name>

        The token is read from stdin (typed without echo, or piped). Never pass it as an argument.
        """;

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (args.Any(a => a.StartsWith("--token", StringComparison.OrdinalIgnoreCase) || a.StartsWith("--pat", StringComparison.OrdinalIgnoreCase)))
        {
            error.WriteLine("Do not pass the token as an argument – it is read from stdin");
            return 2;
        }

        var verb = args.ElementAtOrDefault(0);
        var name = args.ElementAtOrDefault(1);
        try
        {
            return verb switch
            {
                "add" when name is not null && Option(args, "--url") is { } url => await AddAsync(name, url, Expires(args), ct),
                "set-token" when name is not null => await SetTokenAsync(name, Expires(args), ct),
                "remove" when name is not null => Remove(name),
                "list" => List(),
                "test" when name is not null => await TestAsync(name, ct),
                _ => UsageError(),
            };
        }
        catch (ConfigurationException ex)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    private async Task<int> AddAsync(string shortName, string url, DateOnly? expires, CancellationToken ct)
    {
        var candidate = new Connection
        {
            ShortName = ConnectionRules.NormalizeShortName(shortName),
            Url = ConnectionRules.NormalizeUrl(url),
            TokenExpires = expires,
        };
        if (store.Find(candidate.ShortName) is not null)
        {
            throw new ConfigurationException($"Short name “{candidate.ShortName}” is already in use");
        }

        var token = ReadTokenOrFail();
        if (token is null)
        {
            return 1;
        }

        output.WriteLine($"Testing {candidate.ShortName} …");
        var outcome = await new CapabilityDetector(_time).DetectAsync(clients.Create(candidate, token), ct);
        if (outcome.Unauthorized || !outcome.Result.RestAvailable)
        {
            error.WriteLine(outcome.Result.Error ?? "Connection test failed");
            error.WriteLine("Nothing saved.");
            return 1;
        }

        store.Add(candidate.ShortName, candidate.Url, token, expires, c => CapabilityDetector.Apply(c, outcome));
        await DetectTypesAsync(candidate.ShortName, ct);
        Report(store.Find(candidate.ShortName)!);
        output.WriteLine($"Saved {candidate.ShortName}.");
        return 0;
    }

    private async Task<int> SetTokenAsync(string shortName, DateOnly? expires, CancellationToken ct)
    {
        var connection = store.Find(shortName) ?? throw new ConfigurationException($"Unknown connection “{shortName}”");
        var token = ReadTokenOrFail();
        if (token is null)
        {
            return 1;
        }

        var outcome = await new CapabilityDetector(_time).DetectAsync(clients.Create(connection, token), ct);
        if (outcome.Unauthorized)
        {
            error.WriteLine(outcome.Result.Error);
            error.WriteLine("Token not replaced.");
            return 1;
        }

        store.SetToken(connection.ShortName, token, expires);
        store.Update(doc => CapabilityDetector.Apply(ConnectionStore.Require(doc, connection.ShortName), outcome));
        await DetectTypesAsync(connection.ShortName, ct);
        Report(store.Find(connection.ShortName)!);
        output.WriteLine($"Token of {connection.ShortName} replaced.");
        return 0;
    }

    private int Remove(string shortName)
    {
        store.Remove(shortName);
        output.WriteLine($"Removed {shortName.ToUpperInvariant()}.");
        return 0;
    }

    private int List()
    {
        var today = DateOnly.FromDateTime(_time.GetLocalNow().DateTime);
        if (store.Connections.Count == 0)
        {
            output.WriteLine("No connection set up.");
            return 0;
        }

        foreach (var c in store.Connections)
        {
            var visible = c.Projects.Count(p => p.IsOffered);
            output.WriteLine($"{c.ShortName,-16} {c.Url}  token: {ExpiryStatus.For(c, today).Text}  projects: {visible}  interface: {c.Detection?.Interface ?? "not detected"}");
        }

        return 0;
    }

    private async Task<int> TestAsync(string shortName, CancellationToken ct)
    {
        var connection = store.Find(shortName) ?? throw new ConfigurationException($"Unknown connection “{shortName}”");
        string token;
        try
        {
            token = store.ReadToken(connection);
        }
        catch (SecretUnreadableException)
        {
            error.WriteLine(SecretUnreadableException.ShortText);
            return 1;
        }

        var outcome = await new CapabilityDetector(_time).DetectAsync(clients.Create(connection, token), ct);
        store.Update(doc => CapabilityDetector.Apply(ConnectionStore.Require(doc, connection.ShortName), outcome));
        await DetectTypesAsync(connection.ShortName, ct);
        Report(store.Find(connection.ShortName)!);
        return outcome.Result.Error is null ? 0 : 1;
    }

    /// <summary>Full type and link role pass in the foreground (spec requirement-types, design D2).</summary>
    private async Task DetectTypesAsync(string shortName, CancellationToken ct)
    {
        var offered = store.Find(shortName)?.Projects.Count(p => p.IsOffered) ?? 0;
        if (offered > 0)
        {
            output.WriteLine($"Reading work item types of {offered} project{(offered == 1 ? "" : "s")} …");
            await new TypeDetector(store, clients, _time).RefreshAsync(shortName, full: true, ct);
        }
    }

    private void Report(Connection c)
    {
        var d = c.Detection;
        var today = DateOnly.FromDateTime(_time.GetLocalNow().DateTime);
        output.WriteLine($"Server            {(d?.Error is { } e ? e : $"reachable · {d?.DurationSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s")}");
        output.WriteLine($"Interface         {d?.Interface ?? "–"}");
        output.WriteLine($"Polarion version  {d?.Version ?? "unknown"}");
        output.WriteLine($"Page size (max.)  {d?.PageSizeLimit} per call");
        output.WriteLine($"Token             {ExpiryStatus.For(c, today).Text}");
        if (d is not null)
        {
            foreach (var f in Enum.GetValues<Feature>())
            {
                output.WriteLine($"  {f.Display(),-30} {(d[f] switch { FeatureState.Yes => "yes", FeatureState.No => f == Feature.History ? "not in REST API · postponed" : "no", _ => "?" })}");
            }
        }

        output.WriteLine($"Projects readable {c.Projects.Count(p => p.Read == Right.Yes)}");
        var offered = c.Projects.Where(p => p.IsOffered).ToList();
        var mapped = offered.Count(p => p.RequirementTypes is { Count: > 0 });
        output.WriteLine($"Requirement types set for {mapped} of {offered.Count} projects");
        if (mapped < offered.Count)
        {
            output.WriteLine($"  Without: {string.Join(", ", offered.Where(p => p.RequirementTypes is not { Count: > 0 }).Select(p => p.Id).Take(10))}{(offered.Count - mapped > 10 ? ", …" : "")} – set them with: polarion-mcp project types {c.ShortName}/<project> --set <types>");
        }
    }

    private string? ReadTokenOrFail()
    {
        var token = readToken()?.Trim();
        if (string.IsNullOrEmpty(token))
        {
            error.WriteLine("No token given on stdin.");
            return null;
        }

        return token;
    }

    private int UsageError()
    {
        error.WriteLine(Usage);
        return 2;
    }

    private static string? Option(string[] args, string name)
    {
        var i = Array.FindIndex(args, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static DateOnly? Expires(string[] args)
    {
        if (Option(args, "--expires") is not { } s)
        {
            return null;
        }

        return DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : throw new ConfigurationException($"Expiry date “{s}” is not in the form yyyy-mm-dd");
    }

    /// <summary>Reads the token from stdin; without echo when stdin is a console.</summary>
    public static string? ReadTokenFromConsole()
    {
        if (Console.IsInputRedirected)
        {
            return Console.In.ReadLine();
        }

        Console.Error.Write("Token (input hidden): ");
        var sb = new System.Text.StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                break;
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (sb.Length > 0)
                {
                    sb.Length--;
                }

                continue;
            }

            if (!char.IsControl(key.KeyChar))
            {
                sb.Append(key.KeyChar);
            }
        }

        Console.Error.WriteLine();
        return sb.ToString();
    }
}

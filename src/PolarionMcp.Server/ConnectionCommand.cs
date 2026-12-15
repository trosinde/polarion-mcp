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
        Usage:  polarion-mcp connection add <short name> --url <https url> [--project <ID>]... [--expires <yyyy-mm-dd>]
                polarion-mcp connection add-project <short name> <project ID>
                polarion-mcp connection remove-project <short name> <project ID>
                polarion-mcp connection set-token <short name> [--expires <yyyy-mm-dd>]
                polarion-mcp connection remove <short name>
                polarion-mcp connection list
                polarion-mcp connection test <short name>

        The token is read from stdin (typed without echo, or piped). Never pass it as an argument.
        Any Polarion URL works (server root, …/polarion, a project page). When the token may not list
        all projects, name them with --project, paste a project URL, or use add-project.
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
                "add" when name is not null && Option(args, "--url") is { } url => await AddAsync(name, url, Options(args, "--project"), Expires(args), ct),
                "add-project" when name is not null && args.ElementAtOrDefault(2) is { } project => await AddProjectAsync(name, project, ct),
                "remove-project" when name is not null && args.ElementAtOrDefault(2) is { } removed => RemoveProject(name, removed),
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

    private ConnectionService Service => new(store, clients, _time);

    private async Task<int> AddAsync(string shortName, string url, IReadOnlyList<string> projects, DateOnly? expires, CancellationToken ct)
    {
        var name = ConnectionRules.NormalizeShortName(shortName);
        ConnectionRules.NormalizeUrl(url);
        if (store.Find(name) is not null)
        {
            throw new ConfigurationException($"Short name “{name}” is already in use");
        }

        var token = ReadTokenOrFail();
        if (token is null)
        {
            return 1;
        }

        output.WriteLine($"Testing {name} …");
        var result = await Service.AddAsync(name, url, token, expires, ct, projects);
        if (!Print(result))
        {
            return 1;
        }

        output.WriteLine($"Saved {name}.");
        return 0;
    }

    private async Task<int> AddProjectAsync(string shortName, string projectId, CancellationToken ct)
    {
        var result = await Service.AddProjectAsync(shortName, projectId, ct);
        if (!Print(result))
        {
            return 1;
        }

        output.WriteLine($"Project {ConnectionRules.ProjectFromUrl(projectId) ?? projectId.Trim()} added to {result.Connection!.ShortName}.");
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

        var result = await Service.SetTokenAsync(connection.ShortName, token, expires, ct);
        if (!Print(result))
        {
            return 1;
        }

        output.WriteLine($"Token of {connection.ShortName} replaced.");
        return 0;
    }

    private int RemoveProject(string shortName, string project)
    {
        Service.RemoveProject(shortName, project);
        var id = ConnectionRules.ProjectFromUrl(project) ?? project.Trim();
        output.WriteLine($"Project {id} removed from {store.Find(shortName)!.ShortName}.");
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
        var result = await Service.TestAsync(shortName, ct);
        if (result.Errors.Count > 0)
        {
            foreach (var e in result.Errors)
            {
                error.WriteLine(e);
            }

            return 1;
        }

        Print(result);
        return result.Ok ? 0 : 1;
    }

    /// <summary>Errors to stderr and false; otherwise warnings to stderr, the report to stdout and true.</summary>
    private bool Print(ConnectionResult result)
    {
        if (result.Errors.Count > 0)
        {
            foreach (var e in result.Errors)
            {
                error.WriteLine(e);
            }

            return false;
        }

        foreach (var w in result.Warnings)
        {
            error.WriteLine(w);
        }

        var today = DateOnly.FromDateTime(_time.GetLocalNow().DateTime);
        foreach (var line in ConnectionService.ReportLines(result.Connection!, today))
        {
            output.WriteLine(line);
        }

        return true;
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

    private static List<string> Options(string[] args, string name) =>
        [.. args.Select((a, i) => (a, i))
            .Where(x => string.Equals(x.a, name, StringComparison.OrdinalIgnoreCase) && x.i + 1 < args.Length)
            .Select(x => args[x.i + 1])];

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

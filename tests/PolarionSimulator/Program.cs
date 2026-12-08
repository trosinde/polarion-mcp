using System.Globalization;
using PolarionSimulator;

// Standalone start (spec "Standalone start"):
// dotnet run --project tests/PolarionSimulator -- [--port <n>] [--seed <n>] [--variant <name>=<value>] [--control-key <key>]
var options = new SimulatorOptions();
var variants = new List<string>();
try
{
    for (var i = 0; i < args.Length; i++)
    {
        string Value() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
        switch (args[i])
        {
            case "--port":
                options.Port = int.Parse(Value(), CultureInfo.InvariantCulture);
                break;
            case "--seed":
                options.Seed = int.Parse(Value(), CultureInfo.InvariantCulture);
                break;
            case "--variant":
                variants.Add(Value());
                break;
            case "--control-key":
                options.ControlKey = Value();
                break;
            default:
                throw new ArgumentException($"Unknown argument '{args[i]}'");
        }
    }

    options.Variants = SimVariants.Parse(variants);
}
catch (Exception ex) when (ex is ArgumentException or FormatException)
{
    Console.Error.WriteLine(ex.Message);
    Console.Error.WriteLine("Usage: PolarionSimulator [--port <n>] [--seed <n>] [--variant <name>=<value>]... [--control-key <key>]");
    return 2;
}

await using var host = await SimulatorHost.StartAsync(options);
Console.WriteLine($"Polarion simulator listening on {host.BaseUrl}");
Console.WriteLine($"Tokens: {SimTokens.Read} (all projects), {SimTokens.Restricted} (not {SimData.Hidden})");
Console.WriteLine($"Control key: {host.ControlKey}");
Console.WriteLine("Press Ctrl+C to stop.");

var stop = new TaskCompletionSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.TrySetResult();
};
await stop.Task;
return 0;

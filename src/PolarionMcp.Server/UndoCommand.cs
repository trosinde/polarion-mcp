using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Polarion;
using PolarionMcp.Core.Tools;

namespace PolarionMcp.Server;

/// <summary>
/// <c>polarion-mcp undo &lt;job ID&gt; [--yes]</c> (spec write-fields, "Undo"): shows what changes back and asks
/// before it writes; the same as "Undo" in the Manager's log.
/// </summary>
internal sealed class UndoCommand(UndoService undo, Func<string?> readLine, TextWriter output, TextWriter error)
{
    public const string Usage = "Usage:  polarion-mcp undo <job ID> [--yes]";

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        var jobId = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal));
        var yes = args.Contains("--yes", StringComparer.OrdinalIgnoreCase);
        if (jobId is null || args.Length > 2)
        {
            error.WriteLine(Usage);
            return 2;
        }

        try
        {
            var plan = await undo.PlanAsync(jobId, ct).ConfigureAwait(false);
            output.WriteLine($"Job {plan.Entry.JobId}: {plan.Entry.Tool} by {plan.Entry.Client} in {plan.Entry.Connection}/{plan.Entry.Project}, {plan.Entry.Time.ToLocalTime():yyyy-MM-dd HH:mm}");
            foreach (var line in plan.Lines)
            {
                output.WriteLine(line.Now is null && line.Back is null
                    ? $"  {line.Id} · {line.What}"
                    : $"  {line.Id} · {line.What}: {line.Now ?? "(empty)"} → {line.Back ?? "(empty)"}");
            }

            foreach (var (id, reason) in plan.Skipped)
            {
                output.WriteLine($"  {id} · left alone: {reason}");
            }

            if (!plan.HasWork)
            {
                output.WriteLine("Nothing to undo.");
                return 1;
            }

            if (!yes)
            {
                output.Write("Undo these changes? [y/N] ");
                if (!string.Equals(readLine()?.Trim(), "y", StringComparison.OrdinalIgnoreCase))
                {
                    output.WriteLine("Cancelled.");
                    return 1;
                }
            }

            var result = await undo.ExecuteAsync(plan, "polarion-mcp undo", ct).ConfigureAwait(false);
            output.WriteLine($"{result.Undone} undone, {result.Failed.Count} failed, {result.Skipped.Count} left alone.");
            foreach (var (id, message) in result.Failed)
            {
                output.WriteLine($"  {id} · {message}");
            }

            return result.Failed.Count == 0 ? 0 : 1;
        }
        catch (Exception ex) when (ex is ConfigurationException or PolarionException or SecretUnreadableException)
        {
            error.WriteLine(ex is SecretUnreadableException ? SecretUnreadableException.ShortText : ex.Message);
            return 1;
        }
    }
}

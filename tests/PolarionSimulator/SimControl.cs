using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;

namespace PolarionSimulator;

/// <summary>
/// The control endpoint below /_sim (spec "Control endpoint"): faults and the request log. Every call
/// needs the control key in <see cref="SimulatorHost.ControlHeader"/>.
/// </summary>
internal static class SimControl
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task HandleAsync(SimulatorHost host, HttpContext ctx)
    {
        if (ctx.Request.Headers[SimulatorHost.ControlHeader] != host.ControlKey)
        {
            await SimApi.WriteError(ctx, 403, "Missing or wrong control key").ConfigureAwait(false);
            return;
        }

        var path = ctx.Request.Path.Value;
        var method = ctx.Request.Method;
        switch (path, method)
        {
            case ("/_sim/faults", "POST"):
                var fault = await JsonSerializer.DeserializeAsync<SimFault>(ctx.Request.Body, Json, ctx.RequestAborted).ConfigureAwait(false);
                if (fault is null || fault.Count < 1 || (fault.Status is null && fault.DelayMs is null && !fault.Drop))
                {
                    await SimApi.WriteError(ctx, 400, "A fault needs count >= 1 and a status, a delay or drop").ConfigureAwait(false);
                    return;
                }

                host.SetFault(fault);
                ctx.Response.StatusCode = 204;
                return;
            case ("/_sim/faults", "DELETE"):
                host.ClearFaults();
                ctx.Response.StatusCode = 204;
                return;
            case ("/_sim/requests", "GET"):
                var list = new JsonArray(host.Requests.Select(r => (JsonNode)new JsonObject { ["method"] = r.Method, ["path"] = r.Path, ["query"] = r.Query }).ToArray());
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync(list.ToJsonString(), ctx.RequestAborted).ConfigureAwait(false);
                return;
            case ("/_sim/requests", "DELETE"):
                host.ClearRequests();
                ctx.Response.StatusCode = 204;
                return;
            default:
                await SimApi.WriteError(ctx, 404, "Unknown control path").ConfigureAwait(false);
                return;
        }
    }
}

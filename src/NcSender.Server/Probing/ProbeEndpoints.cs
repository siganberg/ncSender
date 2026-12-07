using System.Diagnostics.CodeAnalysis;
using NcSender.Core.Interfaces;
using NcSender.Core.Models;
using NcSender.Server.Infrastructure;

namespace NcSender.Server.Probing;

[UnconditionalSuppressMessage("AOT", "IL2026:RequiresUnreferencedCode", Justification = "Request Delegate Generator handles endpoint AOT compatibility")]
[UnconditionalSuppressMessage("AOT", "IL3050:RequiresDynamicCode", Justification = "Request Delegate Generator handles endpoint AOT compatibility")]
public static class ProbeEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/api/probe/start", async (ProbeStartRequest request, IProbeService svc) =>
        {
            try
            {
                var result = await svc.StartAsync(request.Options ?? request.ExtensionData, request.Commands);
                return Results.Ok(new ProbeStartResponse(true, result.MeasuredX, result.MeasuredY));
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new ApiError(ex.Message));
            }
        });

        // The Probe dialog: its wireless probe is awake while the dialog is
        // open (the probe test needs it), and rests when it closes.
        app.MapPost("/api/probe/hold", async (ProbeHoldRequest request, NcSender.Server.Accessories.ProbePower power) =>
            Results.Ok(new ProbeHoldResponse(await power.HoldForDialogAsync(request.ProbeType))));
        app.MapPost("/api/probe/release", (NcSender.Server.Accessories.ProbePower power) =>
        {
            power.ReleaseDialog();
            return Results.Ok();
        });

        app.MapPost("/api/probe/stop", (IProbeService svc) =>
        {
            svc.Stop();
            return Results.Ok(new ApiSuccess(true));
        });
    }
}

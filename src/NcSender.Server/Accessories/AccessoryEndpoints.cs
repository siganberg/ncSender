using NcSender.Core.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using NcSender.Core.Models;
using NcSender.Server.Infrastructure;

namespace NcSender.Server.Accessories;

/// <summary>
/// The Accessories view's API: one list covering every accessory, wired or
/// wireless, with firmware state — and one way to update any of them.
/// </summary>
[System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL2026:RequiresUnreferencedCode",
    Justification = "Request Delegate Generator handles endpoint AOT compatibility")]
[System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050:RequiresDynamicCode",
    Justification = "Request Delegate Generator handles endpoint AOT compatibility")]
public static class AccessoryEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        NcRapidChange.Map(app);

        // GET /api/accessories?check=true
        //
        // `check` is opt-in because it reaches out to GitHub for every product.
        // The view can poll cheaply for connection state and ask for the
        // release comparison only when it is actually showing it.
        app.MapGet("/api/accessories",
            async (AccessoryService svc, HttpRequest req, CancellationToken ct) =>
        {
            var check = req.Query["check"].ToString() is "1" or "true";
            return Results.Ok(await svc.ListAsync(check, ct));
        });

        // POST /api/accessories/{id}/update
        //
        // Pushes the latest published release to the device. The transport is
        // decided downstream: the same call updates a cabled device over USB
        // and a paired one over the radio.
        app.MapPost("/api/accessories/{id}/update",
            async (string id, AccessoryService svc, NcSender.Server.Dongle.DongleOtaService ota,
                   IPendantManager pendant, CancellationToken ct) =>
        {
            var def = AccessoryCatalog.ById(id);
            if (def is null) return Results.NotFound(new ApiError($"Unknown accessory '{id}'"));

            var list = await svc.ListAsync(checkUpdates: true, ct);
            var info = list.FirstOrDefault(a => a.Id == def.Id);
            if (info is null || !info.Connected)
                return Results.BadRequest(new ApiError($"{def.Name} is not connected"));
            if (string.IsNullOrEmpty(info.DownloadUrl))
                return Results.BadRequest(new ApiError(
                    info.UpdateCheckError ?? $"No firmware available for {def.Name}"));

            var target = AccessoryCatalog.IsDongle(def.Id)
                ? NcSender.Server.Dongle.DongleOtaService.SelfDeviceName
                : def.PeerName ?? def.Id;

            // The pendant comes in two boards. The asset was picked by model,
            // but a wrong image is expensive: it writes to 100% and only fails
            // at Update.end() on the device. So download first and refuse an
            // image built for the other chip before a byte goes over the air.
            if (def.Id == "pendant")
            {
                var expectedChip = info.AssetPrefix.Contains("pibot", StringComparison.OrdinalIgnoreCase) ? 0 : 9;
                byte[] image;
                try
                {
                    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
                    http.DefaultRequestHeaders.Add("User-Agent", "ncSender");
                    image = await http.GetByteArrayAsync(info.DownloadUrl, ct);
                }
                catch (Exception ex)
                {
                    return Results.BadRequest(new ApiError($"Download failed: {ex.Message}"));
                }
                var chip = NcSender.Server.Dongle.DongleOtaService.EspChipId(image);
                if (chip is not null && chip != expectedChip)
                    return Results.BadRequest(new ApiError(
                        $"That firmware is built for the {NcSender.Server.Dongle.DongleOtaService.EspChipName(chip.Value)}, " +
                        $"but this pendant is an {NcSender.Server.Dongle.DongleOtaService.EspChipName(expectedChip)}. Not flashed."));
                // TODO(2027-03): deprecate — see DongleOtaService.PendantNeedsLegacyUsbFlash.
                // A cabled pendant older than v1.0.31 does not speak the BEGIN
                // protocol on its USB port, and one older than v1.0.18 cannot take
                // a wireless update either. Its own wired flasher still works, so
                // that is the path for it — the way such a pendant gets onto a
                // firmware that supports everything else.
                var pstatus = pendant.GetStatus();
                var usbPendant = pstatus.UsbPendant;
                if (usbPendant is not null
                    && NcSender.Server.Dongle.DongleOtaService.PendantNeedsLegacyUsbFlash(usbPendant.Version))
                {
                    var legacyVersion = usbPendant.Version;
                    _ = Task.Run(async () =>
                    {
                        try { await ota.FlashPendantLegacyUsbAsync(image, info.DeviceId, pendant, legacyVersion); }
                        catch { /* already broadcast */ }
                    });
                    return Results.Ok(new ApiSuccess(true));
                }

                _ = Task.Run(async () =>
                {
                    try { await ota.FlashAsync(target, image, info.DeviceId, CancellationToken.None); }
                    catch { /* already broadcast */ }
                });
                return Results.Ok(new ApiSuccess(true));
            }

            // Fire and forget: progress and completion go out on plugin-ota:*,
            // which is the same stream the existing flashing UI already reads.
            _ = Task.Run(async () =>
            {
                try { await ota.FlashFromUrlAsync(target, info.DownloadUrl, info.DeviceId, CancellationToken.None); }
                catch { /* already broadcast */ }
            });
            return Results.Ok(new ApiSuccess(true));
        });

        // POST /api/accessories/{id}/activate   { installationId? }
        //
        // One activation path for every accessory. Omitting the Installation ID
        // asks the store to reactivate from the device fingerprint; that is the
        // normal case for hardware it has seen before, and it asks the user for
        // nothing. Only a device the store does not recognise comes back with
        // needsInstallationId, and only then does the view prompt.
        // Use or ignore a wireless probe on the receiver's wired output. For a
        // probe that lost its link while touched: ignoring it releases the
        // probe input so another probe can be used.
        app.MapPost("/api/accessories/{id}/probe-ignore",
            async (string id, AccessoryProbeIgnoreRequest req, AccessoryService svc) =>
        {
            var def = AccessoryCatalog.ById(id);
            if (def is null || !AccessoryService.CanIgnoreProbe(def.Id))
                return Results.NotFound(new ApiError($"Unknown wireless probe '{id}'"));
            try
            {
                await svc.SetProbeIgnoredAsync(def, req.Ignored);
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new ApiError(ex.Message));
            }
            return Results.Ok();
        });

        // 3D Wireless Probe contact type: normally open or normally closed.
        // Kept on the probe, not in ncSender.
        app.MapPost("/api/accessories/{id}/probe-contact",
            async (string id, AccessoryProbeContactRequest req, AccessoryService svc) =>
        {
            var def = AccessoryCatalog.ById(id);
            if (def is null || !AccessoryService.HasProbeContact(def.Id))
                return Results.NotFound(new ApiError($"Unknown 3D probe '{id}'"));
            try
            {
                await svc.SetProbeContactAsync(def, req.NormallyClosed);
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new ApiError(ex.Message));
            }
            return Results.Ok();
        });

        app.MapGet("/api/accessories/{id}/inputs", async (string id, AccessoryService svc) =>
        {
            if (AccessoryService.HostInvertedInputs(id))
            {
                var host = svc.ReadHostInputs(id);
                return host is null
                    ? Results.Json(new ApiError("The device is not connected"), NcSenderJsonContext.Default.ApiError, statusCode: 503)
                    : Results.Ok(host);
            }
            if (!string.Equals(id, AccessoryCatalog.WirelessReceiverId, StringComparison.OrdinalIgnoreCase))
                return Results.NotFound(new ApiError($"'{id}' has no wired inputs"));
            var state = await svc.ReadInputsAsync();
            return state is null
                ? Results.Json(new ApiError("The Wireless Receiver is not connected"), NcSenderJsonContext.Default.ApiError, statusCode: 503)
                : Results.Ok(state);
        });

        app.MapPost("/api/accessories/{id}/input-pullup",
            async (string id, AccessoryInputPullUpRequest req, AccessoryService svc) =>
        {
            if (!string.Equals(id, AccessoryCatalog.WirelessReceiverId, StringComparison.OrdinalIgnoreCase))
                return Results.NotFound(new ApiError($"'{id}' has no pull-up setting"));
            try
            {
                await svc.SetInputPullUpAsync(req.Input, req.PullUp);
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new ApiError(ex.Message));
            }
            return Results.Ok();
        });

        // Wireless Receiver radio power, kept on the receiver.
        app.MapPost("/api/accessories/{id}/radio-power",
            async (string id, AccessoryRadioPowerRequest req, AccessoryService svc) =>
        {
            if (!string.Equals(id, AccessoryCatalog.WirelessReceiverId, StringComparison.OrdinalIgnoreCase))
                return Results.NotFound(new ApiError($"'{id}' has no radio power setting"));
            try
            {
                return Results.Json(await svc.SetRadioPowerAsync(req.Dbm), NcSenderJsonContext.Default.AccessoryRadioPowerResult);
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new ApiError(ex.Message));
            }
        });

        app.MapPost("/api/accessories/{id}/input-invert",
            async (string id, AccessoryInputInvertRequest req, AccessoryService svc) =>
        {
            if (AccessoryService.HostInvertedInputs(id))
            {
                try
                {
                    await svc.SetHostInputInvertedAsync(id, req.Input, req.Inverted);
                }
                catch (InvalidOperationException ex)
                {
                    return Results.BadRequest(new ApiError(ex.Message));
                }
                return Results.Ok();
            }
            if (!string.Equals(id, AccessoryCatalog.WirelessReceiverId, StringComparison.OrdinalIgnoreCase))
                return Results.NotFound(new ApiError($"'{id}' has no wired inputs"));
            try
            {
                await svc.SetInputInvertedAsync(req.Input, req.Inverted);
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new ApiError(ex.Message));
            }
            return Results.Ok();
        });

        // Start pairing on an accessory that is on a USB cable.
        app.MapPost("/api/accessories/{id}/pair", async (string id, AccessoryService svc) =>
        {
            var def = AccessoryCatalog.ById(id);
            if (def is null) return Results.NotFound(new ApiError($"Unknown accessory '{id}'"));
            try
            {
                return Results.Ok(new AccessoryPairResponse(await svc.PairByCableAsync(def)));
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new ApiError(ex.Message));
            }
        });

        app.MapPost("/api/accessories/{id}/activate",
            async (string id, AccessoryActivateRequest? req, AccessoryService svc,
                   IHttpClientFactory httpFactory, CancellationToken ct) =>
        {
            var def = AccessoryCatalog.ById(id);
            if (def is null) return Results.NotFound(new ApiError($"Unknown accessory '{id}'"));
            if (def.LicenseProduct is null)
                return Results.BadRequest(new ApiError($"{def.Name} cannot be activated"));

            var list = await svc.ListAsync(checkUpdates: false, ct);
            var info = list.FirstOrDefault(a => a.Id == def.Id);
            if (info is null || !info.Connected)
                return Results.BadRequest(new ApiError($"{def.Name} is not connected"));
            if (string.IsNullOrEmpty(info.DeviceId))
                return Results.BadRequest(new ApiError(
                    $"{def.Name} did not report a device ID. Please reconnect it."));

            var http = httpFactory.CreateClient();
            var fetched = await LicenseClient.FetchAsync(
                req?.InstallationId, info.DeviceId, def.LicenseProduct, http, ct);
            if (!fetched.Ok)
            {
                if (fetched.NeedsInstallationId)
                    return Results.Ok(new AccessoryActivateResponse(false, true, fetched.Error));
                return Results.BadRequest(new ApiError(fetched.Error ?? "Activation failed"));
            }

            try
            {
                await svc.ImportLicenceAsync(def, fetched.Json, ct);
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new ApiError(ex.Message));
            }

            svc.InvalidateLicence(def.PeerName ?? def.Id);
            return Results.Ok(new AccessoryActivateResponse(true, false, null));
        });
    }
}

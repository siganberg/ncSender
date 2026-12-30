using System.Text.Json;
using Microsoft.Extensions.Logging;
using NcSender.Core.Interfaces;
using NcSender.Core.Models;

namespace NcSender.Server.Accessories;

/// <summary>
/// One place that answers "what accessories are attached, what firmware is on
/// them, and is there anything newer" — for every accessory, whether it is
/// reached over the cable or relayed through the radio.
///
/// This exists to replace per-device firmware update built into each device's
/// plugin. Those each re-implemented release lookup, version comparison and
/// asset naming, so a fix to any of it had to be made several times.
/// </summary>
public sealed class AccessoryService
{
    private readonly IDongleDeviceService _dongle;
    private readonly IPendantManager _pendant;
    private readonly ILogger<AccessoryService> _logger;

    // Release lookups are cached: the view polls, GitHub rate-limits
    // unauthenticated callers hard, and a published release does not change
    // minute to minute.
    private static readonly TimeSpan ReleaseCacheTtl = TimeSpan.FromMinutes(15);
    private readonly Dictionary<string, (DateTime At, ReleaseInfo Info)> _releaseCache = new();
    private readonly SemaphoreSlim _releaseLock = new(1, 1);

    private sealed record ReleaseInfo(string Version, string DownloadUrl, string? Error);

    // A device's firmware version changes only when it reboots or is updated,
    // so asking on every list call is wasted time — and time is the problem
    // here: a device that does not implement $VERSION never answers, and the
    // query costs its full timeout on every single call. Cached per device and
    // cleared when it disconnects, so a reconnect re-asks.

    // Licence state for relayed peers, cached on the same terms as the version
    // above and for the same reason: it changes only on activation, removal or
    // a reboot, and every uncached miss costs a full radio timeout.

    // Short on purpose. This is a local cable or a one-hop radio link; a device
    // that is going to answer answers in tens of milliseconds. Anything longer
    // is a device that will not answer at all, and the view should not stall
    // for it.
    private const int VersionQueryTimeoutMs = 700;

    // A licence import crosses the radio and then writes NVS on the device, so
    // it is nothing like the quick status queries above and needs a real budget.
    private const int LicenceImportTimeoutMs = 6000;

    private readonly INcSenderUsbCatalog _usbCatalog;
    private readonly NcSender.Server.Usb.UsbAccessoryLink _usbLink;
    private readonly NcSender.Server.Dongle.InputInvertStore _inputInvert;
    // Holds the 3D probe's cable (it carries the probe's own traffic too).
    private readonly NcSender.Server.Dongle.NcProbeRouter? _probeRouter;

    public AccessoryService(IDongleDeviceService dongle, IPendantManager pendant,
                            INcSenderUsbCatalog usbCatalog,
                            NcSender.Server.Usb.UsbAccessoryLink usbLink,
                            NcSender.Server.Dongle.InputInvertStore inputInvert,
                            ILogger<AccessoryService> logger,
                            NcSender.Server.Dongle.NcProbeRouter? probeRouter = null)
    {
        _probeRouter = probeRouter;
        _dongle = dongle;
        _pendant = pendant;
        _usbCatalog = usbCatalog;
        _usbLink = usbLink;
        _inputInvert = inputInvert;
        _logger = logger;

        // Nothing is cached about a device, so nothing here has to be invalidated.
        // Version and licence are single round trips to hardware on the end of a
        // cable or a radio link the host already owns — measured at well under
        // 100ms for the whole list — and holding those answers only ever produced
        // a wrong one: a device that rebooted into new firmware inside the peer
        // timeout kept reporting its old version, and a query made before the
        // devices had reported in cached the silence and blanked every row. The
        // GitHub release lookup is the one genuinely remote call, and that is
        // cached on its own behind _releaseLock.

    }

    /// <summary>
    /// No-op, kept so callers that used to poke the cache still compile. Nothing
    /// is held any more: the next read asks the device.
    /// </summary>
    public void InvalidateLicence(string name) { }

    public async Task<List<AccessoryInfo>> ListAsync(bool checkUpdates, CancellationToken ct)
    {
        var peers = _dongle.GetDevices().ToDictionary(d => d.Name, StringComparer.OrdinalIgnoreCase);
        var dongleLicence = await SafeDongleLicenceAsync().ConfigureAwait(false);
        var pendantStatus = _pendant.GetStatus();
        var wire = dongleLicence?.Connected == true ? await ReadWireAsync().ConfigureAwait(false) : null;
        var ignored = ParseProbeIgnore(wire);
        var inverted = ParseInputInvert(wire);

        // Built in parallel. Sequentially, every device that does not answer
        // costs its own timeout and they add up — five accessories could stall
        // the view for the sum of all of them. Concurrently the worst case is
        // one timeout total, and the release lookups overlap too.
        var tasks = AccessoryCatalog.All.Select(def => BuildAsync(
            def, peers, dongleLicence, pendantStatus, ignored, inverted, checkUpdates, ct));
        var built = await Task.WhenAll(tasks).ConfigureAwait(false);
        var pullUp = ParseInputMask(wire, "PU=");
        foreach (var a in built)
            if (a.Id == AccessoryCatalog.WirelessReceiverId && a.InputInverted is not null)
            {
                a.InputPullUp = pullUp;
                a.RadioPower = await RadioPowerAsync("$TXPWR").ConfigureAwait(false);
                if (a.RadioPower is not null)
                    a.RadioPowerMax = await RadioPowerMaxAsync(a.CurrentVersion).ConfigureAwait(false);
            }
        // Catalogue order, not completion order.
        return built.ToList();
    }

    private async Task<AccessoryInfo> BuildAsync(
        AccessoryDefinition def,
        Dictionary<string, DongleDeviceInfo> peers,
        DongleLicenseStatus? dongleLicence,
        PendantStatus pendantStatus,
        HashSet<string>? ignoredProbes,
        List<bool>? inputInverted,
        bool checkUpdates,
        CancellationToken ct)
    {
        {
            var info = new AccessoryInfo { Id = def.Id, Name = def.Name, Availability = def.Availability,
                                            PluginName = def.PluginName,
                                            AssetPrefix = def.AssetPrefix };
            if (ignoredProbes is not null && ProbeIgnoreTokens.TryGetValue(def.Id, out var token))
                info.ProbeIgnored = ignoredProbes.Contains(token);
            if (inputInverted is not null && def.Id == AccessoryCatalog.WirelessReceiverId)
                info.InputInverted = inputInverted;
            else if (HostInvertedInputs(def.Id))
                info.InputInverted = HostInputInvert(def.Id, peers.GetValueOrDefault(def.Id)?.LastMessage);
            string? pendantAssetPrefix = null;

            if (AccessoryCatalog.IsDongle(def.Id))
            {
                // Always the cable: it is the radio, so it is never behind one.
                // The Wireless USB and the receiver share a USB id; the licence
                // product the firmware reports says which row this one is.
                info.Transport = "usb";
                info.Connected = (dongleLicence?.Connected ?? false)
                    && string.Equals(dongleLicence!.Product, def.LicenseProduct, StringComparison.OrdinalIgnoreCase);
                info.Licensed = dongleLicence?.Licensed;
                info.DeviceId = dongleLicence?.DeviceId ?? "";
                if (info.Connected)
                    info.CurrentVersion = await _pendant.GetDongleVersionAsync().ConfigureAwait(false) ?? "";
            }
            else if (def.Id == "pendant")
            {
                // The pendant is relayed untagged, so the peer list is not the
                // authority on it — the pendant manager is.
                var dev = pendantStatus.UsbPendant ?? pendantStatus.WifiPendant;
                info.Connected = !string.Equals(pendantStatus.ConnectionState, "disconnected",
                                                StringComparison.OrdinalIgnoreCase);
                info.Transport = pendantStatus.ActiveConnectionType == "espnow" ? "wireless" : "usb";
                info.CurrentVersion = dev?.Version ?? "";
                // Licensed is false until the pendant's metadata arrives, which over
                // the radio can take a while or be lost. Without a version or a
                // device ID nothing has been reported yet, so the answer is
                // "unknown", not "not activated".
                var reported = !string.IsNullOrEmpty(dev?.Version) || !string.IsNullOrEmpty(dev?.DeviceId);
                info.Licensed = reported ? dev?.Licensed : null;
                info.DeviceId = dev?.DeviceId ?? "";
                if (info.Connected) ApplyPendantBattery(info, pendantStatus);
                // Two boards, two images: a pibot (ESP32) and an ncsender
                // (ESP32-S3) pendant need different assets. The catalog prefix
                // is only the ncsender one; pick by the model the pendant
                // reports, or refuse rather than flash the wrong chip's image
                // — which writes to 100% and then fails at Update.end().
                var model = PendantModel(dev);
                if (model is null)
                {
                    pendantAssetPrefix = null;
                    if (checkUpdates && info.Connected)
                        info.UpdateCheckError = "The pendant has not reported which board it is. Reconnect it, or update from the Pendant page.";
                }
                else
                {
                    pendantAssetPrefix = $"firmware_{model}_pendant_v";
                    info.AssetPrefix = pendantAssetPrefix;
                }
            }
            else if (def.PeerName is not null)
            {
                peers.TryGetValue(def.PeerName, out var peer);
                // "wireless" used to be hardcoded here, so an accessory sitting
                // on a cable still reported Wireless. The host does reach these
                // over the cable when one is present — that is the path a
                // firmware update takes — so report what is actually there.
                var wired = IsCabled(def.PeerName);
                info.Transport = wired || HasCable(def.PeerName) ? "usb" : "wireless";
                info.Connected = wired || (peer?.Connected ?? false);
                // A battery board resting in low power listens only every two
                // seconds and holds a few lines: it is not asked. What it said
                // the last time it was awake is shown instead.
                var resting = !wired && peer?.LastMessage == NcSender.Server.Dongle.DongleDeviceService.SleepLine;
                // Asked once all the same when nothing is known yet (after a
                // server start): without its version no update can be offered.
                if (info.Connected && resting && _lastKnown.TryGetValue(def.PeerName, out var known))
                {
                    info.CurrentVersion = known.Version;
                    info.Licensed = def.LicenseProduct is null ? null : known.Licensed;
                    info.DeviceId = known.DeviceId;
                    if (HasProbeContact(def.Id) && _lastContact.TryGetValue(def.PeerName, out var nc))
                        info.ProbeNormallyClosed = nc;
                    ApplyBattery(info, peer);
                }
                else if (info.Connected)
                {
                    info.CurrentVersion = await PeerVersionAsync(def.PeerName, ct).ConfigureAwait(false);
                    // Without this the row reports no licence at all, which the
                    // view cannot tell apart from "licensed" — so an unlicensed
                    // accessory showed a dash and never offered activation.
                    var lic = await PeerLicenceAsync(def.PeerName, ct).ConfigureAwait(false);
                    // A device with no store product cannot be activated, so
                    // "unlicensed" from it is not something to act on.
                    info.Licensed = def.LicenseProduct is null ? null : lic.Licensed;
                    info.DeviceId = lic.DeviceId;
                    if (info.CurrentVersion.Length > 0 || lic.Licensed is not null)
                        _lastKnown[def.PeerName] = (info.CurrentVersion, lic.Licensed, lic.DeviceId);
                    ApplyBattery(info, peer);
                    info.CanPair = wired && CanPairByCable(def);
                    if (HasProbeContact(def.Id))
                    {
                        info.ProbeNormallyClosed = await ReadProbeContactAsync(def.PeerName).ConfigureAwait(false);
                        if (info.ProbeNormallyClosed is bool nc) _lastContact[def.PeerName] = nc;
                    }
                    // On a cable alone no heartbeat arrives to carry the level.
                    if (info.BatteryState is null && wired && def.Battery)
                        await ApplyCabledBatteryAsync(info, def.PeerName).ConfigureAwait(false);
                }
            }

            if (checkUpdates && info.Connected && info.UpdateCheckError is null && def.ReleaseRepo.Length > 0)
                await ApplyReleaseAsync(def, info, pendantAssetPrefix ?? def.AssetPrefix, ct).ConfigureAwait(false);

            return info;
        }
    }

    // Wireless probes the receiver can be told to ignore, by the word its $WIRE
    // IGNORE= setting uses for them.
    private static readonly Dictionary<string, string> ProbeIgnoreTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        ["nc3dair"] = "3D",
        ["nczeroair"] = "ZERO",
    };

    public static bool CanIgnoreProbe(string id) => ProbeIgnoreTokens.ContainsKey(id);

    // "$WIRE:EN=1 … IGNORE=3D,ZERO …" -> {"3D","ZERO"}. Null when the cabled
    // radio does not answer $WIRE (the Wireless USB) or predates IGNORE=.
    private static HashSet<string>? ParseProbeIgnore(string? reply)
    {
        if (reply is null) return null;
        foreach (var field in reply.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!field.StartsWith("IGNORE=", StringComparison.Ordinal)) continue;
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var w in field["IGNORE=".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (!w.Equals("NONE", StringComparison.OrdinalIgnoreCase)) set.Add(w);
            return set;
        }
        return null;
    }

    private Task<string?> ReadWireAsync() =>
        _pendant.QueryDongleLineAsync("$WIRE",
            l => l.StartsWith("$WIRE:", StringComparison.Ordinal), VersionQueryTimeoutMs);

    private async Task<HashSet<string>?> ReadProbeIgnoreAsync() =>
        ParseProbeIgnore(await ReadWireAsync().ConfigureAwait(false));

    // "… IN=00 INV=1,2" -> [true, true]. Null when the reply has no INV=
    // (the Wireless USB, the Super Mini receiver, or older receiver firmware).
    private static List<bool>? ParseInputInvert(string? reply) => ParseInputMask(reply, "INV=");

    // Same shape for PU= (internal pull-up per input); null on firmware without it.
    private static List<bool>? ParseInputMask(string? reply, string key)
    {
        if (reply is null) return null;
        foreach (var field in reply.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!field.StartsWith(key, StringComparison.Ordinal)) continue;
            var words = field[key.Length..].Split(',', StringSplitOptions.RemoveEmptyEntries);
            return [words.Contains("1"), words.Contains("2")];
        }
        return null;
    }

    /// <summary>
    /// Accessories whose inputs are inverted here in ncSender, because their
    /// firmware reports raw states and has no polarity setting.
    /// </summary>
    public static bool HostInvertedInputs(string id) =>
        string.Equals(id, "xio", StringComparison.OrdinalIgnoreCase);

    // One entry per input the device reports; null until it has reported.
    private List<bool>? HostInputInvert(string id, string? status)
    {
        var states = NcSender.Server.Dongle.InputInvert.ReadStates(status);
        if (states is null) return null;
        var mask = _inputInvert.Mask(id);
        return states.Select((_, i) => (mask & (1 << i)) != 0).ToList();
    }

    /// <summary>
    /// Inputs of an accessory inverted in ncSender: the setting and whether
    /// each reads triggered (after inversion). Null when it has not reported.
    /// </summary>
    public AccessoryInputsState? ReadHostInputs(string id)
    {
        var status = _dongle.GetDevice(id)?.LastMessage;
        var states = NcSender.Server.Dongle.InputInvert.ReadStates(status);
        var inv = HostInputInvert(id, status);
        return states is null || inv is null ? null : new AccessoryInputsState(inv, states);
    }

    /// <summary>
    /// Invert one input (1-based) of an accessory whose polarity is kept in
    /// ncSender. Saved in the settings; the device is asked for its status so
    /// the new reading shows at once.
    /// </summary>
    public async Task SetHostInputInvertedAsync(string id, int input, bool inverted)
    {
        var count = NcSender.Server.Dongle.InputInvert.ReadStates(_dongle.GetDevice(id)?.LastMessage)?.Count ?? 0;
        if (count == 0) throw new InvalidOperationException("The device is not connected");
        if (input < 1 || input > count) throw new InvalidOperationException($"Input must be 1 to {count}");
        await _inputInvert.SetAsync(id, input - 1, inverted).ConfigureAwait(false);
        _logger.LogInformation("{Id} input {Input} {State}", id, input, inverted ? "inverted" : "normal");
        try { await _dongle.SendAsync(id, "status").ConfigureAwait(false); }
        catch (Exception ex) { _logger.LogDebug(ex, "Status request to {Id} failed", id); }
    }

    /// <summary>
    /// The receiver's wired inputs right now: inverted setting and whether each
    /// reads triggered (after inversion). Null when the receiver is not cabled
    /// or its firmware predates INV=.
    /// </summary>
    public async Task<AccessoryInputsState?> ReadInputsAsync()
    {
        var reply = await ReadWireAsync().ConfigureAwait(false);
        var inv = ParseInputInvert(reply);
        if (inv is null) return null;
        var trig = new List<bool> { false, false };
        foreach (var field in reply!.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (field.StartsWith("IN=", StringComparison.Ordinal) && field.Length >= 5)
                trig = [field[3] == '1', field[4] == '1'];
        return new AccessoryInputsState(inv, trig, ParseInputMask(reply, "PU="));
    }

    /// <summary>
    /// Turn the internal pull-up of one of the Wireless Receiver's two wired
    /// inputs (1 or 2) on or off, for a sensor that only pulls to ground (NPN).
    /// Takes effect at once and is kept on the receiver. Throws when it cannot be done.
    /// </summary>
    public async Task SetInputPullUpAsync(int input, bool pullUp)
    {
        if (input is not (1 or 2)) throw new InvalidOperationException("Input must be 1 or 2");
        var cur = ParseInputMask(await ReadWireAsync().ConfigureAwait(false), "PU=")
            ?? throw new InvalidOperationException("The Wireless Receiver is not connected, or its firmware is too old for the pull-up setting. Update it from Accessories.");
        cur[input - 1] = pullUp;
        var words = new List<string>();
        if (cur[0]) words.Add("1");
        if (cur[1]) words.Add("2");
        var value = words.Count == 0 ? "NONE" : string.Join(",", words);
        var reply = await _pendant.QueryDongleLineAsync($"$WIRE PU={value}",
            l => l.StartsWith("$WIRE:", StringComparison.Ordinal), 2000).ConfigureAwait(false);
        var now = ParseInputMask(reply, "PU=");
        if (now is null || now[input - 1] != pullUp)
            throw new InvalidOperationException($"The Wireless Receiver did not accept the change: {reply ?? "no answer"}");
        _logger.LogInformation("Wireless Receiver input {Input} pull-up {State}", input, pullUp ? "on" : "off");
    }

    /// <summary>Radio power levels the Wireless Receiver can be set to, in dBm.</summary>
    public static readonly int[] RadioPowerLevels = [11, 13, 20];

    private static int? ParseRadioPower(string? reply) =>
        reply is not null && int.TryParse(reply["$TXPWR:".Length..].Trim(), out var dbm) ? dbm : null;

    private async Task<int?> RadioPowerAsync(string line, int timeoutMs = 2000) =>
        ParseRadioPower(await _pendant.QueryDongleLineAsync(line,
            l => l.StartsWith("$TXPWR:", StringComparison.Ordinal), timeoutMs).ConfigureAwait(false));

    // Firmware without the board test never answers "$TXMAX"; remembered by
    // version so each refresh of the list does not wait out the timeout again.
    private string? _noRadioPowerMaxIn;

    private async Task<int?> RadioPowerMaxAsync(string? firmware)
    {
        if (firmware is not null && firmware == _noRadioPowerMaxIn) return null;
        var reply = await _pendant.QueryDongleLineAsync("$TXMAX",
            l => l.StartsWith("$TXMAX:", StringComparison.Ordinal), 2000).ConfigureAwait(false);
        var max = reply is not null && int.TryParse(reply["$TXMAX:".Length..].Trim(), out var dbm) ? dbm : (int?)null;
        _noRadioPowerMaxIn = max is null ? firmware : null;
        return max;
    }

    /// <summary>
    /// Set the Wireless Receiver's radio power; it is kept on the receiver. The
    /// receiver tests a level above Normal on its own board before answering,
    /// and a board that cannot carry it restarts and comes back one step lower.
    /// So the answer is what the receiver ended up at, which can be less than
    /// asked. Throws when the receiver gives no answer at all.
    /// </summary>
    public async Task<AccessoryRadioPowerResult> SetRadioPowerAsync(int dbm)
    {
        if (!RadioPowerLevels.Contains(dbm))
            throw new InvalidOperationException($"Radio power must be one of {string.Join(", ", RadioPowerLevels)} dBm");
        if (ParseInputInvert(await ReadWireAsync().ConfigureAwait(false)) is null)
            throw new InvalidOperationException("The Wireless Receiver is not connected");
        if (await RadioPowerAsync("$TXPWR").ConfigureAwait(false) is null)
            throw new InvalidOperationException("The Wireless Receiver's firmware is too old for the radio power setting. Update it from Accessories.");

        // The test takes about a second before the answer comes.
        var now = await RadioPowerAsync($"$TXPWR:{dbm}", 4000).ConfigureAwait(false);
        // No answer: the board restarted during the test. It settles within a
        // few seconds, on a level it can carry.
        for (var waited = 0; now is null && waited < 10_000; waited += 1500)
        {
            await Task.Delay(500).ConfigureAwait(false);
            now = await RadioPowerAsync("$TXPWR", 1000).ConfigureAwait(false);
        }
        if (now is null)
            throw new InvalidOperationException("The Wireless Receiver stopped answering after the change. Unplug it and plug it back in.");
        _noRadioPowerMaxIn = null;
        var max = await RadioPowerMaxAsync(null).ConfigureAwait(false);
        _logger.LogInformation("Wireless Receiver radio power {Now} dBm (asked {Dbm}, board limit {Max})", now, dbm, max?.ToString() ?? "unknown");
        return new AccessoryRadioPowerResult(now.Value, max);
    }

    /// <summary>
    /// Invert one of the Wireless Receiver's two wired inputs (1 or 2). Takes
    /// effect at once and is kept on the receiver. Throws when it cannot be done.
    /// </summary>
    public async Task SetInputInvertedAsync(int input, bool inverted)
    {
        if (input is not (1 or 2)) throw new InvalidOperationException("Input must be 1 or 2");
        var cur = ParseInputInvert(await ReadWireAsync().ConfigureAwait(false))
            ?? throw new InvalidOperationException("The Wireless Receiver is not connected, or its firmware is too old to invert an input. Update it from Accessories.");
        cur[input - 1] = inverted;
        var words = new List<string>();
        if (cur[0]) words.Add("1");
        if (cur[1]) words.Add("2");
        var value = words.Count == 0 ? "NONE" : string.Join(",", words);
        var reply = await _pendant.QueryDongleLineAsync($"$WIRE INV={value}",
            l => l.StartsWith("$WIRE:", StringComparison.Ordinal), 2000).ConfigureAwait(false);
        var now = ParseInputInvert(reply);
        if (now is null || now[input - 1] != inverted)
            throw new InvalidOperationException($"The Wireless Receiver did not accept the change: {reply ?? "no answer"}");
        _logger.LogInformation("Wireless Receiver input {Input} {State}", input, inverted ? "inverted" : "normal");
    }

    /// <summary>
    /// Tell the receiver to use or ignore one wireless probe. Takes effect at
    /// once and is kept on the receiver. Throws when it cannot be done.
    /// </summary>
    public async Task SetProbeIgnoredAsync(AccessoryDefinition def, bool ignored)
    {
        if (!ProbeIgnoreTokens.TryGetValue(def.Id, out var token))
            throw new InvalidOperationException($"{def.Name} is not a wireless probe");
        var set = await ReadProbeIgnoreAsync().ConfigureAwait(false)
            ?? throw new InvalidOperationException("The Wireless Receiver is not connected, or its firmware is too old to ignore a probe. Update it from Accessories.");
        if (ignored) set.Add(token); else set.Remove(token);
        var words = ProbeIgnoreTokens.Values.Where(set.Contains).ToList();
        var value = words.Count == 0 ? "NONE" : string.Join(",", words);
        var reply = await _pendant.QueryDongleLineAsync($"$WIRE IGNORE={value}",
            l => l.StartsWith("$WIRE:", StringComparison.Ordinal), 2000).ConfigureAwait(false);
        var now = ParseProbeIgnore(reply);
        if (now is null || now.Contains(token) != ignored)
            throw new InvalidOperationException($"The Wireless Receiver did not accept the change: {reply ?? "no answer"}");
        _logger.LogInformation("{Name} {State} on the Wireless Receiver output", def.Name, ignored ? "ignored" : "in use");
    }

    // Probes whose contact type (normally open / normally closed) is set on
    // the probe itself.
    // Same transmitter firmware on the 3D probe and the ncZeroAir plate.
    public static bool HasProbeContact(string id) =>
        id.Equals("nc3dair", StringComparison.OrdinalIgnoreCase) || id.Equals("nczeroair", StringComparison.OrdinalIgnoreCase);

    // Last contact type read from each probe, for when it rests.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _lastContact =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The probe's contact type from "$STATUS ... inv=0|1". Null when it does
    /// not answer, or its firmware predates the setting (no inv=). Never asks
    /// with a bare "$INVERT": older firmware toggles on it.
    /// </summary>
    private async Task<bool?> ReadProbeContactAsync(string peerName)
    {
        try
        {
            var reply = await QueryPeerAsync(peerName, "$STATUS",
                l => l.StartsWith("$STATUS ", StringComparison.Ordinal), VersionQueryTimeoutMs).ConfigureAwait(false);
            var m = reply is null ? null : System.Text.RegularExpressions.Regex.Match(reply, @"\binv=([01])\b");
            return m is { Success: true } ? m.Groups[1].Value == "1" : null;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "No contact type from {Peer}", peerName);
            return null;
        }
    }

    /// <summary>
    /// Set the probe for a normally open or normally closed contact. Saved on
    /// the probe; works by cable or radio. Refused on firmware without the
    /// setting, so an older probe is never sent "$INVERT" (it would toggle).
    /// </summary>
    public async Task SetProbeContactAsync(AccessoryDefinition def, bool normallyClosed)
    {
        if (!HasProbeContact(def.Id) || def.PeerName is null)
            throw new InvalidOperationException($"{def.Name} has no contact type setting");
        if (await ReadProbeContactAsync(def.PeerName).ConfigureAwait(false) is null)
            throw new InvalidOperationException($"{def.Name} is not answering, or its firmware is too old to change the contact type. Update it from Accessories.");
        var reply = await QueryPeerAsync(def.PeerName, normallyClosed ? "$INVERT:1" : "$INVERT:0",
            l => l.StartsWith("$INVERT:", StringComparison.Ordinal), 2000).ConfigureAwait(false);
        var m = reply is null ? null : System.Text.RegularExpressions.Regex.Match(reply, @"^\$INVERT:([01])\b");
        if (m is not { Success: true } || (m.Groups[1].Value == "1") != normallyClosed)
            throw new InvalidOperationException($"{def.Name} did not accept the change: {reply ?? "no answer"}");
        _lastContact[def.PeerName] = normallyClosed;
        _logger.LogInformation("{Name} set to normally {State}", def.Name, normallyClosed ? "closed" : "open");
    }

    /// <summary>
    /// Every radio accessory takes "$PAIR" on its USB console. The pendant does
    /// not: it pairs from its own screen.
    /// </summary>
    internal static bool CanPairByCable(AccessoryDefinition def) =>
        def.PeerName is not null && def.Id != "pendant";

    /// <summary>
    /// Starts pairing on a cabled accessory: opens the pairing window on the
    /// attached Wireless USB or Receiver (it only beacons while one is open),
    /// then tells the accessory "$PAIR" down its own cable. The accessory first
    /// forgets the radio it had, so on a paired one this is a re-pair. True
    /// when a radio was attached to open the window on.
    /// </summary>
    public async Task<bool> PairByCableAsync(AccessoryDefinition def)
    {
        if (!CanPairByCable(def))
            throw new InvalidOperationException($"{def.Name} cannot be paired from here.");
        if (!IsCabled(def.PeerName!))
            throw new InvalidOperationException($"Connect the {def.Name} with a USB cable to pair it from here.");
        var radio = _dongle.RadioAttached;
        if (radio) await _dongle.OpenPairingAsync().ConfigureAwait(false);
        // SendAsync goes down the cable while the accessory is on one.
        if (OnProbeCable(def.PeerName!)) _probeRouter!.SendUsb("$PAIR");
        else await _dongle.SendAsync(def.PeerName!, "$PAIR").ConfigureAwait(false);
        _logger.LogInformation("{Name} told to pair over its USB cable (radio window {Window})", def.Name, radio ? "opened" : "not opened: no radio attached");
        return radio;
    }

    private static void ApplyBattery(AccessoryInfo info, DongleDeviceInfo? peer)
    {
        if (peer?.BatteryState is not { } state) return;
        info.BatteryState = state;
        if (peer.BatteryMv is not { } mv) return;
        info.BatteryMv = mv;
        info.BatteryPercent = NcSender.Server.Dongle.BatteryReading.Percent(mv);
        if (state == "charging" && mv >= NcSender.Server.Dongle.BatteryReading.FullMv)
        {
            info.BatteryState = "full";
            info.BatteryPercent = 100;
        }
        info.BatteryLow = state == "battery" && mv < NcSender.Server.Dongle.BatteryReading.LowMv;
    }

    // Asked over the cable, where no heartbeat carries the level.
    private async Task ApplyCabledBatteryAsync(AccessoryInfo info, string peerName)
    {
        string? reply;
        try
        {
            reply = await QueryPeerAsync(peerName, "$BATT",
                l => l.StartsWith("$BATT:", StringComparison.Ordinal), VersionQueryTimeoutMs).ConfigureAwait(false);
        }
        catch { return; }
        if (ReadCabledBattery(reply) is not { } read) return;
        info.BatteryState = read.State;
        if (read.Mv is not { } mv) return;
        var charging = read.State == "charging";
        info.BatteryMv = mv;
        info.BatteryPercent = NcSender.Server.Dongle.BatteryReading.Percent(mv);
        if (charging && mv >= NcSender.Server.Dongle.BatteryReading.FullMv)
        {
            info.BatteryState = "full";
            info.BatteryPercent = 100;
        }
        info.BatteryLow = !charging && mv < NcSender.Server.Dongle.BatteryReading.LowMv;
    }

    /// <summary>
    /// A battery accessory's "$BATT" reply, as the same state and cell voltage
    /// its radio heartbeat gives. Two shapes are in the field:
    ///   RapidChangeATC Air  "$BATT:&lt;cellMv&gt;:&lt;usb 0|1&gt;"                 0 mV = no cell fitted
    ///   probes              "$BATT:&lt;netMv&gt;:&lt;cellMv&gt;:&lt;pct&gt;:&lt;charging 0|1&gt;"  cellMv -1 = cell not readable on the cable
    /// The percent is worked out here, as it is over the radio, so both links
    /// show the same number. Null when the reply is neither.
    /// </summary>
    internal static (string State, int? Mv)? ReadCabledBattery(string? reply)
    {
        var parts = reply?.Trim().Split(':');
        if (parts is null || parts.Length < 3 || parts[0] != "$BATT") return null;
        int mv;
        bool usb;
        if (parts.Length >= 5)
        {
            if (!int.TryParse(parts[2], out mv)) return null;
            usb = parts[4].Trim() == "1";
        }
        else
        {
            if (!int.TryParse(parts[1], out mv)) return null;
            usb = parts[2].Trim() == "1";
        }
        // No usable cell voltage: on a cable that is all there is to say.
        if (mv is <= 2000 or >= 5000) return usb ? ("usb", null) : null;
        return (usb ? "charging" : "battery", mv);
    }

    // The pendant reports its own percent; the voltage is shown beside it.
    private static void ApplyPendantBattery(AccessoryInfo info, PendantStatus status)
    {
        if (status.BatteryState is not { } state) return;
        info.BatteryState = state;
        if (state == "usb" || status.BatteryPercent is not { } percent) return;
        info.BatteryPercent = percent;
        info.BatteryMv = status.BatteryMv;
        if (state == "charging" && percent >= 100) info.BatteryState = "full";
        info.BatteryLow = state == "battery" && (status.BatteryMv is { } mv
            ? mv < NcSender.Server.Dongle.BatteryReading.LowMv
            : percent <= 10);
    }

    /// <summary>
    /// "pibot" or "ncsender" for the connected pendant: what it reported in
    /// its metadata, else inferred from its USB port (native CDC = ncsender,
    /// a USB-serial bridge = pibot). Null when neither is known.
    /// </summary>
    private static string? PendantModel(PendantDeviceInfo? dev)
    {
        var m = dev?.DeviceModel?.Trim().ToLowerInvariant();
        if (m == "pibot" || m == "ncsender") return m;
        var port = dev?.Port ?? "";
        if (port.Contains("usbmodem", StringComparison.OrdinalIgnoreCase) ||
            port.Contains("ttyACM", StringComparison.OrdinalIgnoreCase))
            return "ncsender";
        if (port.Contains("usbserial", StringComparison.OrdinalIgnoreCase) ||
            port.Contains("ttyUSB", StringComparison.OrdinalIgnoreCase) ||
            port.Contains("SLAB_USBtoUART", StringComparison.Ordinal) ||
            port.Contains("wchusbserial", StringComparison.OrdinalIgnoreCase))
            return "pibot";
        return null;
    }

    /// <summary>Ask a relayed peer its version. Empty when it does not answer.</summary>
    // Is this accessory on a cable we can identify? Same VID/PID + product-string
    // lookup the updater uses to decide wired-vs-wireless, so the label and the
    // routing can never disagree.
    private bool HasCable(string peerName)
    {
        var kind = peerName.ToLowerInvariant() switch
        {
            "nc3dair" or "ncprobe" => NcSenderUsbKind.NcProbe,
            "nczeroair"    => NcSenderUsbKind.NcZeroAir,
            "autodustboot" => NcSenderUsbKind.AutoDustBoot,
            "pendant"      => NcSenderUsbKind.Pendant,
            "xio"          => NcSenderUsbKind.Xio,
            "ncrapidchange" => NcSenderUsbKind.NcRapidChange,
            // RGB is a C3: no wired path today, so it is never on a cable as
            // far as this is concerned.
            _              => NcSenderUsbKind.Unknown,
        };
        if (kind == NcSenderUsbKind.Unknown) return false;
        try
        {
            foreach (var d in _usbCatalog.GetDevices())
                if (d.Kind == kind) return true;
        }
        catch { /* enumeration is best-effort; absence just means "no cable" */ }
        return false;
    }

    internal Task<string?> QueryPeerAsync(string peerName, string payload, Func<string, bool> match, int timeoutMs) =>
        _usbLink.IsConnected(peerName) ? _usbLink.QueryAsync(peerName, payload, match, timeoutMs)
        : OnProbeCable(peerName) ? _probeRouter!.QueryUsbAsync(payload, match, timeoutMs)
        : _dongle.QueryAsync(peerName, payload, match, timeoutMs);

    // The 3D probe's cable belongs to the probe router, not the accessory link.
    private bool OnProbeCable(string peerName) =>
        _probeRouter is { UsbActive: true } && peerName.Equals("nc3dair", StringComparison.OrdinalIgnoreCase);

    /// <summary>True while this accessory answers on a USB cable.</summary>
    internal bool IsCabled(string peerName) => _usbLink.IsConnected(peerName) || OnProbeCable(peerName);

    // Version and licence as last read from each peer, for when it rests.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Version, bool? Licensed, string DeviceId)> _lastKnown =
        new(StringComparer.OrdinalIgnoreCase);

    private async Task<string> PeerVersionAsync(string peerName, CancellationToken ct)
    {
        string version;
        try
        {
            var reply = await QueryPeerAsync(peerName, "$VERSION",
                l => l.StartsWith("$VERSION:", StringComparison.Ordinal),
                VersionQueryTimeoutMs).ConfigureAwait(false);
            version = reply is null ? "" : reply["$VERSION:".Length..].Trim();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "No version from {Peer}", peerName);
            version = "";
        }

        return version;
    }

    /// <summary>
    /// Push a signed licence to an accessory. Fetching it is identical for
    /// every device; only this last hop differs, so it is the only part that
    /// branches on which accessory we are talking to.
    /// </summary>
    public async Task ImportLicenceAsync(AccessoryDefinition def, string licenceJson, CancellationToken ct)
    {
        var compact = LicenseClient.Compact(licenceJson);

        if (AccessoryCatalog.IsDongle(def.Id))
        {
            await _pendant.ImportDongleLicenseAsync(compact).ConfigureAwait(false);
            return;
        }

        if (def.Id == "pendant")
        {
            await _pendant.ImportPendantLicenseAsync(licenceJson).ConfigureAwait(false);
            return;
        }

        if (def.PeerName is null)
            throw new InvalidOperationException($"{def.Name} cannot be activated");

        // The RapidChangeATC Air takes its licence over the radio only while
        // awake: wake it first (it rests again by itself).
        if (def.Id == NcRapidChange.Id && !IsCabled(def.PeerName)
            && await QueryPeerAsync(def.PeerName, $"wake:{RapidChangePower.ManualIdleSec}", NcRapidChange.IsWakeAnswer,
                                    RapidChangePower.WakeTimeoutMs).ConfigureAwait(false) is null)
            throw new InvalidOperationException($"{def.Name} did not wake up. Press its button, or connect it by USB, then try again.");

        // The relayed peers all speak the same line protocol.
        var reply = await QueryPeerAsync(def.PeerName, $"$LICENSE:SET {compact}",
            l => l == "$LICENSE:OK" || l.StartsWith("$LICENSE:ERR", StringComparison.Ordinal),
            LicenceImportTimeoutMs).ConfigureAwait(false);

        if (reply is null)
            throw new InvalidOperationException($"{def.Name} did not answer the licence import");
        if (reply != "$LICENSE:OK")
            throw new InvalidOperationException(
                $"{def.Name} rejected the licence: {reply["$LICENSE:ERR".Length..].TrimStart(':', ' ')}");
    }

    /// <summary>
    /// Ask a relayed peer whether it is licensed, and for its device id.
    /// Null licence means it never answered — firmware without the licence
    /// commands, or a device that has gone quiet. That is deliberately distinct
    /// from false, which is a device that answered "unlicensed" and can be
    /// activated.
    /// </summary>
    private async Task<(bool? Licensed, string DeviceId)> PeerLicenceAsync(string peerName, CancellationToken ct)
    {
        bool? licensed = null;
        var deviceId = "";
        try
        {
            var status = await QueryPeerAsync(peerName, "$LICENSE:STATUS",
                l => l.StartsWith("$LICENSE:STATUS:", StringComparison.Ordinal),
                VersionQueryTimeoutMs).ConfigureAwait(false);
            if (status is not null)
            {
                var value = status["$LICENSE:STATUS:".Length..].Trim();
                licensed = value.Equals("LICENSED", StringComparison.OrdinalIgnoreCase);
            }

            // Only worth asking when the device is talking; the id is what the
            // activation call binds the licence to.
            if (licensed is not null)
            {
                var id = await QueryPeerAsync(peerName, "$LICENSE:ID",
                    l => l.StartsWith("$LICENSE:ID:", StringComparison.Ordinal),
                    VersionQueryTimeoutMs).ConfigureAwait(false);
                deviceId = id is null ? "" : id["$LICENSE:ID:".Length..].Trim();
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "No licence state from {Peer}", peerName);
        }

        var result = (licensed, deviceId);
        return result;
    }

    private async Task ApplyReleaseAsync(AccessoryDefinition def, AccessoryInfo info, string assetPrefix, CancellationToken ct)
    {
        var release = await LatestReleaseAsync(def, assetPrefix, ct).ConfigureAwait(false);
        if (release.Error is not null) { info.UpdateCheckError = release.Error; return; }

        info.LatestVersion = release.Version;
        info.DownloadUrl = release.DownloadUrl;
        // Only claim an update when both versions are actually known. A device
        // that has not reported its version must not be told it is out of date.
        info.UpdateAvailable = info.CurrentVersion.Length > 0
                            && release.Version.Length > 0
                            && IsNewer(release.Version, info.CurrentVersion);
    }

    private async Task<ReleaseInfo> LatestReleaseAsync(AccessoryDefinition def, string assetPrefix, CancellationToken ct)
    {
        await _releaseLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Cached per asset, not per accessory: the pendant's asset depends
            // on which board is connected.
            var cacheKey = $"{def.Id}:{assetPrefix}";
            if (_releaseCache.TryGetValue(cacheKey, out var hit) && DateTime.UtcNow - hit.At < ReleaseCacheTtl)
                return hit.Info;

            ReleaseInfo info;
            try
            {
                var json = await NcSender.Server.Infrastructure.GitHubApi.GetJsonAsync(
                    $"https://api.github.com/repos/{def.ReleaseRepo}/releases/latest", ct: ct).ConfigureAwait(false);

                using var doc = JsonDocument.Parse(json);
                var version = (doc.RootElement.GetProperty("tag_name").GetString() ?? "").TrimStart('v');
                var url = "";
                if (doc.RootElement.TryGetProperty("assets", out var assets))
                {
                    var wanted = $"{assetPrefix}{version}.bin";
                    foreach (var asset in assets.EnumerateArray())
                    {
                        if (!string.Equals(asset.GetProperty("name").GetString(), wanted,
                                           StringComparison.OrdinalIgnoreCase)) continue;
                        url = asset.GetProperty("browser_download_url").GetString() ?? "";
                        break;
                    }
                }
                info = new ReleaseInfo(version, url,
                    url.Length == 0 ? $"No asset named {assetPrefix}{version}.bin in the latest release" : null);
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                // Nothing released yet for this device: no update, not a fault.
                info = new ReleaseInfo("", "", null);
            }
            catch (Exception ex)
            {
                // Offline is the normal case for a machine in a workshop, so
                // this is reported to the row rather than logged as a fault.
                info = new ReleaseInfo("", "", $"Could not reach {def.ReleaseRepo}");
                _logger.LogDebug(ex, "Release check failed for {Id}", def.Id);
            }

            // "Nothing released yet" is not kept: a first release should show
            // on the next check, not a quarter of an hour later.
            if (info.Version.Length > 0 || info.Error is not null)
                _releaseCache[cacheKey] = (DateTime.UtcNow, info);
            return info;
        }
        finally { _releaseLock.Release(); }
    }

    private async Task<DongleLicenseStatus?> SafeDongleLicenceAsync()
    {
        try { return await _pendant.GetDongleLicenseAsync().ConfigureAwait(false); }
        catch { return null; }   // no dongle attached is not an error here
    }

    /// <summary>Numeric-segment compare, ignoring any pre-release suffix.</summary>
    internal static bool IsNewer(string candidate, string current)
    {
        static int[] Parts(string v)
        {
            var core = v.TrimStart('v').Split('-', '+')[0];
            return core.Split('.').Select(p => int.TryParse(p, out var n) ? n : 0).ToArray();
        }
        var a = Parts(candidate);
        var b = Parts(current);
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            var x = i < a.Length ? a[i] : 0;
            var y = i < b.Length ? b[i] : 0;
            if (x != y) return x > y;
        }
        return false;
    }
}

using NcSender.Core.Models;

namespace NcSender.Core.Interfaces;

/// <summary>
/// Generic bridge for "addressed" ESP-NOW devices reachable through the dongle. The dongle
/// relays each paired device's traffic to the host prefixed with "@&lt;name&gt; ". Core only
/// tracks presence and relays raw payloads — it does not interpret them. Accessory plugins
/// (e.g. AutoDustBoot) own the payload semantics via the REST/WS/ctx.dongle surface.
/// </summary>
public interface IDongleDeviceService
{
    /// <summary>Snapshot of every device seen this session.</summary>
    IReadOnlyList<DongleDeviceInfo> GetDevices();

    /// <summary>Snapshot of a single device, or null if never seen.</summary>
    DongleDeviceInfo? GetDevice(string name);

    /// <summary>
    /// Feed a raw dongle line that starts with "@name …". Non-addressed lines are ignored.
    /// Called by the pendant/dongle transport.
    /// </summary>
    void OnDongleLine(string line);

    /// <summary>Wire up the transport used to write "@name payload" back to the dongle.</summary>
    void SetSender(Func<string, Task>? sender);

    /// <summary>Send a raw payload to a named device (framed as "@name payload").</summary>
    Task SendAsync(string name, string payload);

    /// <summary>
    /// Whether the spindle is turning, used to refuse a drawbar release (see
    /// SendAsync). Set once at startup; null means "unknown" and refuses nothing.
    /// </summary>
    Func<bool>? SpindleActive { get; set; }

    /// <summary>
    /// Accessories on a USB cable that take the shared machine-state (DRO)
    /// frame there, because they read the spindle from it (they advertise
    /// "dr=" in their status). The radio carries it to everyone else.
    /// </summary>
    bool HasWiredDroSubscribers { get; }

    /// <summary>Send the shared machine-state (DRO) line down those cables.</summary>
    Task SendDroToWiredAsync(string line);

    /// <summary>
    /// Ask a device something and wait for the first reply matching
    /// <paramref name="match"/>, or null on timeout.
    ///
    /// Devices are chatty — a peer emits status lines several times a second —
    /// so a caller cannot simply take the next line it sees and must say what
    /// it is actually waiting for.
    /// </summary>
    Task<string?> QueryAsync(string name, string payload, Func<string, bool> match, int timeoutMs);

    /// <summary>
    /// Wait until the device reports numeric <paramref name="field"/> (a "field=N"
    /// token in its status line) within <paramref name="tolerance"/> of
    /// <paramref name="target"/>. Returns at once when the latest status already
    /// shows it, so an accessory that is already in place costs no time.
    /// </summary>
    Task<DongleWaitResult> WaitForValueAsync(string name, string field, long target, long tolerance,
        int timeoutMs, CancellationToken ct = default);

    /// <summary>
    /// Send a raw dongle line verbatim (no "@name " wrapping). Used for
    /// commands the dongle firmware itself parses — $PAIR, $UNPAIR, $OTA:*,
    /// etc. — where wrapping would defeat the dongle's own line parser.
    /// </summary>
    Task SendRawLineAsync(string line);

    /// <summary>Open the dongle's pairing window ("$PAIR") so a new device can join (~30s).</summary>
    Task OpenPairingAsync();

    /// <summary>True while a Wireless USB or Wireless Receiver is attached to this host.</summary>
    bool RadioAttached { get; }

    Task CancelPairingAsync();

    /// <summary>Forget a paired device on the dongle ("$UNPAIR &lt;name&gt;") and drop it locally.</summary>
    Task UnpairAsync(string name);

    /// <summary>
    /// Ask the dongle for its current paired-devices list ("$DEVICES"). Reply arrives async
    /// on the same serial channel and is fed back through <see cref="OnDongleLine"/>. Used on
    /// dongle attach to seed the paired-device table from the dongle's NVS, so the plugin can
    /// tell a paired-but-offline device apart from an unpaired one after a server restart.
    /// </summary>
    Task RequestDevicesAsync();

    /// <summary>
    /// Mark the start of a fresh $DEVICES enumeration. Devices the reply does not
    /// mention are dropped when it completes — the paired list belongs to the
    /// dongle's NVS, not to this process, so different hardware invalidates it.
    /// Nothing is removed up front: the handler re-attaches routinely with the
    /// same dongle, and clearing on attach emptied the list every time it did.
    /// </summary>
    void BeginEnumeration();

    /// <summary>
    /// True once a dongle has answered a $DEVICES query with its terminating
    /// "$DEVICES:END". Distinguishes "this dongle has no peers" from "we never
    /// got an answer" — a count alone cannot.
    /// </summary>
    bool DevicesEnumerated { get; }

    /// <summary>
    /// Fires (name, payload) for every "@name payload" line received, un-throttled — used
    /// by consumers that need per-message latency (e.g. translating a wireless input to a
    /// realtime byte). The generic WebSocket relay is throttled ~1/sec and is unsuitable
    /// for that path.
    /// </summary>
    event Action<string, string>? DeviceMessageReceived;

    /// <summary>
    /// Fires (name, connected) on every connect/disconnect edge for a peer — same instants
    /// where the generic WebSocket relay emits "dongle:device-changed". Consumers that need
    /// to re-poll state on reconnect (so a stale host-side cache converges) subscribe here.
    /// </summary>
    event Action<string, bool>? DeviceConnectivityChanged;
}

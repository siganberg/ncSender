using System.Text.Json.Serialization;

namespace NcSender.Core.Models;

/// <summary>
/// A generic "addressed device" reachable through the ESP-NOW dongle. The dongle relays
/// each device's traffic to the host prefixed with "@&lt;name&gt; ". The host does not
/// interpret the payload — that's the accessory plugin's job. Core only tracks presence
/// and relays the raw last message.
/// </summary>
public enum DongleWaitResult
{
    /// <summary>The latest status already showed the value: no wait.</summary>
    AlreadyThere,
    /// <summary>A status with the value arrived while waiting.</summary>
    Arrived,
    TimedOut,
    /// <summary>The device is not linked, so nothing will arrive: not waited for.</summary>
    Offline
}

public class DongleDeviceInfo
{
    public string Name { get; set; } = "";

    /// <summary>True when a line from this device was seen recently (device linked).</summary>
    public bool Connected { get; set; }

    /// <summary>Milliseconds since the last line from this device (or -1 if never seen).</summary>
    public long LastSeenMs { get; set; } = -1;

    /// <summary>The raw last payload from the device (everything after "@name "), if any.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LastMessage { get; set; }

    /// <summary>
    /// In the radio's own paired table: it listed the device, or relayed a line
    /// from it. False for a device known only because it is on a USB cable.
    /// </summary>
    public bool Paired { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Transport { get; set; }

    /// <summary>Smoothed cell voltage from the device's heartbeat, for battery-powered devices.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? BatteryMv { get; set; }

    /// <summary>"battery", "charging" (BatteryMv is charge-inflated) or "usb" (a cable, no reading).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BatteryState { get; set; }
}

/// <summary>Body for POST /api/dongle/devices/{name}/send.</summary>
public record DongleSendRequest(string Payload);

/// <summary>
/// The Wireless USB dongle's own license state, read via the "$LICENSE" line command.
/// Connected=false when no dongle is present (DeviceId/Licensed then meaningless).
/// </summary>
/// <param name="Product">
/// Licence product the dongle firmware reports: "ncsender-wireless-usb" for the
/// T-Dongle, "ncsender.wireless-receiver" for the headless receiver. Both answer
/// on the same USB id, so this is what tells them apart.
/// </param>
public record DongleLicenseStatus(bool Connected, bool Licensed, string DeviceId,
    string Product = "ncsender-wireless-usb");

/// <summary>Body for POST /api/dongle/activate.</summary>
public record DongleActivateRequest(string InstallationId);

/// <summary>WS event payload: a raw line arrived from an addressed device.</summary>
public class DongleDeviceMessage
{
    public string Name { get; set; } = "";
    public string Payload { get; set; } = "";
}

/// <summary>WS event payload: a device's connected state changed.</summary>
public class DongleDeviceChanged
{
    public string Name { get; set; } = "";
    public bool Connected { get; set; }
}

/// <summary>Body for POST /api/dongle/devices/{name}/ota-from-url.</summary>
public record DongleOtaFromUrlRequest(string DownloadUrl, string? DeviceId);

/// <summary>
/// WS event payload for plugin-ota:progress|message|error|done. Mirrors the
/// PluginOtaEvent used by USB OTA so plugins can consume both transports with
/// one subscription.
/// </summary>
public class DongleOtaEvent
{
    public string DeviceId { get; set; } = "";
    public string Device { get; set; } = "";  // the addressed @name
    public int? Percent { get; set; }
    public string? Type { get; set; }         // "info" | "warn" | "error"
    public string? Message { get; set; }
}

/// <summary>
/// Activation request for an accessory. The Installation ID is optional: with
/// it absent the server reactivates from the device fingerprint, which is what
/// a device already known to the store needs.
/// </summary>
public record AccessoryActivateRequest(string? InstallationId);

/// <summary>Use (false) or ignore (true) a wireless probe on the receiver's wired output.</summary>
public record AccessoryProbeIgnoreRequest(bool Ignored);

/// <summary>A wireless probe's power settings, kept on the probe: low power before hibernate (minutes, 0 = off) and the idle time while active.</summary>
public record ProbePowerSettings(bool LowPower, int LowPowerMinutes, int IdleMinutes);

/// <summary>The Probe dialog is open on this probe type.</summary>
public record ProbeHoldRequest(string? ProbeType);

/// <summary>False when the wireless probe did not answer the wake.</summary>
public record ProbeHoldResponse(bool Awake);

/// <summary>Change one or both; a null field is left as it is.</summary>
public record ProbePowerRequest(bool? LowPower, int? IdleMinutes);
public record AccessoryInputInvertRequest(int Input, bool Inverted);
public record AccessoryInputPullUpRequest(int Input, bool PullUp);
public record AccessoryInputsState(List<bool> Inverted, List<bool> Triggered, List<bool>? PullUp = null);

/// <summary>RapidChangeATC Air: what it reads right now. Triggered values are after the device's own invert.</summary>
public record RapidChangeState(bool Tls, bool Ir, bool CoverOpen, bool HasCover, bool Awake);
/// <summary>RapidChangeATC Air settings, all kept on the device. Servo positions are pulse widths in microseconds.</summary>
public record RapidChangeSettings(bool HasCover, int FrontOpenUs, int FrontCloseUs, int BackOpenUs, int BackCloseUs,
                                  int MoveMs, bool InvertTls, bool InvertIr, int FilterMs,
                                  // Whether each sensor is fitted and used; null when the firmware predates the setting.
                                  bool? EnableTls = null, bool? EnableIr = null,
                                  // Minutes with no wake before it hibernates by itself (0 = never); null on older firmware.
                                  int? HibernateMin = null);
/// <summary>
/// RapidChangeATC Air power saving. Hibernating: deep sleep, off the air until
/// its button is pressed (or WakeAt, Unix ms, 0 = button only). Why is the
/// board's own reason: host, button, nolink, nohost, idle, lowbatt, unpaired.
/// Quiet*: the daily time ncSender hibernates it, "HH:mm" local.
/// </summary>
public record RapidChangePowerInfo(bool Hibernating, string? Why, long WakeAt, bool QuietEnabled, string QuietStart, string QuietWake);
public record RapidChangeQuietRequest(bool Enabled, string? Start, string? Wake);
/// <summary>RapidChangeATC Air: which of its two sensors are in use.</summary>
public record RapidChangeSensors(bool Tls, bool Ir);
/// <summary>Only the fields present are changed. A servo needs both of its positions.</summary>
public record RapidChangeSettingsRequest(bool? HasCover, int? FrontOpenUs, int? FrontCloseUs, int? BackOpenUs, int? BackCloseUs,
                                         int? MoveMs, bool? InvertTls, bool? InvertIr, int? FilterMs,
                                         bool? EnableTls = null, bool? EnableIr = null, int? HibernateMin = null);
/// <summary>Move one cover servo ("F" front, "B" back) to a pulse width now, for calibration.</summary>
public record RapidChangeServoGoRequest(string Servo, int Us);
public record RapidChangeCoverRequest(bool Open);

/// <summary>
/// <paramref name="NeedsInstallationId"/> means the store has never seen this
/// device, so the view should ask for an Installation ID and try again.
/// </summary>
public record AccessoryActivateResponse(bool Success, bool NeedsInstallationId, string? Error);

/// <summary>Reply to POST /api/accessories/{id}/pair. Radio: a pairing window was opened on an attached Wireless USB or Receiver.</summary>
public record AccessoryPairResponse(bool Radio);

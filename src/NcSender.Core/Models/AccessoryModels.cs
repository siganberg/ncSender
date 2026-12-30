namespace NcSender.Core.Models;

/// <summary>
/// One ncSender accessory as the Accessories view sees it: what it is, how it
/// is reached, whether it is licensed, and what firmware it has against what is
/// available.
/// </summary>
public class AccessoryInfo
{
    /// <summary>Stable id, matching the factory catalogue ("wireless-usb", "pendant", …).</summary>
    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    /// <summary>
    /// How the host reaches it: "usb" or "wireless". The Wireless USB is always
    /// "usb" — it is the thing that provides wireless, so it can never be on the
    /// far side of its own radio.
    /// </summary>
    public string Transport { get; set; } = "usb";

    public bool Connected { get; set; }

    /// <summary>Null when the device has not told us, rather than guessing false.</summary>
    public bool? Licensed { get; set; }

    public string DeviceId { get; set; } = "";

    /// <summary>Firmware on the device now, or "" if it has not reported one.</summary>
    public string CurrentVersion { get; set; } = "";

    /// <summary>Newest published release, or "" if the check has not run or failed.</summary>
    public string LatestVersion { get; set; } = "";

    public bool UpdateAvailable { get; set; }

    /// <summary>Asset to push when updating. Empty when there is nothing to offer.</summary>
    public string DownloadUrl { get; set; } = "";

    /// <summary>Why the release check could not answer, for the UI to show plainly.</summary>
    public string? UpdateCheckError { get; set; }

    /// <summary>
    /// Short label for hardware not yet on sale ("Coming Soon", "Not
    /// available"), or null once it ships.
    /// </summary>
    public string? Availability { get; set; }

    /// <summary>Companion plugin carrying this device's settings, if any.</summary>
    public string? PluginName { get; set; }

    /// <summary>
    /// Filename prefix of this device's firmware, e.g. "firmware_ncprobe_v".
    /// The view checks a hand-picked file against it before flashing: most of
    /// these devices are the same ESP32-S3, so a mismatched image passes every
    /// check the device itself makes and boots as the wrong product.
    /// </summary>
    public string AssetPrefix { get; set; } = "";

    /// <summary>
    /// Null for a device with no battery reading. "battery", "charging",
    /// "full" (charging and at the top of the curve) or "usb" (a cable, no
    /// cell reading, so no level).
    /// </summary>
    public string? BatteryState { get; set; }

    /// <summary>Charge 0-100. While charging it reads high, so it is a guide only.</summary>
    public int? BatteryPercent { get; set; }

    /// <summary>Smoothed cell voltage behind <see cref="BatteryPercent"/>.</summary>
    public int? BatteryMv { get; set; }

    /// <summary>Below the low threshold on battery; never set while charging.</summary>
    public bool BatteryLow { get; set; }

    /// <summary>
    /// On a USB cable and able to start pairing when told to over it, so the
    /// view can offer Pair / Re-pair without the accessory's own button.
    /// </summary>
    public bool CanPair { get; set; }

    /// <summary>
    /// Wireless probes only: true when the receiver is set to ignore this probe
    /// (its contact and lost-signal state no longer reach the controller's probe
    /// input). Null when it does not apply, or the cabled radio cannot do it
    /// (the Wireless USB, or receiver firmware from before the setting).
    /// </summary>
    public bool? ProbeIgnored { get; set; }
    /// <summary>
    /// 3D Wireless Probe: true when the probe is set for a normally closed
    /// contact (opening it triggers). Kept on the probe. Null when it does not
    /// apply or the probe firmware predates the setting ($STATUS has no inv=).
    /// </summary>
    public bool? ProbeNormallyClosed { get; set; }
    /// <summary>Wireless Receiver wired inputs 1 and 2: inverted or not. Null when the receiver is not cabled or its firmware predates INV=.</summary>
    public List<bool>? InputInverted { get; set; }
    /// <summary>Wireless Receiver wired inputs 1 and 2: internal pull-up on or off, for sensors that only pull to ground. Null when the receiver is not cabled or its firmware predates PU=.</summary>
    public List<bool>? InputPullUp { get; set; }
    /// <summary>Wireless Receiver radio power in dBm, kept on the receiver. Null when the receiver is not cabled or its firmware predates the setting.</summary>
    public int? RadioPower { get; set; }
    /// <summary>Highest radio power in dBm this receiver's board has not failed at. Null when its firmware does not test the board.</summary>
    public int? RadioPowerMax { get; set; }
}

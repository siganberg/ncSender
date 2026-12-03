using NcSender.Core.Models;

namespace NcSender.Core.Interfaces;

public interface IProtocolHandler
{
    string Name { get; }

    /// <summary>
    /// Protocol key used for cache directories (e.g. "grblhal", "fluidnc").
    /// </summary>
    string CacheKey { get; }

    /// <summary>
    /// Returns true if this handler recognizes the greeting line.
    /// </summary>
    bool MatchesGreeting(string line);

    /// <summary>
    /// Returns init commands to send after the first status report is received.
    /// </summary>
    string[] GetInitCommands();

    /// <summary>
    /// Optional real-time byte to request a full status report on connect (e.g. 0x87 for grblHAL).
    /// Returns null if not supported.
    /// </summary>
    byte? FullStatusRequestByte => null;

    /// <summary>
    /// The command to fetch alarm codes from the controller.
    /// </summary>
    string AlarmFetchCommand { get; }

    /// <summary>
    /// Parse an alarm data line. Returns (id, description) or null if not an alarm line.
    /// </summary>
    (string Id, string Description)? ParseAlarmLine(string line);

    /// <summary>
    /// The command to fetch error codes from the controller. Null if not supported.
    /// </summary>
    string? ErrorFetchCommand => null;

    /// <summary>
    /// Parse an error code data line (e.g. [ERRORCODE:N||description]).
    /// Returns (id, description) or null if not an error line.
    /// </summary>
    (string Id, string Description)? ParseErrorLine(string line) => null;

    /// <summary>
    /// Normalize the Pn (pin state) string after status report parsing.
    /// Allows protocol-specific mapping of probe/TLS indicators.
    /// </summary>
    string NormalizePinState(string pn, int activeProbe, int tlsIndex = 0, int probeCount = 0);

    /// <summary>
    /// Whether this protocol supports dynamic setting enumeration ($EG, $ES, $ESH).
    /// If false, <see cref="StaticSettingDefinitions"/> provides the metadata.
    /// </summary>
    bool SupportsSettingEnumeration => true;

    /// <summary>
    /// Whether the controller keeps its settings in a config file the Config
    /// tab can edit (FluidNC config.yaml over HTTP).
    /// </summary>
    bool SupportsConfigFile => false;

    /// <summary>
    /// Whether the controller understands override control (M51) and the
    /// #&lt;_speed_override&gt; parameter. Tool changer plugins use it to hold the
    /// spindle override at 100% during load/unload; a controller without it
    /// rejects the line, which stops the tool change.
    /// </summary>
    bool SupportsOverrideControl => true;

    /// <summary>
    /// Post-process the status report after all fields are parsed.
    /// Used for protocol-specific state inference (e.g. homing detection).
    /// </summary>
    void PostProcessStatus(MachineState state, string previousStatus) { }

    /// <summary>
    /// Try to handle a controller-specific data line (e.g. [PARAM:...], [AXS:...]).
    /// Returns true if the line was handled and should not be processed further.
    /// </summary>
    bool TryHandleData(string line, MachineState state, out bool stateChanged);

    /// <summary>
    /// Parse an error line and return the error code and message.
    /// Returns true if this handler recognized the error format.
    /// </summary>
    bool TryParseError(string line, out int? errorCode, out string errorMessage);

    /// <summary>
    /// Returns true if the given command requires a $G refresh to detect state changes
    /// (e.g. workspace switches on protocols that don't report WCS in status reports).
    /// </summary>
    bool NeedsGCodeStateRefresh(string command) => false;

    /// <summary>
    /// True when the controller answers $# only while idle. Classic Grbl
    /// rejects it with error:8 during a move, so the offset re-read after a
    /// G10 waits for the machine to stop.
    /// </summary>
    bool OffsetsReadableOnlyWhenIdle => false;

    /// <summary>
    /// The controller reports lengths in inches when its $13 is 1, and nothing
    /// else converts them: ncSender reads $13 and converts reports to mm.
    /// </summary>
    bool ReportsInchesWhenSet => false;

    /// <summary>
    /// Returns true if the command does NOT send an "ok" reply — the controller
    /// either reboots, disconnects, or otherwise drops the line into the void
    /// (e.g. grblHAL $REBOOT). The queue consumer writes the bytes and then
    /// completes the command immediately instead of waiting forever.
    /// </summary>
    bool IsFireAndForget(string command) => false;

    /// <summary>
    /// A translator every queued line passes through just before it is written,
    /// for controllers that can't run what the rest of ncSender sends, and that
    /// corrects what they report, so everything else only sees grblHAL (classic
    /// Grbl has no expressions, parameters, o-words or M6; FluidNC reports
    /// differently and lacks a few grblHAL codes). Null means lines go out as
    /// they are: grblHAL.
    /// </summary>
    IGcodeTranslator? CreateTranslator(Func<MachineState> state) => null;

    /// <summary>
    /// Alarm descriptions for a controller that can't list its own (no $EA).
    /// Null means they are fetched with <see cref="AlarmFetchCommand"/>.
    /// </summary>
    IReadOnlyDictionary<string, string>? StaticAlarmDescriptions => null;

    /// <summary>
    /// Setting names, units and types for a controller with a fixed settings
    /// list it can't describe itself (no $ES). Null means there is no Firmware
    /// tab unless <see cref="SupportsSettingEnumeration"/> is set.
    /// </summary>
    IReadOnlyDictionary<int, FirmwareSetting>? StaticSettingDefinitions => null;

    /// <summary>
    /// When a data line proves the controller is really another protocol (a
    /// grblHAL build announcing itself with the classic Grbl greeting answers
    /// $I with [NEWOPT:...]), the <see cref="CacheKey"/> of the protocol to
    /// switch to. Null keeps this one.
    /// </summary>
    string? RedirectProtocol(string line) => null;
}

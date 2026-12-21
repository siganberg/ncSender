using NcSender.Server.Plugins;
using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using NcSender.Core.Models;
using NcSender.Server.Infrastructure;

namespace NcSender.Server.Accessories;

/// <summary>
/// The ncRapidChangeAir: the wireless board in a RapidChange ATC magazine. It
/// reads the tool setter and the IR beam and drives the two dust cover servos.
/// Its settings live on the device; this reads and writes them over whichever
/// link reaches it (its cable, or the radio), for the Accessories view.
///
/// Nothing here moves the cover by itself: a servo only moves when the
/// operator presses a button for it.
/// </summary>
[System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL2026:RequiresUnreferencedCode",
    Justification = "Request Delegate Generator handles endpoint AOT compatibility")]
[System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050:RequiresDynamicCode",
    Justification = "Request Delegate Generator handles endpoint AOT compatibility")]
public static class NcRapidChange
{
    /// <summary>Device tag, accessory id and radio peer name.</summary>
    public const string Id = "ncrapidchange";

    public const int ServoMinUs = 500;
    public const int ServoMaxUs = 2500;
    public const int MoveMinMs = 100;
    public const int MoveMaxMs = 5000;
    public const int FilterMaxMs = 50;

    private const int ReadTimeoutMs = 900;
    // A change is written to flash on the device before it answers.
    private const int WriteTimeoutMs = 2500;
    private const string Resting = "The RapidChangeATC Air is in low power. Wake it to read its settings.";
    // What was last read, for when it rests and is not asked.
    private static bool? _lastHasCover;   // null until read
    internal static bool? LastHasCover => _lastHasCover;

    /// <summary>The cover as an output in Settings > Auxiliary Outputs:
    /// "(PLUGIN:ncrapidchange:out cover 1)" opens it, "… 0)" closes it.
    /// Registered by <see cref="RapidChangePower"/> while the board is paired.</summary>
    public const string CoverOutputId = "cover";
    public const string CoverOutputName = "RapidChangeATC Air Cover";
    private static (bool Tls, bool Ir) _lastEnabled = (true, true);
    private const int WakeAnswerMs = 5000;   // at rest it listens once every 2 s
    private const string NoAnswer = "The RapidChangeATC Air did not answer. Check that it is on, and paired or cabled.";

    private static async Task<string> AskAsync(AccessoryService svc, string command, string prefix, int timeoutMs)
    {
        var reply = await svc.QueryPeerAsync(Id, command,
            l => l.StartsWith(prefix, StringComparison.Ordinal), timeoutMs).ConfigureAwait(false);
        // Name the command: an older firmware answers some and not others.
        return reply ?? throw new InvalidOperationException(
            $"The RapidChangeATC Air did not answer {prefix.TrimEnd(':')}. Check that it is on, and that its firmware is current.");
    }

    /// <summary>
    /// What the sensors and the cover read now. Asked with the two short
    /// commands, not $STATUS: that answer is too long for the board's USB
    /// buffer, arrives cut off, and takes the next answer with it.
    /// Null when the device does not answer.
    /// </summary>
    public static async Task<RapidChangeState?> ReadStateAsync(AccessoryService svc)
    {
        var frame = await svc.QueryPeerAsync(Id, "status",
            l => StateFrame(l) is not null, ReadTimeoutMs).ConfigureAwait(false);
        if (frame is null) return null;
        var cover = await svc.QueryPeerAsync(Id, "$COVER",
            l => l.StartsWith("$COVER:", StringComparison.Ordinal), ReadTimeoutMs).ConfigureAwait(false);
        return cover is null ? null : ParseState(StateFrame(frame)!, cover);
    }

    /// <summary>
    /// The answer to "status": the state frame "&lt;digit&gt;:S:&lt;seq&gt;:R" (tagged
    /// "@ncrapidchange " on the cable, bare over the radio) or "$SLEEP" in low
    /// power. Null for any other line.
    /// </summary>
    internal static string? StateFrame(string line)
    {
        const string tag = "@" + Id + " ";
        var payload = line.StartsWith(tag, StringComparison.OrdinalIgnoreCase) ? line[tag.Length..] : line;
        if (payload == "$SLEEP") return payload;
        return payload.Length > 3 && payload[0] is >= '0' and <= '3' && payload.AsSpan(1, 3).SequenceEqual(":S:")
            ? payload : null;
    }

    /// <summary>A state frame of any kind ("2:S:41:R", tagged or not): the board is awake and reading its sensors.</summary>
    internal static bool IsAwakeFrame(string line)
    {
        const string tag = "@" + Id + " ";
        var payload = line.StartsWith(tag, StringComparison.OrdinalIgnoreCase) ? line[tag.Length..] : line;
        return NcSender.Server.Dongle.DongleDeviceService.FrameBits(payload) is not null;
    }

    /// <summary>
    /// The answer to "wake": a state frame that is not a heartbeat. The board
    /// sends it at once when its cover is open, and after the move when it had
    /// to open it; a heartbeat already on its way would pass too early.
    /// </summary>
    internal static bool IsWakeAnswer(string line)
    {
        const string tag = "@" + Id + " ";
        var payload = line.StartsWith(tag, StringComparison.OrdinalIgnoreCase) ? line[tag.Length..] : line;
        return IsAwakeFrame(payload) && !NcSender.Server.Dongle.DongleDeviceService.IsHeartbeat(payload);
    }

    // frame: "2:S:41:R" (bit0 = tool setter, bit1 = IR beam) or "$SLEEP"; cover: "$COVER:1 open".
    internal static RapidChangeState ParseState(string frame, string cover)
    {
        var awake = frame != "$SLEEP";
        var bits = awake ? frame[0] - '0' : 0;
        return new RapidChangeState((bits & 1) != 0, (bits & 2) != 0,
                                    cover.EndsWith(" open", StringComparison.Ordinal), ParseHasCover(cover), awake);
    }

    public static async Task<RapidChangeSettings> ReadSettingsAsync(AccessoryService svc)
    {
        // One at a time: the radio carries one question and its answer.
        var cover = await AskAsync(svc, "$COVER", "$COVER:", ReadTimeoutMs).ConfigureAwait(false);
        var front = ParseServo(await AskAsync(svc, "$SERVO:F", "$SERVO:", ReadTimeoutMs).ConfigureAwait(false));
        var back = ParseServo(await AskAsync(svc, "$SERVO:B", "$SERVO:", ReadTimeoutMs).ConfigureAwait(false));
        var move = ParseInt(await AskAsync(svc, "$MOVE", "$MOVE:", ReadTimeoutMs).ConfigureAwait(false), "$MOVE:");
        var inv = ParseInvert(await AskAsync(svc, "$INV", "$INV:", ReadTimeoutMs).ConfigureAwait(false));
        var filter = ParseInt(await AskAsync(svc, "$FILTER", "$FILTER:", ReadTimeoutMs).ConfigureAwait(false), "$FILTER:");
        var en = await ReadEnabledAsync(svc).ConfigureAwait(false);
        // "$HIB" -> "$HIB:<min>"; no answer on a firmware without hibernation.
        var hib = await svc.QueryPeerAsync(Id, "$HIB",
            l => l.StartsWith("$HIB:", StringComparison.Ordinal), ReadTimeoutMs).ConfigureAwait(false);
        return new RapidChangeSettings(ParseHasCover(cover), front.Open, front.Close, back.Open, back.Close,
                                       move, inv.Tls, inv.Ir, filter, en?.Tls, en?.Ir, ParseHibernateMin(hib));
    }

    /// <summary>
    /// Which sensors are in use: "$EN" answers "$EN:&lt;tls&gt;:&lt;ir&gt;" (1 = enabled).
    /// Not every changer has a tool setter or an IR beam; one turned off always
    /// reads idle. Null on a firmware without the setting: both are in use.
    /// </summary>
    public static async Task<(bool Tls, bool Ir)?> ReadEnabledAsync(AccessoryService svc)
    {
        var reply = await svc.QueryPeerAsync(Id, "$EN",
            l => l.StartsWith("$EN:", StringComparison.Ordinal), ReadTimeoutMs).ConfigureAwait(false);
        return ParseEnabled(reply);
    }

    internal const int HibernateMaxMin = 10080;

    // "$HIB:240" -> 240; null for no answer or anything else.
    internal static int? ParseHibernateMin(string? reply) =>
        reply is not null && reply.StartsWith("$HIB:", StringComparison.Ordinal)
        && int.TryParse(reply["$HIB:".Length..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var min)
        && min is >= 0 and <= HibernateMaxMin ? min : null;

    // "$EN:1:0" -> (true, false); null for no answer or anything else.
    internal static (bool Tls, bool Ir)? ParseEnabled(string? reply)
    {
        var parts = reply?.Split(':');
        if (parts is not { Length: 3 } || parts[0] != "$EN") return null;
        var (tls, ir) = (parts[1].Trim(), parts[2].Trim());
        return tls is "0" or "1" && ir is "0" or "1" ? (tls == "1", ir == "1") : null;
    }

    // "$COVER:1 open" -> true.
    internal static bool ParseHasCover(string reply) =>
        reply.Length > "$COVER:".Length && reply["$COVER:".Length] == '1';

    // "$SERVO:F:2000:1000" -> (2000, 1000).
    internal static (int Open, int Close) ParseServo(string reply)
    {
        var parts = reply.Split(':');
        if (parts.Length == 4
            && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var open)
            && int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out var close))
            return (open, close);
        throw new InvalidOperationException($"Unexpected answer from the RapidChangeATC Air: {reply}");
    }

    // "$INV:1:0" -> (true, false). 1 = that sensor pulls its line low when triggered.
    internal static (bool Tls, bool Ir) ParseInvert(string reply)
    {
        var parts = reply.Split(':');
        if (parts.Length == 3) return (parts[1].Trim() == "1", parts[2].Trim() == "1");
        throw new InvalidOperationException($"Unexpected answer from the RapidChangeATC Air: {reply}");
    }

    internal static int ParseInt(string reply, string prefix) =>
        int.TryParse(reply[prefix.Length..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var v)
            ? v
            : throw new InvalidOperationException($"Unexpected answer from the RapidChangeATC Air: {reply}");

    /// <summary>
    /// What is wrong with a change, or null when it can be sent. Checked before
    /// anything goes to the device, so a bad value changes nothing.
    /// </summary>
    internal static string? Validate(RapidChangeSettingsRequest req)
    {
        static bool ServoOk(int? us) => us is null or (>= ServoMinUs and <= ServoMaxUs);
        if (!ServoOk(req.FrontOpenUs) || !ServoOk(req.FrontCloseUs) || !ServoOk(req.BackOpenUs) || !ServoOk(req.BackCloseUs))
            return $"A servo position must be {ServoMinUs} to {ServoMaxUs}";
        if ((req.FrontOpenUs is null) != (req.FrontCloseUs is null) || (req.BackOpenUs is null) != (req.BackCloseUs is null))
            return "A servo needs both its open and its closed position";
        if (req.MoveMs is < MoveMinMs or > MoveMaxMs) return $"Travel time must be {MoveMinMs} to {MoveMaxMs} ms";
        if (req.FilterMs is < 0 or > FilterMaxMs) return $"The filter must be 0 to {FilterMaxMs} ms";
        if (req.HibernateMin is < 0 or > HibernateMaxMin) return $"Hibernate after must be 0 to {HibernateMaxMin} minutes";
        return null;
    }

    /// <summary>Apply the fields present, then read everything back.</summary>
    public static async Task<RapidChangeSettings> UpdateAsync(AccessoryService svc, RapidChangeSettingsRequest req)
    {
        if (Validate(req) is { } problem) throw new InvalidOperationException(problem);

        static string N(int v) => v.ToString(CultureInfo.InvariantCulture);

        if (req.HasCover is { } hasCover)
            await AskAsync(svc, $"$COVER:{(hasCover ? 1 : 0)}", "$COVER:", WriteTimeoutMs).ConfigureAwait(false);
        if (req.FrontOpenUs is { } fo && req.FrontCloseUs is { } fc)
            RequireServoOk(await AskAsync(svc, $"$SERVO:F:{N(fo)}:{N(fc)}", "$SERVO:", WriteTimeoutMs).ConfigureAwait(false));
        if (req.BackOpenUs is { } bo && req.BackCloseUs is { } bc)
            RequireServoOk(await AskAsync(svc, $"$SERVO:B:{N(bo)}:{N(bc)}", "$SERVO:", WriteTimeoutMs).ConfigureAwait(false));
        if (req.MoveMs is { } move)
            await AskAsync(svc, $"$MOVE:{N(move)}", "$MOVE:", WriteTimeoutMs).ConfigureAwait(false);
        if (req.InvertTls is not null || req.InvertIr is not null)
        {
            // The device takes both at once; keep the one that was not sent.
            var cur = ParseInvert(await AskAsync(svc, "$INV", "$INV:", ReadTimeoutMs).ConfigureAwait(false));
            var tls = req.InvertTls ?? cur.Tls;
            var ir = req.InvertIr ?? cur.Ir;
            await AskAsync(svc, $"$INV:{(tls ? 1 : 0)}:{(ir ? 1 : 0)}", "$INV:", WriteTimeoutMs).ConfigureAwait(false);
        }
        if (req.EnableTls is not null || req.EnableIr is not null)
        {
            var cur = await ReadEnabledAsync(svc).ConfigureAwait(false)
                ?? throw new InvalidOperationException("This RapidChangeATC Air's firmware cannot turn a sensor off. Update it from Accessories.");
            var tls = req.EnableTls ?? cur.Tls;
            var ir = req.EnableIr ?? cur.Ir;
            await AskAsync(svc, $"$EN:{(tls ? 1 : 0)}:{(ir ? 1 : 0)}", "$EN:", WriteTimeoutMs).ConfigureAwait(false);
        }
        if (req.HibernateMin is { } hibMin)
            await AskAsync(svc, $"$HIB:{N(hibMin)}", "$HIB:", WriteTimeoutMs).ConfigureAwait(false);
        if (req.FilterMs is { } filter)
            await AskAsync(svc, $"$FILTER:{N(filter)}", "$FILTER:", WriteTimeoutMs).ConfigureAwait(false);

        return await ReadSettingsAsync(svc).ConfigureAwait(false);
    }

    private static void RequireServoOk(string reply)
    {
        if (reply.StartsWith("$SERVO:ERR", StringComparison.Ordinal))
            throw new InvalidOperationException($"The RapidChangeATC Air refused the servo setting: {reply["$SERVO:ERR".Length..].Trim()}");
    }

    /// <summary>Move one servo to a pulse width now. Refused by the device while it has no cover set.</summary>
    public static async Task ServoGoAsync(AccessoryService svc, string servo, int us)
    {
        var which = servo.Trim().ToUpperInvariant();
        if (which is not ("F" or "B")) throw new InvalidOperationException("Servo must be F (front) or B (back)");
        if (us is < ServoMinUs or > ServoMaxUs)
            throw new InvalidOperationException($"A servo position must be {ServoMinUs} to {ServoMaxUs}");
        var reply = await AskAsync(svc, $"$SERVO:{which}:GO:{us.ToString(CultureInfo.InvariantCulture)}",
            "$SERVO:", WriteTimeoutMs).ConfigureAwait(false);
        if (reply.StartsWith("$SERVO:ERR", StringComparison.Ordinal))
            throw new InvalidOperationException("Turn on \"Has a dust cover\" before moving a servo.");
    }

    /// <summary>Open or close the cover, to the saved positions.</summary>
    public static async Task MoveCoverAsync(AccessoryService svc, bool open)
    {
        var reply = await AskAsync(svc, open ? "cover:open" : "cover:close", "$COVER:", WriteTimeoutMs).ConfigureAwait(false);
        if (reply.StartsWith("$COVER:disabled", StringComparison.Ordinal))
            throw new InvalidOperationException("Turn on \"Has a dust cover\" before moving the cover.");
    }

    public static void Map(IEndpointRouteBuilder app)
    {
        const string root = "/api/accessories/" + Id;

        static IResult Unreachable(string message) =>
            Results.Json(new ApiError(message), NcSenderJsonContext.Default.ApiError, statusCode: 503);

        app.MapGet(root + "/state", async (AccessoryService svc, RapidChangePower power, PluginOutputRegistry outputs) =>
        {
            // Resting over the radio: nothing is asked. It listens once every
            // two seconds and holds only a few lines, so a page polling it
            // would push a real command (a wake) out.
            if (!power.CanAsk) return Results.Ok(new RapidChangeState(false, false, false, _lastHasCover, false));
            var state = await ReadStateAsync(svc);
            if (state is not null)
            {
                _lastHasCover = state.HasCover;
                outputs.SetState(Id, CoverOutputId, state.CoverOpen);
            }
            return state is null ? Unreachable(NoAnswer) : Results.Ok(state);
        });

        // Which sensors are in use, for the toolbar's Pins list: one question, not the whole settings read.
        app.MapGet(root + "/sensors", async (AccessoryService svc, RapidChangePower power) =>
        {
            if (!power.CanAsk) return Results.Ok(new RapidChangeSensors(_lastEnabled.Tls, _lastEnabled.Ir));
            var en = await ReadEnabledAsync(svc);
            if (en is { } known) _lastEnabled = known;
            return Results.Ok(new RapidChangeSensors(en?.Tls ?? true, en?.Ir ?? true));
        });

        // Settings are only answered reliably by a board that is awake: over
        // the radio a resting one takes a few lines per poll and may drop the
        // rest. Reading waits for a wake; a change wakes it (for 30 s).
        app.MapGet(root + "/settings", async (AccessoryService svc, RapidChangePower power) =>
        {
            if (!power.CanAsk) return Unreachable(Resting);
            try
            {
                var s = await ReadSettingsAsync(svc);
                _lastHasCover = s.HasCover;
                return Results.Ok(s);
            }
            catch (InvalidOperationException ex) { return Unreachable(ex.Message); }
        });

        app.MapPost(root + "/settings", async (RapidChangeSettingsRequest req, AccessoryService svc, RapidChangePower power) =>
        {
            if (!power.CanAsk && !await power.EnsureAwakeAsync()) return Unreachable(NoAnswer);
            try
            {
                var s = await UpdateAsync(svc, req);
                _lastHasCover = s.HasCover;
                return Results.Ok(s);
            }
            catch (InvalidOperationException ex) { return Results.BadRequest(new ApiError(ex.Message)); }
        });

        app.MapPost(root + "/servo-go", async (RapidChangeServoGoRequest req, AccessoryService svc) =>
        {
            try { await ServoGoAsync(svc, req.Servo ?? "", req.Us); }
            catch (InvalidOperationException ex) { return Results.BadRequest(new ApiError(ex.Message)); }
            return Results.Ok();
        });

        // Wake from the page: awake for 30 s of idle, then it rests by itself.
        app.MapPost(root + "/wake", async (RapidChangePower power) =>
            await power.ManualWakeAsync() ? Results.Ok() : Unreachable(NoAnswer));

        app.MapGet(root + "/power", (RapidChangePower power) => Results.Ok(power.Info()));
        app.MapPost(root + "/quiet", async (RapidChangeQuietRequest req, RapidChangePower power) =>
        {
            try { await power.SetQuietAsync(req.Enabled, req.Start, req.Wake); }
            catch (InvalidOperationException ex) { return Results.BadRequest(new ApiError(ex.Message)); }
            return Results.Ok(power.Info());
        });

        // Deep sleep: off the air until its button is pressed. Only on battery;
        // on a cable the board refuses ("$HIBERNATE:USB").
        app.MapPost(root + "/hibernate", async (AccessoryService svc) =>
        {
            var reply = await svc.QueryPeerAsync(Id, "hibernate",
                l => l.Contains("$HIBERNATE", StringComparison.Ordinal), WakeAnswerMs);
            if (reply is null) return Unreachable(NoAnswer);
            return reply.Contains("$HIBERNATE:USB", StringComparison.Ordinal)
                ? Results.BadRequest(new ApiError("It only hibernates on battery. Unplug its USB cable first."))
                : Results.Ok();
        });

        // A resting board is woken first, so the toggle works from low power too.
        app.MapPost(root + "/cover", async (RapidChangeCoverRequest req, AccessoryService svc, RapidChangePower power, PluginOutputRegistry outputs) =>
        {
            if (!power.CanAsk && !await power.EnsureAwakeAsync()) return Unreachable(NoAnswer);
            try
            {
                await MoveCoverAsync(svc, req.Open);
                outputs.SetState(Id, CoverOutputId, req.Open);
            }
            catch (InvalidOperationException ex) { return Results.BadRequest(new ApiError(ex.Message)); }
            return Results.Ok();
        });
    }
}

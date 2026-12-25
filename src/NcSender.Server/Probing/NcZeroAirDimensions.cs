using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NcSender.Server.Probing;

/// <summary>
/// The sizes of one ncZeroAir Probe that its routines depend on, in mm, all
/// measured from the faces that touch the material: the seat (the material's
/// top) and the lip's two inner faces (the material's edges).
///
/// Side A and side B are the probe's own two lip sides. With the probe on a
/// front-left corner, side A is the lip on the left (along X) and side B the
/// one at the front (along Y); on a back-right corner it is the same, and on
/// the other two corners the probe is turned a quarter, so they swap.
/// </summary>
public sealed record NcZeroAirDimensions(
    double Top, double Floor, double CentreA, double CentreB, double SideA, double SideB)
{
    /// <summary>The drawing's sizes: what an uncalibrated probe uses.</summary>
    public static readonly NcZeroAirDimensions Nominal = new(25, 5, 20, 20, 10, 10);

    /// <summary>Further than this from the drawing is a wrong reading, not a probe.</summary>
    public const double Tolerance = 1.5;

    /// <summary>The settings key of the saved calibration.</summary>
    public const string SettingKey = "probe.nczeroair.calibration";

    private static readonly string[] Keys = ["top", "floor", "centreA", "centreB", "sideA", "sideB"];

    private double[] Values => [Top, Floor, CentreA, CentreB, SideA, SideB];

    /// <summary>The first size further from the drawing than the tolerance, or null.</summary>
    public string? OutOfRange()
    {
        var mine = Values;
        var nominal = Nominal.Values;
        for (var i = 0; i < mine.Length; i++)
            if (!(Math.Abs(mine[i] - nominal[i]) <= Tolerance)) return Keys[i];
        return null;
    }

    private static bool SideAIsX(string corner) => corner is "BottomLeft" or "TopRight";

    /// <summary>Hole centre to the material's edges, for a probe on this corner.</summary>
    public (double X, double Y) Centre(string corner) => SideAIsX(corner) ? (CentreA, CentreB) : (CentreB, CentreA);

    /// <summary>Outer faces beyond the material's edges, for a probe on this corner.</summary>
    public (double X, double Y) Side(string corner) => SideAIsX(corner) ? (SideA, SideB) : (SideB, SideA);

    // One axis alone does not say which corner the probe is on, so which lip
    // side faces it is unknown: the two are within hundredths, take the middle.
    public double CentreEither => (CentreA + CentreB) / 2;
    public double SideEither => (SideA + SideB) / 2;

    /// <summary>The saved calibration, or the drawing's sizes when there is none or it is not believable.</summary>
    public static NcZeroAirDimensions FromSetting(JsonObject? saved)
    {
        if (saved is null) return Nominal;
        var v = new double[Keys.Length];
        for (var i = 0; i < Keys.Length; i++)
        {
            if (saved[Keys[i]] is not JsonValue value || !value.TryGetValue<double>(out v[i])) return Nominal;
        }
        var dims = new NcZeroAirDimensions(v[0], v[1], v[2], v[3], v[4], v[5]);
        return dims.OutOfRange() is null ? dims : Nominal;
    }

    /// <summary>The sizes a probe run carries in its options (see <see cref="AddTo"/>).</summary>
    public static NcZeroAirDimensions FromOptions(Dictionary<string, JsonElement> options)
    {
        if (!options.TryGetValue(OptionKey, out var json) || json.ValueKind != JsonValueKind.String) return Nominal;
        var parts = json.GetString()!.Split(',');
        var v = new double[Keys.Length];
        if (parts.Length != v.Length) return Nominal;
        for (var i = 0; i < v.Length; i++)
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return Nominal;
        var dims = new NcZeroAirDimensions(v[0], v[1], v[2], v[3], v[4], v[5]);
        return dims.OutOfRange() is null ? dims : Nominal;
    }

    public void AddTo(Dictionary<string, JsonElement> options) =>
        options[OptionKey] = JsonSerializer.SerializeToElement(
            string.Join(',', Values.Select(x => x.ToString("0.####", CultureInfo.InvariantCulture))),
            Infrastructure.NcSenderJsonContext.Default.String);

    private const string OptionKey = "ncZeroAirDimensions";
}

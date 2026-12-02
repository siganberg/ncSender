using System.Globalization;

namespace NcSender.Server.Probing.Strategies;

/// <summary>
/// The Carbide 3D BitZero V2: a 58 x 58 mm plate, 13.42 mm thick, that hooks
/// over a corner of the material by a lip on two sides. The corner it hooks has
/// a round ear with a 14.7 mm bore, and the bore's centre is right over the
/// material's corner.
///
/// So the tool touches the bore's wall on four sides; the middle of each pair
/// is the bore's centre whatever the tool's diameter, and that centre is X0 Y0.
/// For XYZ the tool does the bore first, lifts out, moves diagonally onto the
/// plate and touches its top. For Z alone the probe is turned upside down and
/// laid on top of the material: the tool touches its flat underside, which is
/// the plate's thickness above the material either way up.
/// X or Y alone uses the lip's flat outer side like a touch plate, with the
/// tool's diameter given.
///
/// Sizes are from a reverse-engineered model of the probe.
/// </summary>
public static class BitZeroStrategy
{
    // The probe, in mm.
    private const double BoreDiameter = 14.7;
    /// <summary>The bore's floor is this far below the top face.</summary>
    private const double BoreDepth = 10.2;
    /// <summary>Top face above the material.</summary>
    public const double TopToMaterial = 13.42;
    /// <summary>The lip's flat outer sides are this far outside the material's edges.</summary>
    public const double SideToMaterial = 3.1;

    /// <summary>From the bore's centre onto the flat top, measured along the diagonal.</summary>
    private const double DiagonalToTop = 15;
    /// <summary>Lift out of the bore: its depth and a little more, wherever in it the tool was.</summary>
    private const double LiftOutOfBore = 15;

    /// <summary>Where the tool is left once the zero is set: this far above the top face.</summary>
    private const double ParkAboveTop = 3;

    private const double Bounce = 2;
    private const double ZBounce = 3;
    private const double SeekFeed = 300;
    private const double TouchFeed = 75;
    private const string WaitCommand = "G4 P0.1";

    /// <summary>
    /// Z alone: the probe lies upside down on the material and the tool comes
    /// down on its flat face, clear of the lip and the bore. Ends just above it.
    /// </summary>
    public static List<string> GetZProbeRoutine()
    {
        return
        [
            "(Probe Z - BitZero, upside down on the material)",
            "#<return_units> = [20 + #<_metric>]",
            "G21 G91",
            "G38.2 Z-30 F200",
            $"G0 Z{F(ZBounce)}",
            $"G38.2 Z-{F(ZBounce + 1)} F{F(TouchFeed)}",
            WaitCommand,
            $"G10 L20 Z{F(TopToMaterial)}",
            $"G0 Z{F(ParkAboveTop)}",
            "G90",
            "G[#<return_units>]"
        ];
    }

    /// <summary>
    /// Touch both walls along one axis and stop halfway between them. A chord of
    /// a circle is centred on the circle, so this is the bore's centre on that
    /// axis even when the tool starts off-centre on the other one.
    /// </summary>
    public static List<string> BuildBoreAxisSequence(string axis)
    {
        var a = axis.ToUpperInvariant();
        var register = a == "X" ? "#5061" : "#5062";
        var radius = BoreDiameter / 2;

        return
        [
            $"G38.2 {a}{F(radius + 1)} F{F(SeekFeed)}",
            $"G0 {a}{F(-Bounce)}",
            $"G38.2 {a}{F(Bounce + 1)} F{F(TouchFeed)}",
            WaitCommand,
            $"#<{a}1> = {register}",
            $"G0 {a}{F(-Bounce)}",
            $"G38.2 {a}{F(-(BoreDiameter + 1))} F{F(SeekFeed)}",
            $"G0 {a}{F(Bounce)}",
            $"G38.2 {a}{F(-(Bounce + 1))} F{F(TouchFeed)}",
            WaitCommand,
            $"#<{a}2> = {register}",
            $"G0 {a}[[#<{a}1>-#<{a}2>]/2]"
        ];
    }

    // ---- X or Y alone: the lip's flat outer side, like a touch plate ----

    public static List<string> GetXProbeRoutine(string selectedSide, double bitDiameter) =>
        StandardBlockStrategy.GetXProbeRoutine(selectedSide, SideToMaterial, bitDiameter);

    public static List<string> GetYProbeRoutine(string selectedSide, double bitDiameter) =>
        StandardBlockStrategy.GetYProbeRoutine(selectedSide, SideToMaterial, bitDiameter);

    /// <summary>
    /// XY from inside the bore. Z is not known here, so the tool is left at the
    /// bore's centre: there is no safe height to leave by.
    /// </summary>
    public static List<string> GetXYProbeRoutine(string selectedCorner)
    {
        var code = Header($"Probe XY - {selectedCorner}, BitZero bore");
        code.AddRange(BuildBoreAxisSequence("X"));
        code.AddRange(BuildBoreAxisSequence("Y"));
        code.Add("G10 L20 X0 Y0");
        code.Add("G90");
        code.Add("G[#<return_units>]");
        return code;
    }

    /// <summary>
    /// XY in the bore, then out of it, diagonally onto the plate and down onto
    /// its top for Z. Ends over X0 Y0, just above the probe: the tool never goes
    /// down to the material.
    /// </summary>
    public static List<string> GetXYZProbeRoutine(string selectedCorner)
    {
        var (x, y) = CornerSigns(selectedCorner);
        var along = Math.Round(DiagonalToTop / Math.Sqrt(2), 3);
        var code = Header($"Probe XYZ - {selectedCorner}, BitZero");

        code.AddRange(BuildBoreAxisSequence("X"));
        code.AddRange(BuildBoreAxisSequence("Y"));
        code.Add("G10 L20 X0 Y0");

        code.Add($"G0 Z{F(LiftOutOfBore)}");
        code.Add($"G0 X{F(along * x)} Y{F(along * y)}");
        code.Add($"G38.2 Z-{F(LiftOutOfBore + 5)} F200");
        code.Add($"G0 Z{F(ZBounce)}");
        code.Add($"G38.2 Z-{F(ZBounce + 1)} F{F(TouchFeed)}");
        code.Add(WaitCommand);
        code.Add($"G10 L20 Z{F(TopToMaterial)}");

        code.Add("G90");
        code.Add($"G0 Z{F(TopToMaterial + ParkAboveTop)}");
        code.Add("G0 X0 Y0");
        code.Add("G[#<return_units>]");
        return code;
    }

    private static List<string> Header(string title) =>
    [
        $"({title})",
        "#<return_units> = [20 + #<_metric>]",
        "G91 G21"
    ];

    // +1 when the corner is on the left / front: the plate then lies on the
    // positive side of the work zero.
    private static (int X, int Y) CornerSigns(string corner) =>
        (corner is "TopLeft" or "BottomLeft" ? 1 : -1,
         corner is "BottomLeft" or "BottomRight" ? 1 : -1);

    private static string F(double value) =>
        value.ToString(CultureInfo.InvariantCulture);
}

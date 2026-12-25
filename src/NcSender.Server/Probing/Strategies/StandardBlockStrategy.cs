using System.Globalization;

namespace NcSender.Server.Probing.Strategies;

public static class StandardBlockStrategy
{
    private const double ZParkHeight = 4;

    /// <summary>
    /// Clearance left above the block when traversing to X0 Y0 at the end of a
    /// cycle, on top of however far the tool was lowered to reach the sides.
    /// </summary>
    private const double ZTraverseClearance = 5;

    /// <summary>
    /// The lift that used to be hardcoded. Kept as a floor so a normal cycle
    /// retracts exactly as much as it always did.
    /// </summary>
    private const double ZTraverseMinimum = 10;

    public static List<string> GetZProbeRoutine(
        double zThickness = 15,
        double secondProbeDelay = 0.1,
        double retractDistance = 4,
        double firstProbeFeedrate = 200,
        double secondProbeFeedrate = 75)
    {
        return
        [
            "(Probe Z - Generic Block)",
            "#<return_units> = [20 + #<_metric>]",
            "G21 G91",
            $"G38.2 Z-30 F{F(firstProbeFeedrate)}",
            $"G0 Z{F(retractDistance)}",
            $"G4 P{F(secondProbeDelay)}",
            $"G38.2 Z-{F(retractDistance + 1)} F{F(secondProbeFeedrate)}",
            $"G10 L20 Z{F(zThickness)}",
            $"G0 Z{F(ZParkHeight)}",
            "G90",
            "G[#<return_units>]"
        ];
    }

    public static List<string> GetXProbeRoutine(
        string selectedSide, double xyThickness = 10, double bitDiameter = 6.35)
    {
        var bitRadius = bitDiameter / 2;
        var isLeft = selectedSide == "Left";
        var fastProbe = isLeft ? 30 : -30;
        var bounce = isLeft ? -4 : 4;
        var slowProbe = isLeft ? 5 : -5;
        var offset = isLeft ? -(xyThickness + bitRadius) : (xyThickness + bitRadius);
        var moveAway = isLeft ? -4 : 4;

        return
        [
            $"(Probe X - {selectedSide}, Generic Block, {F(bitDiameter)}mm bit)",
            "#<return_units> = [20 + #<_metric>]",
            "G10 L20 X0",
            "G91 G21",
            $"G38.2 X{F(fastProbe)} F150",
            $"G0 X{F(bounce)}",
            $"G38.2 X{F(slowProbe)} F75",
            "G4 P0.3",
            $"G10 L20 X{F(offset)}",
            $"G0 X{F(moveAway)}",
            "G90",
            "G[#<return_units>]"
        ];
    }

    public static List<string> GetYProbeRoutine(
        string selectedSide, double xyThickness = 10, double bitDiameter = 6.35)
    {
        var bitRadius = bitDiameter / 2;
        var isFront = selectedSide == "Front";
        var fastProbe = isFront ? 30 : -30;
        var bounce = isFront ? -4 : 4;
        var slowProbe = isFront ? 5 : -5;
        var offset = isFront ? -(xyThickness + bitRadius) : (xyThickness + bitRadius);
        var moveAway = isFront ? -4 : 4;

        return
        [
            $"(Probe Y - {selectedSide}, Generic Block, {F(bitDiameter)}mm bit)",
            "#<return_units> = [20 + #<_metric>]",
            "G10 L20 Y0",
            "G91 G21",
            $"G38.2 Y{F(fastProbe)} F150",
            $"G0 Y{F(bounce)}",
            $"G38.2 Y{F(slowProbe)} F75",
            "G4 P0.3",
            $"G10 L20 Y{F(offset)}",
            $"G0 Y{F(moveAway)}",
            "G90",
            "G[#<return_units>]"
        ];
    }

    /// <param name="zProbeDistance">
    /// How far below the top of the block the tool was lowered to reach the
    /// sides. Zero for a standalone XY cycle, where nothing lowered it.
    /// </param>
    /// <param name="yThickness">The block's thickness on its Y side, when it differs from X.</param>
    public static List<string> GetXYProbeRoutine(
        string selectedCorner, double xyThickness = 10,
        double bitDiameter = 6.35, bool skipPrepMove = false,
        double zProbeDistance = 0, double? edgeDistance = null, double? yThickness = null)
    {
        var bitRadius = bitDiameter / 2;
        var isLeft = selectedCorner is "TopLeft" or "BottomLeft";
        var isBottom = selectedCorner is "BottomLeft" or "BottomRight";

        var xProbe = isLeft ? 30 : -30;
        var yProbe = isBottom ? 30 : -30;
        var xRetract = isLeft ? -4 : 4;
        var yRetract = isBottom ? -4 : 4;
        var xSlow = isLeft ? 5 : -5;
        var ySlow = isBottom ? 5 : -5;
        var xOffset = isLeft ? -(xyThickness + bitRadius) : (xyThickness + bitRadius);
        var yBlock = yThickness ?? xyThickness;
        var yOffset = isBottom ? -(yBlock + bitRadius) : (yBlock + bitRadius);

        var reach = (edgeDistance ?? xyThickness) + bitDiameter + 5;
        var xMove = isLeft ? reach : -reach;
        var yMove = isBottom ? reach : -reach;

        var code = new List<string>
        {
            $"(Probe XY - {selectedCorner}, Generic Block, {F(bitDiameter)}mm bit)",
            "#<return_units> = [20 + #<_metric>]",
            "G91 G21"
        };

        if (!skipPrepMove)
        {
            code.Add($"G0 X{F(xRetract)} Y{F(yRetract)}");
            code.Add($"G0 Y{F(yMove)}");
        }

        code.Add($"G38.2 X{F(xProbe)} F150");
        code.Add($"G0 X{F(xRetract)}");
        code.Add($"G38.2 X{F(xSlow)} F75");
        code.Add("G4 P0.3");
        code.Add($"G10 L20 X{F(xOffset)}");

        code.Add($"G0 X{F(xRetract * 2)}");
        code.Add($"G0 Y{F(-yMove + yRetract)}");
        code.Add($"G0 X{F(xMove - xRetract)}");

        code.Add($"G38.2 Y{F(yProbe)} F150");
        code.Add($"G0 Y{F(yRetract)}");
        code.Add($"G38.2 Y{F(ySlow)} F75");
        code.Add("G4 P0.3");
        code.Add($"G10 L20 Y{F(yOffset)}");
        code.Add($"G0 Y{F(yRetract)}");

        // Clear the block before traversing to the corner.
        //
        // This was a flat "G0 Z10" in relative mode. In an XYZ cycle the tool is
        // sitting zProbeDistance BELOW the top of the block at this point — the
        // Z probe parks it 4mm above, then G0 Z-(zProbeDistance + 4) drops it to
        // reach the sides — so a fixed 10 leaves 10 - zProbeDistance of
        // clearance. Fine at the default 3mm, and 5mm UNDER the top of the block
        // at 15mm, which drove the tool straight through it on the way to X0 Y0.
        //
        // Derived now, the way ThreeDProbeStrategy already does it, with the old
        // value as a floor so ordinary cycles are unchanged.
        var zTraverse = Math.Max(ZTraverseMinimum, zProbeDistance + ZTraverseClearance);
        code.Add($"G0 Z{F(zTraverse)}");
        code.Add("G90 G0 X0 Y0");
        code.Add("G21");
        code.Add("G[#<return_units>]");

        return code;
    }

    public static List<string> GetXYZProbeRoutine(
        string selectedCorner, double xyThickness = 10,
        double zThickness = 15, double zProbeDistance = 3,
        double bitDiameter = 6.35, double? edgeDistance = null, double? yThickness = null)
    {
        var isLeft = selectedCorner is "TopLeft" or "BottomLeft";
        var reach = (edgeDistance ?? xyThickness) + bitDiameter + 5;
        var xMove = isLeft ? -reach : reach;

        var code = new List<string>();
        code.AddRange(GetZProbeRoutine(zThickness));

        // The Z routine put the units back (G20 on an inch setup); these
        // distances are mm. The XY routine saves the units again, so they go
        // back first.
        code.Add("G21 G91");
        code.Add($"G0 X{F(xMove)}");
        code.Add($"G0 Z-{F(zProbeDistance + ZParkHeight)}");
        code.Add("G[#<return_units>]");

        code.AddRange(GetXYProbeRoutine(selectedCorner, xyThickness, bitDiameter,
                                        skipPrepMove: true, zProbeDistance: zProbeDistance,
                                        edgeDistance: edgeDistance, yThickness: yThickness));

        return code;
    }

    private static string F(double value) =>
        value.ToString(CultureInfo.InvariantCulture);
}

using System.Globalization;

namespace NcSender.Server.Probing.Strategies;

/// <summary>
/// Touches one surface over and over with a 3D probe, backing off each time
/// until it lets go. The first touch only finds the surface, fast. It only
/// measures: no offset, zero or setting changes.
/// </summary>
public static class BacklashStrategy
{
    public static readonly IReadOnlyList<string> Approaches = ["X+", "X-", "Y+", "Y-", "Z-"];

    public const int Cycles = 10;

    private const double Search = 10;
    // Past the touch, so the probe is firmly closed when it has to open again.
    private const double Press = 0.2;
    // Also the most slack that can be measured, less the press or the clearance.
    private const double Reach = 3;
    private const double Clear = 0.5;
    private const double Park = 4;

    public static string Title(string approach) => $"(Backlash {approach})";

    public static List<string> GetRoutine(string approach)
    {
        var sign = approach[1] == '-' ? -1 : 1;
        string Move(double distance) => $"{approach[0]}{F(distance * sign)}";

        List<string> Touch(double distance, int feed) =>
        [
            $"G38.2 {Move(distance)} F{feed}",
            $"G1 {Move(Press)} F30",
            "G4 P0.2",
            $"G38.4 {Move(-Reach)} F{feed}",
            $"G1 {Move(-Clear)} F150"
        ];

        List<string> code =
        [
            Title(approach),
            "#<return_units> = [20 + #<_metric>]",
            "G21 G91",
            .. Touch(Search, 150)
        ];
        for (var i = 0; i < Cycles; i++)
            code.AddRange(Touch(Reach, 30));
        code.Add($"G0 {Move(-Park)}");
        code.Add("G90");
        code.Add("G[#<return_units>]");
        return code;
    }

    private static string F(double value) =>
        value.ToString(CultureInfo.InvariantCulture);
}

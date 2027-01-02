using System.Globalization;
using System.Text.Json;
using NcSender.Server.Probing.Strategies;

namespace NcSender.Server.Probing;

public static class ProbeCommandGenerator
{
    private static readonly HashSet<string> CornerValues = ["TopRight", "TopLeft", "BottomRight", "BottomLeft"];
    private static readonly HashSet<string> XSideValues = ["Left", "Right"];
    private static readonly HashSet<string> YSideValues = ["Front", "Back"];
    private static readonly HashSet<string> BitDiameterSpecial = ["Auto", "Tip"];

    public static (List<string> Commands, List<string> Errors) GenerateCommands(
        Dictionary<string, JsonElement>? options)
    {
        var errors = new List<string>();

        if (options is null or { Count: 0 })
        {
            errors.Add("No probe options provided");
            return ([], errors);
        }

        var probeType = GetString(options, "probeType")?.Trim() ?? "";
        var probingAxis = GetString(options, "probingAxis")?.Trim() ?? "";

        if (string.IsNullOrEmpty(probeType))
        {
            errors.Add("Invalid probe type");
            return ([], errors);
        }

        if (string.IsNullOrEmpty(probingAxis))
        {
            errors.Add("Invalid probing axis for selected probe type");
            return ([], errors);
        }

        // Map standardBlockBitDiameter to bitDiameter for Standard Block
        if (probeType == "standard-block" && options.ContainsKey("standardBlockBitDiameter"))
            options["bitDiameter"] = options["standardBlockBitDiameter"];

        var commands = probeType switch
        {
            "3d-probe" => Generate3DProbe(probingAxis, options, errors),
            "standard-block" => GenerateStandardBlock(probingAxis, options, errors),
            "autozero-touch" => GenerateAutoZeroTouch(probingAxis, options, errors),
            "nczeroair" => GenerateNcZeroAir(probingAxis, options, errors),
            "bitzero" => GenerateBitZero(probingAxis, options, errors),
            "tool-length-setter" => GenerateToolLengthSetter(probingAxis, options, errors),
            "backlash" => GenerateBacklash(probingAxis, errors),
            _ => null
        };

        if (commands is null && errors.Count == 0)
            errors.Add("Invalid probe type");

        return (commands ?? [], errors);
    }

    private static List<string>? GenerateBacklash(string approach, List<string> errors)
    {
        if (BacklashStrategy.Approaches.Contains(approach)) return BacklashStrategy.GetRoutine(approach);
        errors.Add("Invalid probing axis for selected probe type");
        return null;
    }

    private static List<string>? Generate3DProbe(
        string axis, Dictionary<string, JsonElement> opts, List<string> errors)
    {
        return axis switch
        {
            "Z" => ThreeDProbeStrategy.GetZProbeRoutine(
                GetDouble(opts, "zOffset", 0)),

            "X" => RequireXSide(opts, errors, side =>
                ThreeDProbeStrategy.GetXProbeRoutine(side,
                    GetDouble(opts, "toolDiameter", 6))),

            "Y" => RequireYSide(opts, errors, side =>
                ThreeDProbeStrategy.GetYProbeRoutine(side,
                    GetDouble(opts, "toolDiameter", 6))),

            "XY" => RequireCorner(opts, errors, corner =>
                ThreeDProbeStrategy.GetXYProbeRoutine(corner,
                    GetDouble(opts, "toolDiameter", 6))),

            "XYZ" => RequireCorner(opts, errors, corner =>
                ThreeDProbeStrategy.GetXYZProbeRoutine(corner,
                    GetDouble(opts, "toolDiameter", 6),
                    GetDouble(opts, "zPlunge", 3),
                    GetDouble(opts, "zOffset", 0))),

            "Center - Inner" => ThreeDProbeStrategy.GetCenterInnerRoutine(
                GetDouble(opts, "xDimension", 0),
                GetDouble(opts, "yDimension", 0),
                GetDouble(opts, "toolDiameter", 2),
                GetDouble(opts, "rapidMovement", 2000),
                GetDouble(opts, "zPlunge", 3),
                CenterAxes(opts)),

            "Center - Outer" => ThreeDProbeStrategy.GetCenterOuterRoutine(
                GetDouble(opts, "xDimension", 0),
                GetDouble(opts, "yDimension", 0),
                GetDouble(opts, "toolDiameter", 2),
                GetDouble(opts, "rapidMovement", 2000),
                GetBool(opts, "probeZFirst", false),
                GetDouble(opts, "zPlunge", 3),
                GetDouble(opts, "zOffset", 0),
                axes: CenterAxes(opts)),

            _ => AddError(errors, "Invalid probing axis for 3D probe")
        };
    }

    /// <summary>The axes a Center probe centres on: "XY" (both), "X" or "Y"
    /// (one, when the part only gives room to probe one way).</summary>
    private static string CenterAxes(Dictionary<string, JsonElement> opts) =>
        GetString(opts, "centerAxes")?.Trim().ToUpperInvariant() switch
        {
            "X" => "X",
            "Y" => "Y",
            _ => "XY",
        };

    private static List<string>? GenerateStandardBlock(
        string axis, Dictionary<string, JsonElement> opts, List<string> errors)
    {
        return axis switch
        {
            "Z" => StandardBlockStrategy.GetZProbeRoutine(
                GetDouble(opts, "zThickness", 15)),

            "X" => RequireXSide(opts, errors, side =>
                StandardBlockStrategy.GetXProbeRoutine(side,
                    GetDouble(opts, "xyThickness", 10),
                    GetDouble(opts, "bitDiameter", 6.35))),

            "Y" => RequireYSide(opts, errors, side =>
                StandardBlockStrategy.GetYProbeRoutine(side,
                    GetDouble(opts, "xyThickness", 10),
                    GetDouble(opts, "bitDiameter", 6.35))),

            "XY" => RequireCorner(opts, errors, corner =>
                StandardBlockStrategy.GetXYProbeRoutine(corner,
                    GetDouble(opts, "xyThickness", 10),
                    GetDouble(opts, "bitDiameter", 6.35))),

            "XYZ" => RequireCorner(opts, errors, corner =>
                StandardBlockStrategy.GetXYZProbeRoutine(corner,
                    GetDouble(opts, "xyThickness", 10),
                    GetDouble(opts, "zThickness", 15),
                    GetDouble(opts, "zProbeDistance", 3),
                    GetDouble(opts, "bitDiameter", 6.35),
                    GetDouble(opts, "edgeDistance", GetDouble(opts, "xyThickness", 10)))),

            _ => AddError(errors, "Invalid probing axis for standard block")
        };
    }

    // Tool Length Setter is a Z-only touchoff to a fixed vertical setter.
    // Same probe sequence as Standard Block Z — approach + G38.2 seek + backoff
    // — so we reuse the Standard Block strategy directly. The client-side
    // "Tool Length Setter height" label just relabels the same zThickness
    // input; server-side it maps to the same routine parameter.
    private static List<string>? GenerateToolLengthSetter(
        string axis, Dictionary<string, JsonElement> opts, List<string> errors)
    {
        if (axis != "Z")
        {
            errors.Add("Tool Length Setter only supports Z probing");
            return null;
        }
        return StandardBlockStrategy.GetZProbeRoutine(
            GetDouble(opts, "zThickness", 15),
            Math.Clamp(GetDouble(opts, "secondProbeDelay", 0.5), 0, 5),
            Math.Clamp(GetDouble(opts, "retractDistance", 4), 0.1, 20),
            Math.Clamp(GetDouble(opts, "firstProbeFeedrate", 200), 1, 5000),
            Math.Clamp(GetDouble(opts, "secondProbeFeedrate", 75), 1, 1000));
    }

    private static List<string>? GenerateAutoZeroTouch(
        string axis, Dictionary<string, JsonElement> opts, List<string> errors)
    {
        var bitDiameter = GetString(opts, "selectedBitDiameter")?.Trim() ?? "Auto";
        if (!ValidateBitDiameter(bitDiameter))
        {
            errors.Add("Invalid bit diameter");
            return null;
        }

        // The user's own plate size (Adjust in the dialog); the standard plate otherwise.
        var thickness = GetDouble(opts, "aztPlateThickness", AutoZeroTouchStrategy.StandardPlateThickness);
        var pocket = GetDouble(opts, "aztPocketSize", AutoZeroTouchStrategy.StandardPocketSize);
        if (thickness is < 1 or > 10) { errors.Add("Plate thickness must be between 1 and 10 mm"); return null; }
        if (pocket is < 40 or > 50) { errors.Add("Pocket size must be between 40 and 50 mm"); return null; }
        // A wrong diameter (3175 for a 3.175 mm bit in the Tool Library) became a 3 m probe move.
        if (double.TryParse(bitDiameter, CultureInfo.InvariantCulture, out var bit) && bit >= pocket)
        {
            errors.Add($"A {bit.ToString(CultureInfo.InvariantCulture)} mm bit does not fit the {pocket.ToString(CultureInfo.InvariantCulture)} mm pocket. Check the bit diameter.");
            return null;
        }

        return axis switch
        {
            "Z" => AutoZeroTouchStrategy.GetZProbeRoutine(bitDiameter, thickness),

            "X" => RequireXSide(opts, errors, side =>
                AutoZeroTouchStrategy.GetXProbeRoutine(side, bitDiameter,
                    GetDouble(opts, "rapidMovement", 2000), pocket)),

            "Y" => RequireYSide(opts, errors, side =>
                AutoZeroTouchStrategy.GetYProbeRoutine(side, bitDiameter,
                    GetDouble(opts, "rapidMovement", 2000), pocket)),

            "XY" => RequireCorner(opts, errors, corner =>
                AutoZeroTouchStrategy.GetXYProbeRoutine(corner, bitDiameter,
                    GetDouble(opts, "rapidMovement", 2000),
                    GetBool(opts, "returnToXYZero") || GetBool(opts, "moveToZero"),
                    pocketSize: pocket)),

            "XYZ" => RequireCorner(opts, errors, corner =>
                AutoZeroTouchStrategy.GetXYZProbeRoutine(corner, bitDiameter,
                    GetDouble(opts, "rapidMovement", 2000), thickness, pocket)),

            _ => AddError(errors, "Invalid probing axis for AutoZero touch")
        };
    }

    // ncZeroAir Probe. "hole" (the default) touches the wall of the hole on four
    // sides and needs no tool diameter; "edge" uses the block's top and outer
    // sides like a standard block, with the tool's diameter. Z alone is the
    // floor of the hole, or ("edge") the underside of the probe turned over.
    private static List<string>? GenerateNcZeroAir(
        string axis, Dictionary<string, JsonElement> opts, List<string> errors)
    {
        var onEdges = GetString(opts, "ncZeroAirMode")?.Trim().ToLowerInvariant() == "edge";
        var dims = NcZeroAirDimensions.FromOptions(opts);
        if (axis == "Z")
            return onEdges ? NcZeroAirStrategy.GetUpsideDownZProbeRoutine(dims) : NcZeroAirStrategy.GetHoleZProbeRoutine(dims);

        if (onEdges)
        {
            var bit = GetDouble(opts, "standardBlockBitDiameter", 6.35);
            if (bit <= 0)
            {
                errors.Add("Invalid bit diameter");
                return null;
            }

            return axis switch
            {
                "X" => RequireXSide(opts, errors, side => NcZeroAirStrategy.GetEdgeXProbeRoutine(side, bit, dims)),
                "Y" => RequireYSide(opts, errors, side => NcZeroAirStrategy.GetEdgeYProbeRoutine(side, bit, dims)),
                "XY" => RequireCorner(opts, errors, corner => NcZeroAirStrategy.GetEdgeXYProbeRoutine(corner, bit, dims)),
                "XYZ" => RequireCorner(opts, errors, corner => NcZeroAirStrategy.GetEdgeXYZProbeRoutine(corner, bit, dims)),
                _ => AddError(errors, "Invalid probing axis for AutoZeroAir")
            };
        }

        return axis switch
        {
            "X" => RequireXSide(opts, errors, side => NcZeroAirStrategy.GetHoleXProbeRoutine(side, dims)),
            "Y" => RequireYSide(opts, errors, side => NcZeroAirStrategy.GetHoleYProbeRoutine(side, dims)),
            "XY" => RequireCorner(opts, errors, corner => NcZeroAirStrategy.GetHoleXYProbeRoutine(corner, dims)),
            "XYZ" => RequireCorner(opts, errors, corner => NcZeroAirStrategy.GetHoleXYZProbeRoutine(corner, dims)),
            _ => AddError(errors, "Invalid probing axis for AutoZeroAir")
        };
    }

    // Carbide 3D BitZero V2: XY in the bore over the material's corner (no tool
    // diameter: the bore's centre is the corner), Z on the plate. X or Y alone
    // is the lip's flat outer side, like a standard block, with the diameter.
    private static List<string>? GenerateBitZero(
        string axis, Dictionary<string, JsonElement> opts, List<string> errors)
    {
        var bit = GetDouble(opts, "standardBlockBitDiameter", 6.35);
        if (axis is "X" or "Y" && bit <= 0)
        {
            errors.Add("Invalid bit diameter");
            return null;
        }

        return axis switch
        {
            "Z" => BitZeroStrategy.GetZProbeRoutine(),
            "X" => RequireXSide(opts, errors, side => BitZeroStrategy.GetXProbeRoutine(side, bit)),
            "Y" => RequireYSide(opts, errors, side => BitZeroStrategy.GetYProbeRoutine(side, bit)),
            "XY" => RequireCorner(opts, errors, BitZeroStrategy.GetXYProbeRoutine),
            "XYZ" => RequireCorner(opts, errors, BitZeroStrategy.GetXYZProbeRoutine),
            _ => AddError(errors, "Invalid probing axis for BitZero")
        };
    }

    private static List<string>? RequireCorner(
        Dictionary<string, JsonElement> opts, List<string> errors,
        Func<string, List<string>> generate)
    {
        var corner = GetString(opts, "selectedCorner")?.Trim()
                     ?? GetString(opts, "probeSelectedCorner")?.Trim()
                     ?? "";
        if (string.IsNullOrEmpty(corner) || !CornerValues.Contains(corner))
        {
            errors.Add("Missing required field: selectedCorner");
            return null;
        }
        return generate(corner);
    }

    private static List<string>? RequireXSide(
        Dictionary<string, JsonElement> opts, List<string> errors,
        Func<string, List<string>> generate)
    {
        var side = GetString(opts, "selectedSide")?.Trim()
                   ?? GetString(opts, "probeSelectedSide")?.Trim()
                   ?? "";
        if (string.IsNullOrEmpty(side) || !XSideValues.Contains(side))
        {
            errors.Add("Missing required field: selectedSide");
            return null;
        }
        return generate(side);
    }

    private static List<string>? RequireYSide(
        Dictionary<string, JsonElement> opts, List<string> errors,
        Func<string, List<string>> generate)
    {
        var side = GetString(opts, "selectedSide")?.Trim()
                   ?? GetString(opts, "probeSelectedSide")?.Trim()
                   ?? "";
        if (string.IsNullOrEmpty(side) || !YSideValues.Contains(side))
        {
            errors.Add("Missing required field: selectedSide");
            return null;
        }
        return generate(side);
    }

    private static bool ValidateBitDiameter(string value)
    {
        if (BitDiameterSpecial.Contains(value))
            return true;
        return double.TryParse(value, CultureInfo.InvariantCulture, out var n) && n > 0;
    }

    private static List<string>? AddError(List<string> errors, string message)
    {
        errors.Add(message);
        return null;
    }

    private static string? GetString(Dictionary<string, JsonElement> opts, string key)
    {
        if (!opts.TryGetValue(key, out var el))
            return null;
        return el.ValueKind == JsonValueKind.String ? el.GetString() : el.ToString();
    }

    internal static double GetDouble(Dictionary<string, JsonElement> opts, string key, double defaultValue = 0)
    {
        if (!opts.TryGetValue(key, out var el))
            return defaultValue;

        if (el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out var d))
            return d;

        if (el.ValueKind == JsonValueKind.String &&
            double.TryParse(el.GetString(), CultureInfo.InvariantCulture, out var parsed))
            return parsed;

        return defaultValue;
    }

    private static bool GetBool(Dictionary<string, JsonElement> opts, string key, bool defaultValue = false)
    {
        if (!opts.TryGetValue(key, out var el))
            return defaultValue;

        if (el.ValueKind is JsonValueKind.True)
            return true;
        if (el.ValueKind is JsonValueKind.False)
            return false;

        if (el.ValueKind == JsonValueKind.String)
        {
            var s = el.GetString()?.Trim().ToLowerInvariant();
            return s is "true" or "1" or "yes" or "on";
        }

        return defaultValue;
    }
}

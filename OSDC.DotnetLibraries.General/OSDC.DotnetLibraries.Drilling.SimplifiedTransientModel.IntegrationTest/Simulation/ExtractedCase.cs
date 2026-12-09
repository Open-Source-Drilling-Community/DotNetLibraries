using System.Globalization;
using System.Xml.Linq;

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest.Simulation;

public sealed record ExtractedStringSection(
    double Start,
    double End,
    double OutsideDiameter,
    double InsideDiameter,
    double DistributedMass,
    double? ToolJointOutsideDiameter,
    double? ToolJointInsideDiameter,
    double? ToolJointLength,
    double? AverageJointLength,
    double HydraulicEccentricity);

public sealed record ExtractedWellSection(double Start, double End, double Diameter, double Roughness);
public sealed record ExtractedSurveyStation(double MeasuredDepth, double Inclination, double Azimuth);
public sealed record ExtractedTemperaturePoint(double MeasuredDepth, double Internal, double Annular);
public sealed record ExtractedVerticalDepthPoint(double MeasuredDepth, double TrueVerticalDepthReference);
public sealed record ExtractedDownholeEcdMeasurement(
    double MinimumDistanceAboveBit,
    double MaximumDistanceAboveBit,
    double RepresentativeDistanceAboveBit,
    double SurfaceAbsolutePressure,
    double Gravity,
    IReadOnlyList<ExtractedVerticalDepthPoint> VerticalDepthProfile);

public enum BhaPlaybackPolicy
{
    Fixed,
    EstimateFromSpp
}

public sealed record ExtractedEightInchCase(
    string Name,
    string SourceFile,
    double BlockPosition,
    double InitialTopOfStringElevation,
    double BitDepth,
    double BottomHoleDepth,
    double OutletPressure,
    double DefaultAxialVelocity,
    double DefaultAngularVelocity,
    double DefaultFlowRate,
    double MudDensity,
    double MudReferencePressure,
    double MudReferenceTemperature,
    double PvtA,
    double PvtB,
    double PvtC,
    double PvtD,
    double PvtE,
    double PvtF,
    double ConsistencyIndex,
    double FlowIndex,
    double HerschelBulkleyYieldStress,
    double BitDiameter,
    double BitPressureLossCoefficient,
    double CuttingsDensity,
    double InitialSuspendedCuttingsFraction,
    double InitialDepositedBedAreaFraction,
    double FormationStrength,
    double FloatValveDistanceAboveBit,
    double FloatValvePressureTolerance,
    IReadOnlyList<ExtractedStringSection> StringSections,
    IReadOnlyList<ExtractedWellSection> WellSections,
    IReadOnlyList<ExtractedSurveyStation> Survey,
    IReadOnlyList<ExtractedTemperaturePoint> Temperatures,
    ExtractedDownholeEcdMeasurement DownholeEcdMeasurement,
    IReadOnlyList<string> Assumptions,
    double? BhaPressureLossCoefficient = null,
    BhaPlaybackPolicy BhaPlaybackPolicy = BhaPlaybackPolicy.EstimateFromSpp)
{
    public static ExtractedEightInchCase Load(string path)
    {
        XDocument document = XDocument.Load(path, LoadOptions.SetLineInfo);
        XElement root = document.Root ?? throw new InvalidDataException("The compact case XML has no root element.");
        XElement Require(string name) => root.Element(name) ??
            throw new InvalidDataException($"The compact case XML is missing {name}.");
        static double Number(XAttribute? attribute, string name) =>
            double.Parse(attribute?.Value ?? throw new InvalidDataException($"Missing {name}."),
                NumberStyles.Float, CultureInfo.InvariantCulture);
        static double ElementNumber(XElement parent, string name) =>
            double.Parse(parent.Element(name)?.Value ?? throw new InvalidDataException($"Missing {name}."),
                NumberStyles.Float, CultureInfo.InvariantCulture);
        static double? OptionalNumber(XAttribute? attribute) => attribute == null
            ? null
            : double.Parse(attribute.Value, NumberStyles.Float, CultureInfo.InvariantCulture);

        XElement initialization = Require("Initialization");
        XElement boundaries = Require("DefaultBoundaries");
        XElement fluid = Require("Fluid");
        XElement pvt = fluid.Element("Pvt") ?? throw new InvalidDataException("Missing PVT data.");
        XElement rheology = fluid.Element("PowerLaw") ?? throw new InvalidDataException("Missing rheology data.");
        XElement bit = Require("BitRock");
        XElement? bha = root.Element("BhaRestriction");
        double? bhaCoefficient = OptionalNumber(bha?.Attribute("pressureLossCoefficient"));
        BhaPlaybackPolicy bhaPolicy = bha?.Attribute("playbackPolicy")?.Value switch
        {
            null or nameof(BhaPlaybackPolicy.EstimateFromSpp) => BhaPlaybackPolicy.EstimateFromSpp,
            nameof(BhaPlaybackPolicy.Fixed) => BhaPlaybackPolicy.Fixed,
            _ => throw new InvalidDataException("BhaRestriction playbackPolicy must be Fixed or EstimateFromSpp.")
        };
        if (bhaCoefficient is double coefficient && (!double.IsFinite(coefficient) || coefficient < 0.0) ||
            bhaPolicy == BhaPlaybackPolicy.Fixed && !bhaCoefficient.HasValue)
        {
            throw new InvalidDataException(
                "The BHA pressure-loss coefficient must be finite and nonnegative (1/m⁴), and is required for Fixed playback.");
        }
        XElement? initialCuttings = root.Element("InitialCuttings");
        XElement floatValve = Require("FloatValve");
        XElement ecdMeasurement = Require("DownholeEcdMeasurement");
        if (ecdMeasurement.Attribute("equivalentDensityUnit")?.Value != "kg/m3" ||
            ecdMeasurement.Attribute("measurementDepthReference")?.Value != "MD" ||
            ecdMeasurement.Attribute("verticalDepthReference")?.Value != "TVDRTE" ||
            ecdMeasurement.Attribute("pressureReference")?.Value != "absolute" ||
            ecdMeasurement.Attribute("surfacePressureReference")?.Value != "atmospheric")
        {
            throw new InvalidDataException(
                "DownholeEcdMeasurement must use kg/m3, MD, TVDRTE, absolute pressure, and an atmospheric surface reference.");
        }
        double ecdMinimumOffset = Number(
            ecdMeasurement.Attribute("minimumDistanceAboveBit"), "minimum ECD sensor distance above bit");
        double ecdMaximumOffset = Number(
            ecdMeasurement.Attribute("maximumDistanceAboveBit"), "maximum ECD sensor distance above bit");
        double ecdRepresentativeOffset = Number(
            ecdMeasurement.Attribute("representativeDistanceAboveBit"), "representative ECD sensor distance above bit");
        double ecdSurfacePressure = Number(
            ecdMeasurement.Attribute("surfaceAbsolutePressure"), "ECD surface absolute pressure");
        double ecdGravity = Number(ecdMeasurement.Attribute("gravity"), "ECD gravity");
        ExtractedVerticalDepthPoint[] ecdVerticalDepth =
            (ecdMeasurement.Element("VerticalDepthProfile") ??
                throw new InvalidDataException("DownholeEcdMeasurement requires a VerticalDepthProfile."))
            .Elements("Point")
            .Select(point => new ExtractedVerticalDepthPoint(
                Number(point.Attribute("md"), "ECD profile MD"),
                Number(point.Attribute("tvdRte"), "ECD profile TVDRTE")))
            .ToArray();
        if (!double.IsFinite(ecdMinimumOffset) || ecdMinimumOffset < 0.0 ||
            !double.IsFinite(ecdMaximumOffset) || ecdMaximumOffset < ecdMinimumOffset ||
            !double.IsFinite(ecdRepresentativeOffset) || ecdRepresentativeOffset < ecdMinimumOffset ||
            ecdRepresentativeOffset > ecdMaximumOffset || !double.IsFinite(ecdSurfacePressure) ||
            ecdSurfacePressure <= 0.0 || !double.IsFinite(ecdGravity) || ecdGravity <= 0.0 ||
            ecdVerticalDepth.Length < 2 ||
            ecdVerticalDepth.Any(point => !double.IsFinite(point.MeasuredDepth) || point.MeasuredDepth < 0.0 ||
                !double.IsFinite(point.TrueVerticalDepthReference) || point.TrueVerticalDepthReference < 0.0) ||
            ecdVerticalDepth.Zip(ecdVerticalDepth.Skip(1), (left, right) =>
                right.MeasuredDepth > left.MeasuredDepth &&
                right.TrueVerticalDepthReference >= left.TrueVerticalDepthReference).Any(valid => !valid))
        {
            throw new InvalidDataException("DownholeEcdMeasurement contains invalid sensor or vertical-depth data.");
        }
        ExtractedDownholeEcdMeasurement parsedEcdMeasurement = new(
            ecdMinimumOffset, ecdMaximumOffset, ecdRepresentativeOffset,
            ecdSurfacePressure, ecdGravity, ecdVerticalDepth);

        return new ExtractedEightInchCase(
            root.Attribute("name")?.Value ?? "8-inch drilling case",
            root.Attribute("source")?.Value ?? string.Empty,
            ElementNumber(initialization, "BlockPosition"),
            ElementNumber(initialization, "TopOfStringElevation"),
            ElementNumber(initialization, "BitDepth"),
            ElementNumber(initialization, "BottomHoleDepth"),
            ElementNumber(boundaries, "AnnularOutletPressure"),
            ElementNumber(boundaries, "TopAxialVelocity"),
            ElementNumber(boundaries, "TopAngularVelocity"),
            ElementNumber(boundaries, "InletVolumetricFlowRate"),
            ElementNumber(fluid, "ReferenceDensity"),
            ElementNumber(fluid, "ReferencePressure"),
            ElementNumber(fluid, "ReferenceTemperature"),
            Number(pvt.Attribute("a"), "PVT a"), Number(pvt.Attribute("b"), "PVT b"),
            Number(pvt.Attribute("c"), "PVT c"), Number(pvt.Attribute("d"), "PVT d"),
            Number(pvt.Attribute("e"), "PVT e"), Number(pvt.Attribute("f"), "PVT f"),
            Number(rheology.Attribute("consistency"), "power-law consistency"),
            Number(rheology.Attribute("flowIndex"), "power-law flow index"),
            Number(rheology.Attribute("herschelBulkleyYieldStress"), "Herschel-Bulkley yield stress"),
            ElementNumber(bit, "Diameter"), ElementNumber(bit, "PressureLossCoefficient"),
            ElementNumber(bit, "CuttingsDensity"),
            OptionalNumber(initialCuttings?.Attribute("suspendedVolumeFraction")) ?? 0.0,
            OptionalNumber(initialCuttings?.Attribute("depositedBedAreaFraction")) ?? 0.0,
            ElementNumber(bit, "FormationStrength"),
            Number(floatValve.Attribute("distanceAboveBit"), "float-valve distance above bit"),
            Number(floatValve.Attribute("pressureTolerance"), "float-valve pressure tolerance"),
            Require("DrillString").Elements("Section").Select(section => new ExtractedStringSection(
                Number(section.Attribute("start"), "string start"), Number(section.Attribute("end"), "string end"),
                Number(section.Attribute("od"), "string OD"), Number(section.Attribute("id"), "string ID"),
                Number(section.Attribute("massPerLength"), "string mass per length"),
                OptionalNumber(section.Attribute("toolJointOd")),
                OptionalNumber(section.Attribute("toolJointId")),
                OptionalNumber(section.Attribute("toolJointLength")),
                OptionalNumber(section.Attribute("averageJointLength")),
                OptionalNumber(section.Attribute("hydraulicEccentricity")) ?? 1.0)).ToArray(),
            Require("Wellbore").Elements("Section").Select(section => new ExtractedWellSection(
                Number(section.Attribute("start"), "well start"), Number(section.Attribute("end"), "well end"),
                Number(section.Attribute("diameter"), "well diameter"), Number(section.Attribute("roughness"), "well roughness"))).ToArray(),
            Require("Trajectory").Elements("Station").Select(station => new ExtractedSurveyStation(
                Number(station.Attribute("md"), "station MD"), Number(station.Attribute("inclination"), "station inclination"),
                Number(station.Attribute("azimuth"), "station azimuth"))).ToArray(),
            Require("TemperatureProfiles").Elements("Point").Select(point => new ExtractedTemperaturePoint(
                Number(point.Attribute("md"), "temperature MD"), Number(point.Attribute("internal"), "internal temperature"),
                Number(point.Attribute("annular"), "annular temperature"))).ToArray(),
            parsedEcdMeasurement,
            Require("Assumptions").Elements("Assumption").Select(item => item.Value.Trim()).ToArray(),
            bhaCoefficient,
            bhaPolicy);
    }
}

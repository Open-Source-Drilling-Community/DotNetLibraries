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
            Require("Assumptions").Elements("Assumption").Select(item => item.Value.Trim()).ToArray(),
            bhaCoefficient,
            bhaPolicy);
    }
}

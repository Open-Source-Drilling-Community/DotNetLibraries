using System.Globalization;
using OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel;

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest.Playback;

public sealed record PlaybackSample(
    double Time,
    double? BlockElevation,
    double? TopAxialVelocity,
    double? RateOfPenetration,
    double? HookLoad,
    double? WeightOnBit,
    double? TopTorque,
    double? HoleDepth,
    double? BitDepth,
    double? TopAngularVelocity,
    double? SurfacePressure,
    double? InletFlow,
    double? Azimuth,
    double? Inclination,
    double? DownholeEcd,
    double? DownholeEcdAge,
    double? DownholeEcdSensorMeasuredDepth,
    double? DownholeEcdSensorTrueVerticalDepth,
    double? DownholePressureAbsolute,
    double? DownholeTemperature,
    double? LagDepth,
    double? ActivePitChange,
    double? TripTankOne,
    double? TripTankTwo,
    double InletTemperature,
    double InletDensity,
    double RheologyConsistency,
    double RheologyFlowIndex);

public sealed class AnonymizedPlaybackCase
{
    public const int PipesPerStand = 4;
    public const double NominalStandLength = 40.20;
    public const double EstimatedBailsAndElevatorLength = 2.479;
    public const double SurfaceLineHydrostaticHeight = 24.0;
    public const double MinimumModeledTopOfStringElevation = 0.3;
    // The source reports 0-0.03 m while the bit is at the rotary table after the pull out of hole. The
    // reduced grid cannot resolve a bit that close to the table (0.001 m ends in
    // HYDRAULIC_TRANSIENT_SUBSTEPS), so shallower readings are modelled as this depth.
    public const double MinimumModeledBitDepth = 1.0;
    public const double MaximumModeledTopOfStringElevation = 48.0;
    internal const double BitContactClearanceTolerance = 0.75;

    internal static bool HasMeasuredBitClearance(double? bitDepth, double? holeDepth) =>
        bitDepth is double bit && holeDepth is double hole && hole - bit > BitContactClearanceTolerance;

    private AnonymizedPlaybackCase(IReadOnlyList<PlaybackSample> samples, double estimatedEmptyBlockWeight)
    {
        Samples = samples;
        EstimatedEmptyBlockWeight = estimatedEmptyBlockWeight;
        InitialOffBottomHoleDepth = samples.FirstOrDefault(sample =>
            sample.WeightOnBit is > 1000.0 && sample.HoleDepth.HasValue)?.HoleDepth ??
            samples.Where(sample => sample.HoleDepth.HasValue)
                .Select(sample => sample.HoleDepth!.Value)
                .DefaultIfEmpty(0.0)
                .Max();
        double[] elevations = samples
            .Where(sample => sample.BlockElevation.HasValue)
            .Select(sample => sample.BlockElevation!.Value)
            .ToArray();
        ObservedMinimumBlockElevation = elevations.Min();
        ObservedMaximumBlockElevation = elevations.Max();
    }

    public IReadOnlyList<PlaybackSample> Samples { get; }
    public double EstimatedEmptyBlockWeight { get; }
    public double InitialOffBottomHoleDepth { get; }
    public double ObservedMinimumBlockElevation { get; }
    public double ObservedMaximumBlockElevation { get; }
    public double Duration => Samples.Count == 0 ? 0.0 : Samples[^1].Time;

    public static AnonymizedPlaybackCase Load(string path)
    {
        using StreamReader reader = File.OpenText(path);
        string[] header = (reader.ReadLine() ?? throw new InvalidDataException("Playback CSV is empty.")).Split(',');
        Dictionary<string, int> columns = header.Select((name, index) => (name, index))
            .ToDictionary(item => item.name, item => item.index, StringComparer.Ordinal);
        string[] required =
        {
            "elapsed_s", "block_elevation_m", "top_axial_velocity_m_s", "rop_m_s", "hook_load_n",
            "wob_n", "top_torque_n_m", "hole_depth_m", "bit_depth_m", "top_angular_velocity_rad_s",
            "surface_pressure_pa", "inlet_flow_m3_s", "azimuth_rad", "inclination_rad",
            "downhole_ecd_kg_m3", "downhole_ecd_age_s", "downhole_ecd_sensor_md_m", "downhole_ecd_sensor_tvd_rte_m",
            "downhole_pressure_absolute_pa", "downhole_temperature_k", "lag_depth_m", "active_pit_change_m3",
            "trip_tank_1_m3", "trip_tank_2_m3", "inlet_temperature_k", "inlet_density_kg_m3",
            "rheology_consistency_pa_s_n", "rheology_flow_index"
        };
        if (required.Any(name => !columns.ContainsKey(name)))
        {
            throw new InvalidDataException("Playback CSV does not match the anonymized SI schema.");
        }
        List<PlaybackSample> samples = new(150_000);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }
            string[] fields = line.Split(',');
            double Required(string name) => double.Parse(fields[columns[name]], CultureInfo.InvariantCulture);
            double? Optional(string name) => string.IsNullOrWhiteSpace(fields[columns[name]])
                ? null
                : double.Parse(fields[columns[name]], CultureInfo.InvariantCulture);
            samples.Add(new PlaybackSample(
                Required("elapsed_s"), Optional("block_elevation_m"), Optional("top_axial_velocity_m_s"),
                Optional("rop_m_s"), Optional("hook_load_n"), Optional("wob_n"), Optional("top_torque_n_m"),
                Optional("hole_depth_m"), Optional("bit_depth_m"), Optional("top_angular_velocity_rad_s"),
                Optional("surface_pressure_pa"), Optional("inlet_flow_m3_s"), Optional("azimuth_rad"),
                Optional("inclination_rad"), Optional("downhole_ecd_kg_m3"), Optional("downhole_ecd_age_s"),
                Optional("downhole_ecd_sensor_md_m"), Optional("downhole_ecd_sensor_tvd_rte_m"),
                Optional("downhole_pressure_absolute_pa"), Optional("downhole_temperature_k"),
                Optional("lag_depth_m"), Optional("active_pit_change_m3"), Optional("trip_tank_1_m3"),
                Optional("trip_tank_2_m3"), Required("inlet_temperature_k"), Required("inlet_density_kg_m3"),
                Required("rheology_consistency_pa_s_n"), Required("rheology_flow_index")));
        }
        if (samples.Count < 2 || samples.Zip(samples.Skip(1), (left, right) => right.Time > left.Time).Any(ok => !ok))
        {
            throw new InvalidDataException("Playback requires at least two strictly time-ordered samples.");
        }
        return new AnonymizedPlaybackCase(samples.AsReadOnly(), EstimateEmptyBlockWeight(samples));
    }

    private static double EstimateEmptyBlockWeight(IReadOnlyList<PlaybackSample> samples)
    {
        double[] stationary = samples
            .Where(sample => sample.HookLoad is > 0.0 &&
                sample.TopAxialVelocity is double axialVelocity && System.Math.Abs(axialVelocity) <= 1.0e-3 &&
                sample.TopAngularVelocity is double angularVelocity && System.Math.Abs(angularVelocity) <= 0.25)
            .Select(sample => sample.HookLoad!.Value)
            .OrderBy(value => value)
            .ToArray();
        if (stationary.Length < 100)
        {
            throw new InvalidDataException("Playback does not contain enough stationary hook-load samples to estimate empty-block weight.");
        }

        double lowerPlateauLimit = stationary[(int)System.Math.Floor(0.35 * (stationary.Length - 1))];
        const double binWidth = 5000.0;
        IGrouping<long, double> mode = stationary
            .Where(value => value <= lowerPlateauLimit)
            .GroupBy(value => (long)System.Math.Round(value / binWidth))
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key)
            .First();
        double[] plateau = mode.OrderBy(value => value).ToArray();
        int middle = plateau.Length / 2;
        return plateau.Length % 2 == 0
            ? 0.5 * (plateau[middle - 1] + plateau[middle])
            : plateau[middle];
    }
}

public sealed record PlaybackResult(
    double Time,
    double? MeasuredHookLoad,
    double EstimatedHookLoad,
    double? MeasuredTopTorque,
    double EstimatedTopTorque,
    double? MeasuredSurfacePressure,
    double EstimatedSurfacePressure,
    double? RawMeasuredWeightOnBit,
    double? MeasuredWeightOnBit,
    double? ReconstructedWeightOnBit,
    double ReconstructedWeightOnBitUncertainty,
    double SurfaceWeightOnBitBias,
    double EstimatedWeightOnBit,
    double? MeasuredRateOfPenetration,
    double EstimatedRateOfPenetration,
    double? MeasuredAngularVelocity,
    double EstimatedBitAngularVelocity,
    double MechanicalFriction,
    double MechanicalFrictionUncertainty,
    double SurfaceHookLoadPressureArea,
    double SurfaceHookLoadPressureAreaUncertainty,
    double InternalHydraulicMultiplier,
    double InternalHydraulicUncertainty,
    double AnnularHydraulicMultiplier,
    double AnnularHydraulicUncertainty,
    double BitPressureLossCoefficient,
    double BitPressureLossUncertainty,
    double BhaPressureLossCoefficient,
    double BhaPressureLossUncertainty,
    double MseFriction,
    double MseFrictionUncertainty,
    double MseToCcs,
    double MseToCcsUncertainty,
    double? BlockPosition,
    double? BitDepth,
    double? BottomHoleDepth,
    string? ActiveStringMassSection = null,
    double? ActiveStringMassFactor = null,
    double? ActiveStringMassUncertainty = null,
    IReadOnlyList<StringMassPlaybackParameter>? StringMassParameters = null,
    double? InternalLiquidLevelDepth = null,
    double? InternalLiquidVolume = null,
    bool? FloatValveOpen = null,
    double? FloatValveFlowRate = null,
    double? UnresolvedInternalFillVolume = null,
    bool? InSlips = null,
    double? MeasuredDownholeEcd = null,
    double? MeasuredDownholeEcdAge = null,
    double? DownholeEcdSensorMeasuredDepth = null,
    double? DownholeEcdSensorTrueVerticalDepth = null,
    double? MeasuredDownholePressureAbsolute = null)
{
    internal double? DisplayedSurfaceWeightOnBit(bool showUnfiltered)
    {
        // Older playback files encoded in-slips through both reported hook loads.
        bool supportedBySlips = InSlips ?? (MeasuredHookLoad == 0.0 && EstimatedHookLoad == 0.0);
        return !showUnfiltered &&
            (supportedBySlips || AnonymizedPlaybackCase.HasMeasuredBitClearance(BitDepth, BottomHoleDepth))
            ? null
            : RawMeasuredWeightOnBit;
    }
}

public sealed record StringMassPlaybackParameter(
    string SectionKey,
    double MassPerLengthMultiplier,
    double StandardUncertainty,
    bool IsFrozen,
    double ActiveNominalMass);

public sealed record PlaybackStatus(
    bool IsRunning,
    bool IsComplete,
    bool IsHealthy,
    string Message,
    int CurrentIndex,
    int SampleCount,
    double CurrentTime,
    double Duration,
    double WallClockSpeed,
    int CalibrationRevision,
    double EstimatedEmptyBlockWeight,
    DateTimeOffset? LastSavedAt,
    IReadOnlyList<PlaybackResult> Results,
    double? ActiveWallClockSeconds = null,
    bool ActiveWallClockIsPartial = false)
{
    public double Progress => SampleCount <= 1 ? 0.0 : (double)CurrentIndex / (SampleCount - 1);
}

internal sealed record PersistedCalibration(
    double MechanicalFriction,
    double StaticMechanicalFriction,
    double SurfaceHookLoadPressureArea,
    double InternalHydraulicMultiplier,
    double AnnularHydraulicMultiplier,
    double BitPressureLossCoefficient,
    double BhaPressureLossCoefficient,
    double MseFriction,
    double MseToCcs,
    IReadOnlyDictionary<string, double> Uncertainties,
    long Revision,
    IReadOnlyList<DrillStringMassCalibrationParameter>? StringMassParameters = null);

internal sealed record PersistedPlaybackState(
    int NextIndex,
    PersistedCalibration Calibration,
    bool InSlips = false,
    bool SurfaceLineFilled = false,
    double? InternalLiquidLevelDepth = null,
    double? AnnularLiquidLevelDepth = null,
    double? InferredActiveStringLength = null,
    bool StandConnectionArmed = false,
    int LastAxialDirection = 1,
    double? LastConnectionBitDepth = null,
    double? ElevatorHookLoadTare = null,
    double? TopDriveHookLoadTare = null,
    bool TopDriveConnected = false,
    bool InternalFillAwaitingPressureConfirmation = false,
    double FillPressureConfirmationDwell = 0.0,
    double SurfaceWeightOnBitBias = 0.0,
    double SurfaceWeightOnBitBiasVariance = 384_000_000.0,
    double SlipsEntryDwell = 0.0,
    double SlipsReleaseDwell = 0.0,
    IReadOnlyList<PersistedWobReference>? WobReferences = null,
    double? ActiveWallClockSeconds = null,
    bool ActiveWallClockIsPartial = false,
    IReadOnlyList<PersistedHydraulicReference>? HydraulicReferences = null,
    double? LastHydraulicReferenceTime = null,
    bool BitCalibrationInitialized = false);

internal sealed record PersistedHydraulicReference(
    int DepthBand,
    int FlowBand,
    int PlateauCount,
    CalibratedPlaybackService.HydraulicCalibrationPoint Mean);

internal sealed record PersistedWobReference(
    double Time,
    double BitDepth,
    double AxialVelocity,
    double AngularVelocity,
    double Flow,
    double HookResidual);

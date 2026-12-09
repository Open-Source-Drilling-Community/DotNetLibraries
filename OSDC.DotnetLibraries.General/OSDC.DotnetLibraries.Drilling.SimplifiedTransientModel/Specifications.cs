namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    /// <summary>
    /// Pressure and absolute-temperature domain in Pa and K.
    /// </summary>
    public sealed record PressureTemperatureRange(
        double MinimumPressure,
        double MaximumPressure,
        double MinimumTemperature,
        double MaximumTemperature);

    /// <summary>
    /// Initial rig and well geometry. All positions are in m. Block position is positive upward from the rotary table.
    /// </summary>
    public sealed record InitializationGeometry(
        double BlockPosition,
        double BitDepth,
        double BottomHoleDepth,
        double TopOfStringOffset = 0.0)
    {
        /// <summary>
        /// Active pipe length above the rotary table, in m.
        /// </summary>
        public double PipeLengthAboveRotaryTable => BlockPosition + TopOfStringOffset;

        /// <summary>
        /// Initial bit-off-bottom clearance, in m.
        /// </summary>
        public double BitClearance => BottomHoleDepth - BitDepth;

        /// <summary>
        /// Active material-string length from top of string to bit, in m.
        /// </summary>
        public double ActiveStringLength => PipeLengthAboveRotaryTable + BitDepth;
    }

    /// <summary>
    /// One-dimensional grid controls, all in m.
    /// </summary>
    public sealed record GridOptions(
        double NominalCellLength,
        double MinimumCellLength,
        double MaximumCellLength,
        double LengthTolerance = 1.0e-6);

    /// <summary>
    /// Repeating drill-pipe connection geometry in SI. AverageJointLength is the connection pitch;
    /// HydraulicEccentricity is the normalized annular eccentricity in (0, 1].
    /// </summary>
    public sealed record ToolJointSpecification(
        double OutsideDiameter,
        double InsideDiameter,
        double Length,
        double AverageJointLength,
        double HydraulicEccentricity = 1.0)
    {
        public double PipeBodyLength => AverageJointLength - Length;
        public double ContactRadius => 0.5 * OutsideDiameter;

        /// <summary>
        /// Polar mass moment per unit length for a body/tool-joint composite whose supplied
        /// distributed mass is preserved. This permits source linear weight to include upsets.
        /// </summary>
        public double AdjustedDistributedMassMomentOfInertia(
            double pipeBodyOutsideDiameter,
            double pipeBodyInsideDiameter,
            double distributedMass)
        {
            double bodyArea = AnnularArea(pipeBodyOutsideDiameter, pipeBodyInsideDiameter);
            double jointArea = AnnularArea(OutsideDiameter, InsideDiameter);
            double meanArea = (bodyArea * PipeBodyLength + jointArea * Length) / AverageJointLength;
            double effectiveDensity = distributedMass / meanArea;
            double bodyPolarMassArea = 0.5 * bodyArea *
                (0.25 * pipeBodyOutsideDiameter * pipeBodyOutsideDiameter +
                 0.25 * pipeBodyInsideDiameter * pipeBodyInsideDiameter);
            double jointPolarMassArea = 0.5 * jointArea *
                (0.25 * OutsideDiameter * OutsideDiameter + 0.25 * InsideDiameter * InsideDiameter);
            return effectiveDensity *
                (bodyPolarMassArea * PipeBodyLength + jointPolarMassArea * Length) /
                AverageJointLength;
        }

        private static double AnnularArea(double outsideDiameter, double insideDiameter) =>
            System.Math.PI * (outsideDiameter * outsideDiameter - insideDiameter * insideDiameter) / 4.0;
    }

    /// <summary>
    /// Drill-string material and geometry over a material-length interval, all in SI.
    /// </summary>
    public sealed record DrillStringSection(
        double StartLength,
        double EndLength,
        double OutsideDiameter,
        double InsideDiameter,
        double DistributedMass,
        double YoungModulus,
        double PoissonRatio,
        double DistributedMassMomentOfInertia,
        ToolJointSpecification? ToolJoint = null,
        string CalibrationKey = "")
    {
        public double ShearModulus => YoungModulus / (2.0 * (1.0 + PoissonRatio));
        public double ContactOutsideDiameter => ToolJoint?.OutsideDiameter ?? OutsideDiameter;
    }

    /// <summary>
    /// Borehole or casing geometry over a measured-depth interval, all in SI.
    /// </summary>
    public sealed record WellboreSection(
        double StartMeasuredDepth,
        double EndMeasuredDepth,
        double InternalDiameter,
        double EquivalentRoughness = 0.0);

    /// <summary>
    /// A passive one-way float valve lumped into the bit/BHA hydraulic boundary.
    /// Pressure tolerance is the opening/closing equivalence band in Pa.
    /// </summary>
    public sealed record FloatValveSpecification(double PressureTolerance = 100.0);

    /// <summary>
    /// Survey station with measured depth in m and angles in rad.
    /// </summary>
    public sealed record TrajectoryStation(double MeasuredDepth, double Inclination, double Azimuth);

    /// <summary>
    /// Complete immutable specification for the preparation increment.
    /// </summary>
    public sealed class SimulationSpecification
    {
        public SimulationSpecification(
            InitializationGeometry initialization,
            GridOptions grid,
            IEnumerable<DrillStringSection> drillStringSections,
            IEnumerable<WellboreSection> wellboreSections,
            IEnumerable<TrajectoryStation> trajectory,
            FixedTemperatureProfiles temperatures,
            BulkMudPvtModel pvt,
            PowerLawRheologyModel rheology,
            PressureTemperatureRange operatingRange,
            MechanicalOptions? mechanics = null,
            HydraulicOptions? hydraulics = null,
            BitRockSpecification? bitRock = null,
            CuttingsTransportSpecification? cuttings = null,
            DetournayBitRockSpecification? detournayBitRock = null,
            FloatValveSpecification? floatValve = null,
            TransientHeatTransferOptions? heatTransfer = null,
            MudPropertyVariationOptions? mudPropertyVariation = null,
            SimulationCalibration? calibration = null,
            LedgeIncidentOptions? ledgeIncident = null,
            BoreholeWashoutOptions? boreholeWashout = null,
            BoreholeCollapseOptions? boreholeCollapse = null)
        {
            Initialization = initialization ?? throw new ArgumentNullException(nameof(initialization));
            Grid = grid ?? throw new ArgumentNullException(nameof(grid));
            DrillStringSections = Array.AsReadOnly((drillStringSections ?? throw new ArgumentNullException(nameof(drillStringSections))).ToArray());
            WellboreSections = Array.AsReadOnly((wellboreSections ?? throw new ArgumentNullException(nameof(wellboreSections))).ToArray());
            Trajectory = Array.AsReadOnly((trajectory ?? throw new ArgumentNullException(nameof(trajectory))).ToArray());
            Temperatures = temperatures ?? throw new ArgumentNullException(nameof(temperatures));
            Pvt = pvt ?? throw new ArgumentNullException(nameof(pvt));
            Rheology = rheology ?? throw new ArgumentNullException(nameof(rheology));
            OperatingRange = operatingRange ?? throw new ArgumentNullException(nameof(operatingRange));
            Mechanics = mechanics ?? MechanicalOptions.Default;
            Hydraulics = hydraulics ?? HydraulicOptions.Default;
            BitRock = bitRock;
            Cuttings = cuttings;
            DetournayBitRock = detournayBitRock;
            FloatValve = floatValve;
            HeatTransfer = heatTransfer;
            MudPropertyVariation = mudPropertyVariation;
            Calibration = calibration;
            LedgeIncident = ledgeIncident;
            BoreholeWashout = boreholeWashout;
            BoreholeCollapse = boreholeCollapse;
        }

        public InitializationGeometry Initialization { get; }
        public GridOptions Grid { get; }
        public IReadOnlyList<DrillStringSection> DrillStringSections { get; }
        public IReadOnlyList<WellboreSection> WellboreSections { get; }
        public IReadOnlyList<TrajectoryStation> Trajectory { get; }
        public FixedTemperatureProfiles Temperatures { get; }
        public BulkMudPvtModel Pvt { get; }
        public PowerLawRheologyModel Rheology { get; }
        public PressureTemperatureRange OperatingRange { get; }
        public MechanicalOptions Mechanics { get; }
        public HydraulicOptions Hydraulics { get; }
        public BitRockSpecification? BitRock { get; }
        public BitRockSpecification? MseBitRock => BitRock;
        public CuttingsTransportSpecification? Cuttings { get; }
        public DetournayBitRockSpecification? DetournayBitRock { get; }
        public FloatValveSpecification? FloatValve { get; }
        public TransientHeatTransferOptions? HeatTransfer { get; }
        public MudPropertyVariationOptions? MudPropertyVariation { get; }
        public SimulationCalibration? Calibration { get; }
        public LedgeIncidentOptions? LedgeIncident { get; }
        public BoreholeWashoutOptions? BoreholeWashout { get; }
        public BoreholeCollapseOptions? BoreholeCollapse { get; }
        public BitRockModelKind? ConfiguredBitRockModelKind =>
            BitRock != null ? BitRockModelKind.Mse :
            DetournayBitRock != null ? BitRockModelKind.DetournayStribeck : null;
        public double? ConfiguredBitDiameter => BitRock?.BitDiameter ?? DetournayBitRock?.BitDiameter;
        public double? ConfiguredBitArea => BitRock?.BitArea ?? DetournayBitRock?.BitArea;
        public SimulationExecutionPlan ExecutionPlan => SimulationExecutionPlan.FromSpecification(this);
    }
}

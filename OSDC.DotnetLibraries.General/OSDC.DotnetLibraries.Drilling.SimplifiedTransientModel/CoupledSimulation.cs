namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    public sealed record CouplingOptions(
        double MaximumMechanicalTimeStep = 0.01,
        double MaximumUnremappedBitAdvance = 0.0)
    {
        public double HydraulicLoadCorrectorRelativeTolerance { get; init; } = 1.0e-4;
        public double MaximumHydraulicMechanicalCouplingTimeStep { get; init; } = 0.01;

        public ValidationResult Validate()
        {
            ValidationResult result = new();
            if (!ValidationNumbers.IsFinite(MaximumMechanicalTimeStep) || MaximumMechanicalTimeStep <= 0.0)
            {
                result.AddError("COUPLING_MECHANICAL_TIME_STEP", "Maximum mechanical time step must be finite and positive in s.");
            }
            if (!ValidationNumbers.IsFinite(MaximumUnremappedBitAdvance) || MaximumUnremappedBitAdvance < 0.0)
            {
                result.AddError("COUPLING_DOMAIN_REMAP_DISTANCE", "Maximum unremapped bit advance must be finite and nonnegative in m.");
            }
            if (!ValidationNumbers.IsFinite(HydraulicLoadCorrectorRelativeTolerance) ||
                HydraulicLoadCorrectorRelativeTolerance < 0.0)
            {
                result.AddError("COUPLING_HYDRAULIC_LOAD_CORRECTOR_TOLERANCE",
                    "The hydraulic-load corrector relative tolerance must be finite and nonnegative.");
            }
            if (!ValidationNumbers.IsFinite(MaximumHydraulicMechanicalCouplingTimeStep) ||
                MaximumHydraulicMechanicalCouplingTimeStep <= 0.0)
            {
                result.AddError("COUPLING_HYDRAULIC_MECHANICAL_TIME_STEP",
                    "The maximum hydraulic-mechanical coupling time step must be finite and positive in s.");
            }
            return result;
        }
    }

    public sealed record MechanicalCouplingLoads(
        IReadOnlyList<double> ExternalAxialForces,
        IReadOnlyList<double> ContactNormalForces);

    public sealed record HydraulicWallMotion(
        IReadOnlyList<double> AxialVelocity,
        IReadOnlyList<double> AngularVelocity,
        IReadOnlyList<double> Eccentricity);

    /// <summary>
    /// Maps the measured-depth hydraulic state and material-coordinate mechanical state without sharing mutable buffers.
    /// </summary>
    public static class CouplingMapper
    {
        public static MechanicalCouplingLoads BuildMechanicalLoads(
            SimulationSpecification specification,
            MechanicalMesh mechanicalMesh,
            MechanicalSnapshot mechanical,
            HydraulicGeometry hydraulicGeometry,
            HydraulicTransientSnapshot hydraulics,
            double annularOutletPressure)
        {
            ArgumentNullException.ThrowIfNull(specification);
            ArgumentNullException.ThrowIfNull(mechanicalMesh);
            ArgumentNullException.ThrowIfNull(mechanical);
            ArgumentNullException.ThrowIfNull(hydraulicGeometry);
            ArgumentNullException.ThrowIfNull(hydraulics);
            int nodeCount = mechanicalMesh.NodeCount;
            if (mechanical.ElementAxialForce.Count != mechanicalMesh.Elements.Count ||
                hydraulics.InternalCellPressure.Count != hydraulicGeometry.Cells.Count)
            {
                throw new ArgumentException("Coupled snapshots do not match their meshes.");
            }

            double[] axial = new double[nodeCount];
            double[] normal = new double[nodeCount];
            Vector3d[] tangent = CellTangents(hydraulicGeometry);
            double hydraulicForceMultiplier =
                specification.Calibration?.Mechanics.HydraulicAxialForceMultiplier ?? 1.0;
            double surfaceInternalPressure = hydraulics.InletPressure;
            double pipeAboveRotaryTable = specification.Initialization.ActiveStringLength - hydraulicGeometry.ActiveLength;
            // Use the hydraulic full-column tolerance so a small inventory deficit cannot drop the inlet pressure reaction.
            bool internalColumnFull = HydraulicTransientSystem.IsInternalColumnFull(
                hydraulics.InternalLiquidLevelDepth, HydraulicTransientSystem.InternalInletDepth(pipeAboveRotaryTable),
                specification.Grid.LengthTolerance);
            foreach (MechanicalElement element in mechanicalMesh.Elements)
            {
                double startDepth = element.StartMaterialCoordinate - pipeAboveRotaryTable;
                double endDepth = element.EndMaterialCoordinate - pipeAboveRotaryTable;
                double centerDepth = 0.5 * (startDepth + endDepth);
                LocalHydraulicState center = Sample(
                    specification, hydraulicGeometry, hydraulics, centerDepth,
                    surfaceInternalPressure, annularOutletPressure, internalColumnFull);

                double gravityForce = element.DistributedMass * specification.Hydraulics.Gravity *
                    System.Math.Cos(center.Inclination) * element.Length;
                axial[element.StartNode] += 0.5 * gravityForce;
                axial[element.EndNode] += 0.5 * gravityForce;

                LocalHydraulicState start = Sample(
                    specification, hydraulicGeometry, hydraulics, startDepth,
                    surfaceInternalPressure, annularOutletPressure, internalColumnFull);
                LocalHydraulicState end = Sample(
                    specification, hydraulicGeometry, hydraulics, endDepth,
                    surfaceInternalPressure, annularOutletPressure, internalColumnFull);
                double internalArea = System.Math.PI * element.InsideDiameter * element.InsideDiameter / 4.0;
                double outsideArea = System.Math.PI * element.OutsideDiameter * element.OutsideDiameter / 4.0;
                double startPressureForce = hydraulicForceMultiplier *
                    (start.InternalPressure * internalArea - start.AnnularPressure * outsideArea);
                double endPressureForce = hydraulicForceMultiplier *
                    (end.InternalPressure * internalArea - end.AnnularPressure * outsideArea);
                // Positive axial load is downward. Internal pressure on the lower end/float
                // therefore carries contained-fluid weight downward, whereas the external
                // annular pressure gradient supplies upward buoyancy.
                axial[element.StartNode] -= startPressureForce;
                axial[element.EndNode] += endPressureForce;

                if (centerDepth >= 0.0 && centerDepth <= hydraulicGeometry.ActiveLength)
                {
                    // The fluid also drags on the pipe walls. Bore friction acts wholly on the pipe, so it
                    // cancels the friction in the bore pressure end forces; only the pipe's share of the
                    // annular friction is left. Signed gradients follow the flow relative to the pipe.
                    HydraulicCellGeometry centerCell = hydraulicGeometry.Cells[center.CellIndex];
                    double wallShear = 0.0;
                    if (hydraulics.InternalFrictionGradient is { } internalFriction &&
                        hydraulics.AnnularFrictionGradient is { } annularFriction &&
                        internalFriction.Count == hydraulicGeometry.Cells.Count &&
                        annularFriction.Count == hydraulicGeometry.Cells.Count)
                    {
                        double annularArea = hydraulics.OpenAnnularArea[center.CellIndex];
                        wallShear = hydraulicForceMultiplier * element.Length * (
                            (internalColumnFull || centerDepth > hydraulics.InternalLiquidLevelDepth
                                ? internalFriction[center.CellIndex] * internalArea
                                : 0.0) +
                            (centerDepth > hydraulics.AnnularLiquidLevelDepth
                                ? PipeShareOfAnnularFriction(centerCell.DrillStringOutsideDiameter,
                                    centerCell.WellboreInsideDiameter) *
                                  annularFriction[center.CellIndex] * annularArea
                                : 0.0));
                    }
                    axial[element.StartNode] += 0.5 * wallShear;
                    axial[element.EndNode] += 0.5 * wallShear;

                    double containedFluidMass = center.InternalDensity * internalArea;
                    double displacedFluidMass = center.AnnularDensity * outsideArea;
                    double submergedLineMass = element.DistributedMass + containedFluidMass - displacedFluidMass;
                    double pressureCorrection = hydraulicForceMultiplier *
                        (center.InternalPressure * internalArea - center.AnnularPressure * outsideArea);
                    double effectiveTension = mechanical.ElementAxialForce[element.Index] - pressureCorrection;
                    // Split the curvature of the path into its inclination and azimuth parts (rad/m).
                    double inclination = center.Inclination;
                    double azimuth = hydraulicGeometry.Cells[center.CellIndex].Azimuth;
                    Vector3d curvature = CurvatureVector(hydraulicGeometry, tangent, center.CellIndex);
                    double inclinationCurvature = Vector3d.Dot(curvature, new Vector3d(
                        System.Math.Cos(inclination) * System.Math.Cos(azimuth),
                        System.Math.Cos(inclination) * System.Math.Sin(azimuth),
                        -System.Math.Sin(inclination)));
                    double azimuthCurvature = Vector3d.Dot(curvature, new Vector3d(
                        -System.Math.Sin(azimuth), System.Math.Cos(azimuth), 0.0));
                    double normalPerLength = ConstrainedContactLoad.PerUnitLength(
                        submergedLineMass * specification.Hydraulics.Gravity, effectiveTension,
                        inclination, inclinationCurvature, azimuthCurvature);
                    double halfNormal = 0.5 * normalPerLength * element.Length;
                    normal[element.StartNode] += halfNormal;
                    normal[element.EndNode] += halfNormal;
                }
            }
            return new MechanicalCouplingLoads(Array.AsReadOnly(axial), Array.AsReadOnly(normal));
        }

        /// <summary>
        /// Fraction of the annular wall friction force that acts on the pipe's outer wall. Exact for laminar
        /// Newtonian flow in a concentric annulus (Lamb): the shear stress vanishes at
        /// r_m^2 = (r_o^2 - r_i^2) / (2 ln(r_o / r_i)), and the inner wall carries
        /// (r_m^2 - r_i^2) / (r_o^2 - r_i^2) of the force. It tends to 1/2 for a thin slot.
        /// shortcut: the turbulent split is by perimeter, D_i / (D_i + D_o), a few percent lower in
        /// drilling annuli; eccentricity, rotation and non-Newtonian shear localization are ignored, and so is the Couette
        /// shear of the pipe's own axial motion.
        /// </summary>
        internal static double PipeShareOfAnnularFriction(double pipeOutsideDiameter, double holeDiameter)
        {
            if (!(pipeOutsideDiameter > 0.0) || !(holeDiameter > pipeOutsideDiameter))
            {
                return 0.5;
            }
            double ratio = pipeOutsideDiameter / holeDiameter;
            if (ratio > 0.999)
            {
                return 0.5;
            }
            double ratioSquared = ratio * ratio;
            return 1.0 / (2.0 * -System.Math.Log(ratio)) - ratioSquared / (1.0 - ratioSquared);
        }

        public static HydraulicWallMotion MapWallMotion(
            SimulationSpecification specification,
            MechanicalMesh mechanicalMesh,
            MechanicalSnapshot mechanical,
            HydraulicGeometry hydraulicGeometry,
            HydraulicTransientSnapshot? hydraulics = null)
        {
            ArgumentNullException.ThrowIfNull(specification);
            ArgumentNullException.ThrowIfNull(mechanicalMesh);
            ArgumentNullException.ThrowIfNull(mechanical);
            ArgumentNullException.ThrowIfNull(hydraulicGeometry);
            if (mechanical.AxialVelocity.Count != mechanicalMesh.NodeCount ||
                mechanical.AngularVelocity.Count != mechanicalMesh.NodeCount)
            {
                throw new ArgumentException("Mechanical snapshot does not match the material mesh.", nameof(mechanical));
            }
            double[] axial = new double[hydraulicGeometry.Cells.Count];
            double[] angular = new double[hydraulicGeometry.Cells.Count];
            double pipeAboveRotaryTable = specification.Initialization.ActiveStringLength - hydraulicGeometry.ActiveLength;
            for (int index = 0; index < hydraulicGeometry.Cells.Count; index++)
            {
                double materialCoordinate = pipeAboveRotaryTable +
                    hydraulicGeometry.Cells[index].CenterMeasuredDepth;
                axial[index] = InterpolateMaterialField(mechanicalMesh.NodeCoordinates, mechanical.AxialVelocity, materialCoordinate);
                angular[index] = InterpolateMaterialField(mechanicalMesh.NodeCoordinates, mechanical.AngularVelocity, materialCoordinate);
            }
            double[] eccentricity = specification.Hydraulics.AnnularPressureLossModel ==
                AnnularPressureLossModel.ThesisEccentricRotationClinging && hydraulics != null
                ? MapEccentricity(specification, mechanicalMesh, mechanical, hydraulicGeometry, hydraulics)
                : new double[hydraulicGeometry.Cells.Count];
            return new HydraulicWallMotion(
                Array.AsReadOnly(axial),
                Array.AsReadOnly(angular),
                Array.AsReadOnly(eccentricity));
        }

        private static double[] MapEccentricity(
            SimulationSpecification specification,
            MechanicalMesh mechanicalMesh,
            MechanicalSnapshot mechanical,
            HydraulicGeometry geometry,
            HydraulicTransientSnapshot hydraulics)
        {
            int count = geometry.Cells.Count;
            if (hydraulics.InternalCellPressure.Count != count ||
                hydraulics.AnnularCellPressure.Count != count)
            {
                throw new ArgumentException("Hydraulic snapshot does not match its geometry.", nameof(hydraulics));
            }

            Vector3d[] tangent = CellTangents(geometry);
            Vector3d[] sideForce = new Vector3d[count];
            double[] magnitude = new double[count];
            double pipeAboveRotaryTable = specification.Initialization.ActiveStringLength - geometry.ActiveLength;
            for (int index = 0; index < count; index++)
            {
                HydraulicCellGeometry cell = geometry.Cells[index];
                if (System.Math.Abs(System.Math.Sin(cell.Inclination)) <= 1.0e-8 &&
                    cell.Curvature <= 1.0e-10)
                {
                    continue;
                }

                double materialCoordinate = pipeAboveRotaryTable + cell.CenterMeasuredDepth;
                MechanicalElement element = mechanicalMesh.Elements.First(candidate =>
                    materialCoordinate <= candidate.EndMaterialCoordinate + specification.Grid.LengthTolerance);
                double internalArea = System.Math.PI * element.InsideDiameter * element.InsideDiameter / 4.0;
                double outsideArea = System.Math.PI * element.OutsideDiameter * element.OutsideDiameter / 4.0;
                double annularDensity = hydraulics.AnnularMixtureDensity is { } mixture && mixture.Count == count
                    ? mixture[index]
                    : hydraulics.AnnularCellDensity[index];
                double containedFluidMass = hydraulics.InternalCellDensity[index] * internalArea;
                double displacedFluidMass = annularDensity * outsideArea;
                double submergedLineMass = element.DistributedMass + containedFluidMass - displacedFluidMass;
                Vector3d gravityTransverse = Vector3d.Down - tangent[index] * tangent[index].Z;
                gravityTransverse *= submergedLineMass * specification.Hydraulics.Gravity;

                double pressureCorrection = hydraulics.InternalCellPressure[index] * internalArea -
                    hydraulics.AnnularCellPressure[index] * outsideArea;
                double effectiveTension = mechanical.ElementAxialForce[element.Index] - pressureCorrection;
                Vector3d curvature = CurvatureVector(geometry, tangent, index);
                sideForce[index] = gravityTransverse + curvature * effectiveTension;
                magnitude[index] = sideForce[index].Norm;
                double scale = gravityTransverse.Norm + System.Math.Abs(effectiveTension) * curvature.Norm;
                if (magnitude[index] <= 1.0e-9 * System.Math.Max(1.0, scale))
                {
                    sideForce[index] = default;
                    magnitude[index] = 0.0;
                }
            }

            double[] eccentricity = new double[count];
            for (int index = 0; index < count; index++)
            {
                if (magnitude[index] == 0.0 || DirectionReverses(sideForce, magnitude, index))
                {
                    continue;
                }
                HydraulicCellGeometry cell = geometry.Cells[index];
                double contactDiameter = cell.ToolJoint?.OutsideDiameter ?? cell.DrillStringOutsideDiameter;
                eccentricity[index] = ThesisAnnularPressureLoss.MaximumBodyEccentricity(
                    cell.WellboreInsideDiameter,
                    cell.DrillStringOutsideDiameter,
                    contactDiameter);
            }
            return eccentricity;
        }

        private static bool DirectionReverses(
            IReadOnlyList<Vector3d> force,
            IReadOnlyList<double> magnitude,
            int index)
        {
            if (index > 0 && magnitude[index - 1] > 0.0 &&
                Vector3d.Dot(force[index], force[index - 1]) < 0.0)
            {
                return true;
            }
            return index + 1 < force.Count && magnitude[index + 1] > 0.0 &&
                Vector3d.Dot(force[index], force[index + 1]) < 0.0;
        }

        private static Vector3d CurvatureVector(
            HydraulicGeometry geometry,
            IReadOnlyList<Vector3d> tangent,
            int index)
        {
            int lower = System.Math.Max(0, index - 1);
            int upper = System.Math.Min(geometry.Cells.Count - 1, index + 1);
            if (lower == upper)
            {
                return default;
            }
            double distance = geometry.Cells[upper].CenterMeasuredDepth -
                geometry.Cells[lower].CenterMeasuredDepth;
            Vector3d derivative = (tangent[upper] - tangent[lower]) / distance;
            if (derivative.Norm == 0.0 || geometry.Cells[index].Curvature == 0.0)
            {
                return derivative;
            }
            return derivative * (geometry.Cells[index].Curvature / derivative.Norm);
        }

        // A geometry never changes after it is built, so its tangents are computed once.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<HydraulicGeometry, Vector3d[]> TangentCache = new();

        private static Vector3d[] CellTangents(HydraulicGeometry geometry) =>
            TangentCache.GetValue(geometry, g => g.Cells.Select(cell => Tangent(cell.Inclination, cell.Azimuth)).ToArray());

        private static Vector3d Tangent(double inclination, double azimuth) => new(
            System.Math.Sin(inclination) * System.Math.Cos(azimuth),
            System.Math.Sin(inclination) * System.Math.Sin(azimuth),
            System.Math.Cos(inclination));

        private readonly record struct Vector3d(double X, double Y, double Z)
        {
            public static Vector3d Down { get; } = new(0.0, 0.0, 1.0);
            public double Norm => System.Math.Sqrt(X * X + Y * Y + Z * Z);
            public static double Dot(Vector3d left, Vector3d right) =>
                left.X * right.X + left.Y * right.Y + left.Z * right.Z;
            public static Vector3d operator +(Vector3d left, Vector3d right) =>
                new(left.X + right.X, left.Y + right.Y, left.Z + right.Z);
            public static Vector3d operator -(Vector3d left, Vector3d right) =>
                new(left.X - right.X, left.Y - right.Y, left.Z - right.Z);
            public static Vector3d operator *(Vector3d value, double scale) =>
                new(value.X * scale, value.Y * scale, value.Z * scale);
            public static Vector3d operator /(Vector3d value, double scale) =>
                new(value.X / scale, value.Y / scale, value.Z / scale);
        }

        private static double InterpolateMaterialField(
            IReadOnlyList<double> coordinates,
            IReadOnlyList<double> values,
            double coordinate)
        {
            if (coordinate <= coordinates[0])
            {
                return values[0];
            }
            if (coordinate >= coordinates[^1])
            {
                return values[^1];
            }
            int upper = 1;
            while (coordinates[upper] < coordinate)
            {
                upper++;
            }
            int lower = upper - 1;
            double fraction = (coordinate - coordinates[lower]) / (coordinates[upper] - coordinates[lower]);
            return values[lower] + fraction * (values[upper] - values[lower]);
        }

        private static LocalHydraulicState Sample(
            SimulationSpecification specification,
            HydraulicGeometry geometry,
            HydraulicTransientSnapshot snapshot,
            double measuredDepth,
            double surfaceInternalPressure,
            double annularOutletPressure,
            bool internalColumnFull)
        {
            // The pressure solver retains a computational state over the complete grid, while
            // liquid-level tracking says which part of the physical string actually contains mud.
            // Mechanical pressure and contained-mass loads must not be applied in the dry part.
            bool internalWet = internalColumnFull || measuredDepth > snapshot.InternalLiquidLevelDepth + 1.0e-9;
            if (measuredDepth <= 0.0)
            {
                HydraulicCellGeometry first = geometry.Cells[0];
                return new LocalHydraulicState(
                    internalWet ? surfaceInternalPressure : annularOutletPressure,
                    annularOutletPressure,
                    internalWet
                        ? specification.Pvt.Density(surfaceInternalPressure,
                            snapshot.InternalCellTemperature?[0] ?? first.InternalTemperature)
                        : 0.0,
                    AnnularMixtureDensity(snapshot, 0),
                    0.0,
                    0.0,
                    0);
            }
            if (measuredDepth >= geometry.ActiveLength)
            {
                HydraulicCellGeometry last = geometry.Cells[^1];
                return new LocalHydraulicState(
                    internalWet ? snapshot.InternalPressureAboveBit : annularOutletPressure,
                    snapshot.AnnularPressureAboveBit,
                    internalWet
                        ? specification.Pvt.Density(snapshot.InternalPressureAboveBit,
                            snapshot.InternalCellTemperature?[^1] ?? last.InternalTemperature)
                        : 0.0,
                    AnnularMixtureDensity(snapshot, snapshot.AnnularCellDensity.Count - 1),
                    last.Inclination,
                    last.Curvature,
                    geometry.Cells.Count - 1);
            }

            int index = 0;
            while (index + 1 < geometry.Cells.Count && measuredDepth > geometry.Cells[index].EndMeasuredDepth)
            {
                index++;
            }
            HydraulicCellGeometry cell = geometry.Cells[index];
            return new LocalHydraulicState(
                internalWet ? snapshot.InternalCellPressure[index] : annularOutletPressure,
                snapshot.AnnularCellPressure[index],
                internalWet ? snapshot.InternalCellDensity[index] : 0.0,
                AnnularMixtureDensity(snapshot, index),
                cell.Inclination,
                cell.Curvature,
                index);
        }

        private static double AnnularMixtureDensity(HydraulicTransientSnapshot snapshot, int index)
        {
            return snapshot.AnnularMixtureDensity is { } mixture && mixture.Count == snapshot.AnnularCellDensity.Count
                ? mixture[index]
                : snapshot.AnnularCellDensity[index];
        }

        private sealed record LocalHydraulicState(
            double InternalPressure,
            double AnnularPressure,
            double InternalDensity,
            double AnnularDensity,
            double Inclination,
            double Curvature,
            int CellIndex);
    }

    public enum SlipsBoundaryMode
    {
        SimulatorCommanded,
        DigitalTwinOffSlips,
        DigitalTwinInSlips
    }

    public sealed record CoupledStepInputs(
        double TopAxialVelocity,
        double TopAngularVelocity,
        double InletVolumetricFlowRate,
        double AnnularOutletPressure,
        IReadOnlyList<double>? DepositedBedArea = null,
        bool FreezeCuttingsTransport = false,
        double? AxialConstraintMaterialCoordinate = null,
        double? AxialConstraintDisplacement = null,
        bool? AnnulusAutoFill = null,
        double? PassiveInletSupplyPressure = null,
        MudPropertyCorrection? InletMudPropertyCorrection = null,
        double? InletFluidTemperature = null,
        InletMudPropertyMeasurement? InletMudProperties = null,
        InternalFillConfirmationMode InternalFillConfirmation = InternalFillConfirmationMode.ModelPredicted,
        SlipsBoundaryMode SlipsBoundary = SlipsBoundaryMode.SimulatorCommanded);

    public sealed record CoupledSnapshot(
        double Time,
        MechanicalSnapshot Mechanics,
        HydraulicTransientSnapshot Hydraulics,
        BitRockSnapshot? BitRock = null,
        CuttingsTransportSnapshot? Cuttings = null,
        CalibrationIdentity? Calibration = null,
        LedgeIncidentSnapshot? LedgeIncident = null,
        BoreholeWashoutSnapshot? BoreholeWashout = null,
        BoreholeCollapseSnapshot? BoreholeCollapse = null);

    public sealed record CoupledStepResult(
        CoupledSnapshot Snapshot,
        ValidationResult Validation,
        int MechanicalSubsteps,
        int HydraulicSubsteps,
        int BitIterations = 0,
        int CuttingsSubsteps = 0)
    {
        public bool IsSuccess => Validation.IsValid;
    }

    public sealed record CoupledPerformanceSnapshot(
        long SuccessfulSteps,
        long MechanicalSubsteps,
        long BitIterations,
        long HydraulicSubsteps,
        long CuttingsSubsteps,
        double MechanicalSeconds,
        double GeometrySeconds,
        double CuttingsSeconds,
        double HydraulicsSeconds,
        double SnapshotSeconds,
        double TotalSeconds);

    /// <summary>
    /// Opaque, deep state copy used to initialize topology-compatible shadow simulations without
    /// exposing mutable solver arrays. The public geometry metadata lets a factory construct a
    /// compatible independent simulator before <see cref="CoupledSimulation.RestoreCheckpoint"/>.
    /// </summary>
    public sealed class CoupledSimulationCheckpoint
    {
        internal CoupledSimulationCheckpoint(
            SimulationSpecification specification,
            SimulationCalibration calibration,
            MechanicalMesh mechanicalMesh,
            HydraulicGeometry hydraulicGeometry,
            PreparedGrid preparedGrid,
            CouplingOptions couplingOptions,
            OnBottomCouplingOptions onBottomOptions,
            HydraulicTransientSnapshot hydraulicSnapshot,
            object mechanicalState,
            object hydraulicState,
            object? bitState,
            object? cuttingsState,
            object? ledgeIncidentState,
            object? boreholeWashoutState,
            object? boreholeCollapseState,
            double initialBottomAxialDisplacement,
            double time)
        {
            Specification = specification;
            Calibration = calibration;
            MechanicalMesh = mechanicalMesh;
            HydraulicGeometry = hydraulicGeometry;
            PreparedGrid = preparedGrid;
            CouplingOptions = couplingOptions;
            OnBottomOptions = onBottomOptions;
            HydraulicSnapshot = hydraulicSnapshot;
            MechanicalState = mechanicalState;
            HydraulicState = hydraulicState;
            BitState = bitState;
            CuttingsState = cuttingsState;
            LedgeIncidentState = ledgeIncidentState;
            BoreholeWashoutState = boreholeWashoutState;
            BoreholeCollapseState = boreholeCollapseState;
            InitialBottomAxialDisplacement = initialBottomAxialDisplacement;
            Time = time;
        }

        public SimulationSpecification Specification { get; }
        public SimulationCalibration Calibration { get; }
        public MechanicalMesh MechanicalMesh { get; }
        public HydraulicGeometry HydraulicGeometry { get; }
        public CouplingOptions CouplingOptions { get; }
        public OnBottomCouplingOptions OnBottomOptions { get; }
        public double Time { get; }

        internal PreparedGrid PreparedGrid { get; }
        internal HydraulicTransientSnapshot HydraulicSnapshot { get; }
        internal object MechanicalState { get; }
        internal object HydraulicState { get; }
        internal object? BitState { get; }
        internal object? CuttingsState { get; }
        internal object? LedgeIncidentState { get; }
        internal object? BoreholeWashoutState { get; }
        internal object? BoreholeCollapseState { get; }
        internal double InitialBottomAxialDisplacement { get; }
    }

    /// <summary>
    /// Predictor-corrected multirate mechanics, bit-rock, cuttings-transport, and hydraulics
    /// scheduler with conservative domain growth. The complete synchronization interval is atomic.
    /// </summary>
    public sealed class CoupledSimulation
    {
        private SimulationSpecification specification_;
        private readonly MechanicalSystem mechanics_;
        private readonly HydraulicTransientSystem hydraulics_;
        private HydraulicGeometry hydraulicGeometry_;
        private PreparedGrid preparedGrid_;
        private readonly CouplingOptions options_;
        private readonly BitRockInteractionModel? bitRock_;
        private readonly OnBottomCouplingOptions onBottomOptions_;
        private readonly CuttingsTransportSystem? cuttings_;
        private readonly LedgeIncidentModel? ledgeIncident_;
        private readonly BoreholeWashoutModel? boreholeWashout_;
        private readonly BoreholeCollapseModel? boreholeCollapse_;
        private SimulationCalibration calibration_;
        private readonly object synchronizationGate_ = new();
        private double initialBottomAxialDisplacement_;
        private long successfulSteps_;
        private long accumulatedMechanicalSubsteps_;
        private long accumulatedBitIterations_;
        private long accumulatedHydraulicSubsteps_;
        private long accumulatedCuttingsSubsteps_;
        private long mechanicalTicks_;
        private long geometryTicks_;
        private long cuttingsTicks_;
        private long hydraulicsTicks_;
        private long snapshotTicks_;
        private long totalTicks_;

        public CoupledSimulation(
            SimulationSpecification specification,
            MechanicalSystem mechanics,
            HydraulicTransientSystem hydraulics,
            HydraulicGeometry hydraulicGeometry,
            CouplingOptions? options = null,
            BitRockInteractionModel? bitRock = null,
            OnBottomCouplingOptions? onBottomOptions = null,
            CuttingsTransportSystem? cuttings = null)
        {
            specification_ = specification ?? throw new ArgumentNullException(nameof(specification));
            calibration_ = specification.Calibration ?? SimulationCalibration.FromSpecification(specification);
            mechanics_ = mechanics ?? throw new ArgumentNullException(nameof(mechanics));
            hydraulics_ = hydraulics ?? throw new ArgumentNullException(nameof(hydraulics));
            hydraulicGeometry_ = hydraulicGeometry ?? throw new ArgumentNullException(nameof(hydraulicGeometry));
            initialBottomAxialDisplacement_ = mechanics.GetSnapshot().AxialDisplacement[^1];
            options_ = options ?? new CouplingOptions();
            onBottomOptions_ = onBottomOptions ?? new OnBottomCouplingOptions();
            bitRock_ = bitRock ?? CreateBitRockModel(specification);
            if (specification.LedgeIncident != null)
            {
                ledgeIncident_ = new LedgeIncidentModel(
                    specification.LedgeIncident,
                    bitRock_?.GetSnapshot().BitDepth ?? specification.Initialization.BitDepth,
                    mechanics.Time);
            }
            if (specification.BoreholeWashout != null)
            {
                boreholeWashout_ = new BoreholeWashoutModel(
                    specification.BoreholeWashout,
                    hydraulicGeometry,
                    mechanics.Time);
            }
            if (specification.BoreholeCollapse != null)
            {
                boreholeCollapse_ = new BoreholeCollapseModel(
                    specification.BoreholeCollapse,
                    hydraulicGeometry,
                    mechanics.Time);
            }
            if (cuttings != null)
            {
                if (specification.Cuttings?.TransportMode == CuttingsTransportMode.NoCuttings)
                {
                    throw new ArgumentException(
                        "A cuttings transport system cannot be supplied when the configured mode is NoCuttings.",
                        nameof(cuttings));
                }
                cuttings_ = cuttings;
            }
            else if (specification.Cuttings != null &&
                specification.Cuttings.TransportMode != CuttingsTransportMode.NoCuttings)
            {
                HydraulicTransientSnapshot hydraulicState = hydraulics.GetSnapshot();
                double[] packedBulkArea = hydraulicGeometry.Cells.Select((cell, index) =>
                    (hydraulicState.PackedCuttingsAreaFraction?[index] ?? 0.0) *
                    cell.GeometricAnnularArea).ToArray();
                double[] packedSolidArea = hydraulicGeometry.Cells.Select((cell, index) =>
                    (hydraulicState.PackedCuttingsAreaFraction?[index] ?? 0.0) *
                    (specification.Cuttings.PackOff?.PackedSolidFraction ?? 0.0) *
                    cell.GeometricAnnularArea).ToArray();
                double[] compactedBedBulkArea = hydraulicGeometry.Cells.Select((cell, index) =>
                    (hydraulicState.BedObstructionAreaFraction?[index] ?? 0.0) *
                    cell.GeometricAnnularArea).ToArray();
                double[] compactedBedSolidArea = hydraulicGeometry.Cells.Select((cell, index) =>
                    compactedBedBulkArea[index] *
                    (specification.Cuttings.BedObstruction?.CompactedPackingFraction ?? 0.0)).ToArray();
                double[] bedArea = hydraulicGeometry.Cells.Select((cell, index) =>
                    System.Math.Max(0.0, cell.GeometricAnnularArea -
                        hydraulicState.OpenAnnularArea[index] - packedBulkArea[index] -
                        compactedBedBulkArea[index])).ToArray();
                cuttings_ = new CuttingsTransportSystem(
                    specification,
                    hydraulicGeometry,
                    hydraulicState,
                    new CuttingsTransportInitialState(
                        DepositedBedArea: bedArea,
                        PackedSolidArea: packedSolidArea,
                        CompactedBedSolidArea: compactedBedSolidArea));
            }
            ValidationResult validation = options_.Validate();
            validation.Merge(onBottomOptions_.Validate());
            if (cuttings_ != null)
            {
                validation.Merge(hydraulics_.UpdateSuspendedVolumeFraction(
                    cuttings_.GetSnapshot().SuspendedVolumeFraction));
            }
            if (!validation.IsValid)
            {
                throw new ArgumentException(string.Join(" ", validation.Issues.Select(issue => issue.Message)), nameof(options));
            }
            GridBuildResult grid = PreparedGridBuilder.Build(specification);
            if (!grid.IsSuccess)
            {
                throw new ArgumentException(string.Join(" ", grid.Validation.Issues.Select(issue => issue.Message)), nameof(specification));
            }
            preparedGrid_ = grid.Grid!;
            if (System.Math.Abs(mechanics.Time - hydraulics.Time) > 1.0e-12 ||
                (bitRock_ != null && System.Math.Abs(mechanics.Time - bitRock_.Time) > 1.0e-12) ||
                (cuttings_ != null && System.Math.Abs(mechanics.Time - cuttings_.Time) > 1.0e-12) ||
                (ledgeIncident_ != null &&
                 System.Math.Abs(mechanics.Time - ledgeIncident_.GetSnapshot().Time) > 1.0e-12) ||
                (boreholeWashout_ != null &&
                 System.Math.Abs(mechanics.Time - boreholeWashout_.GetSnapshot().Time) > 1.0e-12) ||
                (boreholeCollapse_ != null &&
                 System.Math.Abs(mechanics.Time - boreholeCollapse_.GetSnapshot().Time) > 1.0e-12))
            {
                throw new ArgumentException(
                    "Mechanical, hydraulic, bit-rock, cuttings, and ledge-incident solver times must be synchronized.");
            }
        }

        public CoupledSnapshot GetSnapshot()
        {
            lock (synchronizationGate_)
            {
                return new CoupledSnapshot(
                    mechanics_.Time,
                    mechanics_.GetSnapshot(),
                    hydraulics_.GetSnapshot(),
                    bitRock_?.GetSnapshot(),
                    cuttings_?.GetSnapshot(),
                    calibration_.Identity,
                    ledgeIncident_?.GetSnapshot(),
                    boreholeWashout_?.GetSnapshot(),
                    boreholeCollapse_?.GetSnapshot());
            }
        }

        public SimulationCalibration ActiveCalibration => calibration_;

        /// <summary>Captures an independent state copy suitable for a shadow simulation.</summary>
        public CoupledSimulationCheckpoint CaptureCheckpoint()
        {
            lock (synchronizationGate_)
            {
                return new CoupledSimulationCheckpoint(
                    specification_, calibration_, mechanics_.Mesh, hydraulicGeometry_, preparedGrid_,
                    options_, onBottomOptions_, hydraulics_.GetSnapshot(),
                    mechanics_.CaptureState(), hydraulics_.CaptureState(), bitRock_?.CaptureState(),
                    cuttings_?.CaptureState(), ledgeIncident_?.CaptureState(), boreholeWashout_?.CaptureState(),
                    boreholeCollapse_?.CaptureState(),
                    initialBottomAxialDisplacement_, mechanics_.Time);
            }
        }

        /// <summary>
        /// Atomically captures the current state and returns an independent simulation that can be
        /// advanced without changing this instance.
        /// </summary>
        public CoupledSimulation Fork() => CreateFork(CaptureCheckpoint());

        /// <summary>
        /// Atomically captures the current state and creates an independent simulation using the
        /// requested execution modes. Distributed mechanical, hydraulic, bit-rock, and cuttings
        /// state is preserved. Transient-only hydraulic auxiliaries are omitted when steady
        /// hydraulics is requested. Heat transfer can be frozen at the accepted cell temperatures.
        /// If the projection drops transported mud properties, it evaluates the reference fluid
        /// at the accepted pressures and temperatures and accounts for the resulting mass change.
        /// </summary>
        public CoupledSimulation ForkWithExecutionModes(
            MechanicalDynamicsMode mechanicalDynamicsMode,
            HydraulicDynamicsMode hydraulicDynamicsMode,
            bool freezeTemperatureProfiles = true) =>
            CreateProjectedFork(
                CaptureCheckpoint(),
                mechanicalDynamicsMode,
                hydraulicDynamicsMode,
                freezeTemperatureProfiles);

        /// <summary>
        /// Creates an independent simulation from a previously captured checkpoint. Reusing one
        /// checkpoint creates deterministic scenario branches from the same synchronization boundary.
        /// </summary>
        public static CoupledSimulation CreateFork(CoupledSimulationCheckpoint checkpoint)
        {
            ArgumentNullException.ThrowIfNull(checkpoint);
            MechanicalSystem mechanics = new(checkpoint.MechanicalMesh, checkpoint.Specification.Mechanics);
            HydraulicTransientSystem hydraulics = new(
                checkpoint.Specification,
                checkpoint.HydraulicGeometry,
                CreateHydraulicSeed(checkpoint));
            CoupledSimulation fork = new(
                checkpoint.Specification,
                mechanics,
                hydraulics,
                checkpoint.HydraulicGeometry,
                checkpoint.CouplingOptions,
                onBottomOptions: checkpoint.OnBottomOptions);
            ValidationResult restored = fork.RestoreCheckpoint(checkpoint);
            if (!restored.IsValid)
            {
                throw new InvalidOperationException(
                    "The captured simulation checkpoint could not initialize a compatible fork: " +
                    string.Join(" ", restored.Issues.Select(issue => $"{issue.Code}: {issue.Message}")));
            }
            return fork;
        }

        /// <summary>
        /// Creates a topology-compatible scenario branch while projecting its execution modes.
        /// This is intended for multi-fidelity forecasts that retain conservative material state
        /// but replace expensive near-term dynamics with steady approximations farther ahead.
        /// </summary>
        public static CoupledSimulation CreateProjectedFork(
            CoupledSimulationCheckpoint checkpoint,
            MechanicalDynamicsMode mechanicalDynamicsMode,
            HydraulicDynamicsMode hydraulicDynamicsMode,
            bool freezeTemperatureProfiles = true)
        {
            ArgumentNullException.ThrowIfNull(checkpoint);
            if (!Enum.IsDefined(mechanicalDynamicsMode))
            {
                throw new ArgumentOutOfRangeException(nameof(mechanicalDynamicsMode));
            }
            if (!Enum.IsDefined(hydraulicDynamicsMode))
            {
                throw new ArgumentOutOfRangeException(nameof(hydraulicDynamicsMode));
            }

            SimulationSpecification source = checkpoint.Specification;
            bool freezeHeat = freezeTemperatureProfiles && source.HeatTransfer != null;
            HydraulicGeometry geometry = checkpoint.HydraulicGeometry;
            FixedTemperatureProfiles temperatures = source.Temperatures;
            if (freezeHeat)
            {
                var thermal = checkpoint.HydraulicSnapshot;
                geometry = new HydraulicGeometry(geometry.Cells.Select((cell, index) => cell with
                {
                    InternalTemperature = thermal.InternalCellTemperature![index],
                    AnnularTemperature = thermal.AnnularCellTemperature![index]
                }));
                temperatures = new FixedTemperatureProfiles(
                    FreezeProfile(source.Temperatures.Internal, geometry, cell => cell.InternalTemperature),
                    FreezeProfile(source.Temperatures.Annular, geometry, cell => cell.AnnularTemperature));
            }
            SimulationCalibration projectedCalibration = checkpoint.Calibration with
            {
                FullWellGel = hydraulicDynamicsMode == HydraulicDynamicsMode.Transient
                    ? checkpoint.Calibration.FullWellGel
                    : null
            };
            HydraulicOptions hydraulics = source.Hydraulics with
            {
                DynamicsMode = hydraulicDynamicsMode,
                SubBitGelPressure = hydraulicDynamicsMode == HydraulicDynamicsMode.Transient
                    ? source.Hydraulics.SubBitGelPressure
                    : null,
                FullWellGel = hydraulicDynamicsMode == HydraulicDynamicsMode.Transient
                    ? source.Hydraulics.FullWellGel
                    : null
            };
            SimulationSpecification projectedSpecification = new(
                source.Initialization,
                source.Grid,
                source.DrillStringSections,
                source.WellboreSections,
                source.Trajectory,
                temperatures,
                source.Pvt,
                source.Rheology,
                source.OperatingRange,
                source.Mechanics with { DynamicsMode = mechanicalDynamicsMode },
                hydraulics,
                source.BitRock,
                source.Cuttings,
                source.DetournayBitRock,
                source.FloatValve,
                freezeTemperatureProfiles ? null : source.HeatTransfer,
                hydraulicDynamicsMode == HydraulicDynamicsMode.Transient
                    ? source.MudPropertyVariation
                    : null,
                projectedCalibration,
                source.LedgeIncident,
                source.BoreholeWashout,
                source.BoreholeCollapse);
            ValidationResult validation = SimulationValidator.Validate(projectedSpecification);
            validation.Merge(projectedCalibration.Validate(projectedSpecification));
            if (!validation.IsValid)
            {
                throw new ArgumentException(
                    "The projected execution modes are incompatible with the captured simulation: " +
                    string.Join(" ", validation.Issues.Select(issue => $"{issue.Code}: {issue.Message}")),
                    nameof(checkpoint));
            }

            MechanicalSystem mechanics = new(checkpoint.MechanicalMesh, projectedSpecification.Mechanics);
            HydraulicTransientSystem hydraulicSystem = new(
                projectedSpecification,
                geometry,
                CreateHydraulicSeed(checkpoint));
            CoupledSimulation fork = new(
                projectedSpecification,
                mechanics,
                hydraulicSystem,
                geometry,
                checkpoint.CouplingOptions,
                onBottomOptions: checkpoint.OnBottomOptions);

            mechanics.RestoreState(checkpoint.MechanicalState);
            hydraulicSystem.RestoreProjectedState(checkpoint.HydraulicState, geometry,
                source.MudPropertyVariation != null && projectedSpecification.MudPropertyVariation == null);
            if (fork.bitRock_ != null && checkpoint.BitState != null)
            {
                fork.bitRock_.RestoreState(checkpoint.BitState);
            }
            if (fork.cuttings_ != null && checkpoint.CuttingsState != null)
            {
                fork.cuttings_.RestoreState(checkpoint.CuttingsState);
            }
            if (fork.ledgeIncident_ != null && checkpoint.LedgeIncidentState != null)
            {
                fork.ledgeIncident_.RestoreState(checkpoint.LedgeIncidentState);
            }
            if (fork.boreholeWashout_ != null && checkpoint.BoreholeWashoutState != null)
            {
                fork.boreholeWashout_.RestoreState(checkpoint.BoreholeWashoutState);
            }
            if (fork.boreholeCollapse_ != null && checkpoint.BoreholeCollapseState != null)
            {
                fork.boreholeCollapse_.RestoreState(checkpoint.BoreholeCollapseState);
            }
            fork.calibration_ = projectedCalibration;
            if (!freezeHeat) fork.preparedGrid_ = checkpoint.PreparedGrid;
            fork.initialBottomAxialDisplacement_ = checkpoint.InitialBottomAxialDisplacement;
            return fork;
        }

        private static TemperatureProfile FreezeProfile(TemperatureProfile reference, HydraulicGeometry geometry,
            Func<HydraulicCellGeometry, double> temperature) =>
            new TemperatureProfile(
                new[] { new TemperaturePoint(0.0, temperature(geometry.Cells[0])) }
                    .Concat(geometry.Cells.Select(cell => new TemperaturePoint(cell.CenterMeasuredDepth, temperature(cell))))
                    .Concat(reference.Points.Where(point => point.MeasuredDepth > geometry.Cells[^1].CenterMeasuredDepth)));

        private static HydraulicSteadySnapshot CreateHydraulicSeed(CoupledSimulationCheckpoint checkpoint)
        {
            HydraulicTransientSnapshot source = checkpoint.HydraulicSnapshot;
            int count = checkpoint.HydraulicGeometry.Cells.Count;
            double[] faceDepth = new double[count + 1];
            faceDepth[0] = checkpoint.HydraulicGeometry.Cells[0].StartMeasuredDepth;
            for (int index = 0; index < count; index++)
            {
                faceDepth[index + 1] = checkpoint.HydraulicGeometry.Cells[index].EndMeasuredDepth;
            }
            double[] internalFacePressure = CellValuesToFaces(source.InternalCellPressure);
            double[] annularFacePressure = CellValuesToFaces(source.AnnularCellPressure);
            double flowRate = source.InternalFaceFlow.Count > 0 ? source.InternalFaceFlow[0] : 0.0;
            return new HydraulicSteadySnapshot(
                Array.AsReadOnly(faceDepth),
                Array.AsReadOnly(internalFacePressure),
                Array.AsReadOnly(annularFacePressure),
                source.InternalCellDensity,
                source.AnnularCellDensity,
                Array.AsReadOnly(new double[count]),
                Array.AsReadOnly(new double[count]),
                source.OpenAnnularArea,
                Array.AsReadOnly(new double[count]),
                Array.AsReadOnly(new double[count]),
                Array.AsReadOnly(Enumerable.Repeat(HydraulicFlowRegime.Static, count).ToArray()),
                Array.AsReadOnly(Enumerable.Repeat(HydraulicFlowRegime.Static, count).ToArray()),
                flowRate,
                source.InletPressure,
                source.InternalPressureAboveBit,
                source.AnnularPressureAboveBit,
                source.BitPressureDrop);
        }

        private static double[] CellValuesToFaces(IReadOnlyList<double> cellValues)
        {
            double[] faces = new double[cellValues.Count + 1];
            faces[0] = cellValues[0];
            for (int index = 1; index < cellValues.Count; index++)
            {
                faces[index] = 0.5 * (cellValues[index - 1] + cellValues[index]);
            }
            faces[^1] = cellValues[^1];
            return faces;
        }

        /// <summary>
        /// Restores a checkpoint into an independently constructed, topology-compatible simulator.
        /// This operation is intended for shadow instances, not for rewinding the production model.
        /// </summary>
        public ValidationResult RestoreCheckpoint(CoupledSimulationCheckpoint checkpoint)
        {
            ArgumentNullException.ThrowIfNull(checkpoint);
            lock (synchronizationGate_)
            {
                ValidationResult validation = checkpoint.Calibration.Validate(checkpoint.Specification);
                bool mechanicalTopologyMismatch =
                    mechanics_.Mesh.NodeCount != checkpoint.MechanicalMesh.NodeCount ||
                    (mechanics_.Mesh.NodeCount == checkpoint.MechanicalMesh.NodeCount &&
                     mechanics_.Mesh.NodeCoordinates.Zip(
                         checkpoint.MechanicalMesh.NodeCoordinates,
                         (current, expected) => System.Math.Abs(current - expected))
                     .Any(difference => difference > checkpoint.Specification.Grid.LengthTolerance));
                HydraulicTransientSnapshot currentHydraulics = hydraulics_.GetSnapshot();
                bool hydraulicTopologyMismatch =
                    currentHydraulics.CellMeasuredDepth.Count != checkpoint.HydraulicGeometry.Cells.Count ||
                    (currentHydraulics.CellMeasuredDepth.Count == checkpoint.HydraulicGeometry.Cells.Count &&
                     currentHydraulics.CellMeasuredDepth.Zip(
                         checkpoint.HydraulicGeometry.Cells.Select(cell => cell.CenterMeasuredDepth),
                         (current, expected) => System.Math.Abs(current - expected))
                     .Any(difference => difference > checkpoint.Specification.Grid.LengthTolerance));
                if (mechanicalTopologyMismatch || hydraulicTopologyMismatch)
                {
                    validation.AddError("SHADOW_CHECKPOINT_TOPOLOGY",
                        "The shadow factory returned a simulator that is not topology-compatible with the checkpoint.");
                }
                if ((bitRock_ == null) != (checkpoint.BitState == null) ||
                    (cuttings_ == null) != (checkpoint.CuttingsState == null) ||
                    (ledgeIncident_ == null) != (checkpoint.LedgeIncidentState == null) ||
                    (boreholeWashout_ == null) != (checkpoint.BoreholeWashoutState == null) ||
                    (boreholeCollapse_ == null) != (checkpoint.BoreholeCollapseState == null))
                {
                    validation.AddError("SHADOW_CHECKPOINT_SUBSYSTEMS",
                        "The shadow simulator and checkpoint must contain the same optional bit-rock and cuttings subsystems.");
                }
                if (!validation.IsValid)
                {
                    return validation;
                }
                validation.Merge(mechanics_.ApplyOptions(checkpoint.Specification.Mechanics));
                validation.Merge(hydraulics_.ApplySpecification(checkpoint.Specification));
                if (bitRock_ != null)
                {
                    validation.Merge(bitRock_.ApplySpecification(checkpoint.Specification));
                }
                if (!validation.IsValid)
                {
                    return validation;
                }
                mechanics_.RestoreState(checkpoint.MechanicalState);
                hydraulics_.RestoreState(checkpoint.HydraulicState);
                if (bitRock_ != null && checkpoint.BitState != null)
                {
                    bitRock_.RestoreState(checkpoint.BitState);
                }
                if (cuttings_ != null && checkpoint.CuttingsState != null)
                {
                    cuttings_.RestoreState(checkpoint.CuttingsState);
                }
                if (ledgeIncident_ != null && checkpoint.LedgeIncidentState != null)
                {
                    ledgeIncident_.RestoreState(checkpoint.LedgeIncidentState);
                }
                if (boreholeWashout_ != null && checkpoint.BoreholeWashoutState != null)
                {
                    boreholeWashout_.RestoreState(checkpoint.BoreholeWashoutState);
                }
                if (boreholeCollapse_ != null && checkpoint.BoreholeCollapseState != null)
                {
                    boreholeCollapse_.RestoreState(checkpoint.BoreholeCollapseState);
                }
                specification_ = checkpoint.Specification;
                calibration_ = checkpoint.Calibration;
                hydraulicGeometry_ = checkpoint.HydraulicGeometry;
                preparedGrid_ = checkpoint.PreparedGrid;
                initialBottomAxialDisplacement_ = checkpoint.InitialBottomAxialDisplacement;
                return validation;
            }
        }

        /// <summary>
        /// Atomically replaces all effective calibration values while preserving distributed state.
        /// The selected equation variants and allocated optional subsystems cannot change here.
        /// </summary>
        public ValidationResult ApplyCalibration(SimulationCalibration calibration)
        {
            lock (synchronizationGate_)
            {
                return ApplyCalibrationCore(calibration);
            }
        }

        private ValidationResult ApplyCalibrationCore(SimulationCalibration calibration)
        {
            ArgumentNullException.ThrowIfNull(calibration);
            ValidationResult validation = calibration.Validate(specification_);
            double currentDepth = bitRock_?.GetSnapshot().BottomHoleDepth ?? hydraulicGeometry_.ActiveLength;
            if (!calibration.Scope.Covers(currentDepth))
            {
                validation.AddError("CALIBRATION_SCOPE_DEPTH",
                    $"Calibration does not cover the current bottom-hole depth {currentDepth:R} m.");
            }
            if (calibration.Identity == calibration_.Identity)
            {
                validation.AddError("CALIBRATION_ALREADY_ACTIVE", "The requested calibration version is already active.");
            }
            if (calibration.Identity.CalibrationId == calibration_.Identity.CalibrationId &&
                calibration.Identity.Revision <= calibration_.Identity.Revision)
            {
                validation.AddError("CALIBRATION_REVISION_ORDER",
                    "A replacement calibration revision must be greater than the active revision with the same ID.");
            }
            if (!validation.IsValid)
            {
                return validation;
            }

            SimulationSpecification effective = calibration.ApplyTo(specification_);
            validation.Merge(SimulationValidator.Validate(effective));
            if (!validation.IsValid)
            {
                return validation;
            }
            bool stringMassChanged = effective.DrillStringSections.Zip(
                    specification_.DrillStringSections,
                    (updated, current) => updated.DistributedMass != current.DistributedMass ||
                        updated.DistributedMassMomentOfInertia != current.DistributedMassMomentOfInertia)
                .Any(changed => changed);
            MechanicalMesh? calibratedMesh = null;
            if (stringMassChanged)
            {
                MechanicalMeshBuildResult meshBuild = MechanicalMeshBuilder.Build(
                    effective, mechanics_.Mesh.NodeCoordinates.Where(coordinate =>
                        coordinate > effective.Grid.LengthTolerance &&
                        coordinate < effective.Initialization.ActiveStringLength - effective.Grid.LengthTolerance));
                validation.Merge(meshBuild.Validation);
                calibratedMesh = meshBuild.Mesh;
            }
            if (!validation.IsValid)
            {
                return validation;
            }
            if (calibratedMesh != null)
            {
                validation.Merge(mechanics_.Remesh(calibratedMesh, 0.0));
            }
            validation.Merge(mechanics_.ApplyOptions(effective.Mechanics));
            validation.Merge(hydraulics_.ApplySpecification(effective));
            if (bitRock_ != null)
            {
                validation.Merge(bitRock_.ApplySpecification(effective));
            }
            if (!validation.IsValid)
            {
                return validation;
            }
            specification_ = effective;
            calibration_ = calibration;
            return validation;
        }

        public MechanicalMesh MechanicalMesh => mechanics_.Mesh;

        public ValidationResult EnsureMechanicalNode(double materialCoordinate)
        {
            ValidationResult validation = new();
            if (mechanics_.Mesh.NodeCoordinates.Any(coordinate =>
                System.Math.Abs(coordinate - materialCoordinate) <= specification_.Grid.LengthTolerance))
            {
                return validation;
            }
            MechanicalMeshBuildResult mesh = MechanicalMeshBuilder.Build(
                specification_, new[] { materialCoordinate });
            validation.Merge(mesh.Validation);
            if (!mesh.IsSuccess)
            {
                return validation;
            }
            validation.Merge(mechanics_.Remesh(mesh.Mesh!, 0.0));
            return validation;
        }

        public CoupledPerformanceSnapshot GetPerformanceSnapshot()
        {
            double frequency = System.Diagnostics.Stopwatch.Frequency;
            return new CoupledPerformanceSnapshot(
                successfulSteps_, accumulatedMechanicalSubsteps_, accumulatedBitIterations_,
                accumulatedHydraulicSubsteps_, accumulatedCuttingsSubsteps_,
                mechanicalTicks_ / frequency, geometryTicks_ / frequency,
                cuttingsTicks_ / frequency, hydraulicsTicks_ / frequency,
                snapshotTicks_ / frequency, totalTicks_ / frequency);
        }

        /// <summary>
        /// Changes only the active mechanical string above the unchanged downhole hydraulic domain.
        /// Positive addedLength prepends pipe; negative addedLength removes pipe from the top.
        /// </summary>
        public ValidationResult ReconfigureMechanicalString(
            SimulationSpecification specification,
            MechanicalMesh mechanicalMesh,
            double addedLength)
        {
            ArgumentNullException.ThrowIfNull(specification);
            ArgumentNullException.ThrowIfNull(mechanicalMesh);
            ValidationResult validation = new();
            if (!ValidationNumbers.IsFinite(addedLength))
            {
                validation.AddError("COUPLING_STRING_LENGTH_CHANGE", "The string-length change must be finite in m.");
                return validation;
            }
            if (specification.LedgeIncident != specification_.LedgeIncident)
            {
                validation.AddError("COUPLING_LEDGE_RECONFIGURATION",
                    "A mechanical string reconfiguration cannot add, remove, or change the active ledge incident.");
                return validation;
            }
            if (specification.BoreholeWashout != specification_.BoreholeWashout)
            {
                validation.AddError("COUPLING_WASHOUT_RECONFIGURATION",
                    "A mechanical string reconfiguration cannot add, remove, or change the active borehole washout model.");
                return validation;
            }
            if (specification.BoreholeCollapse != specification_.BoreholeCollapse)
            {
                validation.AddError("COUPLING_COLLAPSE_RECONFIGURATION",
                    "A mechanical string reconfiguration cannot add, remove, or change the active borehole collapse model.");
                return validation;
            }
            SimulationSpecification effectiveSpecification = calibration_.ApplyTo(specification);
            GridBuildResult grid = PreparedGridBuilder.Build(effectiveSpecification);
            validation.Merge(grid.Validation);
            if (!grid.IsSuccess)
            {
                return validation;
            }
            double expectedLength = mechanics_.Mesh.NodeCoordinates[^1] + addedLength;
            if (expectedLength <= 0.0 ||
                System.Math.Abs(mechanicalMesh.NodeCoordinates[^1] - expectedLength) > specification.Grid.LengthTolerance)
            {
                validation.AddError("COUPLING_STRING_REMESH_LENGTH",
                    "The replacement mechanical mesh does not match the requested active-string length change.");
                return validation;
            }

            BitRockSnapshot? bitState = bitRock_?.GetSnapshot();
            validation.Merge(mechanics_.Remesh(mechanicalMesh, -addedLength));
            if (!validation.IsValid)
            {
                return validation;
            }
            hydraulics_.ReconfigureStringTop(effectiveSpecification);
            specification_ = effectiveSpecification;
            preparedGrid_ = grid.Grid!;
            double currentBitDepth = bitState?.BitDepth ?? hydraulicGeometry_.ActiveLength;
            initialBottomAxialDisplacement_ = mechanics_.GetSnapshot().AxialDisplacement[^1] -
                (currentBitDepth - specification.Initialization.BitDepth);
            return validation;
        }

        /// <summary>
        /// Preserves all accepted distributed states and begins a new production-time and conservation-accounting interval.
        /// </summary>
        public CoupledSnapshot RebaseTime()
        {
            mechanics_.RebaseTime();
            hydraulics_.RebaseTime();
            bitRock_?.RebaseTime();
            cuttings_?.RebaseTime();
            ledgeIncident_?.RebaseTime();
            boreholeWashout_?.RebaseTime();
            boreholeCollapse_?.RebaseTime();
            return GetSnapshot();
        }

        private static BitRockInteractionModel? CreateBitRockModel(SimulationSpecification specification)
        {
            if (specification.BitRock != null)
            {
                return new BitRockInteraction(
                    specification.BitRock,
                    specification.Initialization.BitDepth,
                    specification.Initialization.BottomHoleDepth);
            }
            if (specification.DetournayBitRock != null)
            {
                return new DetournayBitRockInteraction(
                    specification.DetournayBitRock,
                    specification.Initialization.BitDepth,
                    specification.Initialization.BottomHoleDepth);
            }
            return null;
        }

        public CoupledStepResult Advance(double timeStep, CoupledStepInputs inputs)
        {
            lock (synchronizationGate_)
            {
                return AdvanceCore(timeStep, inputs);
            }
        }

        private CoupledStepResult AdvanceCore(double timeStep, CoupledStepInputs inputs)
        {
            if (!ValidationNumbers.IsFinite(timeStep) || timeStep <= 0.0 ||
                timeStep <= options_.MaximumHydraulicMechanicalCouplingTimeStep)
            {
                return AdvanceCorrectedInterval(timeStep, inputs);
            }
            if (specification_.Mechanics.DynamicsMode == MechanicalDynamicsMode.Disabled)
            {
                return AdvancePass(timeStep, inputs, null);
            }

            object mechanicalCheckpoint = mechanics_.CaptureState();
            object hydraulicCheckpoint = hydraulics_.CaptureState();
            object? bitCheckpoint = bitRock_?.CaptureState();
            object? cuttingsCheckpoint = cuttings_?.CaptureState();
            object? ledgeIncidentCheckpoint = ledgeIncident_?.CaptureState();
            object? boreholeWashoutCheckpoint = boreholeWashout_?.CaptureState();
            object? boreholeCollapseCheckpoint = boreholeCollapse_?.CaptureState();
            HydraulicGeometry geometryCheckpoint = hydraulicGeometry_;
            double bottomDisplacementCheckpoint = initialBottomAxialDisplacement_;
            PerformanceCounters performanceCheckpoint = CapturePerformanceCounters();
            MechanicalSnapshot initialMechanical = mechanics_.GetSnapshot();
            HydraulicTransientSnapshot initialHydraulics = hydraulics_.GetSnapshot();

            CoupledStepResult outerPredictor = AdvancePass(timeStep, inputs, null);
            if (!outerPredictor.IsSuccess || !RequiresHydraulicLoadCorrection(
                    initialMechanical, initialHydraulics, geometryCheckpoint,
                    outerPredictor.Snapshot.Hydraulics, hydraulicGeometry_, inputs.AnnularOutletPressure))
            {
                return outerPredictor;
            }
            PerformanceCounters predictorWork = CapturePerformanceCounters();
            RestoreInterval(mechanicalCheckpoint, hydraulicCheckpoint, bitCheckpoint,
                geometryCheckpoint, cuttingsCheckpoint, ledgeIncidentCheckpoint, boreholeWashoutCheckpoint, boreholeCollapseCheckpoint);
            initialBottomAxialDisplacement_ = bottomDisplacementCheckpoint;
            RestorePerformanceCounters(performanceCheckpoint);

            // Restored solver buffers can be updated in place by a successful subinterval.
            // Keep an independent snapshot in case a later subinterval rejects the outer step.
            mechanicalCheckpoint = mechanics_.CaptureState();
            hydraulicCheckpoint = hydraulics_.CaptureState();
            bitCheckpoint = bitRock_?.CaptureState();
            cuttingsCheckpoint = cuttings_?.CaptureState();
            ledgeIncidentCheckpoint = ledgeIncident_?.CaptureState();
            boreholeWashoutCheckpoint = boreholeWashout_?.CaptureState();
            boreholeCollapseCheckpoint = boreholeCollapse_?.CaptureState();

            ValidationResult validation = new();
            int intervalCount = (int)System.Math.Ceiling(
                timeStep / options_.MaximumHydraulicMechanicalCouplingTimeStep);
            double interval = timeStep / intervalCount;
            int mechanicalSubsteps = 0;
            int hydraulicSubsteps = 0;
            int bitIterations = 0;
            int cuttingsSubsteps = 0;
            CoupledStepResult? accepted = null;
            for (int index = 0; index < intervalCount; index++)
            {
                accepted = AdvanceCorrectedInterval(interval, inputs);
                validation.Merge(accepted.Validation);
                mechanicalSubsteps += accepted.MechanicalSubsteps;
                hydraulicSubsteps += accepted.HydraulicSubsteps;
                bitIterations += accepted.BitIterations;
                cuttingsSubsteps += accepted.CuttingsSubsteps;
                if (!accepted.IsSuccess)
                {
                    RestoreInterval(mechanicalCheckpoint, hydraulicCheckpoint, bitCheckpoint,
                        geometryCheckpoint, cuttingsCheckpoint, ledgeIncidentCheckpoint, boreholeWashoutCheckpoint, boreholeCollapseCheckpoint);
                    initialBottomAxialDisplacement_ = bottomDisplacementCheckpoint;
                    RestorePerformanceCounters(performanceCheckpoint);
                    return new CoupledStepResult(GetSnapshot(), validation, mechanicalSubsteps,
                        hydraulicSubsteps, bitIterations, cuttingsSubsteps);
                }
            }
            AddPredictorWork(performanceCheckpoint, predictorWork);
            return new CoupledStepResult(accepted!.Snapshot, validation, mechanicalSubsteps,
                hydraulicSubsteps, bitIterations, cuttingsSubsteps);
        }

        private CoupledStepResult AdvanceCorrectedInterval(double timeStep, CoupledStepInputs inputs)
        {
            if (specification_.Mechanics.DynamicsMode == MechanicalDynamicsMode.Disabled)
            {
                return AdvancePass(timeStep, inputs, null);
            }

            object mechanicalCheckpoint = mechanics_.CaptureState();
            object hydraulicCheckpoint = hydraulics_.CaptureState();
            object? bitCheckpoint = bitRock_?.CaptureState();
            object? cuttingsCheckpoint = cuttings_?.CaptureState();
            object? ledgeIncidentCheckpoint = ledgeIncident_?.CaptureState();
            object? boreholeWashoutCheckpoint = boreholeWashout_?.CaptureState();
            object? boreholeCollapseCheckpoint = boreholeCollapse_?.CaptureState();
            HydraulicGeometry geometryCheckpoint = hydraulicGeometry_;
            double bottomDisplacementCheckpoint = initialBottomAxialDisplacement_;
            PerformanceCounters performanceCheckpoint = CapturePerformanceCounters();
            MechanicalSnapshot initialMechanical = mechanics_.GetSnapshot();
            HydraulicTransientSnapshot initialHydraulics = hydraulics_.GetSnapshot();

            CoupledStepResult predictor = AdvancePass(timeStep, inputs, null);
            if (!predictor.IsSuccess || !RequiresHydraulicLoadCorrection(
                    initialMechanical, initialHydraulics, geometryCheckpoint,
                    predictor.Snapshot.Hydraulics, hydraulicGeometry_, inputs.AnnularOutletPressure))
            {
                return predictor;
            }

            HydraulicLoadPrediction prediction = new(predictor.Snapshot.Hydraulics, hydraulicGeometry_);
            PerformanceCounters predictorWork = CapturePerformanceCounters();
            RestoreInterval(mechanicalCheckpoint, hydraulicCheckpoint, bitCheckpoint,
                geometryCheckpoint, cuttingsCheckpoint, ledgeIncidentCheckpoint, boreholeWashoutCheckpoint, boreholeCollapseCheckpoint);
            initialBottomAxialDisplacement_ = bottomDisplacementCheckpoint;
            RestorePerformanceCounters(performanceCheckpoint);

            CoupledStepResult corrected = AdvancePass(timeStep, inputs, prediction);
            if (corrected.IsSuccess)
            {
                AddPredictorWork(performanceCheckpoint, predictorWork);
            }
            return corrected;
        }

        private CoupledStepResult AdvancePass(
            double timeStep,
            CoupledStepInputs inputs,
            HydraulicLoadPrediction? hydraulicLoadPrediction)
        {
            ArgumentNullException.ThrowIfNull(inputs);
            ValidationResult validation = new();
            if (!Enum.IsDefined(inputs.SlipsBoundary) ||
                (inputs.SlipsBoundary != SlipsBoundaryMode.SimulatorCommanded &&
                 (inputs.AxialConstraintMaterialCoordinate.HasValue || inputs.AxialConstraintDisplacement.HasValue)))
            {
                validation.AddError("COUPLING_SLIPS_BOUNDARY",
                    "Commanded axial support constraints are only valid in simulator mode.");
                return new CoupledStepResult(GetSnapshot(), validation, 0, 0);
            }
            if (inputs.SlipsBoundary == SlipsBoundaryMode.DigitalTwinInSlips)
            {
                // Travelling equipment can move independently of the supported string.
                inputs = inputs with { TopAxialVelocity = 0.0, TopAngularVelocity = 0.0 };
            }
            if (!ValidationNumbers.IsFinite(timeStep) || timeStep <= 0.0)
            {
                validation.AddError("COUPLING_TIME_STEP", "Coupling time step must be finite and positive in s.");
                return new CoupledStepResult(GetSnapshot(), validation, 0, 0);
            }
            if (!ValidationNumbers.IsFinite(inputs.AnnularOutletPressure) || inputs.AnnularOutletPressure <= 0.0)
            {
                validation.AddError("COUPLING_OUTLET_PRESSURE", "Annular outlet pressure must be finite, positive, and absolute in Pa.");
                return new CoupledStepResult(GetSnapshot(), validation, 0, 0);
            }
            if (cuttings_ != null && inputs.DepositedBedArea != null)
            {
                validation.AddError("COUPLING_BED_OWNERSHIP", "Deposited-bed area is owned by the cuttings transport state when transport is configured.");
                return new CoupledStepResult(GetSnapshot(), validation, 0, 0);
            }
            MudPropertyCorrection? inletMudCorrection = inputs.InletMudPropertyCorrection;
            if (inputs.InletMudProperties != null)
            {
                if (inletMudCorrection != null)
                {
                    validation.AddError("MUD_VARIATION_AMBIGUOUS_INPUT",
                        "Supply either an inlet mud-property measurement or a precomputed correction, not both.");
                    return new CoupledStepResult(GetSnapshot(), validation, 0, 0);
                }
                if (specification_.MudPropertyVariation == null)
                {
                    validation.AddError("MUD_VARIATION_NOT_CONFIGURED",
                        "An inlet mud-property measurement requires MudPropertyVariationOptions in the simulation specification.");
                    return new CoupledStepResult(GetSnapshot(), validation, 0, 0);
                }
                try
                {
                    inletMudCorrection = MudPropertyCorrection.FromMeasurement(
                        specification_.Pvt,
                        specification_.Rheology,
                        specification_.MudPropertyVariation.HighGravitySolidPvt,
                        inputs.InletMudProperties,
                        specification_.MudPropertyVariation.MaximumAbsolutePvtBlend);
                }
                catch (ArgumentException exception)
                {
                    validation.AddError("MUD_VARIATION_MEASUREMENT", exception.Message);
                    return new CoupledStepResult(GetSnapshot(), validation, 0, 0);
                }
            }
            if (inputs.AxialConstraintMaterialCoordinate.HasValue != inputs.AxialConstraintDisplacement.HasValue)
            {
                validation.AddError("COUPLING_AXIAL_CONSTRAINT",
                    "The axial support requires both a material coordinate and a displacement.");
                return new CoupledStepResult(GetSnapshot(), validation, 0, 0);
            }
            int? axialConstraintNode = null;
            if (inputs.AxialConstraintMaterialCoordinate is double constraintCoordinate)
            {
                axialConstraintNode = Enumerable.Range(0, mechanics_.Mesh.NodeCount)
                    .FirstOrDefault(index => System.Math.Abs(
                        mechanics_.Mesh.NodeCoordinates[index] - constraintCoordinate) <= specification_.Grid.LengthTolerance);
                if (axialConstraintNode <= 0 || axialConstraintNode >= mechanics_.Mesh.NodeCount - 1 ||
                    !ValidationNumbers.IsFinite(inputs.AxialConstraintDisplacement!.Value))
                {
                    validation.AddError("COUPLING_AXIAL_CONSTRAINT_NODE",
                        "The axial support coordinate must identify a prepared internal mechanical node.");
                    return new CoupledStepResult(GetSnapshot(), validation, 0, 0);
                }
            }

            object mechanicalCheckpoint = mechanics_.CaptureState();
            double bottomDisplacementDatum = initialBottomAxialDisplacement_;
            object hydraulicCheckpoint = hydraulics_.CaptureState();
            object? bitCheckpoint = bitRock_?.CaptureState();
            object? cuttingsCheckpoint = cuttings_?.CaptureState();
            object? ledgeIncidentCheckpoint = ledgeIncident_?.CaptureState();
            object? boreholeWashoutCheckpoint = boreholeWashout_?.CaptureState();
            object? boreholeCollapseCheckpoint = boreholeCollapse_?.CaptureState();
            HydraulicGeometry geometryCheckpoint = hydraulicGeometry_;
            long totalStart = System.Diagnostics.Stopwatch.GetTimestamp();
            long mechanicalStart = System.Diagnostics.Stopwatch.GetTimestamp();
            HydraulicTransientSnapshot hydraulicSnapshot = hydraulics_.GetSnapshot();
            bool mechanicsDisabled = specification_.Mechanics.DynamicsMode == MechanicalDynamicsMode.Disabled;
            int mechanicalSubsteps = specification_.Mechanics.DynamicsMode is MechanicalDynamicsMode.SteadyState or MechanicalDynamicsMode.Disabled
                ? 1
                : (int)System.Math.Ceiling(timeStep / options_.MaximumMechanicalTimeStep);
            double mechanicalStep = timeStep / mechanicalSubsteps;
            int bitIterations = 0;
            for (int step = 0; step < mechanicalSubsteps; step++)
            {
                if (mechanicsDisabled)
                {
                    MechanicalStepResult disabledResult = mechanics_.Advance(
                        mechanicalStep,
                        new MechanicalStepInputs(inputs.TopAxialVelocity, inputs.TopAngularVelocity));
                    validation.Merge(disabledResult.Validation);
                    if (!disabledResult.IsSuccess)
                    {
                        RestoreInterval(mechanicalCheckpoint, hydraulicCheckpoint, bitCheckpoint, geometryCheckpoint, cuttingsCheckpoint, ledgeIncidentCheckpoint, boreholeWashoutCheckpoint, boreholeCollapseCheckpoint);
                        return new CoupledStepResult(GetSnapshot(), validation, step, 0, bitIterations);
                    }
                    continue;
                }
                MechanicalSnapshot currentMechanical = mechanics_.GetSnapshot();
                MechanicalCouplingLoads loads = CouplingMapper.BuildMechanicalLoads(
                    specification_, mechanics_.Mesh, currentMechanical, hydraulicGeometry_, hydraulicSnapshot,
                    inputs.AnnularOutletPressure);
                if (hydraulicLoadPrediction is not null)
                {
                    MechanicalCouplingLoads predictedLoads = CouplingMapper.BuildMechanicalLoads(
                        specification_, mechanics_.Mesh, currentMechanical,
                        hydraulicLoadPrediction.Geometry, hydraulicLoadPrediction.Hydraulics,
                        inputs.AnnularOutletPressure);
                    double correctorFraction = (step + 0.5) / mechanicalSubsteps;
                    loads = InterpolateLoads(loads, predictedLoads, correctorFraction);
                }
                IReadOnlyList<double> externalAxialForces = loads.ExternalAxialForces;
                IReadOnlyList<double>? externalTorques = null;
                if (ledgeIncident_ != null)
                {
                    double currentBitDepth = bitRock_?.GetSnapshot().BitDepth ??
                        specification_.Initialization.BitDepth +
                        currentMechanical.AxialDisplacement[^1] - bottomDisplacementDatum;
                    LedgeIncidentLoads ledgeLoads = ledgeIncident_.Advance(
                        mechanicalStep,
                        currentBitDepth,
                        currentMechanical.AxialVelocity[^1],
                        currentMechanical.AngularVelocity[^1]);
                    double[] axialLoads = loads.ExternalAxialForces.ToArray();
                    double[] torqueLoads = new double[mechanics_.Mesh.NodeCount];
                    axialLoads[^1] += ledgeLoads.AxialForce;
                    torqueLoads[^1] += ledgeLoads.Torque;
                    externalAxialForces = Array.AsReadOnly(axialLoads);
                    externalTorques = Array.AsReadOnly(torqueLoads);
                }
                if (cuttings_ != null && specification_.Cuttings?.BedObstruction != null)
                {
                    double currentBitDepth = bitRock_?.GetSnapshot().BitDepth ??
                        specification_.Initialization.BitDepth +
                        currentMechanical.AxialDisplacement[^1] - bottomDisplacementDatum;
                    BedObstructionLoads bedLoads = cuttings_.EvaluateBedObstructionLoads(
                        currentBitDepth,
                        currentMechanical.AxialVelocity[^1],
                        currentMechanical.AngularVelocity[^1]);
                    double[] axialLoads = externalAxialForces.ToArray();
                    double[] torqueLoads = externalTorques?.ToArray() ??
                        new double[mechanics_.Mesh.NodeCount];
                    axialLoads[^1] += bedLoads.AxialForce;
                    torqueLoads[^1] += bedLoads.Torque;
                    externalAxialForces = Array.AsReadOnly(axialLoads);
                    externalTorques = Array.AsReadOnly(torqueLoads);
                }
                if (boreholeCollapse_ != null)
                {
                    double currentBitDepth = bitRock_?.GetSnapshot().BitDepth ??
                        specification_.Initialization.BitDepth +
                        currentMechanical.AxialDisplacement[^1] - bottomDisplacementDatum;
                    BoreholeCollapseLoads collapseLoads = boreholeCollapse_.EvaluateLoads(
                        currentBitDepth,
                        currentMechanical.AxialVelocity[^1],
                        currentMechanical.AngularVelocity[^1]);
                    double[] axialLoads = externalAxialForces.ToArray();
                    double[] torqueLoads = externalTorques?.ToArray() ??
                        new double[mechanics_.Mesh.NodeCount];
                    axialLoads[^1] += collapseLoads.AxialForce;
                    torqueLoads[^1] += collapseLoads.Torque;
                    externalAxialForces = Array.AsReadOnly(axialLoads);
                    externalTorques = Array.AsReadOnly(torqueLoads);
                }
                if (bitRock_ != null && bitRock_.GetSnapshot().IsOnBottom)
                {
                    OnBottomStepResult bitResult = OnBottomCoupling.Advance(
                        mechanics_,
                        bitRock_,
                        mechanicalStep,
                        new OnBottomStepInputs(
                            inputs.TopAxialVelocity,
                            inputs.TopAngularVelocity,
                            bitRock_.GetSnapshot().BitDepth,
                            externalAxialForces,
                            externalTorques,
                            loads.ContactNormalForces,
                            axialConstraintNode,
                            inputs.AxialConstraintDisplacement),
                        onBottomOptions_);
                    validation.Merge(bitResult.Validation);
                    bitIterations += bitResult.Iterations;
                    if (!bitResult.IsSuccess)
                    {
                        RestoreInterval(mechanicalCheckpoint, hydraulicCheckpoint, bitCheckpoint, geometryCheckpoint, cuttingsCheckpoint, ledgeIncidentCheckpoint, boreholeWashoutCheckpoint, boreholeCollapseCheckpoint);
                        return new CoupledStepResult(GetSnapshot(), validation, step, 0, bitIterations);
                    }
                    if (!bitResult.BitRock.IsOnBottom)
                    {
                        // The first free step starts from the last accepted bit depth. Keep that
                        // datum for subsequent transient free steps and commit it with the interval.
                        bottomDisplacementDatum = bitResult.Mechanical.AxialDisplacement[^1] -
                            (bitResult.BitRock.BitDepth - specification_.Initialization.BitDepth);
                    }
                }
                else
                {
                    MechanicalStepResult result = mechanics_.Advance(
                        mechanicalStep,
                        new MechanicalStepInputs(
                            inputs.TopAxialVelocity,
                            inputs.TopAngularVelocity,
                            externalAxialForces,
                            externalTorques,
                            loads.ContactNormalForces,
                            AxialConstraintNode: axialConstraintNode,
                            AxialConstraintDisplacement: inputs.AxialConstraintDisplacement));
                    validation.Merge(result.Validation);
                    if (!result.IsSuccess)
                    {
                        RestoreInterval(mechanicalCheckpoint, hydraulicCheckpoint, bitCheckpoint, geometryCheckpoint, cuttingsCheckpoint, ledgeIncidentCheckpoint, boreholeWashoutCheckpoint, boreholeCollapseCheckpoint);
                        return new CoupledStepResult(GetSnapshot(), validation, step, 0, bitIterations);
                    }
                    if (bitRock_ != null)
                    {
                        double unconstrainedDepth = specification_.Mechanics.DynamicsMode == MechanicalDynamicsMode.SteadyState
                            ? bitRock_.GetSnapshot().BitDepth + result.Snapshot.AxialVelocity[^1] * mechanicalStep
                            : specification_.Initialization.BitDepth +
                                result.Snapshot.AxialDisplacement[^1] - bottomDisplacementDatum;
                        double currentDepth = System.Math.Clamp(
                            unconstrainedDepth,
                            0.0,
                            bitRock_.GetSnapshot().BottomHoleDepth);
                        BitRockStepResult freeBit = bitRock_.Advance(
                            mechanicalStep,
                            currentDepth,
                            result.Snapshot.AxialVelocity[^1],
                            result.Snapshot.AngularVelocity[^1],
                            0.0);
                        validation.Merge(freeBit.Validation);
                        if (!freeBit.IsSuccess)
                        {
                            RestoreInterval(mechanicalCheckpoint, hydraulicCheckpoint, bitCheckpoint, geometryCheckpoint,
                                cuttingsCheckpoint, ledgeIncidentCheckpoint, boreholeWashoutCheckpoint, boreholeCollapseCheckpoint);
                            return new CoupledStepResult(GetSnapshot(), validation, step, 0, bitIterations);
                        }
                    }
                }
            }
            int reportedMechanicalSubsteps = mechanicsDisabled ? 0 : mechanicalSubsteps;
            long mechanicalElapsed = System.Diagnostics.Stopwatch.GetTimestamp() - mechanicalStart;

            long geometryStart = System.Diagnostics.Stopwatch.GetTimestamp();
            if (bitRock_ != null && specification_.Hydraulics.DynamicsMode != HydraulicDynamicsMode.Disabled)
            {
                double currentBitDepth = bitRock_.GetSnapshot().BitDepth;
                double remapDistance = System.Math.Max(
                    specification_.Grid.LengthTolerance,
                    options_.MaximumUnremappedBitAdvance);
                if (System.Math.Abs(currentBitDepth - hydraulicGeometry_.ActiveLength) > remapDistance)
                {
                    if (cuttings_ == null && inputs.DepositedBedArea != null && inputs.DepositedBedArea.Any(area => area > 0.0))
                    {
                        validation.AddError("COUPLING_BED_DOMAIN_GROWTH", "A requested nonzero deposited-bed field cannot be applied during hydraulic-domain growth.");
                        RestoreInterval(mechanicalCheckpoint, hydraulicCheckpoint, bitCheckpoint, geometryCheckpoint, cuttingsCheckpoint, ledgeIncidentCheckpoint, boreholeWashoutCheckpoint, boreholeCollapseCheckpoint);
                        return new CoupledStepResult(GetSnapshot(), validation, reportedMechanicalSubsteps, 0, bitIterations);
                    }
                    HydraulicGeometryBuildResult geometryResult = HydraulicGeometryBuilder.Build(
                        specification_, preparedGrid_, currentBitDepth);
                    validation.Merge(geometryResult.Validation);
                    if (!geometryResult.IsSuccess)
                    {
                        RestoreInterval(mechanicalCheckpoint, hydraulicCheckpoint, bitCheckpoint, geometryCheckpoint, cuttingsCheckpoint, ledgeIncidentCheckpoint, boreholeWashoutCheckpoint, boreholeCollapseCheckpoint);
                        return new CoupledStepResult(GetSnapshot(), validation, reportedMechanicalSubsteps, 0, bitIterations);
                    }
                    IReadOnlyList<double>? remappedBedArea = null;
                    IReadOnlyList<double>? remappedPackedFraction = null;
                    IReadOnlyList<double>? remappedBedObstructionFraction = null;
                    if (cuttings_ != null)
                    {
                        CuttingsDomainRemapResult cuttingsRemap = cuttings_.RemapDomain(geometryResult.Geometry!);
                        validation.Merge(cuttingsRemap.Validation);
                        if (!cuttingsRemap.IsSuccess)
                        {
                            RestoreInterval(mechanicalCheckpoint, hydraulicCheckpoint, bitCheckpoint, geometryCheckpoint,
                                cuttingsCheckpoint, ledgeIncidentCheckpoint, boreholeWashoutCheckpoint, boreholeCollapseCheckpoint);
                            return new CoupledStepResult(GetSnapshot(), validation, reportedMechanicalSubsteps, 0, bitIterations);
                        }
                        remappedPackedFraction = cuttingsRemap.Snapshot.PackedAreaFraction;
                        remappedBedObstructionFraction = cuttingsRemap.Snapshot.BedObstructionAreaFraction;
                        remappedBedArea = Array.AsReadOnly(cuttingsRemap.Snapshot.DepositedBedArea
                            .Select((bed, index) => bed +
                                (remappedPackedFraction?[index] ?? 0.0) *
                                geometryResult.Geometry!.Cells[index].GeometricAnnularArea +
                                (remappedBedObstructionFraction?[index] ?? 0.0) *
                                geometryResult.Geometry!.Cells[index].GeometricAnnularArea)
                            .ToArray());
                    }
                    HydraulicDomainRemapResult remap = hydraulics_.RemapDomain(
                        geometryResult.Geometry!,
                        remappedBedArea,
                        cuttings_?.GetSnapshot().SuspendedVolumeFraction,
                        remappedPackedFraction,
                        remappedBedObstructionFraction);
                    validation.Merge(remap.Validation);
                    if (!remap.IsSuccess)
                    {
                        RestoreInterval(mechanicalCheckpoint, hydraulicCheckpoint, bitCheckpoint, geometryCheckpoint, cuttingsCheckpoint, ledgeIncidentCheckpoint, boreholeWashoutCheckpoint, boreholeCollapseCheckpoint);
                        return new CoupledStepResult(GetSnapshot(), validation, reportedMechanicalSubsteps, 0, bitIterations);
                    }
                    hydraulicGeometry_ = geometryResult.Geometry!;
                }
            }
            IReadOnlyList<double>? washoutSolidVolumeRate = null;
            if (boreholeWashout_ != null)
            {
                HydraulicTransientSnapshot hydraulicState = hydraulics_.GetSnapshot();
                double currentBitDepth = bitRock_?.GetSnapshot().BitDepth ?? hydraulicGeometry_.ActiveLength;
                double actualBitFlow = hydraulicState.InternalFaceFlow.Count > 0
                    ? hydraulicState.InternalFaceFlow[^1]
                    : 0.0;
                BoreholeWashoutStepResult washoutResult = boreholeWashout_.Advance(
                    timeStep,
                    hydraulicGeometry_,
                    hydraulicState,
                    currentBitDepth,
                    actualBitFlow);
                validation.Merge(washoutResult.Validation);
                if (!washoutResult.IsSuccess)
                {
                    RestoreInterval(mechanicalCheckpoint, hydraulicCheckpoint, bitCheckpoint,
                        geometryCheckpoint, cuttingsCheckpoint, ledgeIncidentCheckpoint, boreholeWashoutCheckpoint, boreholeCollapseCheckpoint);
                    return new CoupledStepResult(GetSnapshot(), validation, reportedMechanicalSubsteps, 0, bitIterations);
                }
                washoutSolidVolumeRate = washoutResult.DistributedSolidVolumeRate;
                if (washoutResult.GeometryChanged)
                {
                    CuttingsDomainRemapResult cuttingsRemap = cuttings_!.RemapDomain(washoutResult.Geometry);
                    validation.Merge(cuttingsRemap.Validation);
                    if (!cuttingsRemap.IsSuccess)
                    {
                        RestoreInterval(mechanicalCheckpoint, hydraulicCheckpoint, bitCheckpoint,
                            geometryCheckpoint, cuttingsCheckpoint, ledgeIncidentCheckpoint, boreholeWashoutCheckpoint, boreholeCollapseCheckpoint);
                        return new CoupledStepResult(GetSnapshot(), validation, reportedMechanicalSubsteps, 0, bitIterations);
                    }
                    IReadOnlyList<double>? packedFraction = cuttingsRemap.Snapshot.PackedAreaFraction;
                    IReadOnlyList<double>? bedObstructionFraction = cuttingsRemap.Snapshot.BedObstructionAreaFraction;
                    double[] excludedBedArea = cuttingsRemap.Snapshot.DepositedBedArea
                        .Select((bed, index) => bed +
                            (packedFraction?[index] ?? 0.0) *
                            washoutResult.Geometry.Cells[index].GeometricAnnularArea +
                            (bedObstructionFraction?[index] ?? 0.0) *
                            washoutResult.Geometry.Cells[index].GeometricAnnularArea)
                        .ToArray();
                    HydraulicDomainRemapResult hydraulicRemap = hydraulics_.RemapDomain(
                        washoutResult.Geometry,
                        excludedBedArea,
                        cuttingsRemap.Snapshot.SuspendedVolumeFraction,
                        packedFraction,
                        bedObstructionFraction,
                        preserveExistingFluidMass: true);
                    validation.Merge(hydraulicRemap.Validation);
                    if (!hydraulicRemap.IsSuccess)
                    {
                        RestoreInterval(mechanicalCheckpoint, hydraulicCheckpoint, bitCheckpoint,
                            geometryCheckpoint, cuttingsCheckpoint, ledgeIncidentCheckpoint, boreholeWashoutCheckpoint, boreholeCollapseCheckpoint);
                        return new CoupledStepResult(GetSnapshot(), validation, reportedMechanicalSubsteps, 0, bitIterations);
                    }
                    hydraulicGeometry_ = washoutResult.Geometry;
                }
            }
            IReadOnlyList<double>? collapseObstructionArea = null;
            IReadOnlyList<double>? collapseFineSolidVolumeRate = null;
            if (boreholeCollapse_ != null)
            {
                HydraulicWallMotion collapseWallMotion = CouplingMapper.MapWallMotion(
                    specification_, mechanics_.Mesh, mechanics_.GetSnapshot(), hydraulicGeometry_, hydraulics_.GetSnapshot());
                BoreholeCollapseStepResult collapseResult = boreholeCollapse_.Advance(
                    timeStep,
                    hydraulicGeometry_,
                    hydraulics_.GetSnapshot(),
                    bitRock_?.GetSnapshot().BitDepth ?? hydraulicGeometry_.ActiveLength,
                    collapseWallMotion.AxialVelocity,
                    collapseWallMotion.AngularVelocity,
                    inputs.FreezeCuttingsTransport);
                validation.Merge(collapseResult.Validation);
                if (!collapseResult.IsSuccess)
                {
                    RestoreInterval(mechanicalCheckpoint, hydraulicCheckpoint, bitCheckpoint,
                        geometryCheckpoint, cuttingsCheckpoint, ledgeIncidentCheckpoint,
                        boreholeWashoutCheckpoint, boreholeCollapseCheckpoint);
                    return new CoupledStepResult(GetSnapshot(), validation, reportedMechanicalSubsteps, 0, bitIterations);
                }
                collapseObstructionArea = collapseResult.FragmentObstructionArea;
                collapseFineSolidVolumeRate = collapseResult.FineSolidVolumeRate;
                if (collapseResult.GeometryChanged)
                {
                    CuttingsDomainRemapResult cuttingsRemap = cuttings_!.RemapDomain(collapseResult.Geometry);
                    validation.Merge(cuttingsRemap.Validation);
                    if (!cuttingsRemap.IsSuccess)
                    {
                        RestoreInterval(mechanicalCheckpoint, hydraulicCheckpoint, bitCheckpoint,
                            geometryCheckpoint, cuttingsCheckpoint, ledgeIncidentCheckpoint,
                            boreholeWashoutCheckpoint, boreholeCollapseCheckpoint);
                        return new CoupledStepResult(GetSnapshot(), validation, reportedMechanicalSubsteps, 0, bitIterations);
                    }
                    IReadOnlyList<double>? packedFraction = cuttingsRemap.Snapshot.PackedAreaFraction;
                    IReadOnlyList<double>? bedObstructionFraction = cuttingsRemap.Snapshot.BedObstructionAreaFraction;
                    double[] excludedBedArea = cuttingsRemap.Snapshot.DepositedBedArea
                        .Select((bed, index) => bed + collapseResult.FragmentObstructionArea[index] +
                            (packedFraction?[index] ?? 0.0) *
                            collapseResult.Geometry.Cells[index].GeometricAnnularArea +
                            (bedObstructionFraction?[index] ?? 0.0) *
                            collapseResult.Geometry.Cells[index].GeometricAnnularArea)
                        .ToArray();
                    HydraulicDomainRemapResult hydraulicRemap = hydraulics_.RemapDomain(
                        collapseResult.Geometry,
                        excludedBedArea,
                        cuttingsRemap.Snapshot.SuspendedVolumeFraction,
                        packedFraction,
                        bedObstructionFraction);
                    validation.Merge(hydraulicRemap.Validation);
                    if (!hydraulicRemap.IsSuccess)
                    {
                        RestoreInterval(mechanicalCheckpoint, hydraulicCheckpoint, bitCheckpoint,
                            geometryCheckpoint, cuttingsCheckpoint, ledgeIncidentCheckpoint,
                            boreholeWashoutCheckpoint, boreholeCollapseCheckpoint);
                        return new CoupledStepResult(GetSnapshot(), validation, reportedMechanicalSubsteps, 0, bitIterations);
                    }
                    hydraulicGeometry_ = collapseResult.Geometry;
                }
            }
            long geometryElapsed = System.Diagnostics.Stopwatch.GetTimestamp() - geometryStart;

            HydraulicWallMotion wallMotion = CouplingMapper.MapWallMotion(
                specification_, mechanics_.Mesh, mechanics_.GetSnapshot(), hydraulicGeometry_, hydraulics_.GetSnapshot());

            long cuttingsStart = System.Diagnostics.Stopwatch.GetTimestamp();
            int cuttingsSubsteps = 0;
            IReadOnlyList<double>? depositedBed = inputs.DepositedBedArea;
            CuttingsTransportSnapshot? cuttingsSnapshot = null;
            if (cuttings_ != null)
            {
                CuttingsTransportStepResult cuttingsResult;
                if (inputs.FreezeCuttingsTransport)
                {
                    cuttingsResult = cuttings_.AdvanceFrozen(timeStep);
                }
                else
                {
                    BitRockSnapshot? bitState = bitRock_?.GetSnapshot();
                    double[]? distributedSolidVolumeRate = null;
                    if (washoutSolidVolumeRate != null || collapseFineSolidVolumeRate != null)
                    {
                        distributedSolidVolumeRate = Enumerable.Range(0, hydraulicGeometry_.Cells.Count)
                            .Select(index => (washoutSolidVolumeRate?[index] ?? 0.0) +
                                (collapseFineSolidVolumeRate?[index] ?? 0.0))
                            .ToArray();
                    }
                    cuttingsResult = cuttings_.Advance(
                        timeStep,
                        hydraulics_.GetSnapshot(),
                        new CuttingsTransportInputs(
                            bitState?.GeneratedRockVolumeRate ?? 0.0,
                            bitState?.RateOfPenetration ?? 0.0,
                            wallMotion.AngularVelocity,
                            wallMotion.AxialVelocity,
                            bitState?.BitDepth ?? hydraulicGeometry_.ActiveLength,
                            distributedSolidVolumeRate));
                }
                validation.Merge(cuttingsResult.Validation);
                if (!cuttingsResult.IsSuccess)
                {
                    RestoreInterval(mechanicalCheckpoint, hydraulicCheckpoint, bitCheckpoint, geometryCheckpoint,
                        cuttingsCheckpoint, ledgeIncidentCheckpoint, boreholeWashoutCheckpoint, boreholeCollapseCheckpoint);
                    return new CoupledStepResult(
                        GetSnapshot(), validation, reportedMechanicalSubsteps, 0, bitIterations, cuttingsResult.Substeps);
                }
                cuttingsSubsteps = cuttingsResult.Substeps;
                cuttingsSnapshot = cuttingsResult.Snapshot;
                depositedBed = Array.AsReadOnly(cuttingsSnapshot.DepositedBedArea
                    .Select((bed, index) => bed + (collapseObstructionArea?[index] ?? 0.0) +
                        (cuttingsSnapshot.PackedAreaFraction?[index] ?? 0.0) *
                        hydraulicGeometry_.Cells[index].GeometricAnnularArea +
                        (cuttingsSnapshot.BedObstructionAreaFraction?[index] ?? 0.0) *
                        hydraulicGeometry_.Cells[index].GeometricAnnularArea)
                    .ToArray());
            }
            long cuttingsElapsed = System.Diagnostics.Stopwatch.GetTimestamp() - cuttingsStart;

            long hydraulicsStart = System.Diagnostics.Stopwatch.GetTimestamp();
            if (depositedBed != null && depositedBed.Count != hydraulicGeometry_.Cells.Count &&
                depositedBed.All(area => area == 0.0))
            {
                depositedBed = new double[hydraulicGeometry_.Cells.Count];
            }
            HydraulicTransientStepResult hydraulicResult = hydraulics_.Advance(
                timeStep,
                new HydraulicTransientInputs(
                    inputs.InletVolumetricFlowRate,
                    inputs.AnnularOutletPressure,
                    wallMotion.AxialVelocity,
                    wallMotion.AngularVelocity,
                    depositedBed,
                    cuttingsSnapshot?.SuspendedVolumeFraction,
                    wallMotion.Eccentricity,
                    bitRock_?.GetSnapshot().BitDepth ?? hydraulicGeometry_.ActiveLength,
                    bitRock_?.GetSnapshot().BottomHoleDepth ?? specification_.Initialization.BottomHoleDepth,
                    bitRock_?.GetSnapshot().BitAxialVelocity ?? wallMotion.AxialVelocity[^1],
                    inputs.AnnulusAutoFill,
                    inputs.PassiveInletSupplyPressure,
                    inletMudCorrection,
                    inputs.InletFluidTemperature,
                    inputs.InternalFillConfirmation,
                    cuttingsSnapshot?.PackedAreaFraction,
                    cuttingsSnapshot?.BedObstructionAreaFraction));
            if (!hydraulicResult.IsSuccess)
            {
                validation.Merge(hydraulicResult.Validation);
                RestoreInterval(mechanicalCheckpoint, hydraulicCheckpoint, bitCheckpoint, geometryCheckpoint,
                    cuttingsCheckpoint, ledgeIncidentCheckpoint, boreholeWashoutCheckpoint, boreholeCollapseCheckpoint);
                return new CoupledStepResult(
                    GetSnapshot(), validation, reportedMechanicalSubsteps, hydraulicResult.Substeps, bitIterations, cuttingsSubsteps);
            }
            long hydraulicsElapsed = System.Diagnostics.Stopwatch.GetTimestamp() - hydraulicsStart;
            initialBottomAxialDisplacement_ = bottomDisplacementDatum;
            long snapshotStart = System.Diagnostics.Stopwatch.GetTimestamp();
            CoupledSnapshot finalSnapshot = GetSnapshot();
            long snapshotElapsed = System.Diagnostics.Stopwatch.GetTimestamp() - snapshotStart;
            successfulSteps_++;
            accumulatedMechanicalSubsteps_ += reportedMechanicalSubsteps;
            accumulatedBitIterations_ += bitIterations;
            accumulatedHydraulicSubsteps_ += hydraulicResult.Substeps;
            accumulatedCuttingsSubsteps_ += cuttingsSubsteps;
            mechanicalTicks_ += mechanicalElapsed;
            geometryTicks_ += geometryElapsed;
            cuttingsTicks_ += cuttingsElapsed;
            hydraulicsTicks_ += hydraulicsElapsed;
            snapshotTicks_ += snapshotElapsed;
            totalTicks_ += System.Diagnostics.Stopwatch.GetTimestamp() - totalStart;
            return new CoupledStepResult(
                finalSnapshot, validation, reportedMechanicalSubsteps, hydraulicResult.Substeps, bitIterations, cuttingsSubsteps);
        }

        private void RestoreInterval(
            object mechanicalCheckpoint,
            object hydraulicCheckpoint,
            object? bitCheckpoint,
            HydraulicGeometry geometryCheckpoint,
            object? cuttingsCheckpoint,
            object? ledgeIncidentCheckpoint,
            object? boreholeWashoutCheckpoint,
            object? boreholeCollapseCheckpoint)
        {
            mechanics_.RestoreState(mechanicalCheckpoint);
            hydraulics_.RestoreState(hydraulicCheckpoint);
            if (bitRock_ != null && bitCheckpoint != null)
            {
                bitRock_.RestoreState(bitCheckpoint);
            }
            if (cuttings_ != null && cuttingsCheckpoint != null)
            {
                cuttings_.RestoreState(cuttingsCheckpoint);
            }
            if (ledgeIncident_ != null && ledgeIncidentCheckpoint != null)
            {
                ledgeIncident_.RestoreState(ledgeIncidentCheckpoint);
            }
            if (boreholeWashout_ != null && boreholeWashoutCheckpoint != null)
            {
                boreholeWashout_.RestoreState(boreholeWashoutCheckpoint);
            }
            if (boreholeCollapse_ != null && boreholeCollapseCheckpoint != null)
            {
                boreholeCollapse_.RestoreState(boreholeCollapseCheckpoint);
            }
            hydraulicGeometry_ = geometryCheckpoint;
        }

        private bool RequiresHydraulicLoadCorrection(
            MechanicalSnapshot mechanics,
            HydraulicTransientSnapshot initialHydraulics,
            HydraulicGeometry initialGeometry,
            HydraulicTransientSnapshot predictedHydraulics,
            HydraulicGeometry predictedGeometry,
            double annularOutletPressure)
        {
            MechanicalCouplingLoads initial = CouplingMapper.BuildMechanicalLoads(
                specification_, mechanics_.Mesh, mechanics, initialGeometry, initialHydraulics,
                annularOutletPressure);
            MechanicalCouplingLoads predicted = CouplingMapper.BuildMechanicalLoads(
                specification_, mechanics_.Mesh, mechanics, predictedGeometry, predictedHydraulics,
                annularOutletPressure);
            double scale = 1.0;
            double difference = 0.0;
            for (int index = 0; index < initial.ExternalAxialForces.Count; index++)
            {
                scale = System.Math.Max(scale, System.Math.Max(
                    System.Math.Abs(initial.ExternalAxialForces[index]),
                    System.Math.Abs(predicted.ExternalAxialForces[index])));
                difference = System.Math.Max(difference, System.Math.Abs(
                    predicted.ExternalAxialForces[index] - initial.ExternalAxialForces[index]));
                scale = System.Math.Max(scale, System.Math.Max(
                    System.Math.Abs(initial.ContactNormalForces[index]),
                    System.Math.Abs(predicted.ContactNormalForces[index])));
                difference = System.Math.Max(difference, System.Math.Abs(
                    predicted.ContactNormalForces[index] - initial.ContactNormalForces[index]));
            }
            return difference > System.Math.Max(
                1.0, options_.HydraulicLoadCorrectorRelativeTolerance * scale);
        }

        private static MechanicalCouplingLoads InterpolateLoads(
            MechanicalCouplingLoads initial,
            MechanicalCouplingLoads predicted,
            double fraction)
        {
            double[] axial = new double[initial.ExternalAxialForces.Count];
            double[] normal = new double[initial.ContactNormalForces.Count];
            for (int index = 0; index < axial.Length; index++)
            {
                axial[index] = initial.ExternalAxialForces[index] + fraction *
                    (predicted.ExternalAxialForces[index] - initial.ExternalAxialForces[index]);
                normal[index] = initial.ContactNormalForces[index] + fraction *
                    (predicted.ContactNormalForces[index] - initial.ContactNormalForces[index]);
            }
            return new MechanicalCouplingLoads(axial, normal);
        }

        private PerformanceCounters CapturePerformanceCounters() => new(
            successfulSteps_, accumulatedMechanicalSubsteps_, accumulatedBitIterations_,
            accumulatedHydraulicSubsteps_, accumulatedCuttingsSubsteps_, mechanicalTicks_,
            geometryTicks_, cuttingsTicks_, hydraulicsTicks_, snapshotTicks_, totalTicks_);

        private void RestorePerformanceCounters(PerformanceCounters counters)
        {
            successfulSteps_ = counters.SuccessfulSteps;
            accumulatedMechanicalSubsteps_ = counters.MechanicalSubsteps;
            accumulatedBitIterations_ = counters.BitIterations;
            accumulatedHydraulicSubsteps_ = counters.HydraulicSubsteps;
            accumulatedCuttingsSubsteps_ = counters.CuttingsSubsteps;
            mechanicalTicks_ = counters.MechanicalTicks;
            geometryTicks_ = counters.GeometryTicks;
            cuttingsTicks_ = counters.CuttingsTicks;
            hydraulicsTicks_ = counters.HydraulicsTicks;
            snapshotTicks_ = counters.SnapshotTicks;
            totalTicks_ = counters.TotalTicks;
        }

        private void AddPredictorWork(PerformanceCounters before, PerformanceCounters after)
        {
            accumulatedMechanicalSubsteps_ += after.MechanicalSubsteps - before.MechanicalSubsteps;
            accumulatedBitIterations_ += after.BitIterations - before.BitIterations;
            accumulatedHydraulicSubsteps_ += after.HydraulicSubsteps - before.HydraulicSubsteps;
            accumulatedCuttingsSubsteps_ += after.CuttingsSubsteps - before.CuttingsSubsteps;
            mechanicalTicks_ += after.MechanicalTicks - before.MechanicalTicks;
            geometryTicks_ += after.GeometryTicks - before.GeometryTicks;
            cuttingsTicks_ += after.CuttingsTicks - before.CuttingsTicks;
            hydraulicsTicks_ += after.HydraulicsTicks - before.HydraulicsTicks;
            snapshotTicks_ += after.SnapshotTicks - before.SnapshotTicks;
            totalTicks_ += after.TotalTicks - before.TotalTicks;
        }

        private sealed record HydraulicLoadPrediction(
            HydraulicTransientSnapshot Hydraulics,
            HydraulicGeometry Geometry);

        private sealed record PerformanceCounters(
            long SuccessfulSteps,
            long MechanicalSubsteps,
            long BitIterations,
            long HydraulicSubsteps,
            long CuttingsSubsteps,
            long MechanicalTicks,
            long GeometryTicks,
            long CuttingsTicks,
            long HydraulicsTicks,
            long SnapshotTicks,
            long TotalTicks);
    }
}

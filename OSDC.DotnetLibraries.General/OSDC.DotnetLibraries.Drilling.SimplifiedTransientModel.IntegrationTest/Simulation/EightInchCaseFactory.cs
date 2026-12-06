using OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel;

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest.Simulation;

internal sealed record EightInchRuntime(
    ExtractedEightInchCase Case,
    SimulationSpecification Specification,
    MechanicalMesh MechanicalMesh,
    HydraulicGeometry HydraulicGeometry,
    CoupledSimulation Simulation);

internal static class EightInchCaseFactory
{
    internal const double DefaultMaximumRateOfPenetration = 200.0 / 3600.0;
    internal const double DefaultInitialTopOfStringElevation = 28.0;
    internal const double DefaultMaximumTopOfStringElevation = 32.0;

    public static EightInchRuntime Create(
        string casePath,
        BitRockModelKind bitRockModelKind = BitRockModelKind.Mse,
        bool includeToolJoints = true,
        AnnularPressureLossModel annularPressureLossModel = AnnularPressureLossModel.ResultantConcentric,
        MechanicalFrictionModel mechanicalFrictionModel = MechanicalFrictionModel.RegularizedKineticCoulomb,
        RheologyModelKind rheologyModelKind = RheologyModelKind.PowerLaw,
        bool includeSubBitGelPressure = false,
        bool includeTransientHeatTransfer = true,
        MechanicalDynamicsMode mechanicalDynamicsMode = MechanicalDynamicsMode.Transient,
        HydraulicDynamicsMode hydraulicDynamicsMode = HydraulicDynamicsMode.Transient,
        CuttingsTransportMode cuttingsTransportMode = CuttingsTransportMode.Transient,
        double maximumRateOfPenetration = DefaultMaximumRateOfPenetration,
        double initialTopOfStringElevation = DefaultInitialTopOfStringElevation,
        double maximumTopOfStringElevation = DefaultMaximumTopOfStringElevation,
        double initialInternalLiquidLevelDepth = 0.0,
        double initialAnnularLiquidLevelDepth = 0.0,
        bool annulusAutoFill = true,
        double? initialBitDepth = null,
        double? initialBottomHoleDepth = null,
        LedgeIncidentOptions? ledgeIncident = null,
        AnnularPackOffSpecification? annularPackOff = null,
        HighInclinationBedObstructionSpecification? bedObstruction = null,
        BoreholeWashoutOptions? boreholeWashout = null,
        BoreholeCollapseOptions? boreholeCollapse = null,
        double? initialSuspendedCuttingsFraction = null,
        double? initialDepositedBedAreaFraction = null,
        double initialInletFlowRate = 0.0)
    {
        if (!double.IsFinite(maximumRateOfPenetration) || maximumRateOfPenetration < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumRateOfPenetration),
                "Maximum ROP must be finite and nonnegative in m/s.");
        }
        if (!double.IsFinite(initialInletFlowRate) || initialInletFlowRate < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(initialInletFlowRate),
                "Initial inlet flow must be finite and nonnegative in m3/s.");
        }
        if (!double.IsFinite(initialTopOfStringElevation) || initialTopOfStringElevation < 0.0 ||
            !double.IsFinite(maximumTopOfStringElevation) ||
            maximumTopOfStringElevation < initialTopOfStringElevation)
        {
            throw new ArgumentOutOfRangeException(nameof(initialTopOfStringElevation),
                "Top-of-string elevations must be finite, nonnegative, and ordered in m above RTE.");
        }
        ExtractedEightInchCase source = ExtractedEightInchCase.Load(casePath);
        double effectiveBitDepth = initialBitDepth ?? source.BitDepth;
        double effectiveBottomHoleDepth = initialBottomHoleDepth ?? source.BottomHoleDepth;
        if (!double.IsFinite(effectiveBitDepth) || !double.IsFinite(effectiveBottomHoleDepth) ||
            effectiveBitDepth < 0.0 || effectiveBottomHoleDepth < effectiveBitDepth)
        {
            throw new ArgumentOutOfRangeException(nameof(initialBitDepth),
                "Initial playback depths must be finite, nonnegative, and bit depth cannot exceed bottom-hole depth.");
        }
        const double youngModulus = 210.0e9;
        const double poissonRatio = 0.30;

        DrillStringSection[] sourceStringSections = source.StringSections.Select((section, sectionIndex) =>
        {
            ToolJointSpecification? toolJoint = includeToolJoints && section.ToolJointOutsideDiameter.HasValue
                ? new ToolJointSpecification(
                    section.ToolJointOutsideDiameter.Value,
                    section.ToolJointInsideDiameter ?? throw new InvalidDataException("Tool-joint ID is missing."),
                    section.ToolJointLength ?? throw new InvalidDataException("Tool-joint length is missing."),
                    section.AverageJointLength ?? throw new InvalidDataException("Average joint length is missing."),
                    section.HydraulicEccentricity)
                : null;
            double distributedInertia = toolJoint?.AdjustedDistributedMassMomentOfInertia(
                section.OutsideDiameter,
                section.InsideDiameter,
                section.DistributedMass) ??
                PolarMassMomentPerLength(section.DistributedMass, section.OutsideDiameter, section.InsideDiameter);
            return new DrillStringSection(
                section.Start,
                section.End,
                section.OutsideDiameter,
                section.InsideDiameter,
                section.DistributedMass,
                youngModulus,
                poissonRatio,
                distributedInertia,
                toolJoint,
                $"string-section-{sectionIndex}");
        })
            .ToArray();
        double activeStringLength = effectiveBitDepth + initialTopOfStringElevation;
        DrillStringSection[] stringSections = ResizeStringFromTop(sourceStringSections, activeStringLength);
        double maximumDrillableDepth =
            System.Math.Max(effectiveBitDepth, effectiveBottomHoleDepth) + maximumTopOfStringElevation;
        WellboreSection[] wellSections = ResizeWellbore(
            source.WellSections.Select(section =>
                new WellboreSection(section.Start, section.End, section.Diameter, section.Roughness)).ToArray(),
            effectiveBottomHoleDepth,
            initialTopOfStringElevation);
        TrajectoryStation[] trajectory = ExtendSurvey(source.Survey, maximumDrillableDepth).Select(station =>
            new TrajectoryStation(station.MeasuredDepth, station.Inclination, station.Azimuth)).ToArray();
        IReadOnlyList<ExtractedTemperaturePoint> extendedTemperatures =
            ExtendTemperatures(source.Temperatures, maximumDrillableDepth);
        TemperatureProfile internalTemperature = new(extendedTemperatures.Select(point =>
            new TemperaturePoint(point.MeasuredDepth, point.Internal)));
        TemperatureProfile annularTemperature = new(extendedTemperatures.Select(point =>
            new TemperaturePoint(point.MeasuredDepth, point.Annular)));

        MechanicalOptions mechanics = MechanicalOptions.Default with
        {
            CoulombFrictionCoefficient = 0.20,
            AxialRegularizationSpeed = 0.10,
            TangentialRegularizationSpeed = 0.10,
            SlipSpeedFloor = 1.0e-8,
            AxialModalDampingRatio = 0.02,
            TorsionalModalDampingRatio = 0.02,
            MaximumNonlinearIterations = 200,
            NonlinearVelocityTolerance = 1.0e-4,
            FrictionModel = mechanicalFrictionModel,
            StaticFrictionCoefficient = 0.30,
            StaticVelocityThreshold = 1.0e-4,
            StribeckCriticalSlipSpeed = 0.01,
            DynamicsMode = mechanicalDynamicsMode
        };
        HydraulicOptions hydraulics = HydraulicOptions.Default with
        {
            BitPressureLossCoefficient = source.BitPressureLossCoefficient,
            BhaPressureLossCoefficient = source.BhaPressureLossCoefficient ?? 0.0,
            PressureTolerance = 1.0,
            MaximumPressureIterations = 60,
            AnnularPressureLossModel = annularPressureLossModel,
            DynamicsMode = hydraulicDynamicsMode,
            LiquidLevels = new LiquidLevelTrackingOptions(
                initialInternalLiquidLevelDepth,
                initialAnnularLiquidLevelDepth,
                annulusAutoFill,
                AnnulusAutoFillTargetDepth: 0.0,
                FreeSurfacePressure: source.OutletPressure),
            SubBitGelPressure = includeSubBitGelPressure
                ? new SubBitGelPressureOptions(
                    CellCount: 8,
                    RestShearRateThreshold: 0.01,
                    FirstGelTime: 10.0,
                    FirstGelStrength: 8.0,
                    SecondGelTime: 600.0,
                    SecondGelStrength: 15.0,
                    MaximumGelStrength: 30.0,
                    FastBreakdownFraction: 0.6,
                    FastBreakdownTime: 5.0,
                    SlowBreakdownTime: 60.0,
                    MinimumModeledClearance: 0.05)
                : null,
            FullWellGel = includeSubBitGelPressure
                ? new FullWellGelOptions(
                    RestShearRateThreshold: 0.01,
                    FirstGelTime: 10.0,
                    FirstGelStrength: 8.0,
                    SecondGelTime: 600.0,
                    SecondGelStrength: 15.0,
                    MaximumGelStrength: 30.0,
                    FastBreakdownFraction: 0.6,
                    FastBreakdownTime: 5.0,
                    SlowBreakdownTime: 60.0)
                : null
        };
        CuttingsTransportSpecification cuttings = CuttingsTransportSpecification.Default with
        {
            CorrelationRefreshInterval = 0.5,
            SolidDensity = source.CuttingsDensity,
            TransportMode = cuttingsTransportMode,
            PackOff = annularPackOff,
            BedObstruction = bedObstruction
        };
        BitRockSpecification bitRock = new(
            source.BitDiameter,
            0.35,
            0.09402,
            1.16e-9,
            maximumRateOfPenetration,
            1000.0,
            2.0,
            1.0e-4,
            new FormationStrengthProfile(new[]
            {
                new FormationStrengthPoint(0.0, source.FormationStrength),
                new FormationStrengthPoint(maximumDrillableDepth, source.FormationStrength)
            }));
        // Chosen to reproduce the existing MSE benchmark's 120 rpm ROP envelope.
        // These values are performance-test defaults, not a field calibration.
        DetournayBitRockSpecification detournayBitRock = new(
            BitDiameter: source.BitDiameter,
            InnerRadiusRatio: 0.0,
            IntrinsicSpecificEnergy: 120.0e6,
            CuttingWeightCoefficient: 3.0,
            ContactLengthRate: 2.0,
            CharacteristicContactLength: 0.002,
            ContactStrength: source.FormationStrength,
            BitConstant: 1.2,
            StaticFrictionCoefficient: 0.5,
            KineticFrictionCoefficient: 0.3,
            StribeckAngularVelocity: 2.0,
            StribeckExponent: 2.0,
            ViscousFrictionCoefficient: 0.0,
            AngularRegularizationSpeed: 0.1,
            MaximumDepthOfCutPerRevolution: 0.01,
            MaximumRateOfPenetration: maximumRateOfPenetration,
            AngularSpeedAveragingWindow: 2.0,
            ContactTolerance: 1.0e-4);

        PowerLawRheologyModel rheology = rheologyModelKind == RheologyModelKind.HerschelBulkley
            ? new HerschelBulkleyRheologyModel(
                PressureTemperaturePolynomial.Constant(source.HerschelBulkleyYieldStress),
                PressureTemperaturePolynomial.Constant(source.ConsistencyIndex),
                PressureTemperaturePolynomial.Constant(source.FlowIndex),
                0.01)
            : new PowerLawRheologyModel(
                PressureTemperaturePolynomial.Constant(source.ConsistencyIndex),
                PressureTemperaturePolynomial.Constant(source.FlowIndex),
                0.01);
        SimulationSpecification specification = new(
            new InitializationGeometry(
                source.BlockPosition,
                effectiveBitDepth,
                effectiveBottomHoleDepth,
                initialTopOfStringElevation - source.BlockPosition),
            new GridOptions(50.0, 1.0, 100.0),
            stringSections,
            wellSections,
            trajectory,
            new FixedTemperatureProfiles(internalTemperature, annularTemperature),
            new BulkMudPvtModel(source.PvtA, source.PvtB, source.PvtC, source.PvtD, source.PvtE, source.PvtF),
            rheology,
            new PressureTemperatureRange(0.0, 200.0e6, 275.0, 375.0),
            mechanics,
            hydraulics,
            bitRock: bitRockModelKind == BitRockModelKind.Mse ? bitRock : null,
            cuttings: cuttings,
            detournayBitRock: bitRockModelKind == BitRockModelKind.DetournayStribeck
                ? detournayBitRock
                : null,
            floatValve: new FloatValveSpecification(source.FloatValvePressureTolerance),
            heatTransfer: includeTransientHeatTransfer
                ? new TransientHeatTransferOptions(
                    GeothermalTemperature: annularTemperature,
                    FluidSpecificHeatCapacity: 3000.0,
                    FluidThermalConductivity: 0.6,
                    SteelDensity: 7850.0,
                    SteelSpecificHeatCapacity: 500.0,
                    SteelThermalConductivity: 45.0,
                    InternalFluidToPipeHeatTransferCoefficient: 150.0,
                    PipeToAnnulusHeatTransferCoefficient: 100.0,
                    AnnulusToFormationHeatTransferCoefficient: 25.0)
                : null,
            mudPropertyVariation: new MudPropertyVariationOptions(
                new BulkMudPvtModel(4230.0, -0.1, 1.0e-7, 0.0, 0.0, 0.0),
                MaximumAbsolutePvtBlend: 0.10),
            ledgeIncident: ledgeIncident,
            boreholeWashout: boreholeWashout,
            boreholeCollapse: boreholeCollapse);

        ValidationResult specificationValidation = SimulationValidator.Validate(specification);
        EnsureValid(specificationValidation, "case specification");
        GridBuildResult gridBuild = PreparedGridBuilder.Build(specification);
        EnsureValid(gridBuild.Validation, "prepared grid");
        PreparedGrid grid = gridBuild.Grid ??
            throw new InvalidOperationException("The prepared grid could not be built.");
        MechanicalMeshBuildResult mechanicalBuild = MechanicalMeshBuilder.Build(specification);
        EnsureValid(mechanicalBuild.Validation, "mechanical mesh");
        MechanicalMesh mechanicalMesh = mechanicalBuild.Mesh ??
            throw new InvalidOperationException("The mechanical mesh could not be built.");
        HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry ??
            throw new InvalidOperationException("The hydraulic geometry could not be built.");
        double requestedSuspendedFraction = initialSuspendedCuttingsFraction ??
            source.InitialSuspendedCuttingsFraction;
        double requestedBedFraction = initialDepositedBedAreaFraction ??
            source.InitialDepositedBedAreaFraction;
        if (requestedSuspendedFraction < 0.0 || requestedSuspendedFraction >= 1.0 ||
            requestedBedFraction < 0.0 ||
            requestedBedFraction > cuttings.MaximumBedAreaFraction)
        {
            throw new InvalidDataException("Initial suspended-cuttings and deposited-bed fractions are outside their configured ranges.");
        }
        double initialSuspendedFraction = cuttingsTransportMode == CuttingsTransportMode.NoCuttings
            ? 0.0
            : requestedSuspendedFraction;
        double initialBedFraction = cuttingsTransportMode == CuttingsTransportMode.NoCuttings
            ? 0.0
            : requestedBedFraction;
        double[] initialSuspendedCuttings = Enumerable.Repeat(
            initialSuspendedFraction, geometry.Cells.Count).ToArray();
        double[] initialDepositedBedArea = geometry.Cells.Select(cell =>
            initialBedFraction * cell.GeometricAnnularArea).ToArray();
        HydraulicSteadyResult steadyResult = HydraulicSteadyStateSolver.Solve(
            specification,
            geometry,
            new HydraulicSteadyInputs(
                initialInletFlowRate,
                source.OutletPressure,
                DepositedBedArea: initialDepositedBedArea,
                SuspendedVolumeFraction: initialSuspendedCuttings));
        EnsureValid(steadyResult.Validation, "initial hydraulic state");
        HydraulicSteadySnapshot steady = steadyResult.Snapshot ??
            throw new InvalidOperationException("The steady hydraulic initialization returned no state.");

        HydraulicTransientSystem hydraulicSystem = new(specification, geometry, steady, initialDepositedBedArea);
        ValidationResult initialSuspensionValidation = hydraulicSystem.UpdateSuspendedVolumeFraction(initialSuspendedCuttings);
        EnsureValid(initialSuspensionValidation, "initial suspended-cuttings state");
        MechanicalSystem unloadedMechanicalSystem = new(mechanicalMesh, mechanics);
        MechanicalCouplingLoads initialLoads = CouplingMapper.BuildMechanicalLoads(
            specification,
            mechanicalMesh,
            unloadedMechanicalSystem.GetSnapshot(),
            geometry,
            hydraulicSystem.GetSnapshot(),
            source.OutletPressure);
        double[] equilibriumDisplacement = StaticAxialDisplacement(mechanicalMesh, initialLoads.ExternalAxialForces);
        MechanicalSystem mechanicalSystem = new(
            mechanicalMesh,
            mechanics,
            new MechanicalInitialState(AxialDisplacement: equilibriumDisplacement));
        CoupledSimulation simulation = new(
            specification,
            mechanicalSystem,
            hydraulicSystem,
            geometry,
            new CouplingOptions(
                mechanicalDynamicsMode == MechanicalDynamicsMode.SteadyState ? 1.0 : 0.01,
                MaximumUnremappedBitAdvance: 0.02),
            onBottomOptions: new OnBottomCouplingOptions(
                MaximumIterations: 80,
                WeightOnBitTolerance: 100.0,
                AngularVelocityTolerance: 1.0e-4,
                UseSecantAcceleration: true,
                AcceptBestEffortOnNonconvergence: true),
            cuttings: cuttingsTransportMode == CuttingsTransportMode.NoCuttings
                ? null
                : new CuttingsTransportSystem(
                    specification,
                    geometry,
                    hydraulicSystem.GetSnapshot(),
                    new CuttingsTransportInitialState(initialSuspendedCuttings, initialDepositedBedArea)));
        return new EightInchRuntime(source, specification, mechanicalMesh, geometry, simulation);
    }

    private static double PolarMassMomentPerLength(double massPerLength, double outsideDiameter, double insideDiameter) =>
        massPerLength * (outsideDiameter * outsideDiameter + insideDiameter * insideDiameter) / 8.0;

    private static WellboreSection[] ResizeWellbore(
        IReadOnlyList<WellboreSection> source, double bottomHoleDepth, double minimumBottomElementLength)
    {
        List<WellboreSection> result = new();
        foreach (WellboreSection section in source)
        {
            if (section.StartMeasuredDepth >= bottomHoleDepth)
            {
                break;
            }
            result.Add(section with
            {
                EndMeasuredDepth = System.Math.Min(section.EndMeasuredDepth, bottomHoleDepth)
            });
            if (section.EndMeasuredDepth >= bottomHoleDepth)
            {
                break;
            }
        }
        if (result.Count == 0)
        {
            throw new InvalidDataException("The source wellbore does not cover the playback bottom-hole depth.");
        }
        if (result[^1].EndMeasuredDepth < bottomHoleDepth)
        {
            WellboreSection last = result[^1];
            result.Add(last with
            {
                StartMeasuredDepth = last.EndMeasuredDepth,
                EndMeasuredDepth = bottomHoleDepth
            });
        }
        while (result.Count > 1 &&
            result[^1].EndMeasuredDepth - result[^1].StartMeasuredDepth < minimumBottomElementLength)
        {
            // The simplified grid cannot place a diameter boundary inside the bottom element,
            // which must also contain all pipe above RTE. Extend the current bottom-hole geometry
            // upward across a nearby boundary; this is the documented coarse-section approximation.
            WellboreSection bottom = result[^1];
            WellboreSection previous = result[^2];
            result.RemoveRange(result.Count - 2, 2);
            result.Add(bottom with { StartMeasuredDepth = previous.StartMeasuredDepth });
        }
        return result.ToArray();
    }

    private static DrillStringSection[] ResizeStringFromTop(
        IReadOnlyList<DrillStringSection> source,
        double targetLength)
    {
        double sourceLength = source[^1].EndLength;
        double change = targetLength - sourceLength;
        if (System.Math.Abs(change) <= 1.0e-9)
        {
            return source.ToArray();
        }
        if (change > 0.0)
        {
            DrillStringSection upper = source[0];
            return new[]
            {
                upper with { StartLength = 0.0, EndLength = change }
            }.Concat(source.Select(section => section with
            {
                StartLength = section.StartLength + change,
                EndLength = section.EndLength + change
            })).ToArray();
        }

        double removed = -change;
        if (removed >= sourceLength)
        {
            throw new ArgumentOutOfRangeException(nameof(targetLength), "The active string must retain positive length.");
        }
        return source
            .Where(section => section.EndLength > removed)
            .Select(section => section with
            {
                StartLength = System.Math.Max(0.0, section.StartLength - removed),
                EndLength = section.EndLength - removed
            })
            .ToArray();
    }

    private static IReadOnlyList<ExtractedSurveyStation> ExtendSurvey(
        IReadOnlyList<ExtractedSurveyStation> survey,
        double requiredDepth)
    {
        if (survey.Count == 0 || survey[^1].MeasuredDepth >= requiredDepth)
        {
            return survey;
        }
        ExtractedSurveyStation last = survey[^1];
        return survey.Append(last with { MeasuredDepth = requiredDepth }).ToArray();
    }

    private static IReadOnlyList<ExtractedTemperaturePoint> ExtendTemperatures(
        IReadOnlyList<ExtractedTemperaturePoint> temperatures,
        double requiredDepth)
    {
        if (temperatures.Count == 0 || temperatures[^1].MeasuredDepth >= requiredDepth)
        {
            return temperatures;
        }
        ExtractedTemperaturePoint last = temperatures[^1];
        return temperatures.Append(last with { MeasuredDepth = requiredDepth }).ToArray();
    }

    private static double[] StaticAxialDisplacement(MechanicalMesh mesh, IReadOnlyList<double> nodalLoads)
    {
        double[] elementForce = new double[mesh.Elements.Count];
        double carriedLoad = 0.0;
        for (int elementIndex = mesh.Elements.Count - 1; elementIndex >= 0; elementIndex--)
        {
            carriedLoad += nodalLoads[elementIndex + 1];
            elementForce[elementIndex] = carriedLoad;
        }

        double[] displacement = new double[mesh.NodeCount];
        for (int elementIndex = 0; elementIndex < mesh.Elements.Count; elementIndex++)
        {
            displacement[elementIndex + 1] = displacement[elementIndex] +
                elementForce[elementIndex] / mesh.Elements[elementIndex].AxialStiffness;
        }
        return displacement;
    }

    private static void EnsureValid(ValidationResult validation, string operation)
    {
        if (!validation.IsValid)
        {
            throw new InvalidOperationException($"Invalid {operation}: {string.Join(" ", validation.Issues.Select(issue => $"{issue.Code}: {issue.Message}"))}");
        }
    }
}

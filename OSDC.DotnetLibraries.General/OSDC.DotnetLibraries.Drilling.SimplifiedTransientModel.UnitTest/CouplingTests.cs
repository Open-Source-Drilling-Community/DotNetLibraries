namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest
{
    [TestFixture]
    public class CouplingTests
    {
        [Test]
        public void RigidMechanicalMotionMapsExactlyToHydraulicCells()
        {
            ModelParts parts = CreateParts(0.0);
            double[] axial = Enumerable.Repeat(0.03, parts.MechanicalMesh.NodeCount).ToArray();
            double[] angular = Enumerable.Repeat(2.0, parts.MechanicalMesh.NodeCount).ToArray();
            MechanicalSystem mechanics = new(
                parts.MechanicalMesh,
                parts.Specification.Mechanics,
                new MechanicalInitialState(AxialVelocity: axial, AngularVelocity: angular));

            HydraulicWallMotion motion = CouplingMapper.MapWallMotion(
                parts.Specification,
                parts.MechanicalMesh,
                mechanics.GetSnapshot(),
                parts.HydraulicGeometry);

            Assert.That(motion.AxialVelocity, Is.All.EqualTo(0.03).Within(1.0e-12));
            Assert.That(motion.AngularVelocity, Is.All.EqualTo(2.0).Within(1.0e-12));
        }

        [Test]
        public void SideForceEccentricityIsConcentricWhenVerticalAndCappedByToolJointWhenDeviated()
        {
            ModelParts vertical = CreateParts(
                0.0,
                AnnularPressureLossModel.ThesisEccentricRotationClinging,
                includeToolJoint: true);
            ModelParts deviated = CreateParts(
                System.Math.PI / 4.0,
                AnnularPressureLossModel.ThesisEccentricRotationClinging,
                includeToolJoint: true);

            HydraulicWallMotion verticalMotion = CouplingMapper.MapWallMotion(
                vertical.Specification,
                vertical.MechanicalMesh,
                vertical.Mechanics.GetSnapshot(),
                vertical.HydraulicGeometry,
                vertical.Hydraulics.GetSnapshot());
            HydraulicWallMotion deviatedMotion = CouplingMapper.MapWallMotion(
                deviated.Specification,
                deviated.MechanicalMesh,
                deviated.Mechanics.GetSnapshot(),
                deviated.HydraulicGeometry,
                deviated.Hydraulics.GetSnapshot());

            double expectedCap = (0.216 - 0.168275) / (0.216 - 0.127);
            Assert.That(verticalMotion.Eccentricity, Is.All.EqualTo(0.0).Within(1.0e-12));
            Assert.That(deviatedMotion.Eccentricity,
                Is.All.EqualTo(expectedCap).Within(1.0e-12));
        }

        [Test]
        public void VerticalTrajectoryProducesNoContactNormalLoad()
        {
            ModelParts parts = CreateParts(0.0);

            MechanicalCouplingLoads loads = CouplingMapper.BuildMechanicalLoads(
                parts.Specification,
                parts.MechanicalMesh,
                parts.Mechanics.GetSnapshot(),
                parts.HydraulicGeometry,
                parts.Hydraulics.GetSnapshot(),
                101325.0);

            Assert.That(loads.ContactNormalForces, Is.All.EqualTo(0.0).Within(1.0e-10));
            Assert.That(loads.ExternalAxialForces.All(double.IsFinite), Is.True);
            Assert.That(loads.ExternalAxialForces.Sum(), Is.Not.Zero);
        }

        [Test]
        public void DeviatedTrajectoryProducesPositiveContactNormalLoad()
        {
            ModelParts parts = CreateParts(System.Math.PI / 4.0);

            MechanicalCouplingLoads loads = CouplingMapper.BuildMechanicalLoads(
                parts.Specification,
                parts.MechanicalMesh,
                parts.Mechanics.GetSnapshot(),
                parts.HydraulicGeometry,
                parts.Hydraulics.GetSnapshot(),
                101325.0);

            Assert.That(loads.ContactNormalForces.Sum(), Is.GreaterThan(0.0));
            Assert.That(loads.ContactNormalForces.All(value => value >= 0.0), Is.True);
        }

        [Test]
        public void DryInternalStringDoesNotApplyComputationalMudPressureToMechanics()
        {
            ModelParts parts = CreateParts(System.Math.PI / 4.0);
            HydraulicTransientSnapshot reference = parts.Hydraulics.GetSnapshot();
            HydraulicTransientSnapshot dry = reference with
            {
                InletPressure = 20.0e6,
                InternalPressureAboveBit = 25.0e6,
                InternalCellPressure = Array.AsReadOnly(
                    Enumerable.Repeat(22.0e6, reference.InternalCellPressure.Count).ToArray()),
                InternalCellDensity = Array.AsReadOnly(
                    Enumerable.Repeat(1500.0, reference.InternalCellDensity.Count).ToArray()),
                InternalLiquidLevelDepth = parts.HydraulicGeometry.ActiveLength
            };
            HydraulicTransientSnapshot atmosphericDry = dry with
            {
                InletPressure = 101325.0,
                InternalPressureAboveBit = 101325.0,
                InternalCellPressure = Array.AsReadOnly(
                    Enumerable.Repeat(101325.0, reference.InternalCellPressure.Count).ToArray()),
                InternalCellDensity = Array.AsReadOnly(
                    new double[reference.InternalCellDensity.Count])
            };

            MechanicalCouplingLoads highComputationalPressure = CouplingMapper.BuildMechanicalLoads(
                parts.Specification, parts.MechanicalMesh, parts.Mechanics.GetSnapshot(),
                parts.HydraulicGeometry, dry, 101325.0);
            MechanicalCouplingLoads atmospheric = CouplingMapper.BuildMechanicalLoads(
                parts.Specification, parts.MechanicalMesh, parts.Mechanics.GetSnapshot(),
                parts.HydraulicGeometry, atmosphericDry, 101325.0);

            Assert.That(highComputationalPressure.ExternalAxialForces,
                Is.EqualTo(atmospheric.ExternalAxialForces).Within(1.0e-8));
            Assert.That(highComputationalPressure.ContactNormalForces,
                Is.EqualTo(atmospheric.ContactNormalForces).Within(1.0e-8));
        }

        [Test]
        public void FullColumnTolerancePreservesTheInternalPressureEndLoad()
        {
            const double outletPressure = 101325.0;
            const double inletPressure = 20.0e6;
            ModelParts parts = CreateParts(0.0);
            double topDepth = parts.HydraulicGeometry.ActiveLength - parts.Specification.Initialization.ActiveStringLength;
            HydraulicTransientSnapshot full = parts.Hydraulics.GetSnapshot() with
            {
                InletPressure = inletPressure,
                InternalLiquidLevelDepth = topDepth
            };
            MechanicalSnapshot mechanics = parts.Mechanics.GetSnapshot();
            MechanicalCouplingLoads BuildLoads(HydraulicTransientSnapshot snapshot) =>
                CouplingMapper.BuildMechanicalLoads(parts.Specification, parts.MechanicalMesh, mechanics,
                    parts.HydraulicGeometry, snapshot, outletPressure);
            MechanicalCouplingLoads fullLoads = BuildLoads(full);
            MechanicalCouplingLoads dryInletLoads = BuildLoads(full with { InternalLiquidLevelDepth = topDepth + 0.251 });
            double bore = parts.MechanicalMesh.Elements[0].InsideDiameter;
            double inletEndLoad = (inletPressure - outletPressure) * System.Math.PI * bore * bore / 4.0;

            Assert.That(fullLoads.ExternalAxialForces[0] - dryInletLoads.ExternalAxialForces[0],
                Is.EqualTo(-inletEndLoad).Within(1.0e-8));
            Assert.That(fullLoads.ExternalAxialForces.Skip(1),
                Is.EqualTo(dryInletLoads.ExternalAxialForces.Skip(1)).Within(1.0e-8));
            MechanicalCouplingLoads nearFull = BuildLoads(full with { InternalLiquidLevelDepth = topDepth + 0.25 });
            Assert.That(nearFull.ExternalAxialForces, Is.EqualTo(fullLoads.ExternalAxialForces).Within(1.0e-8));
            Assert.That(nearFull.ContactNormalForces, Is.EqualTo(fullLoads.ContactNormalForces).Within(1.0e-8));
        }

        [Test]
        public void FillingClosedStringAddsContainedMudWeightToAxialLoad()
        {
            ModelParts parts = CreateParts(0.0);
            HydraulicTransientSnapshot wet = parts.Hydraulics.GetSnapshot();
            HydraulicTransientSnapshot dry = wet with
            {
                InletPressure = 101325.0,
                InternalPressureAboveBit = 101325.0,
                InternalCellPressure = Array.AsReadOnly(
                    Enumerable.Repeat(101325.0, wet.InternalCellPressure.Count).ToArray()),
                InternalCellDensity = Array.AsReadOnly(new double[wet.InternalCellDensity.Count]),
                InternalLiquidLevelDepth = parts.HydraulicGeometry.ActiveLength
            };

            MechanicalCouplingLoads wetLoads = CouplingMapper.BuildMechanicalLoads(
                parts.Specification, parts.MechanicalMesh, parts.Mechanics.GetSnapshot(),
                parts.HydraulicGeometry, wet, 101325.0);
            MechanicalCouplingLoads dryLoads = CouplingMapper.BuildMechanicalLoads(
                parts.Specification, parts.MechanicalMesh, parts.Mechanics.GetSnapshot(),
                parts.HydraulicGeometry, dry, 101325.0);

            Assert.That(wetLoads.ExternalAxialForces.Sum(),
                Is.GreaterThan(dryLoads.ExternalAxialForces.Sum()));
        }

        [Test]
        public void CoupledAdvanceKeepsSolverTimesSynchronized()
        {
            ModelParts parts = CreateParts(0.0);
            CoupledSimulation simulation = new(
                parts.Specification,
                parts.Mechanics,
                parts.Hydraulics,
                parts.HydraulicGeometry,
                new CouplingOptions(0.005));

            CoupledStepResult result = simulation.Advance(
                0.02,
                new CoupledStepInputs(0.0, 0.0, 0.0001, 101325.0));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.MechanicalSubsteps, Is.EqualTo(4));
            Assert.That(result.HydraulicSubsteps, Is.GreaterThan(1));
            Assert.That(result.Snapshot.Time, Is.EqualTo(0.02).Within(1.0e-12));
            Assert.That(result.Snapshot.Mechanics.Time, Is.EqualTo(result.Snapshot.Hydraulics.Time).Within(1.0e-12));
            Assert.That(result.Snapshot.Hydraulics.MassResidual, Is.Zero.Within(1.0e-8));
        }

        [Test]
        public void HydraulicLoadPredictorCorrectorImprovesFlowRampTimeStepConvergence()
        {
            RampMetrics correctedCoarse = RunFlowRamp(0.10, 1.0e-4);
            RampMetrics correctedFine = RunFlowRamp(0.05, 1.0e-4);
            RampMetrics uncorrectedCoarse = RunFlowRamp(0.10, double.MaxValue);

            double correctedDifference = System.Math.Abs(
                correctedCoarse.MaximumHookLoadExcursion - correctedFine.MaximumHookLoadExcursion);
            double uncorrectedDifference = System.Math.Abs(
                uncorrectedCoarse.MaximumHookLoadExcursion - correctedFine.MaximumHookLoadExcursion);
            TestContext.WriteLine(
                $"corrected dt=0.10 {correctedCoarse.MaximumHookLoadExcursion:R}, " +
                $"corrected dt=0.05 {correctedFine.MaximumHookLoadExcursion:R}, " +
                $"uncorrected dt=0.10 {uncorrectedCoarse.MaximumHookLoadExcursion:R}");

            Assert.That(correctedCoarse.CorrectorMechanicalWork,
                Is.GreaterThan(correctedCoarse.AcceptedMechanicalWork));
            Assert.That(correctedDifference, Is.LessThan(uncorrectedDifference));
            Assert.That(correctedDifference / System.Math.Max(correctedFine.MaximumHookLoadExcursion, 1.0),
                Is.LessThan(0.10));
        }

        [Test]
        public void AddedStandExtendsInternalCapacityWithoutFillingItOrRaisingAnnularLevel()
        {
            const double addedLength = 40.0;
            const double atmosphericPressure = 101325.0;
            ModelParts baseline = CreateParts(0.0);
            HydraulicOptions sourceHydraulics = baseline.Specification.Hydraulics with
            {
                LiquidLevels = new LiquidLevelTrackingOptions(
                    InitialInternalLiquidLevelDepth: -10.0,
                    InitialAnnularLiquidLevelDepth: 0.0,
                    AnnulusAutoFill: true,
                    AnnulusAutoFillTargetDepth: 0.0)
            };
            SimulationSpecification source = CopySpecification(
                baseline.Specification,
                baseline.Specification.Initialization,
                baseline.Specification.Grid,
                baseline.Specification.DrillStringSections,
                sourceHydraulics);
            PreparedGrid sourceGrid = PreparedGridBuilder.Build(source).Grid!;
            MechanicalMesh sourceMesh = MechanicalMeshBuilder.Build(source).Mesh!;
            HydraulicGeometry sourceGeometry = HydraulicGeometryBuilder.Build(source, sourceGrid).Geometry!;
            HydraulicSteadySnapshot sourceSteady = HydraulicSteadyStateSolver.Solve(
                source, sourceGeometry, new HydraulicSteadyInputs(0.0001, atmosphericPressure)).Snapshot!;
            CoupledSimulation simulation = new(
                source,
                new MechanicalSystem(sourceMesh, source.Mechanics),
                new HydraulicTransientSystem(source, sourceGeometry, sourceSteady),
                sourceGeometry);
            CoupledSnapshot before = simulation.GetSnapshot();

            DrillStringSection[] extendedSections = source.DrillStringSections
                .Select((section, index) => index == source.DrillStringSections.Count - 1
                    ? section with { EndLength = section.EndLength + addedLength }
                    : section)
                .ToArray();
            SimulationSpecification replacement = CopySpecification(
                source,
                source.Initialization with { BlockPosition = source.Initialization.BlockPosition + addedLength },
                new GridOptions(10.0, 2.0, 60.0),
                extendedSections,
                sourceHydraulics);
            MechanicalMesh replacementMesh = MechanicalMeshBuilder.Build(replacement).Mesh!;

            ValidationResult validation = simulation.ReconfigureMechanicalString(
                replacement, replacementMesh, addedLength);
            CoupledSnapshot after = simulation.GetSnapshot();

            Assert.That(validation.IsValid, Is.True, JoinIssues(validation));
            Assert.That(after.Hydraulics.InternalLiquidLevelDepth,
                Is.EqualTo(before.Hydraulics.InternalLiquidLevelDepth).Within(1.0e-9));
            Assert.That(after.Hydraulics.InternalLiquidLevelDepth, Is.GreaterThan(-50.0));
            Assert.That(after.Hydraulics.AnnularLiquidLevelDepth, Is.EqualTo(0.0).Within(1.0e-9));
            Assert.That(after.Hydraulics.InternalLiquidVolume,
                Is.EqualTo(before.Hydraulics.InternalLiquidVolume).Within(1.0e-9));
            Assert.That(after.Hydraulics.InletPressure, Is.EqualTo(atmosphericPressure).Within(1.0e-9));

            CoupledStepResult filling = simulation.Advance(
                0.1,
                new CoupledStepInputs(0.0, 0.0, 0.001, atmosphericPressure, AnnulusAutoFill: true));

            Assert.That(filling.IsSuccess, Is.True, JoinIssues(filling.Validation));
            Assert.That(filling.Snapshot.Hydraulics.InternalLiquidLevelDepth,
                Is.LessThan(after.Hydraulics.InternalLiquidLevelDepth));
            Assert.That(filling.Snapshot.Hydraulics.InternalLiquidLevelDepth, Is.GreaterThan(-50.0));
            Assert.That(filling.Snapshot.Hydraulics.InletPressure,
                Is.EqualTo(atmosphericPressure).Within(1.0e-9));
            Assert.That(filling.Snapshot.Hydraulics.AppliedInletFlowRate,
                Is.EqualTo(0.001).Within(1.0e-12));
            Assert.That(filling.Snapshot.Hydraulics.InternalFaceFlow[0], Is.Zero.Within(1.0e-12));
            Assert.That(filling.Snapshot.Hydraulics.AnnularLiquidLevelDepth,
                Is.EqualTo(0.0).Within(1.0e-9));
        }

        [Test]
        public void RebaseTimePreservesDistributedStateAndRestartsConservationAccounts()
        {
            ModelParts parts = CreateDrillingParts(includeCuttings: true);
            CoupledSimulation simulation = new(
                parts.Specification,
                parts.Mechanics,
                parts.Hydraulics,
                parts.HydraulicGeometry,
                new CouplingOptions(0.01));
            CoupledStepResult advanced = simulation.Advance(
                0.01,
                new CoupledStepInputs(0.0, 0.0, 0.0001, 101325.0));
            Assert.That(advanced.IsSuccess, Is.True, JoinIssues(advanced.Validation));
            CoupledSnapshot before = advanced.Snapshot;

            CoupledSnapshot rebased = simulation.RebaseTime();

            Assert.That(rebased.Time, Is.Zero);
            Assert.That(rebased.Mechanics.Time, Is.Zero);
            Assert.That(rebased.Hydraulics.Time, Is.Zero);
            Assert.That(rebased.BitRock!.Time, Is.Zero);
            Assert.That(rebased.Cuttings!.Time, Is.Zero);
            Assert.That(rebased.Mechanics.AxialDisplacement, Is.EqualTo(before.Mechanics.AxialDisplacement));
            Assert.That(rebased.Mechanics.AngularDisplacement, Is.EqualTo(before.Mechanics.AngularDisplacement));
            Assert.That(rebased.Hydraulics.InternalCellPressure, Is.EqualTo(before.Hydraulics.InternalCellPressure));
            Assert.That(rebased.Hydraulics.AnnularCellPressure, Is.EqualTo(before.Hydraulics.AnnularCellPressure));
            Assert.That(rebased.Cuttings.SuspendedVolumeFraction, Is.EqualTo(before.Cuttings!.SuspendedVolumeFraction));
            Assert.That(rebased.Cuttings.DepositedBedArea, Is.EqualTo(before.Cuttings.DepositedBedArea));
            Assert.That(rebased.Hydraulics.CumulativeBoundaryMass, Is.Zero);
            Assert.That(rebased.Hydraulics.MassResidual, Is.Zero.Within(1.0e-12));
            Assert.That(rebased.Cuttings.CumulativeGeneratedVolume, Is.Zero);
            Assert.That(rebased.Cuttings.CumulativeOutletVolume, Is.Zero);
            Assert.That(rebased.Cuttings.SolidVolumeResidual, Is.Zero.Within(1.0e-12));
        }

        [Test]
        public void CoupledSimulationSelectsConfiguredDetournayModel()
        {
            ModelParts parts = CreateDrillingParts(useDetournay: true);

            CoupledSimulation simulation = new(
                parts.Specification,
                parts.Mechanics,
                parts.Hydraulics,
                parts.HydraulicGeometry,
                new CouplingOptions(0.01));

            Assert.That(parts.Specification.ConfiguredBitRockModelKind,
                Is.EqualTo(BitRockModelKind.DetournayStribeck));
            Assert.That(simulation.GetSnapshot().BitRock, Is.Not.Null);
            Assert.That(simulation.GetSnapshot().BitRock!.ModelKind,
                Is.EqualTo(BitRockModelKind.DetournayStribeck));
        }

        [Test]
        public void HydraulicRejectionRollsBackCompletedMechanicalSubsteps()
        {
            ModelParts parts = CreateParts(0.0);
            CoupledSimulation simulation = new(
                parts.Specification,
                parts.Mechanics,
                parts.Hydraulics,
                parts.HydraulicGeometry,
                new CouplingOptions(0.005));
            CoupledSnapshot before = simulation.GetSnapshot();
            double[] bed = parts.HydraulicGeometry.Cells
                .Select(cell => 0.99 * cell.GeometricAnnularArea)
                .ToArray();

            CoupledStepResult result = simulation.Advance(
                0.02,
                new CoupledStepInputs(0.01, 1.0, 0.0001, 101325.0, bed));

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Validation.Issues.Any(issue => issue.Code == "HYDRAULIC_PACK_OFF"), Is.True);
            Assert.That(result.Snapshot.Time, Is.EqualTo(before.Time));
            Assert.That(result.Snapshot.Mechanics.AxialDisplacement, Is.EqualTo(before.Mechanics.AxialDisplacement));
            Assert.That(result.Snapshot.Mechanics.AngularDisplacement, Is.EqualTo(before.Mechanics.AngularDisplacement));
            Assert.That(result.Snapshot.Hydraulics.TotalFluidMass, Is.EqualTo(before.Hydraulics.TotalFluidMass));
        }

        [Test]
        public void OnBottomAdvanceGrowsHydraulicDomainAndSynchronizesAllModels()
        {
            ModelParts parts = CreateDrillingParts();
            CoupledSimulation simulation = new(
                parts.Specification,
                parts.Mechanics,
                parts.Hydraulics,
                parts.HydraulicGeometry,
                new CouplingOptions(0.01),
                new BitRockInteraction(parts.Specification.BitRock!, 100.0, 100.0),
                onBottomOptions: new OnBottomCouplingOptions(MaximumIterations: 60));
            double initialMass = simulation.GetSnapshot().Hydraulics.TotalFluidMass;

            CoupledStepResult result = simulation.Advance(
                0.01,
                new CoupledStepInputs(0.0, 10.0, 0.0001, 101325.0));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.BitIterations, Is.GreaterThan(0));
            Assert.That(result.Snapshot.BitRock, Is.Not.Null);
            Assert.That(result.Snapshot.BitRock!.RateOfPenetration, Is.GreaterThan(0.0));
            Assert.That(result.Snapshot.BitRock.Time, Is.EqualTo(0.01).Within(1.0e-12));
            Assert.That(result.Snapshot.Mechanics.Time, Is.EqualTo(0.01).Within(1.0e-12));
            Assert.That(result.Snapshot.Hydraulics.Time, Is.EqualTo(0.01).Within(1.0e-12));
            Assert.That(result.Snapshot.Hydraulics.ActiveLength, Is.GreaterThan(100.0));
            Assert.That(result.Snapshot.Hydraulics.TotalFluidMass -
                result.Snapshot.Hydraulics.CumulativeBoundaryMass,
                Is.EqualTo(initialMass).Within(1.0e-8));
            Assert.That(result.Snapshot.Hydraulics.MassResidual, Is.Zero.Within(1.0e-8));
        }

        [Test]
        public void OnBottomAdvanceRemapsAndAdvancesCuttingsWithHydraulicDomain()
        {
            ModelParts parts = CreateDrillingParts(includeCuttings: true);
            CoupledSimulation simulation = new(
                parts.Specification,
                parts.Mechanics,
                parts.Hydraulics,
                parts.HydraulicGeometry,
                new CouplingOptions(0.01),
                new BitRockInteraction(parts.Specification.BitRock!, 100.0, 100.0),
                onBottomOptions: new OnBottomCouplingOptions(MaximumIterations: 60));
            CoupledSnapshot before = simulation.GetSnapshot();

            CoupledStepResult result = simulation.Advance(
                0.01,
                new CoupledStepInputs(0.0, 10.0, 0.0001, 101325.0));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.CuttingsSubsteps, Is.GreaterThan(0));
            Assert.That(result.Snapshot.Cuttings, Is.Not.Null);
            Assert.That(result.Snapshot.Cuttings!.Time, Is.EqualTo(result.Snapshot.Time).Within(1.0e-12));
            Assert.That(result.Snapshot.Cuttings.CellMeasuredDepth.Count,
                Is.EqualTo(result.Snapshot.Hydraulics.CellMeasuredDepth.Count));
            Assert.That(result.Snapshot.Cuttings.CellMeasuredDepth[^1],
                Is.EqualTo(result.Snapshot.Hydraulics.CellMeasuredDepth[^1]).Within(1.0e-12));
            Assert.That(result.Snapshot.Cuttings.CumulativeGeneratedVolume, Is.GreaterThan(0.0));
            Assert.That(result.Snapshot.Cuttings.TotalSuspendedVolume +
                result.Snapshot.Cuttings.TotalDepositedVolume,
                Is.GreaterThan(before.Cuttings!.TotalSuspendedVolume + before.Cuttings.TotalDepositedVolume));
            Assert.That(result.Snapshot.Cuttings.SolidVolumeResidual, Is.Zero.Within(1.0e-12));
            Assert.That(result.Snapshot.Hydraulics.SuspendedVolumeFraction,
                Is.EqualTo(result.Snapshot.Cuttings.SuspendedVolumeFraction));
            Assert.That(result.Snapshot.Hydraulics.AnnularMixtureDensity, Is.Not.Null);
            Assert.That(result.Snapshot.Hydraulics.AnnularMixtureDensity!.Zip(
                result.Snapshot.Hydraulics.AnnularCellDensity,
                (mixture, fluid) => mixture >= fluid).All(value => value), Is.True);
            Assert.That(result.Snapshot.Hydraulics.AnnularMixtureDensity.Zip(
                result.Snapshot.Hydraulics.AnnularCellDensity,
                (mixture, fluid) => mixture > fluid).Any(value => value), Is.True);
        }

        [Test]
        public void CuttingsRejectionRollsBackAllCoupledStatesAndGeometry()
        {
            ModelParts parts = CreateDrillingParts(includeCuttings: true, cuttingsGenerationFactor: 1.0e12);
            CoupledSimulation simulation = new(
                parts.Specification,
                parts.Mechanics,
                parts.Hydraulics,
                parts.HydraulicGeometry,
                new CouplingOptions(0.01),
                new BitRockInteraction(parts.Specification.BitRock!, 100.0, 100.0),
                onBottomOptions: new OnBottomCouplingOptions(MaximumIterations: 60));
            CoupledSnapshot before = simulation.GetSnapshot();

            CoupledStepResult result = simulation.Advance(
                0.01,
                new CoupledStepInputs(0.0, 10.0, 0.0001, 101325.0));

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Validation.Issues.Any(issue =>
                issue.Code == "CUTTINGS_CONCENTRATION_RANGE"), Is.True);
            Assert.That(result.Snapshot.Time, Is.EqualTo(before.Time));
            Assert.That(result.Snapshot.Mechanics.AxialDisplacement,
                Is.EqualTo(before.Mechanics.AxialDisplacement));
            Assert.That(result.Snapshot.BitRock!.BottomHoleDepth,
                Is.EqualTo(before.BitRock!.BottomHoleDepth));
            Assert.That(result.Snapshot.Hydraulics.CellMeasuredDepth,
                Is.EqualTo(before.Hydraulics.CellMeasuredDepth));
            Assert.That(result.Snapshot.Hydraulics.TotalFluidMass,
                Is.EqualTo(before.Hydraulics.TotalFluidMass));
            Assert.That(result.Snapshot.Hydraulics.AnnularMixtureDensity,
                Is.EqualTo(before.Hydraulics.AnnularMixtureDensity));
            Assert.That(result.Snapshot.Hydraulics.SuspendedVolumeFraction,
                Is.EqualTo(before.Hydraulics.SuspendedVolumeFraction));
            Assert.That(result.Snapshot.Cuttings!.CellMeasuredDepth,
                Is.EqualTo(before.Cuttings!.CellMeasuredDepth));
            Assert.That(result.Snapshot.Cuttings.CumulativeGeneratedVolume,
                Is.EqualTo(before.Cuttings.CumulativeGeneratedVolume));
        }

        [Test]
        public void BedRequestDuringDrillingRollsBackMechanicsBitAndHydraulics()
        {
            ModelParts parts = CreateDrillingParts();
            CoupledSimulation simulation = new(
                parts.Specification,
                parts.Mechanics,
                parts.Hydraulics,
                parts.HydraulicGeometry,
                new CouplingOptions(0.01),
                new BitRockInteraction(parts.Specification.BitRock!, 100.0, 100.0),
                onBottomOptions: new OnBottomCouplingOptions(MaximumIterations: 60));
            CoupledSnapshot before = simulation.GetSnapshot();
            double[] bed = new double[parts.HydraulicGeometry.Cells.Count];
            bed[^1] = 1.0e-6;

            CoupledStepResult result = simulation.Advance(
                0.01,
                new CoupledStepInputs(0.0, 10.0, 0.0001, 101325.0, bed));

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Validation.Issues.Any(issue => issue.Code == "COUPLING_BED_DOMAIN_GROWTH"), Is.True);
            Assert.That(result.Snapshot.Time, Is.EqualTo(before.Time));
            Assert.That(result.Snapshot.BitRock!.Time, Is.EqualTo(before.BitRock!.Time));
            Assert.That(result.Snapshot.BitRock.BottomHoleDepth, Is.EqualTo(before.BitRock.BottomHoleDepth));
            Assert.That(result.Snapshot.Mechanics.AxialDisplacement, Is.EqualTo(before.Mechanics.AxialDisplacement));
            Assert.That(result.Snapshot.Hydraulics.CellMeasuredDepth, Is.EqualTo(before.Hydraulics.CellMeasuredDepth));
            Assert.That(result.Snapshot.Hydraulics.TotalFluidMass, Is.EqualTo(before.Hydraulics.TotalFluidMass));
        }

        [Test]
        public void ForkCopiesCompleteStateAndAdvancesIndependently()
        {
            ModelParts parts = CreateDrillingParts(includeCuttings: true);
            CoupledSimulation live = new(
                parts.Specification,
                parts.Mechanics,
                parts.Hydraulics,
                parts.HydraulicGeometry,
                new CouplingOptions(0.01, 0.001),
                onBottomOptions: new OnBottomCouplingOptions(MaximumIterations: 60));
            CoupledStepInputs initialInputs = new(0.0, 10.0, 0.0001, 101325.0);
            CoupledStepResult initialized = live.Advance(0.01, initialInputs);
            Assert.That(initialized.IsSuccess, Is.True, JoinIssues(initialized.Validation));
            Assert.That(initialized.Snapshot.Cuttings, Is.Not.Null);
            Assert.That(initialized.Snapshot.Cuttings!.TotalSuspendedVolume +
                initialized.Snapshot.Cuttings.TotalDepositedVolume, Is.GreaterThan(0.0));

            // Reproduce a mature playback checkpoint: conservation is rebased while a nonzero
            // cuttings inventory remains in the well, then the digital twin is forked.
            live.RebaseTime();

            CoupledSimulation fork = live.Fork();
            CoupledSnapshot liveAtFork = live.GetSnapshot();
            CoupledSnapshot forkAtStart = fork.GetSnapshot();

            AssertEquivalent(forkAtStart, liveAtFork);
            Assert.That(fork.ActiveCalibration.Identity, Is.EqualTo(live.ActiveCalibration.Identity));

            CoupledStepResult forkStep = fork.Advance(
                0.01,
                new CoupledStepInputs(0.0, 8.0, 0.00012, 101325.0));
            Assert.That(forkStep.IsSuccess, Is.True, JoinIssues(forkStep.Validation));
            AssertEquivalent(live.GetSnapshot(), liveAtFork);

            CoupledSnapshot forkAfterStep = fork.GetSnapshot();
            CoupledStepResult liveStep = live.Advance(0.01, initialInputs);
            Assert.That(liveStep.IsSuccess, Is.True, JoinIssues(liveStep.Validation));
            AssertEquivalent(fork.GetSnapshot(), forkAfterStep);
        }

        [Test]
        public void ProjectedForkChangesExecutionModesAndPreservesMaterialState()
        {
            ModelParts parts = CreateDrillingParts(includeCuttings: true);
            CoupledSimulation live = new(
                parts.Specification,
                parts.Mechanics,
                parts.Hydraulics,
                parts.HydraulicGeometry,
                new CouplingOptions(0.01, 0.001),
                onBottomOptions: new OnBottomCouplingOptions(MaximumIterations: 60));

            CoupledSnapshot source = live.GetSnapshot();
            CoupledSimulation projected = live.ForkWithExecutionModes(
                MechanicalDynamicsMode.SteadyState,
                HydraulicDynamicsMode.SteadyState);
            CoupledSimulationCheckpoint projectedCheckpoint = projected.CaptureCheckpoint();
            CoupledSnapshot projectedStart = projected.GetSnapshot();

            Assert.That(projectedCheckpoint.Specification.Mechanics.DynamicsMode,
                Is.EqualTo(MechanicalDynamicsMode.SteadyState));
            Assert.That(projectedCheckpoint.Specification.Hydraulics.DynamicsMode,
                Is.EqualTo(HydraulicDynamicsMode.SteadyState));
            Assert.That(projectedCheckpoint.Specification.HeatTransfer, Is.Null);
            Assert.That(projectedStart.Time, Is.EqualTo(source.Time).Within(1.0e-12));
            Assert.That(projectedStart.Cuttings!.SuspendedVolumeFraction,
                Is.EqualTo(source.Cuttings!.SuspendedVolumeFraction));
            Assert.That(projectedStart.Cuttings.DepositedBedArea,
                Is.EqualTo(source.Cuttings.DepositedBedArea));
            Assert.That(projectedStart.Hydraulics.TotalFluidMass,
                Is.EqualTo(source.Hydraulics.TotalFluidMass).Within(1.0e-9));
            Assert.That(live.GetSnapshot().Time, Is.EqualTo(source.Time).Within(1.0e-12));
        }

        [Test]
        public void ForksFromOneCheckpointProduceDeterministicBranches()
        {
            ModelParts parts = CreateParts(0.0);
            CoupledSimulation live = new(
                parts.Specification,
                parts.Mechanics,
                parts.Hydraulics,
                parts.HydraulicGeometry,
                new CouplingOptions(0.005));
            CoupledStepResult initialized = live.Advance(
                0.02,
                new CoupledStepInputs(0.0, 0.0, 0.0001, 101325.0));
            Assert.That(initialized.IsSuccess, Is.True, JoinIssues(initialized.Validation));
            CoupledSimulationCheckpoint checkpoint = live.CaptureCheckpoint();

            CoupledSimulation first = CoupledSimulation.CreateFork(checkpoint);
            CoupledSimulation second = CoupledSimulation.CreateFork(checkpoint);
            CoupledStepInputs inputs = new(0.01, 1.0, 0.00015, 101325.0);
            CoupledStepResult firstResult = first.Advance(0.015, inputs);
            CoupledStepResult secondResult = second.Advance(0.015, inputs);

            Assert.That(firstResult.IsSuccess, Is.True, JoinIssues(firstResult.Validation));
            Assert.That(secondResult.IsSuccess, Is.True, JoinIssues(secondResult.Validation));
            AssertEquivalent(firstResult.Snapshot, secondResult.Snapshot);
            Assert.That(live.GetSnapshot().Time, Is.EqualTo(checkpoint.Time));
        }

        [Test]
        public void ForkWhileLiveSimulationAdvancesAlwaysCapturesSynchronizedState()
        {
            ModelParts parts = CreateParts(0.0);
            CoupledSimulation live = new(
                parts.Specification,
                parts.Mechanics,
                parts.Hydraulics,
                parts.HydraulicGeometry,
                new CouplingOptions(0.005));
            CoupledStepInputs inputs = new(0.0, 0.0, 0.0001, 101325.0);
            List<CoupledSimulation> forks = new();

            Task advancing = Task.Run(() =>
            {
                for (int index = 0; index < 20; index++)
                {
                    CoupledStepResult result = live.Advance(0.005, inputs);
                    Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
                }
            });
            Task forking = Task.Run(() =>
            {
                for (int index = 0; index < 10; index++)
                {
                    forks.Add(live.Fork());
                }
            });

            Task.WaitAll(advancing, forking);

            Assert.That(forks, Has.Count.EqualTo(10));
            foreach (CoupledSimulation fork in forks)
            {
                CoupledSnapshot snapshot = fork.GetSnapshot();
                Assert.That(snapshot.Mechanics.Time, Is.EqualTo(snapshot.Time).Within(1.0e-12));
                Assert.That(snapshot.Hydraulics.Time, Is.EqualTo(snapshot.Time).Within(1.0e-12));
                Assert.That(snapshot.Time, Is.InRange(0.0, live.GetSnapshot().Time));
            }
        }

        private static void AssertEquivalent(CoupledSnapshot actual, CoupledSnapshot expected)
        {
            Assert.That(actual.Time, Is.EqualTo(expected.Time).Within(1.0e-12));
            Assert.That(actual.Calibration, Is.EqualTo(expected.Calibration));
            Assert.That(actual.Mechanics.AxialDisplacement, Is.EqualTo(expected.Mechanics.AxialDisplacement));
            Assert.That(actual.Mechanics.AxialVelocity, Is.EqualTo(expected.Mechanics.AxialVelocity));
            Assert.That(actual.Mechanics.AngularDisplacement, Is.EqualTo(expected.Mechanics.AngularDisplacement));
            Assert.That(actual.Mechanics.AngularVelocity, Is.EqualTo(expected.Mechanics.AngularVelocity));
            Assert.That(actual.Hydraulics.InternalCellPressure,
                Is.EqualTo(expected.Hydraulics.InternalCellPressure).Within(1.0e-6));
            Assert.That(actual.Hydraulics.AnnularCellPressure,
                Is.EqualTo(expected.Hydraulics.AnnularCellPressure).Within(1.0e-6));
            Assert.That(actual.Hydraulics.InternalFaceFlow,
                Is.EqualTo(expected.Hydraulics.InternalFaceFlow).Within(1.0e-12));
            Assert.That(actual.Hydraulics.AnnularFaceFlow,
                Is.EqualTo(expected.Hydraulics.AnnularFaceFlow).Within(1.0e-12));
            Assert.That(actual.Hydraulics.TotalFluidMass,
                Is.EqualTo(expected.Hydraulics.TotalFluidMass).Within(1.0e-9));
            Assert.That(actual.Hydraulics.CumulativeBoundaryMass,
                Is.EqualTo(expected.Hydraulics.CumulativeBoundaryMass).Within(1.0e-9));
            Assert.That(actual.Hydraulics.MassResidual,
                Is.EqualTo(expected.Hydraulics.MassResidual).Within(1.0e-9));
            Assert.That(actual.BitRock, Is.EqualTo(expected.BitRock));
            Assert.That(actual.Cuttings?.Time, Is.EqualTo(expected.Cuttings?.Time));
            Assert.That(actual.Cuttings?.CellMeasuredDepth, Is.EqualTo(expected.Cuttings?.CellMeasuredDepth));
            Assert.That(actual.Cuttings?.SuspendedVolumeFraction,
                Is.EqualTo(expected.Cuttings?.SuspendedVolumeFraction));
            Assert.That(actual.Cuttings?.SuspendedSolidArea, Is.EqualTo(expected.Cuttings?.SuspendedSolidArea));
            Assert.That(actual.Cuttings?.DepositedBedArea, Is.EqualTo(expected.Cuttings?.DepositedBedArea));
            Assert.That(actual.Cuttings?.CumulativeGeneratedVolume,
                Is.EqualTo(expected.Cuttings?.CumulativeGeneratedVolume));
            Assert.That(actual.Cuttings?.CumulativeOutletVolume,
                Is.EqualTo(expected.Cuttings?.CumulativeOutletVolume));
            Assert.That(actual.Cuttings?.SolidVolumeResidual, Is.EqualTo(expected.Cuttings?.SolidVolumeResidual));
        }

        private static RampMetrics RunFlowRamp(
            double timeStep,
            double hydraulicLoadCorrectorRelativeTolerance)
        {
            ModelParts parts = CreateParts(0.0);
            CoupledSimulation simulation = new(
                parts.Specification,
                parts.Mechanics,
                parts.Hydraulics,
                parts.HydraulicGeometry,
                new CouplingOptions(0.005)
                {
                    HydraulicLoadCorrectorRelativeTolerance = hydraulicLoadCorrectorRelativeTolerance
                });
            double initialHookLoad = simulation.GetSnapshot().Mechanics.TopForce;
            double maximumExcursion = 0.0;
            int acceptedMechanicalWork = 0;
            const double initialFlow = 0.0001;
            const double targetFlow = 0.0010;
            const double rampDuration = 1.0;
            const double duration = 2.0;
            for (double time = 0.0; time < duration - 1.0e-12; time += timeStep)
            {
                double nextTime = System.Math.Min(duration, time + timeStep);
                double fraction = System.Math.Min(1.0, nextTime / rampDuration);
                double flow = initialFlow + fraction * (targetFlow - initialFlow);
                CoupledStepResult result = simulation.Advance(
                    nextTime - time,
                    new CoupledStepInputs(0.0, 0.0, flow, 101325.0));
                Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
                acceptedMechanicalWork += result.MechanicalSubsteps;
                maximumExcursion = System.Math.Max(maximumExcursion,
                    System.Math.Abs(result.Snapshot.Mechanics.TopForce - initialHookLoad));
            }
            CoupledPerformanceSnapshot performance = simulation.GetPerformanceSnapshot();
            return new RampMetrics(maximumExcursion, acceptedMechanicalWork,
                performance.MechanicalSubsteps);
        }

        private static ModelParts CreateParts(
            double inclination,
            AnnularPressureLossModel annularPressureLossModel = AnnularPressureLossModel.ResultantConcentric,
            bool includeToolJoint = false)
        {
            const double blockPosition = 10.0;
            const double bitDepth = 95.0;
            const double bottomHoleDepth = 100.0;
            TemperatureProfile temperature = new(new[]
            {
                new TemperaturePoint(0.0, 300.0),
                new TemperaturePoint(bottomHoleDepth, 300.0)
            });
            SimulationSpecification specification = new(
                new InitializationGeometry(blockPosition, bitDepth, bottomHoleDepth),
                new GridOptions(10.0, 2.0, 20.0),
                new[]
                {
                    new DrillStringSection(
                        0.0,
                        105.0,
                        0.127,
                        0.100,
                        25.0,
                        2.05e11,
                        0.29,
                        0.12,
                        includeToolJoint
                            ? new ToolJointSpecification(0.168275, 0.0889, 0.635, 10.0)
                            : null)
                },
                new[]
                {
                    new WellboreSection(0.0, bottomHoleDepth, 0.216)
                },
                new[]
                {
                    new TrajectoryStation(0.0, inclination, 0.0),
                    new TrajectoryStation(bottomHoleDepth, inclination, 0.0)
                },
                new FixedTemperatureProfiles(temperature, temperature),
                new BulkMudPvtModel(1000.0, 0.0, 5.0e-7, 0.0, 0.0, 0.0),
                new PowerLawRheologyModel(
                    PressureTemperaturePolynomial.Constant(0.05),
                    PressureTemperaturePolynomial.Constant(1.0),
                    0.01),
                new PressureTemperatureRange(1.0e5, 50.0e6, 280.0, 350.0),
                hydraulics: HydraulicOptions.Default with
                {
                    BitPressureLossCoefficient = 1.0e8,
                    PressureTolerance = 1.0e-5,
                    AnnularPressureLossModel = annularPressureLossModel
                });
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            MechanicalMesh mechanicalMesh = MechanicalMeshBuilder.Build(specification).Mesh!;
            HydraulicGeometry hydraulicGeometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification,
                hydraulicGeometry,
                new HydraulicSteadyInputs(0.0001, 101325.0)).Snapshot!;
            MechanicalSystem mechanics = new(mechanicalMesh, specification.Mechanics);
            HydraulicTransientSystem hydraulics = new(specification, hydraulicGeometry, steady);
            return new ModelParts(specification, mechanicalMesh, hydraulicGeometry, mechanics, hydraulics);
        }

        private static ModelParts CreateDrillingParts(
            bool includeCuttings = false,
            double cuttingsGenerationFactor = 1.0,
            bool useDetournay = false)
        {
            const double bitDepth = 99.999999;
            const double bottomHoleDepth = 100.0;
            const double futureDepth = 110.0;
            TemperatureProfile temperature = new(new[]
            {
                new TemperaturePoint(0.0, 300.0),
                new TemperaturePoint(futureDepth, 300.0)
            });
            MechanicalOptions mechanicsOptions = MechanicalOptions.Default with
            {
                CoulombFrictionCoefficient = 0.0,
                AxialModalDampingRatio = 0.0,
                TorsionalModalDampingRatio = 0.0
            };
            BitRockSpecification bitRock = new(
                0.216,
                0.35,
                0.09402,
                1.16e-9,
                0.02,
                1000.0,
                0.1,
                1.0e-4,
                new FormationStrengthProfile(new[]
                {
                    new FormationStrengthPoint(95.0, 50.0e6),
                    new FormationStrengthPoint(futureDepth, 50.0e6)
                }));
            DetournayBitRockSpecification detournayBitRock = new(
                BitDiameter: 0.216,
                InnerRadiusRatio: 0.0,
                IntrinsicSpecificEnergy: 100.0e6,
                CuttingWeightCoefficient: 0.6,
                ContactLengthRate: 2.0,
                CharacteristicContactLength: 0.002,
                ContactStrength: 50.0e6,
                BitConstant: 1.2,
                StaticFrictionCoefficient: 0.5,
                KineticFrictionCoefficient: 0.3,
                StribeckAngularVelocity: 2.0,
                StribeckExponent: 2.0,
                ViscousFrictionCoefficient: 0.0,
                AngularRegularizationSpeed: 0.01,
                MaximumDepthOfCutPerRevolution: 0.01,
                MaximumRateOfPenetration: 0.1,
                AngularSpeedAveragingWindow: 0.1,
                ContactTolerance: 1.0e-4);
            SimulationSpecification specification = new(
                new InitializationGeometry(10.0, bitDepth, bottomHoleDepth),
                new GridOptions(10.0, 2.0, 20.0),
                new[]
                {
                    new DrillStringSection(0.0, 109.999999, 0.127, 0.100, 25.0, 2.05e11, 0.29, 0.12)
                },
                new[] { new WellboreSection(0.0, bottomHoleDepth, 0.216) },
                new[]
                {
                    new TrajectoryStation(0.0, 0.0, 0.0),
                    new TrajectoryStation(futureDepth, 0.0, 0.0)
                },
                new FixedTemperatureProfiles(temperature, temperature),
                new BulkMudPvtModel(1000.0, 0.0, 5.0e-7, 0.0, 0.0, 0.0),
                new PowerLawRheologyModel(
                    PressureTemperaturePolynomial.Constant(0.05),
                    PressureTemperaturePolynomial.Constant(1.0),
                    0.01),
                new PressureTemperatureRange(1.0e5, 50.0e6, 280.0, 350.0),
                mechanicsOptions,
                HydraulicOptions.Default with
                {
                    BitPressureLossCoefficient = 1.0e8,
                    PressureTolerance = 1.0e-5
                },
                bitRock: useDetournay ? null : bitRock,
                cuttings: includeCuttings
                    ? CuttingsTransportSpecification.Default with
                    {
                        GenerationFactor = cuttingsGenerationFactor
                    }
                    : null,
                detournayBitRock: useDetournay ? detournayBitRock : null);
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            MechanicalMesh mechanicalMesh = MechanicalMeshBuilder.Build(specification).Mesh!;
            HydraulicGeometry hydraulicGeometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification,
                hydraulicGeometry,
                new HydraulicSteadyInputs(0.0001, 101325.0)).Snapshot!;
            double[] angularVelocity = Enumerable.Repeat(10.0, mechanicalMesh.NodeCount).ToArray();
            MechanicalSystem mechanics = new(
                mechanicalMesh,
                mechanicsOptions,
                new MechanicalInitialState(AngularVelocity: angularVelocity));
            HydraulicTransientSystem hydraulics = new(specification, hydraulicGeometry, steady);
            return new ModelParts(specification, mechanicalMesh, hydraulicGeometry, mechanics, hydraulics);
        }

        private static string JoinIssues(ValidationResult result)
        {
            return string.Join(Environment.NewLine, result.Issues.Select(issue => $"{issue.Code}: {issue.Message}"));
        }

        private static SimulationSpecification CopySpecification(
            SimulationSpecification source,
            InitializationGeometry initialization,
            GridOptions grid,
            IEnumerable<DrillStringSection> drillStringSections,
            HydraulicOptions hydraulics) => new(
                initialization,
                grid,
                drillStringSections,
                source.WellboreSections,
                source.Trajectory,
                source.Temperatures,
                source.Pvt,
                source.Rheology,
                source.OperatingRange,
                source.Mechanics,
                hydraulics,
                source.BitRock,
                source.Cuttings,
                source.DetournayBitRock,
                source.FloatValve,
                source.HeatTransfer,
                source.MudPropertyVariation,
                source.Calibration);

        private sealed record ModelParts(
            SimulationSpecification Specification,
            MechanicalMesh MechanicalMesh,
            HydraulicGeometry HydraulicGeometry,
            MechanicalSystem Mechanics,
            HydraulicTransientSystem Hydraulics);

        private sealed record RampMetrics(
            double MaximumHookLoadExcursion,
            long AcceptedMechanicalWork,
            long CorrectorMechanicalWork);
    }
}

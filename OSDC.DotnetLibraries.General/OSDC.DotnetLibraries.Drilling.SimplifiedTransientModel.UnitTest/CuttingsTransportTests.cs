namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest
{
    [TestFixture]
    public class CuttingsTransportTests
    {
        [Test]
        public void NewtonianChienSolutionMatchesSiQuadratic()
        {
            const double fluidDensity = 1100.0;
            const double solidDensity = 2650.0;
            const double diameter = 0.005;
            const double sphericity = 0.8;
            const double viscosity = 0.05;
            const double gravity = 9.80665;
            double turbulentDrag = 67.289 * System.Math.Exp(-5.030 * sphericity);
            double linear = 30.0 * viscosity / (fluidDensity * diameter);
            double buoyancy = 4.0 * gravity * diameter * (solidDensity - fluidDensity) /
                (3.0 * fluidDensity);
            double expected = (-linear + System.Math.Sqrt(linear * linear +
                4.0 * turbulentDrag * buoyancy)) / (2.0 * turbulentDrag);

            ChienSlipVelocityResult result = ChienSlipVelocity.Calculate(
                fluidDensity, solidDensity, diameter, sphericity,
                viscosity, 1.0, 0.01, gravity, ChienReynoldsRangePolicy.Reject);

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.SlipVelocity, Is.EqualTo(expected).Within(expected * 1.0e-12));
            Assert.That(result.SettlingShearRate, Is.EqualTo(result.SlipVelocity / diameter).Within(1.0e-12));
        }

        [Test]
        public void PowerLawChienSolutionSatisfiesForceBalance()
        {
            ChienSlipVelocityResult result = ChienSlipVelocity.Calculate(
                1100.0, 2650.0, 0.005, 0.8,
                0.2, 0.7, 0.01,
                rangePolicy: ChienReynoldsRangePolicy.Reject);

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            double drag = 0.75 * result.DragCoefficient * 1100.0 *
                result.SlipVelocity * result.SlipVelocity / 0.005;
            double buoyancy = (2650.0 - 1100.0) * 9.80665;
            Assert.That(drag, Is.EqualTo(buoyancy).Within(buoyancy * 1.0e-12));
            Assert.That(result.EffectiveViscosity,
                Is.EqualTo(0.2 * System.Math.Pow(result.SettlingShearRate, -0.3)).Within(1.0e-12));
        }

        [Test]
        public void ReynoldsRangePolicyRejectsOrClampsOutsideCorrelationRange()
        {
            ChienSlipVelocityResult rejected = ChienSlipVelocity.Calculate(
                1000.0, 2650.0, 1.0e-8, 0.8, 1.0, 1.0, 0.01,
                rangePolicy: ChienReynoldsRangePolicy.Reject);
            ChienSlipVelocityResult clamped = ChienSlipVelocity.Calculate(
                1000.0, 2650.0, 1.0e-8, 0.8, 1.0, 1.0, 0.01,
                rangePolicy: ChienReynoldsRangePolicy.ClampDragCoefficient);

            Assert.That(rejected.IsSuccess, Is.False);
            Assert.That(rejected.Validation.Issues.Any(issue => issue.Code == "CHIEN_REYNOLDS_RANGE"), Is.True);
            Assert.That(clamped.IsSuccess, Is.True);
            Assert.That(clamped.EffectiveParticleReynoldsNumber,
                Is.EqualTo(ChienSlipVelocity.MinimumValidatedReynoldsNumber));
            Assert.That(clamped.Validation.Issues.Any(issue => issue.Code == "CHIEN_REYNOLDS_CLAMP"), Is.True);
        }

        [Test]
        public void LarsenBlendIsZeroAt35HalfAt45AndFullAt55Degrees()
        {
            LarsenTransportCapacityResult at35 = CalculateLarsen(35.0);
            LarsenTransportCapacityResult at45 = CalculateLarsen(45.0);
            LarsenTransportCapacityResult at55 = CalculateLarsen(55.0);

            Assert.That(at35.IsSuccess, Is.True, JoinIssues(at35.Validation));
            Assert.That(at35.InclinationBlendWeight, Is.Zero.Within(1.0e-14));
            Assert.That(at45.InclinationBlendWeight, Is.EqualTo(0.5).Within(1.0e-14));
            Assert.That(at55.InclinationBlendWeight, Is.EqualTo(1.0).Within(1.0e-14));
            Assert.That(at35.EquilibriumBedArea, Is.Zero);
            Assert.That(at45.EquilibriumBedArea, Is.LessThan(at55.EquilibriumBedArea));
        }

        [Test]
        public void LarsenSubcriticalFlowPredictsBedAndSupercriticalFlowDoesNot()
        {
            LarsenTransportCapacityResult subcritical = CalculateLarsen(90.0, 0.001);
            LarsenTransportCapacityResult supercritical = CalculateLarsen(90.0, 1.0);

            Assert.That(subcritical.IsSuccess, Is.True, JoinIssues(subcritical.Validation));
            Assert.That(subcritical.CriticalFlowRate, Is.GreaterThan(0.001));
            Assert.That(subcritical.EquilibriumBedArea, Is.GreaterThan(0.0));
            Assert.That(supercritical.EquilibriumBedArea, Is.Zero);
        }

        [Test]
        public void LarsenIterationConvergesAtRoundedViscosityBranchBreakpoint()
        {
            LarsenTransportCapacityResult result = LarsenTransportCapacity.Calculate(
                0.00344,
                0.01333333336,
                0.4826,
                0.149225,
                0.005,
                1560.0,
                0.105586651107578,
                0.761617721289277,
                0.01,
                55.0 * System.Math.PI / 180.0,
                0.8);

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.ApparentViscosity, Is.EqualTo(0.053).Within(2.0e-5));
            Assert.That(result.CriticalFluidVelocity, Is.GreaterThan(0.0));
            Assert.That(result.Validation.Issues.Any(issue => issue.Code == "LARSEN_CONVERGENCE"), Is.False);
        }

        [Test]
        public void JalukarHoleSizeCorrectionChangesCriticalVelocity()
        {
            LarsenTransportCapacityResult larsen = CalculateLarsen(90.0);
            LarsenTransportCapacityResult extended = CalculateExtendedLarsen(
                90.0, 0.005, pipeAngularVelocity: 0.0);

            Assert.That(extended.IsSuccess, Is.True, JoinIssues(extended.Validation));
            Assert.That(extended.JalukarCriticalVelocityMultiplier, Is.GreaterThan(1.0));
            Assert.That(extended.CriticalFluidVelocity,
                Is.EqualTo(larsen.CriticalFluidVelocity * extended.JalukarCriticalVelocityMultiplier)
                    .Within(1.0e-12));
            Assert.That(extended.BassalRemainingCuttingsMultiplier, Is.EqualTo(1.0).Within(1.0e-14));
        }

        [Test]
        public void BassalRotationReducesRemainingBedAndDependsOnParticleSize()
        {
            double angularVelocity = 120.0 * 2.0 * System.Math.PI / 60.0;
            LarsenTransportCapacityResult stationary = CalculateExtendedLarsen(
                90.0, 0.00635, pipeAngularVelocity: 0.0);
            LarsenTransportCapacityResult rotatingLarge = CalculateExtendedLarsen(
                90.0, 0.00635, angularVelocity);
            LarsenTransportCapacityResult rotatingSmall = CalculateExtendedLarsen(
                90.0, 0.00131, angularVelocity);

            Assert.That(rotatingLarge.IsSuccess, Is.True, JoinIssues(rotatingLarge.Validation));
            Assert.That(rotatingLarge.BassalRemainingCuttingsMultiplier, Is.LessThan(1.0));
            Assert.That(rotatingLarge.EquilibriumBedArea, Is.LessThan(stationary.EquilibriumBedArea));
            Assert.That(rotatingSmall.BassalRemainingCuttingsMultiplier,
                Is.Not.EqualTo(rotatingLarge.BassalRemainingCuttingsMultiplier).Within(1.0e-6));
        }

        [Test]
        public void SuspendedTransportConservesGeneratedSolidVolume()
        {
            TransportParts parts = CreateParts();
            double[] concentration = Enumerable.Repeat(0.01, parts.Geometry.Cells.Count).ToArray();
            CuttingsTransportSystem transport = new(
                parts.Specification,
                parts.Geometry,
                parts.Hydraulics,
                new CuttingsTransportInitialState(concentration));
            CuttingsTransportSnapshot before = transport.GetSnapshot(parts.Hydraulics);
            const double drilledRockRate = 2.0e-6;

            CuttingsTransportStepResult result = transport.Advance(
                0.5, parts.Hydraulics, new CuttingsTransportInputs(drilledRockRate));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.Time, Is.EqualTo(0.5).Within(1.0e-12));
            Assert.That(result.Snapshot.CumulativeGeneratedVolume, Is.EqualTo(drilledRockRate * 0.5).Within(1.0e-15));
            Assert.That(result.Snapshot.TotalSuspendedVolume + result.Snapshot.TotalDepositedVolume,
                Is.EqualTo(before.TotalSuspendedVolume + before.TotalDepositedVolume +
                    result.Snapshot.CumulativeGeneratedVolume - result.Snapshot.CumulativeOutletVolume)
                .Within(1.0e-12));
            Assert.That(result.Snapshot.SolidVolumeResidual, Is.Zero.Within(1.0e-12));
            Assert.That(result.Snapshot.SuspendedVolumeFraction.All(value => value >= 0.0 && value <= 1.0), Is.True);
        }

        [Test]
        public void CorrelationsAreReusedUntilConfiguredRefreshInterval()
        {
            TransportParts parts = CreateParts(correlationRefreshInterval: 0.25);
            CuttingsTransportSystem transport = new(parts.Specification, parts.Geometry, parts.Hydraulics);
            const double drilledRockRate = 2.0e-6;

            CuttingsTransportStepResult first = transport.Advance(
                0.1, parts.Hydraulics, new CuttingsTransportInputs(drilledRockRate));
            CuttingsTransportStepResult second = transport.Advance(
                0.1, parts.Hydraulics, new CuttingsTransportInputs(drilledRockRate));
            CuttingsTransportStepResult third = transport.Advance(
                0.1, parts.Hydraulics, new CuttingsTransportInputs(drilledRockRate));

            Assert.That(first.IsSuccess && second.IsSuccess && third.IsSuccess, Is.True,
                JoinIssues(third.Validation));
            Assert.That(first.Snapshot.CorrelationRefreshCount, Is.EqualTo(1));
            Assert.That(second.Snapshot.CorrelationRefreshCount, Is.EqualTo(1));
            Assert.That(third.Snapshot.CorrelationRefreshCount, Is.EqualTo(2));
            Assert.That(third.Snapshot.CumulativeGeneratedVolume,
                Is.EqualTo(0.3 * drilledRockRate).Within(1.0e-15));
            Assert.That(third.Snapshot.SolidVolumeResidual, Is.Zero.Within(1.0e-12));
        }

        [Test]
        public void SteadyNoSlipUsesTheBitProductionRateThroughoutTheAnnulus()
        {
            const double flowRate = 0.01;
            const double drilledRockRate = 1.0e-4;
            TransportParts parts = CreateParts(
                flowRate: flowRate,
                transportMode: CuttingsTransportMode.SteadyNoSlip);
            CuttingsTransportSystem transport = new(parts.Specification, parts.Geometry, parts.Hydraulics);

            CuttingsTransportStepResult result = transport.Advance(
                0.5, parts.Hydraulics, new CuttingsTransportInputs(drilledRockRate));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Substeps, Is.EqualTo(1));
            Assert.That(result.Snapshot.TransportMode, Is.EqualTo(CuttingsTransportMode.SteadyNoSlip));
            Assert.That(result.Snapshot.SuspendedVolumeFraction,
                Is.All.EqualTo(drilledRockRate / flowRate).Within(1.0e-12));
            Assert.That(result.Snapshot.SlipVelocity, Is.All.Zero.Within(1.0e-14));
            Assert.That(result.Snapshot.TotalDepositedVolume, Is.Zero);
            Assert.That(result.Snapshot.CumulativeGeneratedVolume, Is.EqualTo(drilledRockRate * 0.5).Within(1.0e-15));
            Assert.That(result.Snapshot.CumulativeOutletVolume, Is.EqualTo(drilledRockRate * 0.5).Within(1.0e-15));
            Assert.That(result.Snapshot.SolidVolumeResidual, Is.Zero);
        }

        [Test]
        public void SteadySlipIncludesChienSettlingInTheLocalConcentration()
        {
            const double flowRate = 0.01;
            const double drilledRockRate = 1.0e-5;
            TransportParts noSlipParts = CreateParts(
                flowRate: flowRate,
                transportMode: CuttingsTransportMode.SteadyNoSlip);
            TransportParts slipParts = CreateParts(
                flowRate: flowRate,
                transportMode: CuttingsTransportMode.SteadySlip);
            CuttingsTransportSystem noSlip = new(noSlipParts.Specification, noSlipParts.Geometry, noSlipParts.Hydraulics);
            CuttingsTransportSystem slip = new(slipParts.Specification, slipParts.Geometry, slipParts.Hydraulics);

            CuttingsTransportStepResult noSlipResult = noSlip.Advance(
                0.5, noSlipParts.Hydraulics, new CuttingsTransportInputs(drilledRockRate));
            CuttingsTransportStepResult slipResult = slip.Advance(
                0.5, slipParts.Hydraulics, new CuttingsTransportInputs(drilledRockRate));

            Assert.That(noSlipResult.IsSuccess, Is.True, JoinIssues(noSlipResult.Validation));
            Assert.That(slipResult.IsSuccess, Is.True, JoinIssues(slipResult.Validation));
            Assert.That(slipResult.Snapshot.SlipVelocity, Is.All.GreaterThan(0.0));
            Assert.That(slipResult.Snapshot.SuspendedVolumeFraction.Zip(
                noSlipResult.Snapshot.SuspendedVolumeFraction,
                (withSlip, withoutSlip) => withSlip > withoutSlip).All(value => value), Is.True);
            Assert.That(slipResult.Snapshot.CorrelationRefreshCount, Is.EqualTo(1));
        }

        [Test]
        public void ExcessiveSourceRejectsAndRestoresTransportState()
        {
            TransportParts parts = CreateParts();
            CuttingsTransportSystem transport = new(parts.Specification, parts.Geometry, parts.Hydraulics);
            CuttingsTransportSnapshot before = transport.GetSnapshot(parts.Hydraulics);

            CuttingsTransportStepResult result = transport.Advance(
                1.0, parts.Hydraulics, new CuttingsTransportInputs(1.0));

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Validation.Issues.Any(issue => issue.Code == "CUTTINGS_CONCENTRATION_RANGE"), Is.True);
            Assert.That(result.Snapshot.Time, Is.EqualTo(before.Time));
            Assert.That(result.Snapshot.TotalSuspendedVolume, Is.EqualTo(before.TotalSuspendedVolume));
            Assert.That(result.Snapshot.CumulativeGeneratedVolume, Is.EqualTo(before.CumulativeGeneratedVolume));
            Assert.That(result.Snapshot.CorrelationRefreshCount, Is.EqualTo(before.CorrelationRefreshCount));
        }

        [Test]
        public void HighAngleDepositionTransfersSolidWithoutChangingTotalVolume()
        {
            TransportParts parts = CreateParts(System.Math.PI / 2.0, 0.0001);
            double[] concentration = Enumerable.Repeat(0.05, parts.Geometry.Cells.Count).ToArray();
            CuttingsTransportSystem transport = new(
                parts.Specification,
                parts.Geometry,
                parts.Hydraulics,
                new CuttingsTransportInitialState(concentration));
            CuttingsTransportSnapshot before = transport.GetSnapshot(parts.Hydraulics);

            CuttingsTransportStepResult result = transport.Advance(
                10.0, parts.Hydraulics, new CuttingsTransportInputs(0.0, 0.0));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.TotalDepositedVolume, Is.GreaterThan(before.TotalDepositedVolume));
            Assert.That(result.Snapshot.TotalSuspendedVolume, Is.LessThan(before.TotalSuspendedVolume));
            Assert.That(result.Snapshot.TotalSuspendedVolume + result.Snapshot.TotalDepositedVolume +
                result.Snapshot.CumulativeOutletVolume,
                Is.EqualTo(before.TotalSuspendedVolume + before.TotalDepositedVolume).Within(1.0e-12));
            Assert.That(result.Snapshot.SolidVolumeResidual, Is.Zero.Within(1.0e-12));
            Assert.That(result.Snapshot.LarsenBlendWeight, Is.All.EqualTo(1.0).Within(1.0e-12));
        }

        [Test]
        public void Below35DegreesDoesNotCreatePersistentBed()
        {
            TransportParts parts = CreateParts(30.0 * System.Math.PI / 180.0, 0.0001);
            double[] concentration = Enumerable.Repeat(0.05, parts.Geometry.Cells.Count).ToArray();
            CuttingsTransportSystem transport = new(
                parts.Specification,
                parts.Geometry,
                parts.Hydraulics,
                new CuttingsTransportInitialState(concentration));

            CuttingsTransportStepResult result = transport.Advance(
                10.0, parts.Hydraulics, new CuttingsTransportInputs(0.0, 0.0));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.TotalDepositedVolume, Is.Zero);
            Assert.That(result.Snapshot.LarsenBlendWeight, Is.All.EqualTo(0.0).Within(1.0e-12));
        }

        [Test]
        public void SupercriticalFlowErodesBedWithoutChangingTotalSolidVolume()
        {
            double flowRate = 0.8 * CalculateLarsen(90.0).CriticalFlowRate;
            TransportParts parts = CreateParts(System.Math.PI / 2.0, flowRate, 0.5);
            double[] concentration = Enumerable.Repeat(0.01, parts.Geometry.Cells.Count).ToArray();
            CuttingsTransportSystem transport = new(
                parts.Specification,
                parts.Geometry,
                parts.Hydraulics,
                new CuttingsTransportInitialState(concentration, parts.InitialBedArea));
            CuttingsTransportSnapshot before = transport.GetSnapshot(parts.Hydraulics);

            CuttingsTransportStepResult result = transport.Advance(
                10.0, parts.Hydraulics, new CuttingsTransportInputs(0.0, 0.0));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.TotalDepositedVolume, Is.LessThan(before.TotalDepositedVolume));
            Assert.That(result.Snapshot.TotalSuspendedVolume + result.Snapshot.TotalDepositedVolume +
                result.Snapshot.CumulativeOutletVolume,
                Is.EqualTo(before.TotalSuspendedVolume + before.TotalDepositedVolume).Within(1.0e-12));
            Assert.That(result.Snapshot.SolidVolumeResidual, Is.Zero.Within(1.0e-12));
        }

        [Test]
        public void DomainGrowthConservesSuspendedAndDepositedVolumesIndependently()
        {
            TransportParts parts = CreateParts(initialBedAreaFraction: 0.15);
            double[] concentration = Enumerable.Range(0, parts.Geometry.Cells.Count)
                .Select(index => 0.01 + 0.001 * index)
                .ToArray();
            CuttingsTransportSystem transport = new(
                parts.Specification,
                parts.Geometry,
                parts.Hydraulics,
                new CuttingsTransportInitialState(concentration, parts.InitialBedArea));
            CuttingsTransportSnapshot before = transport.GetSnapshot();
            PreparedGrid grid = PreparedGridBuilder.Build(parts.Specification).Grid!;
            HydraulicGeometry grownGeometry = HydraulicGeometryBuilder.Build(
                parts.Specification, grid, parts.Geometry.ActiveLength + 1.0e-4).Geometry!;

            CuttingsDomainRemapResult result = transport.RemapDomain(grownGeometry);

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.Time, Is.EqualTo(before.Time));
            Assert.That(result.Snapshot.TotalSuspendedVolume,
                Is.EqualTo(before.TotalSuspendedVolume).Within(1.0e-12));
            Assert.That(result.Snapshot.TotalDepositedVolume,
                Is.EqualTo(before.TotalDepositedVolume).Within(1.0e-12));
            Assert.That(result.Snapshot.SolidVolumeResidual, Is.EqualTo(before.SolidVolumeResidual).Within(1.0e-12));
            Assert.That(result.Snapshot.CellMeasuredDepth.Count, Is.EqualTo(grownGeometry.Cells.Count));
            Assert.That(result.Snapshot.CellMeasuredDepth[^1], Is.GreaterThan(before.CellMeasuredDepth[^1]));
        }

        private static LarsenTransportCapacityResult CalculateLarsen(double inclinationDegrees, double flowRate = 0.001)
        {
            return LarsenTransportCapacity.Calculate(
                0.005 / 3600.0,
                flowRate,
                0.216,
                0.127,
                0.005,
                1100.0,
                0.2,
                0.7,
                0.01,
                inclinationDegrees * System.Math.PI / 180.0,
                0.8);
        }

        private static LarsenTransportCapacityResult CalculateExtendedLarsen(
            double inclinationDegrees,
            double particleDiameter,
            double pipeAngularVelocity)
        {
            return LarsenTransportCapacity.Calculate(
                0.005 / 3600.0,
                0.001,
                0.216,
                0.127,
                particleDiameter,
                1100.0,
                0.2,
                0.7,
                0.01,
                inclinationDegrees * System.Math.PI / 180.0,
                0.8,
                pipeAngularVelocity: pipeAngularVelocity,
                includeJalukarBassal: true);
        }

        private static TransportParts CreateParts(
            double inclination = 0.0,
            double flowRate = 0.001,
            double initialBedAreaFraction = 0.0,
            double correlationRefreshInterval = 0.0,
            CuttingsTransportMode transportMode = CuttingsTransportMode.Transient)
        {
            const double bitDepth = 95.0;
            const double bottomHoleDepth = 100.0;
            TemperatureProfile temperature = new(new[]
            {
                new TemperaturePoint(0.0, 300.0),
                new TemperaturePoint(bottomHoleDepth, 300.0)
            });
            SimulationSpecification specification = new(
                new InitializationGeometry(10.0, bitDepth, bottomHoleDepth),
                new GridOptions(10.0, 2.0, 20.0),
                new[] { new DrillStringSection(0.0, 105.0, 0.127, 0.100, 25.0, 2.05e11, 0.29, 0.12) },
                new[] { new WellboreSection(0.0, bottomHoleDepth, 0.216) },
                new[]
                {
                    new TrajectoryStation(0.0, inclination, 0.0),
                    new TrajectoryStation(bottomHoleDepth, inclination, 0.0)
                },
                new FixedTemperatureProfiles(temperature, temperature),
                new BulkMudPvtModel(1100.0, 0.0, 5.0e-7, 0.0, 0.0, 0.0),
                new PowerLawRheologyModel(
                    PressureTemperaturePolynomial.Constant(0.2),
                    PressureTemperaturePolynomial.Constant(0.7),
                    0.01),
                new PressureTemperatureRange(1.0e5, 50.0e6, 280.0, 350.0),
                hydraulics: HydraulicOptions.Default with
                {
                    BitPressureLossCoefficient = 1.0e8,
                    PressureTolerance = 1.0e-5
                },
                cuttings: CuttingsTransportSpecification.Default with
                {
                    CorrelationRefreshInterval = correlationRefreshInterval,
                    TransportMode = transportMode
                });
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            double[] bedArea = geometry.Cells.Select(cell =>
                initialBedAreaFraction * cell.GeometricAnnularArea).ToArray();
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry,
                new HydraulicSteadyInputs(flowRate, 101325.0, DepositedBedArea: bedArea)).Snapshot!;
            HydraulicTransientSystem hydraulics = new(specification, geometry, steady, bedArea);
            return new TransportParts(specification, geometry, hydraulics.GetSnapshot(), bedArea);
        }

        private static string JoinIssues(ValidationResult result) => string.Join(
            Environment.NewLine,
            result.Issues.Select(issue => $"{issue.Code}: {issue.Message}"));

        private sealed record TransportParts(
            SimulationSpecification Specification,
            HydraulicGeometry Geometry,
            HydraulicTransientSnapshot Hydraulics,
            IReadOnlyList<double> InitialBedArea);
    }
}

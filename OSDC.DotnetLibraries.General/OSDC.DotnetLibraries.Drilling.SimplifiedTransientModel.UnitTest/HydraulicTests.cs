namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest
{
    [TestFixture]
    public class HydraulicTests
    {
        [Test]
        public void PorousRestrictionGradientOpposesFlowInEitherDirection()
        {
            Assert.That(HydraulicTransientSystem.SignedRestrictionGradient(2.5e4, 0.2),
                Is.EqualTo(2.5e4));
            Assert.That(HydraulicTransientSystem.SignedRestrictionGradient(2.5e4, -0.2),
                Is.EqualTo(-2.5e4));
            Assert.That(HydraulicTransientSystem.SignedRestrictionGradient(2.5e4, 0.0),
                Is.Zero);
        }

        [TestCase(0.02)]
        [TestCase(-0.02)]
        public void SemiImplicitBitRestrictionSatisfiesQuadraticMomentumBalance(double unrestrictedFlow)
        {
            const double accelerationFactor = 2.0e-8;
            const double unitFlowPressureDrop = 4.0e8;
            double pressureDrive = unrestrictedFlow / accelerationFactor;

            double flow = HydraulicTransientSystem.AdvanceLocalizedRestrictionImplicit(
                0.0, accelerationFactor, pressureDrive, unitFlowPressureDrop);

            double residual = flow + accelerationFactor * unitFlowPressureDrop *
                flow * System.Math.Abs(flow) - unrestrictedFlow;
            Assert.That(residual, Is.Zero.Within(1.0e-12));
            Assert.That(System.Math.Sign(flow), Is.EqualTo(System.Math.Sign(unrestrictedFlow)));
            Assert.That(System.Math.Abs(flow), Is.LessThan(System.Math.Abs(unrestrictedFlow)));
        }

        [Test]
        public void NewtonianLaminarLimitsMatchPipeAndThinSlotSolutions()
        {
            // Annulus: hydraulic diameter Do - Di = 0.1 m, i.e. a slot of gap 0.05 m; dp/dL = 12 mu V / h^2.
            const double viscosity = 0.01;
            const double velocity = 0.01;
            const double diameter = 0.1;
            HydraulicLossResult pipe = PowerLawWallLoss.Evaluate(
                HydraulicConduit.CircularPipe, 1000.0, viscosity, 1.0, diameter, velocity);
            HydraulicLossResult annulus = PowerLawWallLoss.Evaluate(
                HydraulicConduit.ConcentricAnnulus, 1000.0, viscosity, 1.0, diameter, velocity);

            Assert.That(pipe.Regime, Is.EqualTo(HydraulicFlowRegime.Laminar));
            Assert.That(annulus.Regime, Is.EqualTo(HydraulicFlowRegime.Laminar));
            Assert.That(pipe.PressureGradient, Is.EqualTo(32.0 * viscosity * velocity / (diameter * diameter)).Within(1.0e-12));
            double halfGap = 0.5 * diameter;
            Assert.That(annulus.PressureGradient, Is.EqualTo(12.0 * viscosity * velocity / (halfGap * halfGap)).Within(1.0e-12));
            Assert.That(annulus.DarcyFrictionFactor * annulus.GeneralizedReynoldsNumber, Is.EqualTo(96.0).Within(1.0e-9));
        }

        [Test]
        public void PowerLawLaminarLimitsMatchAnalyticalPipeAndThinSlotSolutions()
        {
            const double consistency = 0.2;
            const double flowIndex = 0.7;
            const double diameter = 0.1;
            const double velocity = 0.001;
            HydraulicLossResult pipe = PowerLawWallLoss.Evaluate(
                HydraulicConduit.CircularPipe, 1000.0, consistency, flowIndex, diameter, velocity);
            HydraulicLossResult annulus = PowerLawWallLoss.Evaluate(
                HydraulicConduit.ConcentricAnnulus, 1000.0, consistency, flowIndex, diameter, velocity);

            double pipeShearRate = (3.0 * flowIndex + 1.0) / (4.0 * flowIndex) * 8.0 * velocity / diameter;
            double expectedPipe = 4.0 * consistency * System.Math.Pow(pipeShearRate, flowIndex) / diameter;
            Assert.That(pipe.Regime, Is.EqualTo(HydraulicFlowRegime.Laminar));
            Assert.That(annulus.Regime, Is.EqualTo(HydraulicFlowRegime.Laminar));
            Assert.That(pipe.PressureGradient, Is.EqualTo(expectedPipe).Within(expectedPipe * 1.0e-12));
            double expectedAnnulus = ThinSlotPowerLawGradient(consistency, flowIndex, diameter, velocity);
            Assert.That(annulus.PressureGradient, Is.EqualTo(expectedAnnulus).Within(expectedAnnulus * 1.0e-12));
        }

        // Exact laminar power-law flow between parallel plates of gap h = (Do - Di)/2 and mean velocity V:
        // wall shear rate (2n+1)/(3n) * 6V/h, wall stress K*rate^n, dp/dL = 2*tau_w/h.
        private static double ThinSlotPowerLawGradient(double consistency, double flowIndex, double diameter, double velocity)
        {
            double halfGap = 0.5 * diameter;
            double wallShearRate = (2.0 * flowIndex + 1.0) / (3.0 * flowIndex) * 6.0 * velocity / halfGap;
            return 2.0 * consistency * System.Math.Pow(wallShearRate, flowIndex) / halfGap;
        }

        // Exact laminar Newtonian flow in a concentric annulus (Lamb), dp/dL for mean velocity V.
        private static double ConcentricAnnulusNewtonianGradient(double viscosity, double outerDiameter, double innerDiameter, double velocity)
        {
            double ro = 0.5 * outerDiameter;
            double ri = 0.5 * innerDiameter;
            double areaTerm = ro * ro - ri * ri;
            return 8.0 * viscosity * velocity * areaTerm /
                (ro * ro * ro * ro - ri * ri * ri * ri - areaTerm * areaTerm / System.Math.Log(ro / ri));
        }

        // Slot approximation error against the exact annulus: 2.3 % at Di/Do = 0.3, 0.79 % at 0.5, 0.083 % at 0.8.
        [TestCase(0.3, 0.025)]
        [TestCase(0.5, 0.009)]
        [TestCase(0.8, 0.001)]
        public void NewtonianAnnularLossAgreesWithExactConcentricAnnulusWithinTheSlotApproximation(
            double diameterRatio, double tolerance)
        {
            const double viscosity = 0.05;
            const double velocity = 0.02;
            const double outerDiameter = 0.2;
            double innerDiameter = diameterRatio * outerDiameter;
            HydraulicLossResult annulus = PowerLawWallLoss.Evaluate(
                HydraulicConduit.ConcentricAnnulus, 1000.0, viscosity, 1.0, outerDiameter - innerDiameter, velocity);

            double exact = ConcentricAnnulusNewtonianGradient(viscosity, outerDiameter, innerDiameter, velocity);
            Assert.That(annulus.Regime, Is.EqualTo(HydraulicFlowRegime.Laminar));
            Assert.That(annulus.PressureGradient / exact - 1.0, Is.GreaterThan(0.0).And.LessThan(tolerance));
        }

        [TestCase(0.6)]
        [TestCase(0.85)]
        public void PowerLawAnnularLossMatchesThinSlotFormulaThroughTheLaminarRange(double flowIndex)
        {
            const double consistency = 0.3;
            const double diameter = 0.09;
            foreach (double velocity in new[] { 0.005, 0.05 })
            {
                HydraulicLossResult annulus = PowerLawWallLoss.Evaluate(
                    HydraulicConduit.ConcentricAnnulus, 1200.0, consistency, flowIndex, diameter, velocity);
                double expected = ThinSlotPowerLawGradient(consistency, flowIndex, diameter, velocity);
                Assert.That(annulus.Regime, Is.EqualTo(HydraulicFlowRegime.Laminar));
                Assert.That(annulus.PressureGradient, Is.EqualTo(expected).Within(expected * 1.0e-12));
            }
        }

        [TestCase(HydraulicConduit.CircularPipe, 1.0)]
        [TestCase(HydraulicConduit.CircularPipe, 0.6)]
        [TestCase(HydraulicConduit.ConcentricAnnulus, 1.0)]
        [TestCase(HydraulicConduit.ConcentricAnnulus, 0.6)]
        public void FrictionIsContinuousAcrossTheLaminarAndTurbulentLimits(HydraulicConduit conduit, double flowIndex)
        {
            const double density = 1200.0;
            const double consistency = 0.02;
            const double diameter = 0.09;
            double laminarLimit = 3250.0 - 1150.0 * flowIndex;
            double turbulentLimit = 4150.0 - 1150.0 * flowIndex;
            // The generalized Reynolds number is proportional to V^(2-n); invert it from a reference evaluation.
            HydraulicLossResult reference = PowerLawWallLoss.Evaluate(conduit, density, consistency, flowIndex, diameter, 1.0);
            double VelocityFor(double reynolds) =>
                System.Math.Pow(reynolds / reference.GeneralizedReynoldsNumber, 1.0 / (2.0 - flowIndex));

            foreach (double limit in new[] { laminarLimit, turbulentLimit })
            {
                HydraulicLossResult below = PowerLawWallLoss.Evaluate(
                    conduit, density, consistency, flowIndex, diameter, VelocityFor(limit * (1.0 - 1.0e-9)));
                HydraulicLossResult above = PowerLawWallLoss.Evaluate(
                    conduit, density, consistency, flowIndex, diameter, VelocityFor(limit * (1.0 + 1.0e-9)));
                Assert.That(above.DarcyFrictionFactor, Is.EqualTo(below.DarcyFrictionFactor).Within(1.0e-6 * below.DarcyFrictionFactor));
            }
            HydraulicLossResult atLaminarLimit = PowerLawWallLoss.Evaluate(
                conduit, density, consistency, flowIndex, diameter, VelocityFor(laminarLimit * (1.0 - 1.0e-9)));
            Assert.That(atLaminarLimit.Regime, Is.EqualTo(HydraulicFlowRegime.Laminar));
            Assert.That(atLaminarLimit.DarcyFrictionFactor * laminarLimit,
                Is.EqualTo(conduit == HydraulicConduit.CircularPipe ? 64.0 : 96.0).Within(1.0e-6));
        }

        [Test]
        public void ZeroYieldHerschelBulkleyMatchesPowerLawExactly()
        {
            HydraulicLossResult powerLaw = PowerLawWallLoss.Evaluate(
                HydraulicConduit.CircularPipe, 1100.0, 0.2, 0.7, 0.1, 0.05);
            HydraulicLossResult herschelBulkley = HerschelBulkleyWallLoss.Evaluate(
                HydraulicConduit.CircularPipe, 1100.0, 0.0, 0.2, 0.7, 0.1, 0.05);

            Assert.That(herschelBulkley, Is.EqualTo(powerLaw));
        }

        // Laminar annulus, slot of gap D/2 with D = Do - Di = 0.05 m, V = 0.05 m/s, n = 0.7, K = 0.1, tau_y = 2 Pa.
        // Characteristic wall shear rate gamma = (2n+1)/(3n) * 12 V/D = 13.714 1/s, apparent consistency
        // K_app = K + tau_y/gamma^n, so the wall stress is tau_y + K gamma^n and dp/dL = 4 (tau_y + K gamma^n)/D
        // = 4 (2 + 0.1 * 6.2527)/0.05 = 210.016 Pa/m. A shear scale of 6 in the apparent consistency gives 309.94.
        [Test]
        public void HerschelBulkleyAnnulusMatchesHandValue()
        {
            HydraulicLossResult annulus = HerschelBulkleyWallLoss.Evaluate(
                HydraulicConduit.ConcentricAnnulus, 1200.0, 2.0, 0.1, 0.7, 0.05, 0.05);

            double shearRate = (2.0 * 0.7 + 1.0) / (3.0 * 0.7) * 12.0 * 0.05 / 0.05;
            double expected = 4.0 * (2.0 + 0.1 * System.Math.Pow(shearRate, 0.7)) / 0.05;
            Assert.That(annulus.Regime, Is.EqualTo(HydraulicFlowRegime.Laminar));
            Assert.That(expected, Is.EqualTo(210.016).Within(1.0e-3));
            Assert.That(annulus.PressureGradient, Is.EqualTo(expected).Within(1.0e-9 * expected));
        }

        [Test]
        public void HerschelBulkleyYieldStressRaisesLaminarPipeAndAnnularLoss()
        {
            HydraulicLossResult pipePowerLaw = PowerLawWallLoss.Evaluate(
                HydraulicConduit.CircularPipe, 1100.0, 0.2, 0.7, 0.1, 0.001);
            HydraulicLossResult pipeYield = HerschelBulkleyWallLoss.Evaluate(
                HydraulicConduit.CircularPipe, 1100.0, 5.0, 0.2, 0.7, 0.1, 0.001);
            HydraulicLossResult annularPowerLaw = PowerLawWallLoss.Evaluate(
                HydraulicConduit.ConcentricAnnulus, 1100.0, 0.2, 0.7, 0.1, -0.001);
            HydraulicLossResult annularYield = HerschelBulkleyWallLoss.Evaluate(
                HydraulicConduit.ConcentricAnnulus, 1100.0, 5.0, 0.2, 0.7, 0.1, -0.001);

            Assert.That(pipeYield.Regime, Is.EqualTo(HydraulicFlowRegime.Laminar));
            Assert.That(pipeYield.PressureGradient, Is.GreaterThan(pipePowerLaw.PressureGradient));
            Assert.That(annularYield.Regime, Is.EqualTo(HydraulicFlowRegime.Laminar));
            Assert.That(annularYield.PressureGradient, Is.LessThan(annularPowerLaw.PressureGradient));
            Assert.That(double.IsFinite(pipeYield.PressureGradient), Is.True);
            Assert.That(double.IsFinite(annularYield.PressureGradient), Is.True);
        }

        [Test]
        public void WallMotionChangesAnnularPowerLawLoss()
        {
            HydraulicLossResult stationary = PowerLawWallLoss.Evaluate(
                HydraulicConduit.ConcentricAnnulus, 1100.0, 0.2, 0.7, 0.1, 0.2);
            HydraulicLossResult movingAndRotating = PowerLawWallLoss.Evaluate(
                HydraulicConduit.ConcentricAnnulus, 1100.0, 0.2, 0.7, 0.1, 0.2, 0.05, 0.5);

            Assert.That(movingAndRotating.PressureGradient, Is.Not.EqualTo(stationary.PressureGradient).Within(1.0e-12));
            Assert.That(movingAndRotating.RelativeTangentialVelocity, Is.EqualTo(0.25));
        }

        [Test]
        public void ThesisAnnularLossCombinesClingingEccentricityAndRotation()
        {
            HydraulicLossResult concentric = ThesisAnnularPressureLoss.Evaluate(
                1560.0, 0.1056, 0.7616, 0.01, 0.216, 0.127,
                -0.20, 0.0, 0.0, 0.0);
            HydraulicLossResult eccentric = ThesisAnnularPressureLoss.Evaluate(
                1560.0, 0.1056, 0.7616, 0.01, 0.216, 0.127,
                -0.20, 0.0, 0.0, 0.5);
            HydraulicLossResult rotating = ThesisAnnularPressureLoss.Evaluate(
                1560.0, 0.1056, 0.7616, 0.01, 0.216, 0.127,
                -0.20, 0.0, 12.0, 0.5);
            HydraulicLossResult moving = ThesisAnnularPressureLoss.Evaluate(
                1560.0, 0.1056, 0.7616, 0.01, 0.216, 0.127,
                -0.20, 0.05, 0.0, 0.5);

            Assert.That(eccentric.EccentricityMultiplier, Is.LessThan(1.0));
            Assert.That(System.Math.Abs(eccentric.PressureGradient),
                Is.LessThan(System.Math.Abs(concentric.PressureGradient)));
            Assert.That(rotating.RotationMultiplier, Is.GreaterThan(1.0));
            Assert.That(System.Math.Abs(rotating.PressureGradient),
                Is.GreaterThan(System.Math.Abs(eccentric.PressureGradient)));
            Assert.That(moving.ClingingFactor, Is.InRange(-0.5, 0.0));
            Assert.That(System.Math.Abs(moving.PressureGradient),
                Is.GreaterThan(System.Math.Abs(eccentric.PressureGradient)));
        }

        [Test]
        public void ToolJointDiameterCapsPipeBodyEccentricity()
        {
            double eccentricity = ThesisAnnularPressureLoss.MaximumBodyEccentricity(
                0.216, 0.127, 0.168275);

            Assert.That(eccentricity,
                Is.EqualTo((0.216 - 0.168275) / (0.216 - 0.127)).Within(1.0e-12));
            Assert.That(eccentricity, Is.LessThan(1.0));
        }

        [Test]
        public void ToolJointLossIsHomogenizedAndRespondsToRotation()
        {
            ToolJointSpecification toolJoint = new(0.168275, 0.0889, 0.635, 10.0, 1.0);

            ToolJointHydraulicLossResult stationary = ToolJointAnnularLoss.Evaluate(
                1560.0, 0.1056, 0.7616, 0.01, 0.216, 0.127, toolJoint,
                0.025, 0.0, 0.0);
            ToolJointHydraulicLossResult rotating = ToolJointAnnularLoss.Evaluate(
                1560.0, 0.1056, 0.7616, 0.01, 0.216, 0.127, toolJoint,
                0.025, 0.0, 12.0);
            ToolJointHydraulicLossResult reverse = ToolJointAnnularLoss.Evaluate(
                1560.0, 0.1056, 0.7616, 0.01, 0.216, 0.127, toolJoint,
                -0.025, 0.0, 0.0);

            Assert.That(stationary.PressureDropPerJoint, Is.GreaterThan(0.0));
            Assert.That(stationary.PressureGradient,
                Is.EqualTo(stationary.PressureDropPerJoint / toolJoint.AverageJointLength).Within(1.0e-12));
            Assert.That(rotating.TaylorNumber, Is.GreaterThan(0.0));
            Assert.That(rotating.PressureGradient, Is.Not.EqualTo(stationary.PressureGradient));
            Assert.That(reverse.PressureGradient, Is.EqualTo(-stationary.PressureGradient).Within(1.0e-12));
        }

        [Test]
        public void ToolJointEnvelopeIsReportedWithoutProducingNonfiniteLoss()
        {
            ToolJointSpecification toolJoint = new(0.168275, 0.0889, 0.635, 10.0, 1.0);

            ToolJointHydraulicLossResult result = ToolJointAnnularLoss.Evaluate(
                1000.0, 0.2, 0.7, 0.01, 0.216, 0.127, toolJoint,
                1.0e-8, 0.0, 1.0e-6);

            Assert.That(result.EnvelopeLimited, Is.True);
            Assert.That(double.IsFinite(result.PressureGradient), Is.True);
        }

        [Test]
        public void TurbulentPowerLawFactorSatisfiesImplicitCorrelation()
        {
            const double flowIndex = 0.7;
            HydraulicLossResult result = PowerLawWallLoss.Evaluate(
                HydraulicConduit.CircularPipe, 1100.0, 0.02, flowIndex, 0.1, 2.0);

            double fanning = result.DarcyFrictionFactor / 4.0;
            double inverseRoot = 1.0 / System.Math.Sqrt(fanning);
            double expected = 4.0 / System.Math.Pow(flowIndex, 0.75) *
                System.Math.Log10(result.GeneralizedReynoldsNumber *
                    System.Math.Pow(fanning, 1.0 - 0.5 * flowIndex)) -
                0.395 / System.Math.Pow(flowIndex, 1.2);

            Assert.That(result.Regime, Is.EqualTo(HydraulicFlowRegime.Turbulent));
            Assert.That(inverseRoot, Is.EqualTo(expected).Within(1.0e-9));
        }

        [Test]
        public void EquivalentAnnulusPreservesOpenAreaAndDetectsPackOff()
        {
            double geometricArea = 0.02;
            EquivalentAnnulusResult result = EquivalentAnnulus.Calculate(geometricArea, 0.12, 0.005, 0.05);
            EquivalentAnnulusResult packed = EquivalentAnnulus.Calculate(geometricArea, 0.12, 0.0195, 0.05);

            Assert.That(result.IsSuccess, Is.True);
            double reconstructed = System.Math.PI *
                (result.EquivalentOuterDiameter * result.EquivalentOuterDiameter - 0.12 * 0.12) / 4.0;
            Assert.That(reconstructed, Is.EqualTo(0.015).Within(1.0e-12));
            Assert.That(packed.IsSuccess, Is.False);
            Assert.That(packed.Validation.Issues.Any(issue => issue.Code == "HYDRAULIC_PACK_OFF"), Is.True);
        }

        [Test]
        public void HydraulicGeometryStopsAtInitialBitDepth()
        {
            SimulationSpecification specification = CreateSpecification();
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;

            HydraulicGeometryBuildResult result = HydraulicGeometryBuilder.Build(specification, grid);

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Geometry!.ActiveLength, Is.EqualTo(specification.Initialization.BitDepth).Within(1.0e-12));
            Assert.That(result.Geometry.Cells[^1].EndMeasuredDepth, Is.EqualTo(specification.Initialization.BitDepth));
            Assert.That(result.Geometry.Cells.All(cell => cell.InternalArea > 0.0 && cell.GeometricAnnularArea > 0.0), Is.True);
        }

        [Test]
        public void CurrentDepthGeometryMovesPipeInterfacesAndUsesBitDiameterBelowOriginalHole()
        {
            SimulationSpecification specification = CreateGrowthSpecification();
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;

            HydraulicGeometryBuildResult atOneHundred = HydraulicGeometryBuilder.Build(specification, grid, 100.0);
            HydraulicGeometryBuildResult belowOriginalHole = HydraulicGeometryBuilder.Build(specification, grid, 100.001);

            Assert.That(atOneHundred.IsSuccess, Is.True, JoinIssues(atOneHundred.Validation));
            Assert.That(atOneHundred.Geometry!.Cells.Any(cell =>
                System.Math.Abs(cell.EndMeasuredDepth - 45.0) < 1.0e-12), Is.True,
                "The material interface at 50 m must translate to MD 45 m when 5 m remains above table.");
            Assert.That(belowOriginalHole.IsSuccess, Is.True, JoinIssues(belowOriginalHole.Validation));
            Assert.That(belowOriginalHole.Geometry!.ActiveLength, Is.EqualTo(100.001).Within(1.0e-12));
            Assert.That(belowOriginalHole.Geometry.Cells[^1].WellboreInsideDiameter,
                Is.EqualTo(specification.BitRock!.BitDiameter));
        }

        [Test]
        public void BitCrossingMergesShortTerminalCellAndPreservesBoreholeVolume()
        {
            const double boundary = 80.0;
            const double bitDepth = 80.001;
            const double upperDiameter = 0.240;
            const double lowerDiameter = 0.216;
            SimulationSpecification specification = CreateGrowthSpecification(new[]
            {
                new WellboreSection(0.0, boundary, upperDiameter),
                new WellboreSection(boundary, 100.0, lowerDiameter)
            });
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;

            HydraulicGeometryBuildResult before = HydraulicGeometryBuilder.Build(specification, grid, boundary - 0.001);
            HydraulicGeometryBuildResult after = HydraulicGeometryBuilder.Build(specification, grid, bitDepth);
            HydraulicGeometryBuildResult clear = HydraulicGeometryBuilder.Build(specification, grid, boundary + 2.001);
            Assert.That(before.IsSuccess, Is.True, JoinIssues(before.Validation));
            Assert.That(after.IsSuccess, Is.True, JoinIssues(after.Validation));
            Assert.That(clear.IsSuccess, Is.True, JoinIssues(clear.Validation));
            HydraulicCellGeometry terminal = after.Geometry!.Cells[^1];
            Assert.That(terminal.EndMeasuredDepth, Is.EqualTo(bitDepth));
            Assert.That(terminal.StartMeasuredDepth, Is.EqualTo(before.Geometry!.Cells[^1].StartMeasuredDepth));
            Assert.That(terminal.Length, Is.GreaterThanOrEqualTo(specification.Grid.MinimumCellLength));
            Assert.That(clear.Geometry!.Cells[^1].StartMeasuredDepth, Is.EqualTo(boundary));
            double expectedDiameterSquaredLength =
                upperDiameter * upperDiameter * (boundary - terminal.StartMeasuredDepth) +
                lowerDiameter * lowerDiameter * (bitDepth - boundary);
            Assert.That(terminal.WellboreInsideDiameter * terminal.WellboreInsideDiameter * terminal.Length,
                Is.EqualTo(expectedDiameterSquaredLength).Within(1.0e-12));
        }

        [Test]
        public void DomainGrowthPreservesPvtStateAndAccountsMovingBoundaryMassWithoutAdvancingTime()
        {
            SimulationSpecification specification = CreateGrowthSpecification(
                liquidLevels: new LiquidLevelTrackingOptions(InitialInternalLiquidLevelDepth: -5.0));
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry initialGeometry = HydraulicGeometryBuilder.Build(specification, grid, 100.0).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, initialGeometry, new HydraulicSteadyInputs(0.0001, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, initialGeometry, steady);
            HydraulicTransientSnapshot before = system.GetSnapshot();
            HydraulicGeometry grownGeometry = HydraulicGeometryBuilder.Build(specification, grid, 100.001).Geometry!;

            HydraulicDomainRemapResult result = system.RemapDomain(grownGeometry);

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.Time, Is.EqualTo(before.Time));
            Assert.That(result.Snapshot.TotalFluidMass - before.TotalFluidMass,
                Is.EqualTo(result.Snapshot.CumulativeBoundaryMass - before.CumulativeBoundaryMass).Within(1.0e-9));
            Assert.That(result.Snapshot.MassResidual, Is.EqualTo(before.MassResidual).Within(1.0e-9));
            Assert.That(result.Snapshot.ActiveLength, Is.GreaterThan(100.0));
            Assert.That(result.Snapshot.InletPressure, Is.EqualTo(before.InletPressure));
            Assert.That(result.Snapshot.InternalPressureAboveBit, Is.EqualTo(before.InternalPressureAboveBit));
            Assert.That(result.Snapshot.AnnularPressureAboveBit, Is.EqualTo(before.AnnularPressureAboveBit));
            Assert.That(result.Snapshot.InternalCellPressure.All(double.IsFinite), Is.True);
            Assert.That(result.Snapshot.AnnularCellPressure.All(double.IsFinite), Is.True);
            double inletDepth = -System.Math.Max(0.0,
                specification.Initialization.ActiveStringLength - grownGeometry.ActiveLength);
            Assert.That(result.Snapshot.InternalLiquidLevelDepth,
                Is.LessThanOrEqualTo(inletDepth + specification.Grid.LengthTolerance));

            const double commandedFlow = 0.0001;
            HydraulicTransientStepResult advanced = system.Advance(
                0.1, new HydraulicTransientInputs(commandedFlow, 101325.0));
            Assert.That(advanced.IsSuccess, Is.True, JoinIssues(advanced.Validation));
            Assert.That(advanced.Snapshot.InternalFaceFlow[0],
                Is.EqualTo(commandedFlow).Within(1.0e-12));
            Assert.That(advanced.Snapshot.InletPressure, Is.GreaterThan(101325.0));
        }

        [Test]
        public void PressurizingFullStringAboveRotaryTableDoesNotCreateFalseEmptyColumn()
        {
            const double atmosphericPressure = 101325.0;
            const double pipeAboveRotaryTable = 40.0;
            const double initialFlow = 0.003;
            const double targetFlow = 0.005;
            SimulationSpecification source = CreateGrowthSpecification(
                liquidLevels: new LiquidLevelTrackingOptions(
                    InitialInternalLiquidLevelDepth: -pipeAboveRotaryTable,
                    InitialAnnularLiquidLevelDepth: 0.0,
                    AnnulusAutoFill: true,
                    FreeSurfacePressure: atmosphericPressure));
            HydraulicOptions hydraulics = source.Hydraulics;
            DrillStringSection[] stringSections = source.DrillStringSections
                .Select((section, index) => index == source.DrillStringSections.Count - 1
                    ? section with { EndLength = 135.0 }
                    : section)
                .ToArray();
            SimulationSpecification specification = new(
                new InitializationGeometry(pipeAboveRotaryTable, 95.0, 100.0),
                new GridOptions(
                    source.Grid.NominalCellLength,
                    source.Grid.MinimumCellLength,
                    50.0,
                    source.Grid.LengthTolerance),
                stringSections,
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
            GridBuildResult gridResult = PreparedGridBuilder.Build(specification);
            Assert.That(gridResult.IsSuccess, Is.True, JoinIssues(gridResult.Validation));
            PreparedGrid grid = gridResult.Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            HydraulicSteadyResult steadyResult = HydraulicSteadyStateSolver.Solve(
                specification, geometry,
                new HydraulicSteadyInputs(initialFlow, atmosphericPressure));
            Assert.That(steadyResult.IsSuccess, Is.True, JoinIssues(steadyResult.Validation));
            HydraulicSteadySnapshot steady = steadyResult.Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);

            HydraulicTransientStepResult result = null!;
            const double timeStep = 0.05;
            for (double time = 0.0; time < 30.0 - 1.0e-12; time += timeStep)
            {
                double flow = initialFlow + (targetFlow - initialFlow) *
                    System.Math.Min(1.0, (time + timeStep) / 20.0);
                result = system.Advance(timeStep, new HydraulicTransientInputs(
                    flow, atmosphericPressure, AnnulusAutoFill: true,
                    PassiveInletSupplyPressure: atmosphericPressure));
                Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
                Assert.That(result.Snapshot.InternalLiquidLevelDepth,
                    Is.EqualTo(-pipeAboveRotaryTable).Within(specification.Grid.LengthTolerance));
            }

            Assert.That(result.Snapshot.InletPressure, Is.GreaterThan(atmosphericPressure));
            Assert.That(result.Snapshot.AppliedInletFlowRate,
                Is.EqualTo(targetFlow).Within(1.0e-12));
        }

        [Test]
        public void HydraulicallyIdenticalMovingSectionBoundaryDoesNotCreateSurfaceCutCell()
        {
            SimulationSpecification baseline = CreateSpecification();
            DrillStringSection properties = baseline.DrillStringSections[0];
            SimulationSpecification specification = new(
                baseline.Initialization,
                baseline.Grid,
                new[]
                {
                    properties with { StartLength = 0.0, EndLength = 10.001 },
                    properties with { StartLength = 10.001, EndLength = 105.0 }
                },
                baseline.WellboreSections,
                baseline.Trajectory,
                baseline.Temperatures,
                baseline.Pvt,
                baseline.Rheology,
                baseline.OperatingRange,
                baseline.Mechanics,
                baseline.Hydraulics,
                baseline.BitRock,
                baseline.Cuttings,
                baseline.DetournayBitRock,
                baseline.FloatValve,
                baseline.HeatTransfer);
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;

            HydraulicGeometryBuildResult result = HydraulicGeometryBuilder.Build(specification, grid, 95.0);

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Geometry!.Cells[0].Length,
                Is.GreaterThanOrEqualTo(specification.Grid.MinimumCellLength));
            Assert.That(result.Geometry.Cells.Any(cell =>
                System.Math.Abs(cell.EndMeasuredDepth - 0.001) <= 1.0e-9), Is.False);
        }

        [Test]
        public void MovingHydraulicInterfaceNearPreparedBoundaryDoesNotCreateShortCutCell()
        {
            SimulationSpecification baseline = CreateSpecification();
            DrillStringSection upper = baseline.DrillStringSections[0];
            DrillStringSection lower = upper with
            {
                StartLength = 46.001,
                EndLength = 105.0,
                OutsideDiameter = 0.140,
                InsideDiameter = 0.095
            };
            GridOptions gridOptions = new(20.0, 1.0, 40.0);
            SimulationSpecification specification = new(
                baseline.Initialization,
                gridOptions,
                new[]
                {
                    upper with { StartLength = 0.0, EndLength = 46.001 },
                    lower
                },
                baseline.WellboreSections,
                baseline.Trajectory,
                baseline.Temperatures,
                baseline.Pvt,
                baseline.Rheology,
                baseline.OperatingRange,
                baseline.Mechanics,
                baseline.Hydraulics,
                baseline.BitRock,
                baseline.Cuttings,
                baseline.DetournayBitRock,
                baseline.FloatValve,
                baseline.HeatTransfer);
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;

            HydraulicGeometryBuildResult built = HydraulicGeometryBuilder.Build(specification, grid, 95.0);

            Assert.That(built.IsSuccess, Is.True, JoinIssues(built.Validation));
            HydraulicGeometry geometry = built.Geometry!;
            Assert.That(geometry.ActiveLength, Is.EqualTo(95.0).Within(1.0e-12));
            Assert.That(geometry.Cells.Min(cell => cell.Length),
                Is.GreaterThanOrEqualTo(
                    0.20 * specification.Grid.NominalCellLength - specification.Grid.LengthTolerance));
            Assert.That(geometry.Cells.Any(cell =>
                System.Math.Abs(cell.EndMeasuredDepth - 36.001) <= 1.0e-9), Is.False);
            Assert.That(geometry.Cells.Any(cell =>
                System.Math.Abs(cell.EndMeasuredDepth - 36.0) <= 1.0e-9), Is.True);

            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.001, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);
            HydraulicTransientStepResult advanced = system.Advance(
                1.0, new HydraulicTransientInputs(0.001, 101325.0));

            Assert.That(advanced.IsSuccess, Is.True, JoinIssues(advanced.Validation));
            Assert.That(advanced.Substeps, Is.InRange(1, specification.Hydraulics.MaximumTransientSubsteps));
        }

        [Test]
        public void DomainShrinkRemovesMovingBoundaryMassWithoutCreatingAConservationResidual()
        {
            SimulationSpecification specification = CreateGrowthSpecification();
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry initialGeometry = HydraulicGeometryBuilder.Build(specification, grid, 100.0).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, initialGeometry, new HydraulicSteadyInputs(0.0001, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, initialGeometry, steady);
            HydraulicTransientSnapshot before = system.GetSnapshot();
            HydraulicGeometry shortenedGeometry = HydraulicGeometryBuilder.Build(specification, grid, 99.98).Geometry!;

            HydraulicDomainRemapResult result = system.RemapDomain(shortenedGeometry);

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.Time, Is.EqualTo(before.Time));
            Assert.That(result.Snapshot.TotalFluidMass, Is.LessThan(before.TotalFluidMass));
            Assert.That(result.Snapshot.TotalFluidMass - before.TotalFluidMass,
                Is.EqualTo(result.Snapshot.CumulativeBoundaryMass - before.CumulativeBoundaryMass).Within(1.0e-9));
            Assert.That(result.Snapshot.MassResidual, Is.EqualTo(before.MassResidual).Within(1.0e-9));
            Assert.That(result.Snapshot.InletPressure, Is.EqualTo(before.InletPressure));
            Assert.That(result.Snapshot.InternalPressureAboveBit, Is.EqualTo(before.InternalPressureAboveBit));
            Assert.That(result.Snapshot.AnnularPressureAboveBit, Is.EqualTo(before.AnnularPressureAboveBit));
        }

        [Test]
        public void WashoutGeometryExpansionPreservesExistingFluidMassAndBoundaryAccounting()
        {
            SimulationSpecification specification = CreateGrowthSpecification();
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry initialGeometry = HydraulicGeometryBuilder.Build(specification, grid, 100.0).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, initialGeometry, new HydraulicSteadyInputs(0.0001, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, initialGeometry, steady);
            HydraulicTransientSnapshot before = system.GetSnapshot();
            HydraulicGeometry expanded = new(initialGeometry.Cells.Select(cell =>
            {
                double diameter = cell.WellboreInsideDiameter + 1.0e-6;
                return cell with
                {
                    WellboreInsideDiameter = diameter,
                    GeometricAnnularArea = System.Math.PI / 4.0 *
                        (diameter * diameter - cell.DrillStringOutsideDiameter * cell.DrillStringOutsideDiameter),
                    AnnularHydraulicDiameter = diameter - cell.DrillStringOutsideDiameter
                };
            }));

            HydraulicDomainRemapResult result = system.RemapDomain(
                expanded,
                preserveExistingFluidMass: true);

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.TotalFluidMass,
                Is.EqualTo(before.TotalFluidMass).Within(1.0e-9));
            Assert.That(result.Snapshot.CumulativeBoundaryMass,
                Is.EqualTo(before.CumulativeBoundaryMass).Within(1.0e-12));
            Assert.That(result.Snapshot.OpenAnnularArea.Sum(),
                Is.GreaterThan(before.OpenAnnularArea.Sum()));
        }

        [Test]
        public void DomainGrowthWithDepositedBedIsRejectedWithoutChangingState()
        {
            SimulationSpecification specification = CreateGrowthSpecification();
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry initialGeometry = HydraulicGeometryBuilder.Build(specification, grid, 100.0).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, initialGeometry, new HydraulicSteadyInputs(0.0, 101325.0)).Snapshot!;
            double[] bed = new double[initialGeometry.Cells.Count];
            bed[^1] = 0.01 * initialGeometry.Cells[^1].GeometricAnnularArea;
            HydraulicTransientSystem system = new(specification, initialGeometry, steady, bed);
            HydraulicTransientSnapshot before = system.GetSnapshot();
            HydraulicGeometry grownGeometry = HydraulicGeometryBuilder.Build(specification, grid, 100.001).Geometry!;

            HydraulicDomainRemapResult result = system.RemapDomain(grownGeometry);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Validation.Issues.Any(issue =>
                issue.Code == "HYDRAULIC_DOMAIN_BED_REMAP_REQUIRED"), Is.True);
            Assert.That(result.Snapshot.CellMeasuredDepth, Is.EqualTo(before.CellMeasuredDepth));
            Assert.That(result.Snapshot.TotalFluidMass, Is.EqualTo(before.TotalFluidMass));
        }

        [Test]
        public void CurrentDepthCannotExceedActiveStringLength()
        {
            SimulationSpecification specification = CreateGrowthSpecification();
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;

            HydraulicGeometryBuildResult result = HydraulicGeometryBuilder.Build(specification, grid, 105.001);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Validation.Issues.Any(issue => issue.Code == "HYDRAULIC_BIT_DEPTH_RANGE"), Is.True);
        }

        [Test]
        public void ZeroFlowHydrostaticBranchesReturnToOutletPressure()
        {
            SimulationSpecification specification = CreateSpecification();
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;

            HydraulicSteadyResult result = HydraulicSteadyStateSolver.Solve(
                specification,
                geometry,
                new HydraulicSteadyInputs(0.0, 101325.0));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot!.AnnularPressureAboveBit, Is.GreaterThan(101325.0));
            Assert.That(result.Snapshot.BitPressureDrop, Is.Zero);
            Assert.That(result.Snapshot.InletPressure, Is.EqualTo(101325.0).Within(2.0));
            Assert.That(result.Snapshot.InternalFlowRegime, Is.All.EqualTo(HydraulicFlowRegime.Static));
            Assert.That(result.Snapshot.AnnularFlowRegime, Is.All.EqualTo(HydraulicFlowRegime.Static));
        }

        [Test]
        public void PrescribedFlowRaisesAnnularBitAndSurfaceInletPressures()
        {
            SimulationSpecification specification = CreateSpecification();
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            HydraulicSteadyResult staticResult = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0, 101325.0));

            HydraulicSteadyResult circulating = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0001, 101325.0));

            Assert.That(circulating.IsSuccess, Is.True, JoinIssues(circulating.Validation));
            Assert.That(circulating.Snapshot!.AnnularPressureAboveBit,
                Is.GreaterThan(staticResult.Snapshot!.AnnularPressureAboveBit));
            Assert.That(circulating.Snapshot.InletPressure, Is.GreaterThan(staticResult.Snapshot.InletPressure));
            Assert.That(circulating.Snapshot.BitPressureDrop, Is.GreaterThan(0.0));
            Assert.That(circulating.Snapshot.InternalFrictionGradient.All(value => value > 0.0), Is.True);
            Assert.That(circulating.Snapshot.AnnularFrictionGradient.All(value => value < 0.0), Is.True);
        }

        [Test]
        public void SteadyStandpipePressureMatchesPipeAnnulusAndBitClosedForms()
        {
            // Newtonian 0.05 Pa.s mud in a 95 m vertical string (127/100 mm) inside a 216 mm hole, laminar throughout.
            const double flow = 0.0005;
            const double viscosity = 0.05;
            const double length = 95.0;
            SimulationSpecification specification = CreateSpecification();
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            HydraulicSteadySnapshot staticSnapshot = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0, 101325.0)).Snapshot!;
            HydraulicSteadySnapshot circulating = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(flow, 101325.0)).Snapshot!;

            double pipeVelocity = flow / (System.Math.PI * 0.1 * 0.1 / 4.0);
            double annularVelocity = flow / (System.Math.PI * (0.216 * 0.216 - 0.127 * 0.127) / 4.0);
            double pipeLoss = 32.0 * viscosity * pipeVelocity / (0.1 * 0.1) * length;
            double annularLoss = ConcentricAnnulusNewtonianGradient(viscosity, 0.216, 0.127, annularVelocity) * length;
            double bitLoss = 1.0e8 * 1000.0 * flow * flow;

            Assert.That(circulating.AnnularFlowRegime, Is.All.EqualTo(HydraulicFlowRegime.Laminar));
            Assert.That(circulating.AnnularPressureAboveBit - staticSnapshot.AnnularPressureAboveBit,
                Is.EqualTo(annularLoss).Within(0.02 * annularLoss));
            Assert.That(circulating.InletPressure - staticSnapshot.InletPressure,
                Is.EqualTo(pipeLoss + annularLoss + bitLoss).Within(0.01 * (pipeLoss + annularLoss + bitLoss)));
        }

        [Test]
        public void BitRestrictionSupportsSignedReverseFlowWithoutAFloatValve()
        {
            Assert.That(BitRestriction.PressureDrop(1.0e8, 1000.0, -0.001), Is.LessThan(0.0));
        }

        [Test]
        public void TransientAdvanceConservesWholeSystemMassAndSubcycles()
        {
            SimulationSpecification specification = CreateSpecification();
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0001, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);

            HydraulicTransientStepResult result = system.Advance(
                0.1,
                new HydraulicTransientInputs(0.0001, 101325.0));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Substeps, Is.GreaterThan(1));
            Assert.That(result.Snapshot.Time, Is.EqualTo(0.1).Within(1.0e-12));
            Assert.That(result.Snapshot.MassResidual, Is.Zero.Within(1.0e-8));
            Assert.That(result.Snapshot.InternalCellPressure.All(value => value > 0.0 && double.IsFinite(value)), Is.True);
            Assert.That(result.Snapshot.AnnularCellPressure.All(value => value > 0.0 && double.IsFinite(value)), Is.True);
        }

        [Test]
        public void SteadyHydraulicModeRecomputesTheCompletePressureProfileInOneStep()
        {
            SimulationSpecification specification = CreateSpecification(includeSteadyHydraulics: true);
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            HydraulicSteadySnapshot initial = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, initial);
            HydraulicSteadySnapshot expected = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0001, 101325.0)).Snapshot!;

            HydraulicTransientStepResult result = system.Advance(
                0.1, new HydraulicTransientInputs(0.0001, 101325.0));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Substeps, Is.EqualTo(1));
            Assert.That(result.Snapshot.InletPressure, Is.EqualTo(expected.InletPressure).Within(1.0e-8));
            Assert.That(result.Snapshot.InternalPressureAboveBit,
                Is.EqualTo(expected.InternalPressureAboveBit).Within(1.0e-8));
            Assert.That(result.Snapshot.AnnularPressureAboveBit,
                Is.EqualTo(expected.AnnularPressureAboveBit).Within(1.0e-8));
            Assert.That(result.Snapshot.InternalFaceFlow, Is.All.EqualTo(0.0001).Within(1.0e-15));
            Assert.That(result.Snapshot.AnnularFaceFlow, Is.All.EqualTo(-0.0001).Within(1.0e-15));
            Assert.That(result.Snapshot.MassResidual, Is.Zero.Within(1.0e-9));
        }

        [Test]
        public void DisabledHydraulicsAdvancesOnlyTheClockAndIgnoresBoundaryCommands()
        {
            SimulationSpecification specification = CreateSpecification(includeDisabledHydraulics: true);
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            HydraulicSteadySnapshot initial = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, initial);
            HydraulicTransientSnapshot before = system.GetSnapshot();

            HydraulicTransientStepResult result = system.Advance(
                0.1,
                new HydraulicTransientInputs(
                    0.01,
                    2.0e5,
                    Enumerable.Repeat(0.05, geometry.Cells.Count).ToArray(),
                    Enumerable.Repeat(2.0, geometry.Cells.Count).ToArray()));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Substeps, Is.Zero);
            Assert.That(result.Snapshot.Time, Is.EqualTo(0.1).Within(1.0e-12));
            Assert.That(result.Snapshot.InternalCellPressure, Is.EqualTo(before.InternalCellPressure));
            Assert.That(result.Snapshot.AnnularCellPressure, Is.EqualTo(before.AnnularCellPressure));
            Assert.That(result.Snapshot.InternalFaceFlow, Is.EqualTo(before.InternalFaceFlow));
            Assert.That(result.Snapshot.AnnularFaceFlow, Is.EqualTo(before.AnnularFaceFlow));
            Assert.That(result.Snapshot.TotalFluidMass, Is.EqualTo(before.TotalFluidMass));
        }

        [Test]
        public void FixedTemperatureModeKeepsInputProfilesConstant()
        {
            SimulationSpecification specification = CreateSpecification();
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0001, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);

            HydraulicTransientStepResult result = system.Advance(
                1.0, new HydraulicTransientInputs(0.0001, 101325.0));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.InternalCellTemperature, Is.All.EqualTo(300.0));
            Assert.That(result.Snapshot.AnnularCellTemperature, Is.All.EqualTo(300.0));
            Assert.That(result.Snapshot.PipeCellTemperature, Is.Null);
        }

        [Test]
        public void TransientHeatTransferCouplesMudPipeAndGeothermalBoundary()
        {
            SimulationSpecification specification = CreateSpecification(includeHeatTransfer: true);
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);

            HydraulicTransientStepResult result = system.Advance(
                10.0, new HydraulicTransientInputs(0.0, 101325.0));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.PipeCellTemperature, Is.Not.Null);
            Assert.That(result.Snapshot.AnnularCellTemperature!.Any(value => value > 300.0), Is.True);
            Assert.That(result.Snapshot.PipeCellTemperature!.Any(value => value > 300.0), Is.True);
            Assert.That(result.Snapshot.InternalCellTemperature!.All(value => value >= 300.0), Is.True);
        }

        [Test]
        public void UnequalFaceFlowsPreserveUniformTemperature()
        {
            SimulationSpecification specification = CreateSpecification(includeHeatTransfer: true);
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            var heat = new TransientHeatTransferSystem(specification.HeatTransfer! with
            {
                AnnulusToFormationHeatTransferCoefficient = 0.0
            }, geometry);
            double[] density = Enumerable.Repeat(1000.0, geometry.Cells.Count).ToArray();
            double[] area = geometry.Cells.Select(cell => cell.GeometricAnnularArea).ToArray();
            double[] internalFlow = new double[geometry.Cells.Count + 1];
            double[] annularFlow = new double[geometry.Cells.Count + 1];
            internalFlow[0] = 0.01;
            internalFlow[1] = -0.005;
            annularFlow[0] = -0.008;
            annularFlow[1] = 0.002;

            ValidationResult result = heat.Advance(1.0, geometry, density, density, internalFlow, annularFlow, area);

            Assert.That(result.IsValid, Is.True, JoinIssues(result));
            Assert.That(heat.InternalTemperature, Is.All.EqualTo(300.0));
            Assert.That(heat.AnnularTemperature, Is.All.EqualTo(300.0));
        }

        [Test]
        public void SteadyProjectionFreezesTemperaturesAndRebasesReferenceMud()
        {
            SimulationSpecification specification = CreateSpecification(includeHeatTransfer: true, includeMudVariation: true);
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            MechanicalMesh mesh = MechanicalMeshBuilder.Build(specification).Mesh!;
            const double flow = 0.0001;
            const double outlet = 101325.0;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(flow, outlet)).Snapshot!;
            CoupledSimulation live = new(specification, new MechanicalSystem(mesh, specification.Mechanics),
                new HydraulicTransientSystem(specification, geometry, steady), geometry);
            var inputs = new CoupledStepInputs(0.0, 0.0, flow, outlet,
                InletFluidTemperature: 315.0, InletMudProperties: new(outlet, 315.0, 990.0, 0.05, 1.0),
                InternalFillConfirmation: InternalFillConfirmationMode.PressureConfirmed);
            var warmup = live.Advance(0.1, inputs);
            Assert.That(warmup.IsSuccess, Is.True, JoinIssues(warmup.Validation));
            var source = warmup.Snapshot.Hydraulics;
            Assert.That(source.InternalCellTemperature![0], Is.GreaterThan(300.0));
            Assert.That(source.InternalPvtBlend![0], Is.LessThan(0.0));

            var projected = live.ForkWithExecutionModes(MechanicalDynamicsMode.SteadyState, HydraulicDynamicsMode.SteadyState);
            var atHandoff = projected.GetSnapshot().Hydraulics;
            Assert.That(atHandoff.InternalCellTemperature, Is.EqualTo(source.InternalCellTemperature));
            Assert.That(atHandoff.AnnularCellTemperature, Is.EqualTo(source.AnnularCellTemperature));
            Assert.That(atHandoff.InternalCellPressure, Is.EqualTo(source.InternalCellPressure));
            Assert.That(atHandoff.InternalCellDensity[0], Is.EqualTo(specification.Pvt.Density(
                source.InternalCellPressure[0], source.InternalCellTemperature[0])));
            Assert.That(atHandoff.MassResidual, Is.EqualTo(source.MassResidual).Within(1.0e-8));
            Assert.That(atHandoff.InternalLiquidLevelDepth, Is.EqualTo(source.InternalLiquidLevelDepth));
            Assert.That(atHandoff.AnnularLiquidLevelDepth, Is.EqualTo(source.AnnularLiquidLevelDepth));
            Assert.That(live.GetSnapshot().Hydraulics.InternalCellDensity, Is.EqualTo(source.InternalCellDensity));

            var step = projected.Advance(0.25, inputs with { InletMudProperties = null });
            Assert.That(step.IsSuccess, Is.True, JoinIssues(step.Validation));
        }

        [Test]
        public void SuspendedCuttingsChangeMixtureDensityWithoutChangingMudPvtState()
        {
            SimulationSpecification specification = CreateSpecification(includeCuttings: true);
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0001, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);
            HydraulicTransientSnapshot before = system.GetSnapshot();
            double[] suspendedFraction = Enumerable.Repeat(0.10, geometry.Cells.Count).ToArray();

            ValidationResult validation = system.UpdateSuspendedVolumeFraction(suspendedFraction);
            HydraulicTransientSnapshot after = system.GetSnapshot();

            Assert.That(validation.IsValid, Is.True, JoinIssues(validation));
            Assert.That(after.TotalFluidMass, Is.EqualTo(before.TotalFluidMass));
            Assert.That(after.AnnularCellPressure, Is.EqualTo(before.AnnularCellPressure));
            Assert.That(after.AnnularCellDensity, Is.EqualTo(before.AnnularCellDensity));
            Assert.That(after.SuspendedVolumeFraction, Is.EqualTo(suspendedFraction));
            Assert.That(after.AnnularMixtureDensity, Is.Not.Null);
            for (int index = 0; index < geometry.Cells.Count; index++)
            {
                double expected = 0.90 * before.AnnularCellDensity[index] +
                    0.10 * specification.Cuttings!.SolidDensity;
                Assert.That(after.AnnularMixtureDensity![index], Is.EqualTo(expected).Within(1.0e-12));
            }
        }

        [Test]
        public void TransientFlowStepProducesPositiveInletPressureResponse()
        {
            SimulationSpecification specification = CreateSpecification(
                liquidLevels: new LiquidLevelTrackingOptions(InitialInternalLiquidLevelDepth: -10.0));
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);
            double initialPressure = system.GetSnapshot().InletPressure;

            HydraulicTransientStepResult result = system.Advance(
                0.02,
                new HydraulicTransientInputs(0.0001, 101325.0));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.InletPressure, Is.GreaterThan(initialPressure));
            Assert.That(result.Snapshot.InternalFaceFlow[0], Is.EqualTo(0.0001).Within(1.0e-15));
        }

        [Test]
        public void QuiescentFloatValveStatePreservesInitializedHydraulicEquilibrium()
        {
            SimulationSpecification specification = CreateSpecification(includeFloatValve: true);
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);
            HydraulicTransientSnapshot before = system.GetSnapshot();

            HydraulicTransientStepResult result = system.Advance(
                5.0,
                new HydraulicTransientInputs(
                    0.0,
                    101325.0,
                    PipeAxialVelocity: new double[geometry.Cells.Count],
                    PipeAngularVelocity: new double[geometry.Cells.Count],
                    BitAxialVelocity: 0.0));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.Time, Is.EqualTo(5.0));
            Assert.That(result.Snapshot.InletPressure, Is.EqualTo(before.InletPressure));
            Assert.That(result.Snapshot.InternalPressureAboveBit, Is.EqualTo(before.InternalPressureAboveBit));
            Assert.That(result.Snapshot.AnnularPressureAboveBit, Is.EqualTo(before.AnnularPressureAboveBit));
            Assert.That(result.Snapshot.InternalFaceFlow, Has.All.Zero);
            Assert.That(result.Snapshot.AnnularFaceFlow, Has.All.Zero);
            Assert.That(result.Snapshot.MassResidual, Is.Zero.Within(1.0e-12));
        }

        [Test]
        public void RejectedTransientPackOffRestoresCompleteState()
        {
            SimulationSpecification specification = CreateSpecification();
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);
            HydraulicTransientSnapshot before = system.GetSnapshot();
            double[] bed = geometry.Cells.Select(cell => 0.99 * cell.GeometricAnnularArea).ToArray();

            HydraulicTransientStepResult result = system.Advance(
                0.01,
                new HydraulicTransientInputs(0.0, 101325.0, DepositedBedArea: bed));

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Validation.Issues.Any(issue => issue.Code == "HYDRAULIC_PACK_OFF"), Is.True);
            Assert.That(result.Snapshot.Time, Is.EqualTo(before.Time));
            Assert.That(result.Snapshot.TotalFluidMass, Is.EqualTo(before.TotalFluidMass));
            Assert.That(result.Snapshot.OpenAnnularArea, Is.EqualTo(before.OpenAnnularArea));
        }

        [Test]
        public void BedErosionPreservesMudDensityAndAccountsMovingBoundaryMass()
        {
            SimulationSpecification specification = CreateSpecification();
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            double[] initialBed = new double[geometry.Cells.Count];
            initialBed[0] = 0.01 * geometry.Cells[0].GeometricAnnularArea;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification,
                geometry,
                new HydraulicSteadyInputs(0.0, 101325.0, DepositedBedArea: initialBed)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady, initialBed);
            HydraulicTransientSnapshot before = system.GetSnapshot();

            HydraulicTransientStepResult result = system.Advance(
                0.01,
                new HydraulicTransientInputs(
                    0.0,
                    101325.0,
                    DepositedBedArea: new double[geometry.Cells.Count]));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.OpenAnnularArea[0], Is.GreaterThan(before.OpenAnnularArea[0]));
            Assert.That(result.Snapshot.AnnularCellDensity[0],
                Is.EqualTo(before.AnnularCellDensity[0]).Within(1.0e-10));
            Assert.That(result.Snapshot.TotalFluidMass - before.TotalFluidMass,
                Is.EqualTo(result.Snapshot.CumulativeBoundaryMass - before.CumulativeBoundaryMass).Within(1.0e-9));
            Assert.That(result.Snapshot.MassResidual, Is.Zero.Within(1.0e-8));
        }

        [Test]
        public void TransientSteadyBoundaryRemainsFiniteOverMultipleSeconds()
        {
            SimulationSpecification specification = CreateSpecification();
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0001, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);
            HydraulicTransientStepResult result = system.Advance(
                0.1, new HydraulicTransientInputs(0.0001, 101325.0));

            for (int index = 1; index < 20; index++)
            {
                result = system.Advance(0.1, new HydraulicTransientInputs(0.0001, 101325.0));
                Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            }

            Assert.That(result.Snapshot.Time, Is.EqualTo(2.0).Within(1.0e-10));
            Assert.That(result.Snapshot.InternalCellPressure.All(double.IsFinite), Is.True);
            Assert.That(result.Snapshot.AnnularCellPressure.All(double.IsFinite), Is.True);
            Assert.That(result.Snapshot.MassResidual, Is.Zero.Within(1.0e-8));
        }

        [Test]
        public void DisabledSubBitModelLeavesLegacySnapshotUnset()
        {
            SimulationSpecification specification = CreateSpecification();
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);

            HydraulicTransientStepResult result = system.Advance(
                0.1, new HydraulicTransientInputs(0.0, 101325.0));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.SubBitCellPressure, Is.Null);
            Assert.That(result.Snapshot.PressureBelowBit, Is.NaN);
            Assert.That(result.Snapshot.BottomHolePressure, Is.NaN);
        }

        [Test]
        public void GelledSubBitColumnBuildsStrengthAndAttenuatesSurgeWithDepth()
        {
            SimulationSpecification specification = CreateSpecification(includeSubBitGelPressure: true);
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);

            HydraulicTransientStepResult rested = system.Advance(
                20.0,
                new HydraulicTransientInputs(0.0, 101325.0,
                    CurrentBitDepth: 95.0, CurrentBottomHoleDepth: 100.0, BitAxialVelocity: 0.0));
            Assert.That(rested.IsSuccess, Is.True, JoinIssues(rested.Validation));
            Assert.That(rested.Snapshot.SubBitGelStrength, Is.Not.Null);
            Assert.That(rested.Snapshot.SubBitGelStrength!, Has.All.GreaterThan(0.0));

            HydraulicTransientStepResult surge = system.Advance(
                0.02,
                new HydraulicTransientInputs(0.0, 101325.0,
                    CurrentBitDepth: 95.0, CurrentBottomHoleDepth: 100.0, BitAxialVelocity: 0.005));

            Assert.That(surge.IsSuccess, Is.True, JoinIssues(surge.Validation));
            Assert.That(surge.Snapshot.SubBitCellPressure, Has.Count.EqualTo(8));
            double nearBitDisturbance = surge.Snapshot.PressureBelowBit - surge.Snapshot.AnnularPressureAboveBit;
            double hydrostaticBottom = surge.Snapshot.AnnularPressureAboveBit +
                surge.Snapshot.AnnularCellDensity[^1] * specification.Hydraulics.Gravity * 5.0;
            double bottomDisturbance = surge.Snapshot.BottomHolePressure - hydrostaticBottom;
            Assert.That(nearBitDisturbance, Is.GreaterThan(0.0));
            Assert.That(nearBitDisturbance, Is.GreaterThan(bottomDisturbance));
        }

        [Test]
        public void InvalidSubBitGelCurveIsRejected()
        {
            HydraulicOptions options = HydraulicOptions.Default with
            {
                SubBitGelPressure = new SubBitGelPressureOptions(1, 0.01, 10.0, 8.0, 5.0, 4.0, 3.0, 1.2, 0.0, -1.0)
            };

            ValidationResult validation = options.Validate();

            Assert.That(validation.IsValid, Is.False);
            Assert.That(validation.Issues.Any(issue => issue.Code == "SUB_BIT_GEL_CELL_COUNT"), Is.True);
            Assert.That(validation.Issues.Any(issue => issue.Code == "SUB_BIT_GEL_BUILDUP"), Is.True);
            Assert.That(validation.Issues.Any(issue => issue.Code == "SUB_BIT_GEL_BREAKDOWN"), Is.True);
        }

        [Test]
        public void SteadyHydraulicsRejectsTransientSubBitGelPressure()
        {
            HydraulicOptions options = HydraulicOptions.Default with
            {
                DynamicsMode = HydraulicDynamicsMode.SteadyState,
                SubBitGelPressure = new SubBitGelPressureOptions(
                    8, 0.01, 10.0, 8.0, 600.0, 15.0, 30.0, 0.6, 5.0, 60.0)
            };

            ValidationResult validation = options.Validate();

            Assert.That(validation.IsValid, Is.False);
            Assert.That(validation.Issues.Any(issue =>
                issue.Code == "HYDRAULIC_STEADY_SUB_BIT_GEL"), Is.True);
        }

        [Test]
        public void SteadyHydraulicsReportsTheCurrentlyAppliedInletFlow()
        {
            const double initialFlow = 0.0001;
            const double changedFlow = 0.0002;
            const double atmosphericPressure = 101325.0;
            SimulationSpecification specification = CreateSpecification(includeSteadyHydraulics: true);
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(
                specification, PreparedGridBuilder.Build(specification).Grid!).Geometry!;
            HydraulicSteadySnapshot staticState = HydraulicSteadyStateSolver.Solve(
                specification, geometry,
                new HydraulicSteadyInputs(0.0, atmosphericPressure)).Snapshot!;
            HydraulicSteadySnapshot steady = staticState with
            {
                VolumetricFlowRate = initialFlow
            };
            HydraulicTransientSystem system = new(specification, geometry, steady);

            HydraulicTransientStepResult changed = system.Advance(
                0.25, new HydraulicTransientInputs(changedFlow, atmosphericPressure));
            HydraulicTransientStepResult stopped = system.Advance(
                0.25, new HydraulicTransientInputs(0.0, atmosphericPressure));

            Assert.That(changed.IsSuccess, Is.True, JoinIssues(changed.Validation));
            Assert.That(changed.Snapshot.AppliedInletFlowRate, Is.EqualTo(changedFlow));
            Assert.That(stopped.IsSuccess, Is.True, JoinIssues(stopped.Validation));
            Assert.That(stopped.Snapshot.AppliedInletFlowRate, Is.Zero);
        }

        [Test]
        public void FloatValveSeparatesItsPressureDifferenceFromTheBitNozzleDrop()
        {
            FloatValveResult closed = FloatValve.Apply(10.0e6, 10.1e6, 100.0, -0.001);
            FloatValveResult equivalent = FloatValve.Apply(10.0e6, 10.0e6 + 50.0, 100.0, 0.001);

            Assert.That(closed.IsOpen, Is.False);
            Assert.That(closed.VolumetricFlowRate, Is.Zero);
            Assert.That(closed.PressureAbove, Is.EqualTo(10.0e6));
            Assert.That(closed.PressureBelow, Is.EqualTo(10.1e6));
            Assert.That(equivalent.IsOpen, Is.True);
            Assert.That(equivalent.VolumetricFlowRate, Is.EqualTo(0.001));
            Assert.That(equivalent.PressureBelow, Is.EqualTo(equivalent.PressureAbove));
        }

        [Test]
        public void ForwardCirculationFloatDiagnosticExcludesTheBitNozzlePressureDrop()
        {
            const double flowRate = 0.0001;
            // The steady start state has the nozzle drop above the annular pressure at the bit. The first transient
            // step does not hold that drop: the pressure above the float is then recomputed from the bottom
            // cell of the bore and sits below the annular bit pressure by about the friction pressure drop of
            // the whole annulus (the bore pressure carries none of it). That deficit is proportional to the
            // annular friction, so it grew from inside the default 100 Pa band to above it when the laminar
            // annular friction was corrected. The test band is wide enough to hold it; the point of the test
            // is that the nozzle drop of the start state does not close the valve.
            SimulationSpecification specification = CreateSpecification(includeFloatValve: true, floatValveTolerance: 500.0);
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(flowRate, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);

            HydraulicTransientSnapshot initialized = system.GetSnapshot();
            HydraulicTransientStepResult result = system.Advance(
                0.02, new HydraulicTransientInputs(flowRate, 101325.0));

            Assert.That(initialized.FloatValveOpen, Is.True);
            Assert.That(initialized.FloatValvePressureBelow,
                Is.EqualTo(initialized.FloatValvePressureAbove));
            Assert.That(initialized.InternalPressureAboveBit - initialized.AnnularPressureAboveBit,
                Is.GreaterThan(100.0), "The test must include a nonzero bit-nozzle pressure drop.");
            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.FloatValveOpen, Is.True);
            Assert.That(result.Snapshot.FloatValvePressureBelow,
                Is.EqualTo(result.Snapshot.FloatValvePressureAbove));
        }

        [Test]
        public void PumpShutdownSwitchesToPassiveAtmosphericSupply()
        {
            const double initialFlow = 0.0001;
            const double atmosphericPressure = 101325.0;
            SimulationSpecification specification = CreateSpecification(includeFloatValve: true);
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(
                specification, PreparedGridBuilder.Build(specification).Grid!).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry,
                new HydraulicSteadyInputs(initialFlow, atmosphericPressure)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);

            HydraulicTransientStepResult result = system.Advance(
                0.02,
                new HydraulicTransientInputs(
                    0.0,
                    atmosphericPressure,
                    PassiveInletSupplyPressure: atmosphericPressure));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.InletPressure,
                Is.EqualTo(atmosphericPressure).Within(1.0e-9));
            Assert.That(result.Snapshot.InternalFaceFlow[0], Is.GreaterThanOrEqualTo(0.0));
            Assert.That(result.Validation.Issues.Any(issue =>
                issue.Code == "HYDRAULIC_PASSIVE_INLET_SUPPLY" &&
                issue.Severity == ValidationSeverity.Warning), Is.True);
        }

        [Test]
        public void PositivePrescribedFlowIsNotReplacedByPassiveAtmosphericSupply()
        {
            const double initialFlow = 0.0001;
            const double reducedPositiveFlow = 0.00002;
            const double atmosphericPressure = 101325.0;
            SimulationSpecification specification = CreateSpecification(includeFloatValve: true);
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(
                specification, PreparedGridBuilder.Build(specification).Grid!).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry,
                new HydraulicSteadyInputs(initialFlow, atmosphericPressure)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);

            HydraulicTransientStepResult result = system.Advance(
                0.02,
                new HydraulicTransientInputs(
                    reducedPositiveFlow,
                    atmosphericPressure,
                    PassiveInletSupplyPressure: atmosphericPressure));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.AppliedInletFlowRate,
                Is.EqualTo(reducedPositiveFlow).Within(1.0e-12));
            Assert.That(result.Validation.Issues.Any(issue =>
                issue.Code == "HYDRAULIC_PASSIVE_INLET_SUPPLY"), Is.False);
        }

        [Test]
        public void SuddenPumpFlowReductionIsBoundedByPassiveAtmosphericSupply()
        {
            // A sudden pump flow cut on a full column leaves the column moving down faster than it is
            // fed. The standpipe end would then need a negative absolute pressure (the same cut without
            // a supply pressure ends in HYDRAULIC_INLET_PRESSURE_NONPHYSICAL). The pump valves admit
            // make-up flow instead, so the inlet holds the supply pressure and the flow decays.
            const double pumpFlow = 0.0005;
            const double reducedPositiveFlow = 1.0e-6;
            const double atmosphericPressure = 101325.0;
            SimulationSpecification specification = CreateSpecification(includeFloatValve: true);
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(
                specification, PreparedGridBuilder.Build(specification).Grid!).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry,
                new HydraulicSteadyInputs(pumpFlow, atmosphericPressure)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);

            for (int step = 0; step < 100; step++)
            {
                HydraulicTransientStepResult result = system.Advance(0.1, new HydraulicTransientInputs(
                    reducedPositiveFlow, atmosphericPressure,
                    InternalFillConfirmation: InternalFillConfirmationMode.PressureConfirmed,
                    PassiveInletSupplyPressure: atmosphericPressure));

                Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
                Assert.That(result.Snapshot.InletPressure, Is.GreaterThanOrEqualTo(atmosphericPressure - 1.0e-6));
                Assert.That(result.Snapshot.AppliedInletFlowRate, Is.GreaterThanOrEqualTo(reducedPositiveFlow));
                if (step == 0)
                {
                    Assert.That(result.Snapshot.InletPressure, Is.EqualTo(atmosphericPressure).Within(1.0e-9));
                    Assert.That(result.Snapshot.AppliedInletFlowRate, Is.GreaterThan(10.0 * reducedPositiveFlow));
                    Assert.That(result.Validation.Issues.Any(issue =>
                        issue.Code == "HYDRAULIC_PASSIVE_INLET_SUPPLY"), Is.True);
                }
            }
        }

        [Test]
        public void PassiveSupplyBoundChangesNothingWhileTheRequiredInletPressureIsAboveTheSupply()
        {
            // 0.5 L/s steady, raised to 0.6 L/s: the flow acceleration puts the required inlet pressure above
            // atmospheric, so the bound must not act and the whole state must equal the run without a supply pressure.
            const double atmosphericPressure = 101325.0;
            SimulationSpecification specification = CreateSpecification(includeFloatValve: true);
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(
                specification, PreparedGridBuilder.Build(specification).Grid!).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry,
                new HydraulicSteadyInputs(0.0005, atmosphericPressure)).Snapshot!;
            HydraulicTransientSystem bounded = new(specification, geometry, steady);
            HydraulicTransientSystem free = new(specification, geometry, steady);

            for (int step = 0; step < 10; step++)
            {
                HydraulicTransientStepResult withSupply = bounded.Advance(0.02, new HydraulicTransientInputs(
                    0.0006, atmosphericPressure, PassiveInletSupplyPressure: atmosphericPressure));
                HydraulicTransientStepResult without = free.Advance(0.02, new HydraulicTransientInputs(
                    0.0006, atmosphericPressure));

                Assert.That(withSupply.IsSuccess, Is.True, JoinIssues(withSupply.Validation));
                Assert.That(withSupply.Validation.Issues.Any(issue =>
                    issue.Code == "HYDRAULIC_PASSIVE_INLET_SUPPLY"), Is.False);
                Assert.That(withSupply.Snapshot.InletPressure, Is.EqualTo(without.Snapshot.InletPressure));
                Assert.That(withSupply.Snapshot.AppliedInletFlowRate, Is.EqualTo(0.0006));
                Assert.That(withSupply.Snapshot.InternalCellPressure, Is.EqualTo(without.Snapshot.InternalCellPressure));
                Assert.That(withSupply.Snapshot.AnnularCellPressure, Is.EqualTo(without.Snapshot.AnnularCellPressure));
                Assert.That(withSupply.Snapshot.InternalFaceFlow, Is.EqualTo(without.Snapshot.InternalFaceFlow));
            }
        }

        [Test]
        public void NegativeCommandedFlowIsNotBoundedByThePassiveSupply()
        {
            const double atmosphericPressure = 101325.0;
            SimulationSpecification specification = CreateSpecification();
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(
                specification, PreparedGridBuilder.Build(specification).Grid!).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry,
                new HydraulicSteadyInputs(0.0005, atmosphericPressure)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);

            HydraulicTransientStepResult result = system.Advance(0.1, new HydraulicTransientInputs(
                -0.0005, atmosphericPressure,
                InternalFillConfirmation: InternalFillConfirmationMode.PressureConfirmed,
                PassiveInletSupplyPressure: atmosphericPressure));

            Assert.That(result.IsSuccess, Is.False, "negative commanded flow must still be rejected");
            Assert.That(result.Validation.Issues.Select(issue => issue.Code).ToArray(),
                Does.Contain("HYDRAULIC_INLET_PRESSURE_NONPHYSICAL").And.Not.Contain("HYDRAULIC_PASSIVE_INLET_SUPPLY"));
        }

        [Test]
        public void BitLumpedFloatValveDoesNotRefineTheHydraulicGrid()
        {
            SimulationSpecification specification = CreateSpecification(includeFloatValve: true);
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;

            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;

            SimulationSpecification baseline = CreateSpecification();
            HydraulicGeometry baselineGeometry = HydraulicGeometryBuilder.Build(
                baseline, PreparedGridBuilder.Build(baseline).Grid!).Geometry!;
            Assert.That(geometry.Cells.Count, Is.EqualTo(baselineGeometry.Cells.Count));
            Assert.That(geometry.Cells.Select(cell => cell.EndMeasuredDepth),
                Is.EqualTo(baselineGeometry.Cells.Select(cell => cell.EndMeasuredDepth)));
        }

        [Test]
        public void ClosedFloatPreservesConfiguredInternalLiquidLevelAtRest()
        {
            SimulationSpecification specification = CreateSpecification(
                includeFloatValve: true,
                liquidLevels: new LiquidLevelTrackingOptions(
                    InitialInternalLiquidLevelDepth: 20.0,
                    InitialAnnularLiquidLevelDepth: 0.0,
                    AnnulusAutoFill: false));
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(
                specification, PreparedGridBuilder.Build(specification).Grid!).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);

            HydraulicTransientSnapshot before = system.GetSnapshot();
            HydraulicTransientStepResult result = system.Advance(
                1.0, new HydraulicTransientInputs(0.0, 101325.0, AnnulusAutoFill: false));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(before.InternalLiquidLevelDepth, Is.EqualTo(20.0).Within(1.0e-9));
            Assert.That(result.Snapshot.InternalLiquidLevelDepth,
                Is.EqualTo(before.InternalLiquidLevelDepth).Within(1.0e-9));
            Assert.That(result.Snapshot.InternalLiquidVolume,
                Is.EqualTo(before.InternalLiquidVolume).Within(1.0e-12));
        }

        [Test]
        public void PumpingIntoDryStringRaisesLiquidLevelBeforeCirculationStarts()
        {
            const double freeSurfacePressure = 101325.0;
            SimulationSpecification specification = CreateSpecification(
                includeFloatValve: true,
                liquidLevels: new LiquidLevelTrackingOptions(
                    InitialInternalLiquidLevelDepth: 80.0,
                    InitialAnnularLiquidLevelDepth: 0.0,
                    AnnulusAutoFill: false,
                    FreeSurfacePressure: freeSurfacePressure));
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(
                specification, PreparedGridBuilder.Build(specification).Grid!).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0, freeSurfacePressure)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);

            HydraulicTransientSnapshot before = system.GetSnapshot();
            HydraulicTransientStepResult result = system.Advance(
                1.0, new HydraulicTransientInputs(0.001, freeSurfacePressure, AnnulusAutoFill: false));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.InternalLiquidLevelDepth,
                Is.LessThan(before.InternalLiquidLevelDepth));
            Assert.That(result.Snapshot.InternalLiquidLevelDepth,
                Is.GreaterThan(-specification.Initialization.PipeLengthAboveRotaryTable));
            Assert.That(result.Snapshot.InternalFaceFlow, Has.All.EqualTo(0.0).Within(1.0e-12));
            Assert.That(result.Snapshot.FloatValveOpen, Is.False);
            Assert.That(result.Snapshot.FloatValveFlowRate, Is.EqualTo(0.0).Within(1.0e-12));
            Assert.That(result.Snapshot.InletPressure,
                Is.EqualTo(freeSurfacePressure).Within(1.0e-9));
            Assert.That(result.Snapshot.InternalPressureAboveBit,
                Is.GreaterThan(freeSurfacePressure));
        }

        [Test]
        public void DigitalTwinCanHoldGeometricallyFullStringUntilPressureConfirmation()
        {
            const double atmosphericPressure = 101325.0;
            SimulationSpecification specification = CreateSpecification(
                liquidLevels: new LiquidLevelTrackingOptions(
                    InitialInternalLiquidLevelDepth: 80.0,
                    InitialAnnularLiquidLevelDepth: 0.0,
                    AnnulusAutoFill: false,
                    FreeSurfacePressure: atmosphericPressure));
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(
                specification, PreparedGridBuilder.Build(specification).Grid!).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0, atmosphericPressure)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);

            HydraulicTransientStepResult result = null!;
            for (int index = 0; index < 100; index++)
            {
                result = system.Advance(1.0, new HydraulicTransientInputs(
                    0.01, atmosphericPressure,
                    AnnulusAutoFill: false,
                    InternalFillConfirmation: InternalFillConfirmationMode.AwaitingPressureConfirmation));
                Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            }

            Assert.That(result.Snapshot.InternalFillConfirmation,
                Is.EqualTo(InternalFillConfirmationMode.AwaitingPressureConfirmation));
            Assert.That(result.Snapshot.InternalLiquidLevelDepth,
                Is.EqualTo(-specification.Initialization.PipeLengthAboveRotaryTable).Within(0.25));
            Assert.That(result.Snapshot.UnresolvedInternalFillVolume, Is.GreaterThan(0.0));
            Assert.That(result.Snapshot.InletPressure,
                Is.EqualTo(atmosphericPressure).Within(1.0e-9));
        }

        [Test]
        public void DigitalTwinPressureConfirmationReconcilesEarlyFillInventory()
        {
            const double atmosphericPressure = 101325.0;
            SimulationSpecification specification = CreateSpecification(
                liquidLevels: new LiquidLevelTrackingOptions(
                    InitialInternalLiquidLevelDepth: 80.0,
                    InitialAnnularLiquidLevelDepth: 0.0,
                    AnnulusAutoFill: false,
                    FreeSurfacePressure: atmosphericPressure));
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(
                specification, PreparedGridBuilder.Build(specification).Grid!).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0, atmosphericPressure)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);

            HydraulicTransientStepResult result = system.Advance(
                0.001, new HydraulicTransientInputs(
                    1.0e-6, atmosphericPressure,
                    AnnulusAutoFill: false,
                    InternalFillConfirmation: InternalFillConfirmationMode.PressureConfirmed));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.InternalFillConfirmation,
                Is.EqualTo(InternalFillConfirmationMode.PressureConfirmed));
            Assert.That(result.Snapshot.InternalLiquidLevelDepth,
                Is.EqualTo(-specification.Initialization.PipeLengthAboveRotaryTable).Within(0.25));
            Assert.That(result.Snapshot.CumulativeInternalFillCorrectionVolume, Is.GreaterThan(0.0));
        }

        [Test]
        public void PartialFillFloatCanOpenWhenInternalHydrostaticHeadExceedsPressureBelow()
        {
            const double atmosphericPressure = 101325.0;
            SimulationSpecification specification = CreateSpecification(
                includeFloatValve: true,
                liquidLevels: new LiquidLevelTrackingOptions(
                    InitialInternalLiquidLevelDepth: 20.0,
                    InitialAnnularLiquidLevelDepth: 0.0,
                    AnnulusAutoFill: false,
                    FreeSurfacePressure: atmosphericPressure));
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(
                specification, PreparedGridBuilder.Build(specification).Grid!).Geometry!;
            HydraulicSteadySnapshot solved = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0, atmosphericPressure)).Snapshot!;
            HydraulicSteadySnapshot lowPressureBelow = solved with
            {
                AnnularFacePressure = Array.AsReadOnly(
                    Enumerable.Repeat(atmosphericPressure, solved.AnnularFacePressure.Count).ToArray()),
                AnnularPressureAboveBit = atmosphericPressure
            };
            HydraulicTransientSystem system = new(specification, geometry, lowPressureBelow);

            HydraulicTransientStepResult result = system.Advance(
                0.01, new HydraulicTransientInputs(0.001, atmosphericPressure, AnnulusAutoFill: false));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.InternalLiquidLevelDepth,
                Is.GreaterThan(-specification.Initialization.PipeLengthAboveRotaryTable));
            Assert.That(result.Snapshot.FloatValveOpen, Is.True);
            Assert.That(result.Snapshot.FloatValveFlowRate, Is.GreaterThan(0.0));
            Assert.That(result.Snapshot.InternalFaceFlow[^1],
                Is.EqualTo(result.Snapshot.FloatValveFlowRate).Within(1.0e-12));
        }

        [Test]
        public void AnnulusAutoFillRestoresTargetLevelAndRecordsTripTankVolume()
        {
            SimulationSpecification specification = CreateSpecification(
                liquidLevels: new LiquidLevelTrackingOptions(
                    InitialInternalLiquidLevelDepth: 0.0,
                    InitialAnnularLiquidLevelDepth: 10.0,
                    AnnulusAutoFill: false,
                    AnnulusAutoFillTargetDepth: 0.0));
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(
                specification, PreparedGridBuilder.Build(specification).Grid!).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);

            HydraulicTransientSnapshot before = system.GetSnapshot();
            HydraulicTransientStepResult result = system.Advance(
                1.0, new HydraulicTransientInputs(0.0, 101325.0, AnnulusAutoFill: true));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(before.AnnularLiquidLevelDepth, Is.EqualTo(10.0).Within(1.0e-9));
            Assert.That(result.Snapshot.AnnularLiquidLevelDepth, Is.EqualTo(0.0).Within(1.0e-9));
            Assert.That(result.Snapshot.AnnulusAutoFillEnabled, Is.True);
            Assert.That(result.Snapshot.CumulativeAnnularAutoFillVolume, Is.GreaterThan(0.0));
            Assert.That(result.Snapshot.AnnularLiquidVolume, Is.GreaterThan(before.AnnularLiquidVolume));
        }

        [Test]
        public void MudObservationProducesBariteAndRheologyCorrectionsAtMeasurementConditions()
        {
            BulkMudPvtModel referencePvt = new(1100.0, -0.25, 4.0e-7, 0.0, 0.0, 0.0);
            BulkMudPvtModel baritePvt = new(4200.0, -0.10, 1.0e-7, 0.0, 0.0, 0.0);
            PowerLawRheologyModel referenceRheology = new HerschelBulkleyRheologyModel(
                PressureTemperaturePolynomial.Constant(0.20),
                PressureTemperaturePolynomial.Constant(0.70),
                PressureTemperaturePolynomial.Constant(5.0),
                0.01);
            const double pressure = 2.0e6;
            const double temperature = 310.0;
            const double expectedBlend = 0.025;
            double measuredDensity = referencePvt.Density(pressure, temperature) +
                expectedBlend * (baritePvt.Density(pressure, temperature) -
                    referencePvt.Density(pressure, temperature));
            InletMudPropertyMeasurement measurement = new(
                pressure, temperature, measuredDensity, 0.26, 0.64, 6.5);

            MudPropertyCorrection correction = MudPropertyCorrection.FromMeasurement(
                referencePvt, referenceRheology, baritePvt, measurement);
            BulkMudPvtModel correctedPvt = correction.ApplyPvt(referencePvt, baritePvt);
            PowerLawProperties correctedRheology = correction.EvaluateRheology(
                referenceRheology, pressure, temperature, 10.0);

            Assert.That(correction.PvtBlend, Is.EqualTo(expectedBlend).Within(1.0e-12));
            Assert.That(correctedPvt.Density(pressure, temperature),
                Is.EqualTo(measuredDensity).Within(1.0e-9));
            Assert.That(correctedRheology.ConsistencyIndex, Is.EqualTo(0.26).Within(1.0e-12));
            Assert.That(correctedRheology.FlowIndex, Is.EqualTo(0.64).Within(1.0e-12));
            Assert.That(correctedRheology.YieldStress, Is.EqualTo(6.5).Within(1.0e-12));
        }

        [Test]
        public void FullWellGelBuildsAtRestAndBreaksUnderShear()
        {
            FullWellGelOptions gel = new(
                RestShearRateThreshold: 0.05,
                FirstGelTime: 1.0,
                FirstGelStrength: 4.0,
                SecondGelTime: 10.0,
                SecondGelStrength: 10.0,
                MaximumGelStrength: 12.0,
                FastBreakdownFraction: 0.7,
                FastBreakdownTime: 0.1,
                SlowBreakdownTime: 1.0);
            SimulationSpecification specification = CreateSpecification(fullWellGel: gel);
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(
                specification, PreparedGridBuilder.Build(specification).Grid!).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, steady);

            HydraulicTransientStepResult rested = system.Advance(
                2.0, new HydraulicTransientInputs(0.0, 101325.0));
            Assert.That(rested.IsSuccess, Is.True, JoinIssues(rested.Validation));
            Assert.That(rested.Snapshot.InternalGelStrength, Has.All.GreaterThan(0.0));
            Assert.That(rested.Snapshot.AnnularGelStrength, Has.All.GreaterThan(0.0));
            double restedAnnularGel = rested.Snapshot.AnnularGelStrength!.Average();

            double[] axialWall = Enumerable.Repeat(0.0, geometry.Cells.Count).ToArray();
            double[] angularWall = Enumerable.Repeat(20.0, geometry.Cells.Count).ToArray();
            HydraulicTransientStepResult sheared = system.Advance(
                1.0, new HydraulicTransientInputs(
                    0.0, 101325.0, PipeAxialVelocity: axialWall,
                    PipeAngularVelocity: angularWall));

            Assert.That(sheared.IsSuccess, Is.True, JoinIssues(sheared.Validation));
            Assert.That(sheared.Snapshot.AnnularGelStrength!.Average(),
                Is.LessThan(restedAnnularGel));
            Assert.That(sheared.Snapshot.InternalGelStrength!.Average(),
                Is.GreaterThan(sheared.Snapshot.AnnularGelStrength!.Average()));
        }

        [Test]
        public void NonReferenceMudVariationRequiresTransientHydraulics()
        {
            SimulationSpecification specification = CreateSpecification(
                includeSteadyHydraulics: true, includeMudVariation: true);
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(
                specification, PreparedGridBuilder.Build(specification).Grid!).Geometry!;
            HydraulicSteadySnapshot initial = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0, 101325.0)).Snapshot!;
            HydraulicTransientSystem system = new(specification, geometry, initial);

            HydraulicTransientStepResult result = system.Advance(
                1.0, new HydraulicTransientInputs(
                    0.0, 101325.0,
                    InletMudPropertyCorrection: new MudPropertyCorrection(0.01, 0.0, 0.0, 0.0)));

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Validation.Issues.Any(issue =>
                issue.Code == "MUD_VARIATION_TRANSIENT_REQUIRED"), Is.True);
        }

        private static SimulationSpecification CreateSpecification(
            bool includeCuttings = false,
            bool includeSubBitGelPressure = false,
            bool includeFloatValve = false,
            double floatValveTolerance = 100.0,
            bool includeHeatTransfer = false,
            bool includeSteadyHydraulics = false,
            bool includeDisabledHydraulics = false,
            LiquidLevelTrackingOptions? liquidLevels = null,
            FullWellGelOptions? fullWellGel = null,
            bool includeMudVariation = false)
        {
            const double blockPosition = 10.0;
            const double bitDepth = 95.0;
            const double bottomHoleDepth = 100.0;
            TemperatureProfile temperature = new(new[]
            {
                new TemperaturePoint(0.0, 300.0),
                new TemperaturePoint(bottomHoleDepth, 300.0)
            });
            TemperatureProfile geothermalTemperature = new(new[]
            {
                new TemperaturePoint(0.0, 320.0),
                new TemperaturePoint(105.0, 320.0)
            });
            HydraulicOptions hydraulics = HydraulicOptions.Default with
            {
                BitPressureLossCoefficient = 1.0e8,
                PressureTolerance = 1.0e-5,
                SubBitGelPressure = includeSubBitGelPressure
                    ? new SubBitGelPressureOptions(8, 0.01, 10.0, 8.0, 600.0, 15.0, 30.0, 0.6, 5.0, 60.0)
                    : null,
                DynamicsMode = includeDisabledHydraulics
                    ? HydraulicDynamicsMode.Disabled
                    : includeSteadyHydraulics
                    ? HydraulicDynamicsMode.SteadyState
                    : HydraulicDynamicsMode.Transient,
                LiquidLevels = liquidLevels,
                FullWellGel = fullWellGel
            };
            return new SimulationSpecification(
                new InitializationGeometry(blockPosition, bitDepth, bottomHoleDepth),
                new GridOptions(10.0, 2.0, 20.0),
                new[]
                {
                    new DrillStringSection(0.0, 105.0, 0.127, 0.100, 25.0, 2.05e11, 0.29, 0.12)
                },
                new[]
                {
                    new WellboreSection(0.0, bottomHoleDepth, 0.216)
                },
                new[]
                {
                    new TrajectoryStation(0.0, 0.0, 0.0),
                    new TrajectoryStation(bottomHoleDepth, 0.0, 0.0)
                },
                new FixedTemperatureProfiles(temperature, temperature),
                new BulkMudPvtModel(1000.0, 0.0, 5.0e-7, 0.0, 0.0, 0.0),
                new PowerLawRheologyModel(
                    PressureTemperaturePolynomial.Constant(0.05),
                    PressureTemperaturePolynomial.Constant(1.0),
                    0.01),
                new PressureTemperatureRange(1.0e5, 50.0e6, 280.0, 350.0),
                hydraulics: hydraulics,
                cuttings: includeCuttings ? CuttingsTransportSpecification.Default : null,
                floatValve: includeFloatValve ? new FloatValveSpecification(floatValveTolerance) : null,
                heatTransfer: includeHeatTransfer
                    ? new TransientHeatTransferOptions(
                        geothermalTemperature,
                        4200.0,
                        0.6,
                        7850.0,
                        500.0,
                        45.0,
                        100.0,
                        100.0,
                        100.0)
                    : null,
                mudPropertyVariation: includeMudVariation
                    ? new MudPropertyVariationOptions(
                        new BulkMudPvtModel(4200.0, -0.1, 1.0e-7, 0.0, 0.0, 0.0))
                    : null);
        }

        private static SimulationSpecification CreateGrowthSpecification(
            IReadOnlyList<WellboreSection>? wellboreSections = null,
            LiquidLevelTrackingOptions? liquidLevels = null)
        {
            const double blockPosition = 10.0;
            const double bitDepth = 95.0;
            const double bottomHoleDepth = 100.0;
            const double futureDepth = 105.0;
            TemperatureProfile temperature = new(new[]
            {
                new TemperaturePoint(0.0, 300.0),
                new TemperaturePoint(futureDepth, 300.0)
            });
            HydraulicOptions hydraulics = HydraulicOptions.Default with
            {
                BitPressureLossCoefficient = 1.0e8,
                PressureTolerance = 1.0e-5,
                LiquidLevels = liquidLevels
            };
            BitRockSpecification bitRock = new(
                0.216,
                0.35,
                0.2,
                0.0,
                0.01,
                100.0,
                1.0,
                1.0e-6,
                new FormationStrengthProfile(new[]
                {
                    new FormationStrengthPoint(bottomHoleDepth, 50.0e6),
                    new FormationStrengthPoint(futureDepth, 50.0e6)
                }));
            return new SimulationSpecification(
                new InitializationGeometry(blockPosition, bitDepth, bottomHoleDepth),
                new GridOptions(10.0, 2.0, 20.0),
                new[]
                {
                    new DrillStringSection(0.0, 50.0, 0.127, 0.100, 25.0, 2.05e11, 0.29, 0.12),
                    new DrillStringSection(50.0, 105.0, 0.140, 0.100, 28.0, 2.05e11, 0.29, 0.15)
                },
                wellboreSections ?? new[] { new WellboreSection(0.0, bottomHoleDepth, 0.216) },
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
                hydraulics: hydraulics,
                bitRock: bitRock);
        }

        private static string JoinIssues(ValidationResult result)
        {
            return string.Join(Environment.NewLine, result.Issues.Select(issue => $"{issue.Code}: {issue.Message}"));
        }
    }
}

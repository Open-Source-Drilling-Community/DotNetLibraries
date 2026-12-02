namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest
{
    [TestFixture]
    public class OnBottomCouplingTests
    {
        [Test]
        public void CoupledBitBoundaryConvergesWobTorqueAngularSpeedAndRop()
        {
            (MechanicalSystem mechanics, BitRockInteraction bitRock) = CreateModels();
            double[] axialLoads = new double[mechanics.Mesh.NodeCount];
            axialLoads[^1] = 100000.0;

            OnBottomStepResult result = OnBottomCoupling.Advance(
                mechanics,
                bitRock,
                0.01,
                new OnBottomStepInputs(0.0, 10.0, 95.0, ExternalAxialForces: axialLoads),
                new OnBottomCouplingOptions(
                    MaximumIterations: 60,
                    WeightOnBitTolerance: 1.0,
                    AngularVelocityTolerance: 1.0e-6,
                    Relaxation: 0.5,
                    UseSecantAcceleration: true));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.BitRock.WeightOnBit, Is.GreaterThan(0.0));
            Assert.That(result.BitRock.RateOfPenetration, Is.GreaterThan(0.0));
            Assert.That(result.Mechanical.AxialVelocity[^1],
                Is.EqualTo(result.BitRock.RateOfPenetration).Within(1.0e-12));
            Assert.That(System.Math.Abs(result.WeightOnBitResidual), Is.LessThanOrEqualTo(1.0));
            Assert.That(System.Math.Abs(result.AngularVelocityResidual), Is.LessThanOrEqualTo(1.0e-6));
            Assert.That(result.Iterations, Is.LessThan(20));
            Assert.That(mechanics.Time, Is.EqualTo(0.01).Within(1.0e-12));
            Assert.That(bitRock.Time, Is.EqualTo(0.01).Within(1.0e-12));
        }

        [Test]
        public void NonconvergedBitBoundaryRestoresBothModels()
        {
            (MechanicalSystem mechanics, BitRockInteraction bitRock) = CreateModels();
            double[] axialLoads = new double[mechanics.Mesh.NodeCount];
            axialLoads[^1] = 100000.0;

            OnBottomStepResult result = OnBottomCoupling.Advance(
                mechanics,
                bitRock,
                0.01,
                new OnBottomStepInputs(0.0, 10.0, 95.0, ExternalAxialForces: axialLoads),
                new OnBottomCouplingOptions(
                    MaximumIterations: 1,
                    WeightOnBitTolerance: 1.0e-12,
                    AngularVelocityTolerance: 1.0e-12,
                    Relaxation: 0.5));

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Validation.Issues.Any(issue => issue.Code == "BIT_COUPLING_CONVERGENCE"), Is.True);
            Assert.That(mechanics.Time, Is.Zero);
            Assert.That(bitRock.Time, Is.Zero);
            Assert.That(mechanics.GetSnapshot().AxialDisplacement, Is.All.EqualTo(0.0));
            Assert.That(bitRock.GetSnapshot().BottomHoleDepth, Is.EqualTo(95.0));
        }

        [Test]
        public void BestFiniteBitIterateCanBeAcceptedWithoutBlockingTheSimulation()
        {
            (MechanicalSystem mechanics, BitRockInteraction bitRock) = CreateModels();
            double[] axialLoads = new double[mechanics.Mesh.NodeCount];
            axialLoads[^1] = 100000.0;

            OnBottomStepResult result = OnBottomCoupling.Advance(
                mechanics,
                bitRock,
                0.01,
                new OnBottomStepInputs(0.0, 10.0, 95.0, ExternalAxialForces: axialLoads),
                new OnBottomCouplingOptions(
                    MaximumIterations: 1,
                    WeightOnBitTolerance: 1.0e-12,
                    AngularVelocityTolerance: 1.0e-12,
                    Relaxation: 0.5,
                    AcceptBestEffortOnNonconvergence: true));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Validation.Issues.Any(issue =>
                issue.Code == "BIT_COUPLING_APPROXIMATE" &&
                issue.Severity == ValidationSeverity.Warning), Is.True);
            Assert.That(mechanics.Time, Is.EqualTo(0.01).Within(1.0e-12));
            Assert.That(bitRock.Time, Is.EqualTo(0.01).Within(1.0e-12));
        }

        [TestCase(MechanicalDynamicsMode.SteadyState)]
        [TestCase(MechanicalDynamicsMode.Transient)]
        public void TensileBottomReactionReleasesContactInTheSameStep(MechanicalDynamicsMode dynamicsMode)
        {
            (MechanicalSystem mechanics, BitRockInteraction bitRock) = CreateModels(dynamicsMode);
            const double interval = 0.5;
            OnBottomStepResult result = OnBottomCoupling.Advance(
                mechanics, bitRock, interval, new OnBottomStepInputs(-0.5, 10.0, 95.0));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.BitRock.IsOnBottom, Is.False);
            Assert.That(result.BitRock.BitDepth, Is.LessThan(95.0));
            Assert.That(result.BitRock.BottomHoleDepth, Is.EqualTo(95.0));
            Assert.That(result.BitRock.WeightOnBit, Is.Zero);
            Assert.That(result.BitRock.ReactionTorque, Is.Zero);
            Assert.That(result.Mechanical.BottomForce, Is.Zero);
            Assert.That(mechanics.Time, Is.EqualTo(interval));
            Assert.That(bitRock.Time, Is.EqualTo(interval));
        }

        [Test]
        public void UpwardTopMotionKeepsTheBitSeatedWhileTheReactionIsCompressive()
        {
            (MechanicalSystem mechanics, BitRockInteraction bitRock) =
                CreateModels(MechanicalDynamicsMode.SteadyState);
            double[] axialLoads = new double[mechanics.Mesh.NodeCount];
            axialLoads[^1] = 500_000.0;
            OnBottomStepResult result = OnBottomCoupling.Advance(
                mechanics, bitRock, 0.5,
                new OnBottomStepInputs(-0.05, 0.0, 95.0, ExternalAxialForces: axialLoads));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.BitRock.IsOnBottom, Is.True);
            Assert.That(result.BitRock.WeightOnBit, Is.GreaterThan(0.0));
            Assert.That(result.Mechanical.BottomForce, Is.LessThan(0.0));
        }

        private static (MechanicalSystem Mechanics, BitRockInteraction BitRock) CreateModels(
            MechanicalDynamicsMode dynamicsMode = MechanicalDynamicsMode.Transient)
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
                new PressureTemperatureRange(1.0e5, 50.0e6, 280.0, 350.0));
            MechanicalMesh mesh = MechanicalMeshBuilder.Build(specification).Mesh!;
            double[] angularVelocity = Enumerable.Repeat(10.0, mesh.NodeCount).ToArray();
            MechanicalOptions options = MechanicalOptions.Default with
            {
                CoulombFrictionCoefficient = 0.0,
                DynamicsMode = dynamicsMode,
                AxialModalDampingRatio = 0.0,
                TorsionalModalDampingRatio = 0.0
            };
            MechanicalSystem mechanics = new(
                mesh,
                options,
                new MechanicalInitialState(AngularVelocity: angularVelocity));
            BitRockSpecification bitSpecification = new(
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
                    new FormationStrengthPoint(90.0, 50.0e6),
                    new FormationStrengthPoint(110.0, 50.0e6)
                }));
            return (mechanics, new BitRockInteraction(bitSpecification, bitDepth));
        }

        private static string JoinIssues(ValidationResult result)
        {
            return string.Join(Environment.NewLine, result.Issues.Select(issue => $"{issue.Code}: {issue.Message}"));
        }
    }
}

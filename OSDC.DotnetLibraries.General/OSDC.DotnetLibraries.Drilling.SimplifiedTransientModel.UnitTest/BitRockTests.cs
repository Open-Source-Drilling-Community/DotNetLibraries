namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest
{
    [TestFixture]
    public class BitRockTests
    {
        [Test]
        public void OffBottomStateHasNoBitReactionOrPenetration()
        {
            BitRockInteraction model = new(CreateSpecification(), 1000.0);

            BitRockStepResult result = model.Advance(0.1, 995.0, 0.0, 10.0, 100000.0);

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Snapshot.IsOnBottom, Is.False);
            Assert.That(result.Snapshot.WeightOnBit, Is.Zero);
            Assert.That(result.Snapshot.TorqueOnBit, Is.Zero);
            Assert.That(result.Snapshot.RateOfPenetration, Is.Zero);
            Assert.That(result.Snapshot.BottomHoleDepth, Is.EqualTo(1000.0));
        }

        [Test]
        public void OnBottomRopMatchesVerifiedMseEquation()
        {
            BitRockSpecification specification = CreateSpecification();
            BitRockInteraction model = new(specification, 1000.0);
            const double weightOnBit = 100000.0;
            const double angularVelocity = 10.0;

            BitRockStepResult result = model.Advance(0.1, 1000.0, 0.0, angularVelocity, weightOnBit);

            double strength = 50.0e6;
            double friction = specification.ReferenceSlidingFrictionCoefficient *
                System.Math.Exp(-specification.StrengthDecayCoefficient * strength);
            double denominator = strength * specification.BitArea / specification.BitEfficiency - weightOnBit;
            double expectedRop = friction * specification.BitDiameter * weightOnBit * angularVelocity / denominator;
            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.IsOnBottom, Is.True);
            Assert.That(result.Snapshot.RateOfPenetration, Is.EqualTo(expectedRop).Within(1.0e-14));
            Assert.That(result.Snapshot.MechanicalSpecificEnergy,
                Is.EqualTo(strength / specification.BitEfficiency).Within(1.0e-6));
            Assert.That(result.Snapshot.ReactionAxialForce, Is.EqualTo(-weightOnBit));
            Assert.That(result.Snapshot.ReactionTorque, Is.LessThan(0.0));
            Assert.That(result.Snapshot.BitDepth, Is.EqualTo(result.Snapshot.BottomHoleDepth).Within(1.0e-12));
            Assert.That(result.Snapshot.GeneratedRockVolumeRate,
                Is.EqualTo(specification.BitArea * expectedRop).Within(1.0e-15));
        }

        [Test]
        public void ZeroOrReverseAngularVelocityDoesNotDrill()
        {
            BitRockInteraction zeroModel = new(CreateSpecification(), 1000.0);
            BitRockInteraction reverseModel = new(CreateSpecification(), 1000.0);

            BitRockStepResult zero = zeroModel.Advance(0.1, 1000.0, 0.0, 0.0, 100000.0);
            BitRockStepResult reverse = reverseModel.Advance(0.1, 1000.0, 0.0, -10.0, 100000.0);

            Assert.That(zero.Snapshot.RateOfPenetration, Is.Zero);
            Assert.That(zero.Snapshot.TorqueOnBit, Is.Zero);
            Assert.That(reverse.Snapshot.RateOfPenetration, Is.Zero);
            Assert.That(reverse.Snapshot.ReactionTorque, Is.GreaterThan(0.0));
        }

        [Test]
        public void AngularSpeedAverageUsesConfiguredTrailingWindow()
        {
            BitRockInteraction model = new(CreateSpecification(), 1000.0);
            model.Advance(0.05, 995.0, 0.0, 10.0, 0.0);

            BitRockStepResult result = model.Advance(0.05, 1000.0, 0.0, 20.0, 100000.0);

            Assert.That(result.Snapshot.AveragedPositiveAngularVelocity, Is.EqualTo(15.0).Within(1.0e-12));
        }

        [Test]
        public void DenominatorProtectionAndMaximumRopProduceDiagnostics()
        {
            BitRockSpecification specification = CreateSpecification(
                strength: 1.0e6,
                bitDiameter: 0.10,
                efficiency: 0.5,
                maximumRop: 0.001,
                denominatorMargin: 1000.0);
            BitRockInteraction model = new(specification, 1000.0);

            BitRockStepResult result = model.Advance(0.1, 1000.0, 0.0, 100.0, 20000.0);

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Validation.Issues.Any(issue => issue.Code == "BIT_ROCK_DENOMINATOR_PROTECTION"), Is.True);
            Assert.That(result.Validation.Issues.Any(issue => issue.Code == "BIT_ROCK_ROP_CLAMP"), Is.True);
            Assert.That(result.Snapshot.ProtectedDenominator, Is.EqualTo(1000.0));
            Assert.That(result.Snapshot.RateOfPenetration, Is.EqualTo(0.001));
        }

        [Test]
        public void FormationStrengthIsInterpolatedAndLastValueExtendsBelowProfile()
        {
            FormationStrengthProfile profile = new(new[]
            {
                new FormationStrengthPoint(900.0, 40.0e6),
                new FormationStrengthPoint(1100.0, 60.0e6)
            });

            Assert.That(profile.TryEvaluate(1000.0, out double strength), Is.True);
            Assert.That(strength, Is.EqualTo(50.0e6));
            Assert.That(profile.TryEvaluate(1200.0, out double extendedStrength), Is.True);
            Assert.That(extendedStrength, Is.EqualTo(60.0e6));
            Assert.That(profile.TryEvaluate(800.0, out _), Is.False);
        }

        [Test]
        public void BitRockContinuesDrillingBelowLastStrengthPoint()
        {
            BitRockSpecification specification = CreateSpecification(
                profileStart: 900.0, profileEnd: 999.0);
            BitRockInteraction model = new(specification, 1000.0);

            BitRockStepResult result = model.Advance(
                0.1, 1000.0, 0.0, 10.0, 100000.0);

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.BottomHoleDepth, Is.GreaterThan(1000.0));
        }

        [Test]
        public void MissingFormationStrengthRejectsWithoutAdvancingState()
        {
            BitRockSpecification specification = CreateSpecification(profileStart: 1001.0, profileEnd: 1100.0);
            BitRockInteraction model = new(specification, 1000.0);

            BitRockStepResult result = model.Advance(0.1, 1000.0, 0.0, 10.0, 100000.0);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Validation.Issues.Any(issue => issue.Code == "BIT_ROCK_STRENGTH_RANGE"), Is.True);
            Assert.That(model.Time, Is.Zero);
            Assert.That(model.GetSnapshot().BottomHoleDepth, Is.EqualTo(1000.0));
            Assert.That(model.GetSnapshot().AveragedPositiveAngularVelocity, Is.Zero);
        }

        private static BitRockSpecification CreateSpecification(
            double strength = 50.0e6,
            double bitDiameter = 0.216,
            double efficiency = 0.35,
            double maximumRop = 0.02,
            double denominatorMargin = 1000.0,
            double profileStart = 900.0,
            double profileEnd = 1100.0)
        {
            return new BitRockSpecification(
                bitDiameter,
                efficiency,
                0.09402,
                1.16e-9,
                maximumRop,
                denominatorMargin,
                0.1,
                1.0e-4,
                new FormationStrengthProfile(new[]
                {
                    new FormationStrengthPoint(profileStart, strength),
                    new FormationStrengthPoint(profileEnd, strength)
                }));
        }

        private static string JoinIssues(ValidationResult result)
        {
            return string.Join(Environment.NewLine, result.Issues.Select(issue => $"{issue.Code}: {issue.Message}"));
        }
    }
}

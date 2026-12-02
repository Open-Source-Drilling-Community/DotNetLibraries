namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest
{
    [TestFixture]
    public class DetournayBitRockTests
    {
        [Test]
        public void PhaseOneResponseMatchesDetournayCuttingAndContactDecomposition()
        {
            DetournayBitRockSpecification specification = CreateSpecification();
            DetournayBitRockInteraction model = new(specification, 1000.0, 1000.0);
            const double weightOnBit = 8000.0;
            const double angularVelocity = 10.0;

            BitRockStepResult result = model.Advance(
                0.01, 1000.0, 0.0, angularVelocity, weightOnBit);

            double expectedScaledWeight = weightOnBit / specification.BitRadius;
            double expectedDepthOfCut = expectedScaledWeight / specification.PhaseOneDrillingStrength;
            double expectedContactWeight = specification.ContactLengthRate *
                specification.ContactStrength * expectedDepthOfCut;
            double expectedCuttingWeight = specification.CuttingWeightCoefficient *
                specification.IntrinsicSpecificEnergy * expectedDepthOfCut;
            double expectedFriction = specification.KineticFrictionCoefficient +
                (specification.StaticFrictionCoefficient - specification.KineticFrictionCoefficient) *
                System.Math.Exp(-System.Math.Pow(
                    angularVelocity / specification.StribeckAngularVelocity,
                    specification.StribeckExponent));
            double expectedScaledTorque = specification.IntrinsicSpecificEnergy * expectedDepthOfCut +
                expectedFriction * specification.BitConstant * expectedContactWeight;
            double expectedTorque = 0.5 * expectedScaledTorque *
                specification.BitRadius * specification.BitRadius *
                (1.0 - specification.InnerRadiusRatio * specification.InnerRadiusRatio);
            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.ModelKind, Is.EqualTo(BitRockModelKind.DetournayStribeck));
            Assert.That(result.Snapshot.DetournayPhase, Is.EqualTo(DetournayDrillingPhase.PhaseI));
            Assert.That(result.Snapshot.DepthOfCutPerRevolution,
                Is.EqualTo(expectedDepthOfCut).Within(1.0e-15));
            Assert.That(result.Snapshot.ScaledCuttingWeight,
                Is.EqualTo(expectedCuttingWeight).Within(1.0e-9));
            Assert.That(result.Snapshot.ScaledContactWeight,
                Is.EqualTo(expectedContactWeight).Within(1.0e-9));
            Assert.That(result.Snapshot.ScaledCuttingWeight + result.Snapshot.ScaledContactWeight,
                Is.EqualTo(expectedScaledWeight).Within(1.0e-9));
            Assert.That(result.Snapshot.ScaledTorque, Is.EqualTo(expectedScaledTorque).Within(1.0e-9));
            Assert.That(result.Snapshot.TorqueOnBit, Is.EqualTo(expectedTorque).Within(1.0e-9));
            Assert.That(result.Snapshot.RateOfPenetration,
                Is.EqualTo(expectedDepthOfCut * angularVelocity / (2.0 * System.Math.PI)).Within(1.0e-15));
        }

        [Test]
        public void PhaseTwoKeepsContactWeightFullyMobilized()
        {
            DetournayBitRockSpecification specification = CreateSpecification();
            DetournayBitRockInteraction model = new(specification, 1000.0, 1000.0);
            double scaledWeight = 220000.0;
            double weightOnBit = scaledWeight * specification.BitRadius;

            BitRockStepResult result = model.Advance(0.01, 1000.0, 0.0, 10.0, weightOnBit);

            double expectedContactWeight = specification.CharacteristicContactLength * specification.ContactStrength;
            double expectedDepthOfCut = (scaledWeight - expectedContactWeight) /
                (specification.CuttingWeightCoefficient * specification.IntrinsicSpecificEnergy);
            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.DetournayPhase, Is.EqualTo(DetournayDrillingPhase.PhaseII));
            Assert.That(result.Snapshot.ScaledContactWeight, Is.EqualTo(expectedContactWeight).Within(1.0e-9));
            Assert.That(result.Snapshot.DepthOfCutPerRevolution, Is.EqualTo(expectedDepthOfCut).Within(1.0e-15));
        }

        [Test]
        public void StribeckContactTorqueFallsFromLowToHighAngularSpeed()
        {
            DetournayBitRockSpecification specification = CreateSpecification();
            DetournayBitRockInteraction slow = new(specification, 1000.0, 1000.0);
            DetournayBitRockInteraction fast = new(specification, 1000.0, 1000.0);
            const double weightOnBit = 8000.0;

            BitRockStepResult slowResult = slow.Advance(0.01, 1000.0, 0.0, 0.2, weightOnBit);
            BitRockStepResult fastResult = fast.Advance(0.01, 1000.0, 0.0, 10.0, weightOnBit);

            Assert.That(slowResult.IsSuccess && fastResult.IsSuccess, Is.True);
            Assert.That(slowResult.Snapshot.SlidingFrictionCoefficient,
                Is.GreaterThan(fastResult.Snapshot.SlidingFrictionCoefficient));
            Assert.That(slowResult.Snapshot.ScaledContactTorque,
                Is.GreaterThan(fastResult.Snapshot.ScaledContactTorque));
        }

        [Test]
        public void ZeroAndReverseRotationDoNotDrillAndTorqueSignIsRegularized()
        {
            DetournayBitRockSpecification specification = CreateSpecification();
            DetournayBitRockInteraction stopped = new(specification, 1000.0, 1000.0);
            DetournayBitRockInteraction reverse = new(specification, 1000.0, 1000.0);

            BitRockStepResult zero = stopped.Advance(0.01, 1000.0, 0.0, 0.0, 8000.0);
            BitRockStepResult negative = reverse.Advance(0.01, 1000.0, 0.0, -10.0, 8000.0);

            Assert.That(zero.Snapshot.RateOfPenetration, Is.Zero);
            Assert.That(zero.Snapshot.ReactionTorque, Is.Zero);
            Assert.That(negative.Snapshot.RateOfPenetration, Is.Zero);
            Assert.That(negative.Snapshot.ReactionTorque, Is.GreaterThan(0.0));
        }

        [Test]
        public void InvalidStribeckOrderingIsRejected()
        {
            ValidationResult result = (CreateSpecification() with
            {
                StaticFrictionCoefficient = 0.2,
                KineticFrictionCoefficient = 0.3
            }).Validate();

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Issues.Any(issue => issue.Code == "DETOURNAY_STRIBECK"), Is.True);
        }

        [Test]
        public void PhaseThreeOnsetCannotPrecedePhaseTwo()
        {
            DetournayBitRockSpecification specification = CreateSpecification();

            ValidationResult result = (specification with
            {
                MaximumDepthOfCutPerRevolution = 0.5 * specification.PhaseTransitionDepthOfCut
            }).Validate();

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Issues.Any(issue => issue.Code == "DETOURNAY_NUMERICAL_OPTIONS"), Is.True);
        }

        private static DetournayBitRockSpecification CreateSpecification() => new(
            BitDiameter: 0.2,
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
            ContactTolerance: 1.0e-6);

        private static string JoinIssues(ValidationResult result) => string.Join(
            Environment.NewLine,
            result.Issues.Select(issue => $"{issue.Code}: {issue.Message}"));
    }
}

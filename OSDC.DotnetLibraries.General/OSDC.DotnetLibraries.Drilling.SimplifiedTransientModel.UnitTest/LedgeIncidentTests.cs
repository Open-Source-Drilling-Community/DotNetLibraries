namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest
{
    [TestFixture]
    public class LedgeIncidentTests
    {
        [Test]
        public void DownwardContactProducesUpwardReactionAndNoErosionWithoutRotation()
        {
            LedgeIncidentModel model = CreateModel(LedgeDirection.Downward, 99.9);

            LedgeIncidentLoads loads = model.Advance(0.1, 100.0, 0.1, 0.0);
            LedgeIncidentSnapshot snapshot = model.GetSnapshot();

            Assert.That(loads.AxialForce, Is.LessThan(0.0));
            Assert.That(loads.Torque, Is.Zero);
            Assert.That(snapshot.EngagedDirection, Is.EqualTo(LedgeDirection.Downward));
            Assert.That(snapshot.ErodedFraction, Is.Zero.Within(1.0e-12));
        }

        [Test]
        public void UpwardContactProducesDownwardReactionAndNoErosionWithoutRotation()
        {
            LedgeIncidentModel model = CreateModel(LedgeDirection.Upward, 100.1);

            LedgeIncidentLoads loads = model.Advance(0.1, 100.0, -0.1, 0.0);

            Assert.That(loads.AxialForce, Is.GreaterThan(0.0));
            Assert.That(loads.Torque, Is.Zero);
            Assert.That(model.GetSnapshot().EngagedDirection, Is.EqualTo(LedgeDirection.Upward));
        }

        [Test]
        public void RotationProducesOpposingTorqueAndPermanentPartialErosion()
        {
            LedgeIncidentModel model = CreateModel(LedgeDirection.Downward, 99.9);
            model.Advance(0.1, 100.0, 0.1, 0.0);

            LedgeIncidentLoads loads = model.Advance(0.1, 100.01, 0.0, 10.0);
            LedgeIncidentSnapshot eroded = model.GetSnapshot();
            model.Advance(0.1, 99.99, -0.1, 0.0);
            LedgeIncidentSnapshot released = model.GetSnapshot();

            Assert.That(loads.Torque, Is.LessThan(0.0));
            Assert.That(eroded.ErodedFraction, Is.GreaterThan(0.0));
            Assert.That(released.IsEngaged, Is.False);
            Assert.That(released.ErodedFraction, Is.EqualTo(eroded.ErodedFraction).Within(1.0e-12));
        }

        [Test]
        public void UpwardCuttingErodesLessThanDownwardCuttingByDefault()
        {
            LedgeIncidentModel downward = CreateModel(LedgeDirection.Downward, 99.9);
            downward.Advance(0.1, 100.0, 0.1, 0.0);
            downward.Advance(0.1, 100.01, 0.0, 10.0);

            LedgeIncidentModel upward = CreateModel(LedgeDirection.Upward, 100.1);
            upward.Advance(0.1, 100.0, -0.1, 0.0);
            upward.Advance(0.1, 99.99, 0.0, 10.0);

            Assert.That(downward.GetSnapshot().ErodedFraction,
                Is.GreaterThan(upward.GetSnapshot().ErodedFraction));
        }

        [Test]
        public void RestoreStateRewindsErosionAndEngagementExactly()
        {
            LedgeIncidentModel model = CreateModel(LedgeDirection.Downward, 99.9);
            model.Advance(0.1, 100.0, 0.1, 0.0);
            object checkpoint = model.CaptureState();
            LedgeIncidentSnapshot expected = model.GetSnapshot();

            model.Advance(0.1, 100.01, 0.0, 10.0);
            model.RestoreState(checkpoint);

            Assert.That(model.GetSnapshot(), Is.EqualTo(expected));
        }

        [Test]
        public void InvalidPhysicalParametersAreRejected()
        {
            LedgeIncidentOptions options = new(
                100.0,
                ContactStiffness: -1.0,
                ErosionResistance: 0.0,
                UpwardCuttingEfficiency: 0.0);

            ValidationResult result = options.Validate(200.0);

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Issues.Select(issue => issue.Code),
                Does.Contain("LEDGE_CONTACT").And.Contain("LEDGE_EROSION").And.Contain("LEDGE_EFFICIENCY"));
        }

        private static LedgeIncidentModel CreateModel(LedgeDirection direction, double initialBitDepth) =>
            new(new LedgeIncidentOptions(100.0, direction), initialBitDepth, 0.0);
    }
}

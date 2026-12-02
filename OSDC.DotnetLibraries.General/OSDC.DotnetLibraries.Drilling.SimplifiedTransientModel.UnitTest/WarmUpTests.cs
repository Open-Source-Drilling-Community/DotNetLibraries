namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest
{
    [TestFixture]
    public class WarmUpTests
    {
        [Test]
        public void CompleteSequencePerformsPickUpOvertravelReturnAndFinalDwell()
        {
            WarmUpSpecification options = new(
                RampDuration: 0.2,
                HydraulicDwellWindow: 0.2,
                TorqueDwellWindow: 0.2,
                StoppedDwellWindow: 0.2,
                HookLoadDwellWindow: 0.2,
                FinalDwellWindow: 0.2,
                MaximumDuration: 10.0,
                PickUpAxialVelocity: -0.1,
                SlackOffAxialVelocity: 0.1,
                MinimumPickUpDisplacement: 0.02,
                ReturnPositionTolerance: 1.0e-6,
                PickUpOvertravelFactor: 1.5);
            WarmUpStateMachine machine = new(options, new WarmUpTargets(0.01, 5.0));
            WarmUpObservation observation = new(1000.0, 100.0, 2.0e6, 1.8e6, 1.5e6, 0.01, 0.01);
            HashSet<WarmUpPhase> visited = new();
            double mostNegativeDisplacement = 0.0;

            WarmUpStatus status = machine.GetStatus();
            for (int index = 0; index < 200 && !status.IsComplete; index++)
            {
                visited.Add(status.Phase);
                status = machine.Observe(0.1, observation);
                mostNegativeDisplacement = System.Math.Min(mostNegativeDisplacement, status.TopDisplacement);
            }

            Assert.That(status.Validation.IsValid, Is.True, JoinIssues(status.Validation));
            Assert.That(status.IsComplete, Is.True);
            Assert.That(visited, Does.Contain(WarmUpPhase.HydraulicDwell));
            Assert.That(visited, Does.Contain(WarmUpPhase.TorqueDwell));
            Assert.That(visited, Does.Contain(WarmUpPhase.PickUp));
            Assert.That(visited, Does.Contain(WarmUpPhase.PickUpOvertravel));
            Assert.That(visited, Does.Contain(WarmUpPhase.SlackOffReturn));
            Assert.That(status.StablePickUpDisplacement, Is.Not.Null);
            Assert.That(-mostNegativeDisplacement,
                Is.GreaterThanOrEqualTo(1.5 * status.StablePickUpDisplacement!.Value - 1.0e-12));
            Assert.That(status.TopDisplacement, Is.Zero.Within(options.ReturnPositionTolerance));
        }

        [Test]
        public void DisabledConditioningSkipsFlowRotationAndTravelPhases()
        {
            WarmUpSpecification options = new(
                RampDuration: 0.1,
                FinalDwellWindow: 0.2,
                MaximumDuration: 2.0,
                EnableHydraulicConditioning: false,
                EnableMechanicalConditioning: false);
            WarmUpStateMachine machine = new(options, new WarmUpTargets(0.01, 5.0));
            WarmUpObservation observation = new(0.0, 0.0, 1.0e5, 1.0e5, 1.0e5, 0.0, 0.0);
            WarmUpStatus status = machine.GetStatus();

            while (!status.IsComplete && status.Validation.IsValid)
            {
                Assert.That(status.Phase, Is.EqualTo(WarmUpPhase.FinalDwell));
                status = machine.Observe(0.1, observation);
            }

            Assert.That(status.IsComplete, Is.True);
            Assert.That(status.TopDisplacement, Is.Zero);
        }

        private static string JoinIssues(ValidationResult result) => string.Join(
            Environment.NewLine,
            result.Issues.Select(issue => $"{issue.Code}: {issue.Message}"));
    }
}

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest
{
    [TestFixture]
    public class ExecutionPlanTests
    {
        [Test]
        public void DisabledHydraulicsRejectsTransientCuttings()
        {
            SimulationExecutionPlan plan = new(
                MechanicalDynamicsMode.Transient,
                HydraulicDynamicsMode.Disabled,
                CuttingsTransportMode.Transient,
                HeatTransferExecutionMode.FixedProfiles,
                BitRockExecutionMode.Mse,
                false,
                false);

            ValidationResult result = plan.ValidateCompatibility();

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Issues.Any(issue =>
                issue.Code == "EXECUTION_DISABLED_HYDRAULICS_TRANSIENT_CUTTINGS"), Is.True);
        }

        [Test]
        public void DisabledHydraulicsAllowsSteadyCuttingsWithExplicitOneWayWarnings()
        {
            SimulationExecutionPlan plan = new(
                MechanicalDynamicsMode.Transient,
                HydraulicDynamicsMode.Disabled,
                CuttingsTransportMode.SteadySlip,
                HeatTransferExecutionMode.Transient,
                BitRockExecutionMode.DetournayStribeck,
                true,
                true);

            ValidationResult result = plan.ValidateCompatibility();

            Assert.That(result.IsValid, Is.True);
            Assert.That(result.Issues.All(issue => issue.Severity == ValidationSeverity.Warning), Is.True);
            Assert.That(result.Issues.Any(issue =>
                issue.Code == "EXECUTION_DISABLED_HYDRAULICS_TRANSIENT_HEAT"), Is.True);
            Assert.That(result.Issues.Any(issue =>
                issue.Code == "EXECUTION_DISABLED_HYDRAULICS_FIXED_DOMAIN"), Is.True);
            Assert.That(result.Issues.Any(issue =>
                issue.Code == "EXECUTION_DISABLED_HYDRAULICS_SUB_BIT_GEL"), Is.True);
        }

        [Test]
        public void CompatibilityMatrixRejectsOnlyTransientCuttingsWithDisabledHydraulics()
        {
            foreach (MechanicalDynamicsMode mechanics in Enum.GetValues<MechanicalDynamicsMode>())
            foreach (HydraulicDynamicsMode hydraulics in Enum.GetValues<HydraulicDynamicsMode>())
            foreach (CuttingsTransportMode cuttings in Enum.GetValues<CuttingsTransportMode>())
            foreach (HeatTransferExecutionMode heat in Enum.GetValues<HeatTransferExecutionMode>())
            foreach (BitRockExecutionMode bitRock in Enum.GetValues<BitRockExecutionMode>())
            {
                SimulationExecutionPlan plan = new(
                    mechanics, hydraulics, cuttings, heat, bitRock,
                    SubBitGelPressureEnabled: false,
                    FloatValveEnabled: false);

                ValidationResult result = plan.ValidateCompatibility();
                bool expectedValid = hydraulics != HydraulicDynamicsMode.Disabled ||
                    cuttings != CuttingsTransportMode.Transient;

                Assert.That(result.IsValid, Is.EqualTo(expectedValid),
                    $"Unexpected compatibility result for {plan}.");
            }
        }

        [Test]
        public void SteadyHydraulicsRejectsTransientSubBitGelPressure()
        {
            SimulationExecutionPlan plan = new(
                MechanicalDynamicsMode.SteadyState,
                HydraulicDynamicsMode.SteadyState,
                CuttingsTransportMode.SteadySlip,
                HeatTransferExecutionMode.FixedProfiles,
                BitRockExecutionMode.Mse,
                SubBitGelPressureEnabled: true,
                FloatValveEnabled: true);

            ValidationResult result = plan.ValidateCompatibility();

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Issues.Any(issue =>
                issue.Code == "HYDRAULIC_STEADY_SUB_BIT_GEL"), Is.True);
        }
    }
}

using OSDC.DotnetLibraries.Drilling.Rheology;
using Simplified = OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel;

namespace OSDC.DotnetLibraries.Drilling.Rheology.UnitTest;

/// <summary>Tests of <see cref="ConduitFrictionMethod.ApparentPowerLaw"/>.</summary>
public class ApparentPowerLawTests
{
    private static readonly Conduit Pipe = Conduit.Pipe(0.1086);
    private static readonly Conduit Annulus = Conduit.Annulus(0.2159, 0.127);

    private static ConduitFlow Flow(IRheologicalLaw law, Conduit conduit, double density, double velocity, double roughness = 0.0) =>
        ConduitFriction.Evaluate(new ExactLaminarFlowCurve(law, conduit.Shape), conduit, density, velocity, roughness,
            ConduitFrictionMethod.ApparentPowerLaw);

    [Test]
    public void ReproducesHerschelBulkleyWallLossOfTheSimplifiedTransientModel()
    {
        Assert.Multiple(() =>
        {
            foreach (double yieldStress in new[] { 0.0, 2.0, 8.0, 20.0 })
                foreach (double consistency in new[] { 0.01, 0.1, 0.4, 1.5 })
                    foreach (double index in new[] { 0.3, 0.5, 0.65, 0.8, 1.0 })
                        foreach (Conduit conduit in new[] { Pipe, Annulus })
                        {
                            IRheologicalLaw law = yieldStress == 0.0
                                ? (index == 1.0 ? new NewtonianLaw(consistency) : new PowerLaw(consistency, index))
                                : (index == 1.0 ? new BinghamPlasticLaw(yieldStress, consistency) : new HerschelBulkleyLaw(yieldStress, consistency, index));
                            var reference = conduit.Shape == ConduitShape.Pipe ? Simplified.HydraulicConduit.CircularPipe : Simplified.HydraulicConduit.ConcentricAnnulus;
                            for (double velocity = 0.01; velocity < 10.0; velocity *= 1.1)
                            {
                                ConduitFlow flow = Flow(law, conduit, 1400.0, velocity, 4.6e-5);
                                Simplified.HydraulicLossResult expected = Simplified.HerschelBulkleyWallLoss.Evaluate(reference, 1400.0, yieldStress, consistency,
                                    index, conduit.HydraulicDiameter, velocity);
                                string at = $"τy = {yieldStress}, K = {consistency}, n = {index}, {conduit.Shape}, v = {velocity}";
                                Assert.That(flow.PressureGradient, Is.EqualTo(expected.PressureGradient).Within(1e-12).Percent, at);
                                Assert.That(flow.ReynoldsNumber, Is.EqualTo(expected.GeneralizedReynoldsNumber).Within(1e-12).Percent, at);
                                Assert.That(flow.Regime.ToString(), Is.EqualTo(expected.Regime.ToString()), at);
                            }
                        }
        });
    }

    [Test]
    public void PowerLawLaminarFlowIsThatOfTheFlowCurve()
    {
        // For a power law the apparent power law is the law itself, so laminar flow is exact
        var law = new PowerLaw(0.5, 0.6);
        foreach (Conduit conduit in new[] { Pipe, Annulus })
        {
            var curve = new ExactLaminarFlowCurve(law, conduit.Shape);
            foreach (double velocity in new[] { 0.05, 0.3, 1.0 })
            {
                ConduitFlow flow = Flow(law, conduit, 1200.0, velocity);
                Assert.That(flow.Regime, Is.EqualTo(FlowRegime.Laminar));
                Assert.That(flow.PressureGradient, Is.EqualTo(4.0 * curve.WallShearStress(conduit.NominalShearRate(velocity)) / conduit.HydraulicDiameter).Within(1e-9).Percent);
                Assert.That(flow.FlowBehaviourIndex, Is.EqualTo(0.6));
            }
        }
    }

    [Test]
    public void RobertsonStiffWithoutShiftIsAPowerLaw()
    {
        // Laws outside the Herschel–Bulkley family take n as the local slope of the law, which for τ = A·γ̇^B is B
        foreach (Conduit conduit in new[] { Pipe, Annulus })
            for (double velocity = 0.02; velocity < 8.0; velocity *= 1.3)
                Assert.That(Flow(new RobertsonStiffLaw(0.5, 0.6, 0.0), conduit, 1300.0, velocity).PressureGradient,
                    Is.EqualTo(Flow(new PowerLaw(0.5, 0.6), conduit, 1300.0, velocity).PressureGradient).Within(1e-9).Percent, $"{conduit.Shape}, v = {velocity}");
    }

    [Test]
    public void IsOddZeroAtRestAndIgnoresTheRoughness()
    {
        var law = new HerschelBulkleyLaw(6.0, 0.4, 0.65);
        Assert.That(Flow(law, Pipe, 1400.0, 0.0).PressureGradient, Is.EqualTo(0.0));
        foreach (Conduit conduit in new[] { Pipe, Annulus })
            foreach (double velocity in new[] { 0.1, 2.5, 5.0 })
            {
                ConduitFlow flow = Flow(law, conduit, 1400.0, velocity);
                Assert.That(Flow(law, conduit, 1400.0, -velocity).PressureGradient, Is.EqualTo(-flow.PressureGradient));
                Assert.That(Flow(law, conduit, 1400.0, velocity, 1e-3).PressureGradient, Is.EqualTo(flow.PressureGradient));
                Assert.That(flow.WallShearStress, Is.EqualTo(flow.PressureGradient * conduit.HydraulicDiameter / 4.0).Within(1e-12).Percent);
            }
    }

    [Test]
    public void TurbulenceWeightIsLinearBetweenTheGuillotLimits()
    {
        var law = new HerschelBulkleyLaw(6.0, 0.4, 0.65);
        for (double velocity = 0.5; velocity < 6.0; velocity *= 1.05)
        {
            ConduitFlow flow = Flow(law, Annulus, 1400.0, velocity);
            double low = ConduitFriction.ReynoldsNumberLimitLaminar(0.65), high = ConduitFriction.ReynoldsNumberLimitTurbulent(0.65);
            Assert.That(flow.TurbulenceWeight, Is.EqualTo(Math.Clamp((flow.ReynoldsNumber - low) / (high - low), 0.0, 1.0)).Within(1e-12), $"v = {velocity}");
        }
    }

    [Test]
    public void QuemadaGivesAFiniteFrictionThatRisesWithTheFlowRateInAPipe()
    {
        var law = new QuemadaLaw(0.01, 20.0, 0.8, 0.2);
        double previous = 0.0;
        for (double velocity = 0.01; velocity < 8.0; velocity *= 1.1)
        {
            double gradient = Flow(law, Pipe, 1300.0, velocity).PressureGradient;
            Assert.That(double.IsFinite(gradient) && gradient > previous, $"v = {velocity}: {gradient}");
            previous = gradient;
        }
    }
}

using OSDC.DotnetLibraries.Drilling.Rheology;
using OSDC.DotnetLibraries.General.Common;

namespace OSDC.DotnetLibraries.Drilling.Rheology.UnitTest;

/// <summary>
/// Regimes, Dodge–Metzner and the transition blend. Ported from commonlib's <c>PipeFrictionTest</c> and
/// <c>AnnulusFrictionTest</c> (December 2026), with the same pipe (D = 0.1 m) and annulus (0.2 m by 0.1 m).
/// </summary>
public class ConduitFrictionTests
{
    private const double Density = 1000.0;
    private static readonly Conduit Pipe = Conduit.Pipe(0.1);
    private static readonly Conduit Annulus = Conduit.Annulus(0.2, 0.1);

    /// <summary>0.1 to 10 m/s in steps of 0.1 m/s.</summary>
    private static readonly double[] SweepVelocities = Enumerable.Range(1, 100).Select(i => 0.1 * i).ToArray();

    private static ConduitFlow Flow(IRheologicalLaw law, Conduit conduit, double velocity, double roughness = 0.0) =>
        ConduitFriction.Evaluate(new ExactLaminarFlowCurve(law, conduit.Shape), conduit, Density, velocity, roughness);

    private static double DodgeMetznerResidual(double lambda, double re, double m)
    {
        double f = lambda / 4.0;
        return 1.0 / Math.Sqrt(f) + 0.4 / Math.Pow(m, 1.2) - 4.0 / Math.Pow(m, 0.75) * Math.Log10(re * Math.Pow(f, 1.0 - m / 2.0));
    }

    [Test]
    public void DodgeMetznerSolvesTheEquationAndIsPositive()
    {
        foreach (double m in new[] { 0.005, 0.01, 0.05, 0.1, 0.2, 0.4, 0.6, 0.8, 1.0, 1.2, 1.8 })
        {
            double mUsed = Math.Max(m, ConduitFriction.MinimumDodgeMetznerFlowBehaviourIndex);
            foreach (double re in new[] { 1000.0, 3000.0, 4000.0, 6000.0, 1e4, 1e5, 1e6, 1e7 })
            {
                double lambda = ConduitFriction.DarcyFrictionFactor(re, m);
                Assert.That(lambda > 0 && double.IsFinite(lambda), $"m = {m}, Re = {re}: {lambda}");
                Assert.That(DodgeMetznerResidual(lambda, re, mUsed), Is.EqualTo(0.0).Within(1e-9), $"m = {m}, Re = {re}");
            }
        }
    }

    [Test]
    public void DodgeMetznerDoesNotDecreaseWithFlowIndex()
    {
        foreach (double re in new[] { 4000.0, 1e4, 3e4, 1e5, 1e6, 1e7 })
        {
            double previous = 0.0;
            foreach (double m in new[] { 0.001, 0.005, 0.01, 0.02, 0.05, 0.1, 0.2, 0.3, 0.4, 0.6, 0.8, 1.0, 1.2, 1.5 })
            {
                double lambda = ConduitFriction.DarcyFrictionFactor(re, m);
                Assert.That(lambda, Is.GreaterThanOrEqualTo(previous), $"Re = {re}, m = {m}");
                previous = lambda;
            }
        }
    }

    [Test]
    public void DodgeMetznerInvalidInputIsUndefined()
    {
        Assert.That(Numeric.IsUndefined(ConduitFriction.DarcyFrictionFactor(1e5, 0.0)));
        Assert.That(Numeric.IsUndefined(ConduitFriction.DarcyFrictionFactor(1e5, double.NaN)));
        Assert.That(Numeric.IsUndefined(ConduitFriction.DarcyFrictionFactor(1e5, 2.0)));
        Assert.That(Numeric.IsUndefined(ConduitFriction.DarcyFrictionFactor(0.0, 0.6)));
        Assert.That(Numeric.IsUndefined(ConduitFriction.DarcyFrictionFactor(1e5, 0.6, -1e-3)));
    }

    [Test]
    public void RoughnessSolvesTheReedPilehvariEquationAndRaisesTheFriction()
    {
        foreach (double m in new[] { 0.3, 0.6, 1.0 })
        {
            foreach (double re in new[] { 4000.0, 1e5, 1e7 })
            {
                double smooth = ConduitFriction.DarcyFrictionFactor(re, m);
                Assert.That(ConduitFriction.DarcyFrictionFactor(re, m, 0.0), Is.EqualTo(smooth));
                double previous = smooth;
                foreach (double relative in new[] { 1e-5, 1e-4, 1e-3, 1e-2 })
                {
                    double lambda = ConduitFriction.DarcyFrictionFactor(re, m, relative);
                    double f = lambda / 4.0;
                    double rhs = -4.0 * Math.Log10(0.27 * relative +
                        Math.Pow(10.0, 0.1 / Math.Pow(m, 1.2)) * Math.Pow(re * Math.Pow(f, 1.0 - m / 2.0), -1.0 / Math.Pow(m, 0.75)));
                    Assert.That(1.0 / Math.Sqrt(f), Is.EqualTo(rhs).Within(1e-9), $"m = {m}, Re = {re}, ε/D = {relative}");
                    Assert.That(lambda, Is.GreaterThan(previous));
                    previous = lambda;
                }
            }
        }
    }

    [Test]
    public void NewtonianLaminarPipeAndSlotUseTheMetznerReedReynoldsNumber()
    {
        var law = new NewtonianLaw(0.05);
        var pipe = Flow(law, Pipe, 0.5);
        Assert.That(pipe.ReynoldsNumber, Is.EqualTo(Density * 0.5 * 0.1 / 0.05).Within(1e-9).Percent);
        Assert.That(pipe.Regime, Is.EqualTo(FlowRegime.Laminar));
        Assert.That(pipe.PressureGradient, Is.EqualTo(32.0 * 0.05 * 0.5 / 0.01).Within(1e-9).Percent);
        Assert.That(pipe.WallShearStress, Is.EqualTo(pipe.PressureGradient * 0.1 / 4.0).Within(1e-12).Percent);

        var slot = Flow(law, Annulus, 0.5);
        Assert.That(slot.ReynoldsNumber, Is.EqualTo(Density * 0.5 * 0.1 / 0.05).Within(1e-9).Percent);
        Assert.That(slot.PressureGradient, Is.EqualTo(12.0 * 0.05 * 0.5 / 0.0025).Within(1e-9).Percent);
    }

    [Test]
    public void NewtonianTurbulentPipeIsCloseToBlasius()
    {
        const double viscosity = 1e-3, velocity = 2.0; // Re = 2e5
        double lambda = 0.3164 * Math.Pow(Density * velocity * 0.1 / viscosity, -0.25);
        double expected = lambda / 0.1 * 0.5 * Density * velocity * velocity;
        var flow = Flow(new NewtonianLaw(viscosity), Pipe, velocity);
        Assert.That(flow.Regime, Is.EqualTo(FlowRegime.Turbulent));
        Assert.That(flow.PressureGradient, Is.EqualTo(expected).Within(6).Percent);
    }

    [Test]
    public void NewtonianTurbulentAnnulusIsCloseToBlasiusWithTheHydraulicDiameter()
    {
        const double viscosity = 1e-3, velocity = 2.0;
        double lambda = 0.3164 * Math.Pow(Density * velocity * 0.1 / viscosity, -0.25);
        double expected = lambda / 0.1 * 0.5 * Density * velocity * velocity;
        Assert.That(Flow(new NewtonianLaw(viscosity), Annulus, velocity).PressureGradient, Is.EqualTo(expected).Within(6).Percent);
    }

    [Test]
    public void ResultIsOddInVelocityAndZeroAtRest()
    {
        var law = new HerschelBulkleyLaw(5.0, 0.2, 0.6);
        foreach (Conduit conduit in new[] { Pipe, Annulus })
        {
            var rest = Flow(law, conduit, 0.0);
            Assert.That(rest.PressureGradient, Is.EqualTo(0.0));
            Assert.That(rest.WallShearStress, Is.EqualTo(0.0));
            foreach (double velocity in new[] { 0.01, 0.5, 3.0, 8.0 })
            {
                var forward = Flow(law, conduit, velocity);
                var backward = Flow(law, conduit, -velocity);
                Assert.That(backward.PressureGradient, Is.EqualTo(-forward.PressureGradient));
                Assert.That(backward.WallShearStress, Is.EqualTo(-forward.WallShearStress));
                Assert.That(backward.ReynoldsNumber, Is.EqualTo(forward.ReynoldsNumber));
                Assert.That(backward.Regime, Is.EqualTo(forward.Regime));
            }
        }
    }

    [Test]
    public void YieldPressureGradientIsFourTauYOverTheHydraulicDiameter()
    {
        var law = new BinghamPlasticLaw(6.0, 0.02);
        Assert.That(ConduitFriction.YieldPressureGradient(law, Pipe), Is.EqualTo(240.0).Within(1e-12));
        Assert.That(ConduitFriction.YieldPressureGradient(law, Annulus), Is.EqualTo(240.0).Within(1e-12));
        // the laminar gradient tends to it as the velocity tends to zero
        Assert.That(Flow(law, Pipe, 1e-9).PressureGradient, Is.GreaterThan(240.0).And.EqualTo(240.0).Within(0.01).Percent);
    }

    private static void AssertPositiveNotBelowLaminarAndMonotonic(IRheologicalLaw law, Conduit conduit, string where)
    {
        double previous = 0.0;
        foreach (double velocity in SweepVelocities)
        {
            var flow = Flow(law, conduit, velocity);
            string at = $"{where}, v = {velocity}";
            Assert.That(flow.PressureGradient > 0 && double.IsFinite(flow.PressureGradient), $"{at}: {flow.PressureGradient}");
            Assert.That(flow.PressureGradient, Is.GreaterThanOrEqualTo(flow.LaminarPressureGradient), at);
            Assert.That(flow.PressureGradient, Is.GreaterThanOrEqualTo(previous), at);
            previous = flow.PressureGradient;
        }
    }

    [Test]
    public void HerschelBulkleyPipeIsPositiveNotBelowLaminarAndMonotonic()
    {
        foreach (double tauY in new[] { 0.0, 0.5, 2.0, 5.0, 10.0, 20.0 })
        foreach (double k in new[] { 0.001, 0.01, 0.1, 1.0 })
        foreach (double n in new[] { 0.3, 0.6, 0.9 })
        {
            AssertPositiveNotBelowLaminarAndMonotonic(new HerschelBulkleyLaw(tauY, k, n), Pipe, $"τy = {tauY}, K = {k}, n = {n}");
        }
    }

    [Test]
    public void HerschelBulkleyAnnulusIsPositiveNotBelowLaminarAndMonotonic()
    {
        // NORCE Models main gave 893.48 Pa/m at 4 m/s and 860.29 Pa/m at 8 m/s for this fluid in this annulus
        var plastic = new HerschelBulkleyLaw(20.0, 0.01, 0.3);
        Assert.That(Flow(plastic, Annulus, 8.0).PressureGradient, Is.GreaterThan(Flow(plastic, Annulus, 4.0).PressureGradient));

        foreach (double tauY in new[] { 0.0, 0.5, 2.0, 10.0, 20.0 })
        foreach (double k in new[] { 0.001, 0.01, 0.1 })
        foreach (double n in new[] { 0.3, 0.6, 0.9 })
        {
            AssertPositiveNotBelowLaminarAndMonotonic(new HerschelBulkleyLaw(tauY, k, n), Annulus, $"τy = {tauY}, K = {k}, n = {n}");
        }
    }

    [Test]
    public void RobertsonStiffPipeAndAnnulusArePositiveNotBelowLaminarAndMonotonic()
    {
        foreach (double a in new[] { 0.001, 0.01, 0.1 })
        foreach (double b in new[] { 0.3, 0.6, 0.9 })
        foreach (double c in new[] { 0.0, 10.0, 1000.0, 1e5 })
        {
            var law = new RobertsonStiffLaw(a, b, c);
            AssertPositiveNotBelowLaminarAndMonotonic(law, Pipe, $"pipe A = {a}, B = {b}, C = {c}");
            AssertPositiveNotBelowLaminarAndMonotonic(law, Annulus, $"annulus A = {a}, B = {b}, C = {c}");
        }
    }

    [Test]
    public void QuemadaPipeAndAnnulusArePositiveNotBelowLaminarAndMonotonic()
    {
        foreach (var law in new[] { new QuemadaLaw(0.01, 20.0, 0.8, 0.2), new QuemadaLaw(0.005, 25.0, 0.5, 0.0) })
        {
            AssertPositiveNotBelowLaminarAndMonotonic(law, Pipe, $"pipe {law}");
            AssertPositiveNotBelowLaminarAndMonotonic(law, Annulus, $"annulus {law}");
        }
    }

    [Test]
    public void RoughWallsAreMonotonicAndNotBelowSmoothWalls()
    {
        var law = new HerschelBulkleyLaw(5.0, 0.05, 0.6);
        double previous = 0.0;
        foreach (double velocity in SweepVelocities)
        {
            var rough = Flow(law, Pipe, velocity, 4.6e-5);
            Assert.That(rough.PressureGradient, Is.GreaterThanOrEqualTo(Flow(law, Pipe, velocity).PressureGradient));
            Assert.That(rough.PressureGradient, Is.GreaterThanOrEqualTo(previous));
            previous = rough.PressureGradient;
        }
    }

    [Test]
    public void PipeTransitionIsContinuousAtBothReynoldsLimits()
    {
        // water-like fluid: the transition lies between about 0.02 and 0.04 m/s; steps of 0.1 mm/s must not jump by 3 %
        var law = new NewtonianLaw(1e-3);
        double previous = Flow(law, Pipe, 0.01).PressureGradient;
        var regimes = new HashSet<FlowRegime>();
        for (double velocity = 0.0101; velocity <= 0.06; velocity += 1e-4)
        {
            var flow = Flow(law, Pipe, velocity);
            regimes.Add(flow.Regime);
            Assert.That(flow.PressureGradient, Is.GreaterThanOrEqualTo(previous).And.LessThanOrEqualTo(previous * 1.03), $"v = {velocity}");
            previous = flow.PressureGradient;
        }
        Assert.That(regimes, Is.EquivalentTo(new[] { FlowRegime.Laminar, FlowRegime.Transitional, FlowRegime.Turbulent }));
    }

    [Test]
    public void TabulatedAndExactCurvesGiveTheSameFriction()
    {
        var law = new HerschelBulkleyLaw(8.0, 0.2, 0.55);
        foreach (Conduit conduit in new[] { Pipe, Annulus })
        {
            var exact = new ExactLaminarFlowCurve(law, conduit.Shape);
            var table = new TabulatedLaminarFlowCurve(law, conduit.Shape);
            foreach (double velocity in SweepVelocities)
            {
                double a = ConduitFriction.Evaluate(exact, conduit, Density, velocity).PressureGradient;
                double b = ConduitFriction.Evaluate(table, conduit, Density, velocity).PressureGradient;
                Assert.That(b, Is.EqualTo(a).Within(1e-4).Percent, $"{conduit.Shape}, v = {velocity}");
            }
        }
    }

    [Test]
    public void InvalidArgumentsAreRejected()
    {
        var curve = new ExactLaminarFlowCurve(new NewtonianLaw(1e-3), ConduitShape.Pipe);
        Assert.Throws<ArgumentException>(() => ConduitFriction.Evaluate(curve, Annulus, Density, 1.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ConduitFriction.Evaluate(curve, Pipe, 0.0, 1.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ConduitFriction.Evaluate(curve, Pipe, Density, 1.0, -1.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Conduit.Pipe(0.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Conduit.Annulus(0.1, 0.1));
    }

    [Test]
    public void FlowBeyondTheDodgeMetznerRangeKeepsTheLaminarGradient()
    {
        // A strongly shear-thickening power law, n = 2.5: n′ = 2.5 everywhere and Dodge–Metzner does not apply
        var law = new PowerLaw(1e-5, 2.5);
        Assert.Multiple(() =>
        {
            foreach (Conduit conduit in new[] { Pipe, Annulus })
                foreach (double velocity in new[] { 0.5, 3.0, 10.0 })
                {
                    ConduitFlow flow = Flow(law, conduit, velocity);
                    Assert.That(flow.ReynoldsNumber, Is.GreaterThan(ConduitFriction.ReynoldsNumberLimitTurbulent(2.5)), $"{conduit.Shape}, u = {velocity}");
                    Assert.That(flow.PressureGradient, Is.EqualTo(flow.LaminarPressureGradient), $"{conduit.Shape}, u = {velocity}");
                    Assert.That(flow.Regime, Is.EqualTo(FlowRegime.Laminar), $"{conduit.Shape}, u = {velocity}");
                }
            Assert.That(ConduitFriction.NonLaminarPressureGradient(100.0, 1e5, 2.0, 0.1, Density, 3.0), Is.EqualTo(100.0));
        });
    }
}

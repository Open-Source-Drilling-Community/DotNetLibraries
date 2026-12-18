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

    private static ConduitFlow Flow(IRheologicalLaw law, Conduit conduit, double velocity, double roughness = 0.0,
        ConduitFrictionMethod method = ConduitFrictionMethod.ReedPilehvari) =>
        ConduitFriction.Evaluate(new ExactLaminarFlowCurve(law, conduit.Shape), conduit, Density, velocity, roughness, method);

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
    public void DodgeMetznerSolvesTheEquationOverTheWholeRange()
    {
        // Since 1.4.2 Newton's method starts from the Hanks–Ricks estimate without a bracket found first. It must converge
        // everywhere, also far outside the drilling range, where 1.4.1 sometimes did not find the root
        const double ln10 = 2.302585092994046;
        foreach (double m in new[] { 0.1, 0.3, 0.65, 1.0, 1.5, 1.95 })
        {
            foreach (double relative in new[] { 0.0, 1e-4, 1e-2, 1.0, 3.6 })
            {
                for (double re = 0.25; re < 1e9; re *= 3.0)
                {
                    double lambda = ConduitFriction.DarcyFrictionFactor(re, m, relative);
                    Assert.That(lambda > 0 && double.IsFinite(lambda), $"m = {m}, ε/D = {relative}, Re = {re}: {lambda}");
                    // 1/√f with f = λ/4; E(x) in logarithms, since x can be far from 1 here
                    double x = 2.0 / Math.Sqrt(lambda);
                    double e = Math.Exp(0.1 / Math.Pow(m, 1.2) * ln10 - Math.Log(re) / Math.Pow(m, 0.75) + (2.0 - m) / Math.Pow(m, 0.75) * Math.Log(x));
                    double residual = x + 4.0 * Math.Log10(0.27 * relative + e);
                    Assert.That(residual, Is.EqualTo(0.0).Within(1e-9 * Math.Max(1.0, x)), $"m = {m}, ε/D = {relative}, Re = {re}");
                }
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
    public void FlowIndexIsRaisedToOneTenthInTheTurbulentAndTransitionalFactors()
    {
        Assert.That(ConduitFriction.MinimumDodgeMetznerFlowBehaviourIndex, Is.EqualTo(0.1));
        foreach (double re in new[] { 4000.0, 1e4, 1e5 })
        {
            // Below the floor the factor is the one at the floor; between 0.1 and 0.2 it is not raised (up to 1.4.0 it was)
            Assert.That(ConduitFriction.DarcyFrictionFactor(re, 0.05), Is.EqualTo(ConduitFriction.DarcyFrictionFactor(re, 0.1)));
            Assert.That(ConduitFriction.DarcyFrictionFactor(re, 0.15), Is.LessThan(ConduitFriction.DarcyFrictionFactor(re, 0.2)));
            Assert.That(ConduitFriction.DarcyFrictionFactor(re, 0.15), Is.GreaterThan(ConduitFriction.DarcyFrictionFactor(re, 0.1)));
            Assert.That(ConduitFriction.ReedPilehvariDarcyFrictionFactor(re, 0.05), Is.EqualTo(ConduitFriction.ReedPilehvariDarcyFrictionFactor(re, 0.1)));
            Assert.That(ConduitFriction.ReedPilehvariDarcyFrictionFactor(re, 0.15), Is.LessThan(ConduitFriction.ReedPilehvariDarcyFrictionFactor(re, 0.2)));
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

        var slot = Flow(law, Annulus, 0.5, 0.0, ConduitFrictionMethod.HydraulicDiameter);
        Assert.That(slot.ReynoldsNumber, Is.EqualTo(Density * 0.5 * 0.1 / 0.05).Within(1e-9).Percent);
        Assert.That(slot.PressureGradient, Is.EqualTo(12.0 * 0.05 * 0.5 / 0.0025).Within(1e-9).Percent);

        // Reed–Pilehvari: the Reynolds number of the slot is 2/3 of the one on the hydraulic diameter
        slot = Flow(law, Annulus, 0.5);
        Assert.That(slot.ReynoldsNumber, Is.EqualTo(2.0 / 3.0 * Density * 0.5 * 0.1 / 0.05).Within(1e-9).Percent);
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
        Assert.That(Flow(new NewtonianLaw(viscosity), Annulus, velocity, 0.0, ConduitFrictionMethod.HydraulicDiameter).PressureGradient,
            Is.EqualTo(expected).Within(6).Percent);
    }

    /// <summary>
    /// Reed–Pilehvari: Blasius with the Reynolds number on the "equivalent diameter" 2/3·Dh of Jones and Leung (1981). With
    /// Dodge–Metzner, which falls less steeply with Re than Blasius at Re = 2·10⁵, it is 8 % above the result on the hydraulic diameter.
    /// </summary>
    [Test]
    public void NewtonianTurbulentAnnulusIsCloseToBlasiusWithTheEquivalentDiameter()
    {
        const double viscosity = 1e-3, velocity = 2.0;
        double lambda = 0.3164 * Math.Pow(2.0 / 3.0 * Density * velocity * 0.1 / viscosity, -0.25);
        double expected = lambda / 0.1 * 0.5 * Density * velocity * velocity;
        double gradient = Flow(new NewtonianLaw(viscosity), Annulus, velocity).PressureGradient;
        Assert.That(gradient, Is.EqualTo(expected).Within(6).Percent);
        Assert.That(gradient / Flow(new NewtonianLaw(viscosity), Annulus, velocity, 0.0, ConduitFrictionMethod.HydraulicDiameter).PressureGradient,
            Is.EqualTo(ConduitFriction.DarcyFrictionFactor(2.0 / 3.0 * 2e5, 1.0) / ConduitFriction.DarcyFrictionFactor(2e5, 1.0)).Within(1e-9).Percent);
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
                Assert.That(backward.TurbulenceWeight, Is.EqualTo(forward.TurbulenceWeight));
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
        foreach (ConduitFrictionMethod method in BothMethods)
        {
            AssertPositiveNotBelowLaminarAndMonotonic(law, conduit, method, $"{where}, {method}");
        }
    }

    private static void AssertPositiveNotBelowLaminarAndMonotonic(IRheologicalLaw law, Conduit conduit, ConduitFrictionMethod method, string where)
    {
        double previous = 0.0;
        foreach (double velocity in SweepVelocities)
        {
            var flow = Flow(law, conduit, velocity, 0.0, method);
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
        foreach (ConduitFrictionMethod method in BothMethods)
        foreach (Conduit conduit in new[] { Pipe, Annulus })
        {
            double previous = 0.0;
            foreach (double velocity in SweepVelocities)
            {
                var rough = Flow(law, conduit, velocity, 4.6e-5, method);
                Assert.That(rough.PressureGradient, Is.GreaterThanOrEqualTo(Flow(law, conduit, velocity, 0.0, method).PressureGradient));
                Assert.That(rough.PressureGradient, Is.GreaterThanOrEqualTo(previous));
                previous = rough.PressureGradient;
            }
        }
    }

    [Test]
    public void PipeTransitionIsContinuousAtBothReynoldsLimits()
    {
        // water-like fluid: the transition lies between about 0.02 and 0.04 m/s; steps of 0.1 mm/s must not jump by 3 %
        var law = new NewtonianLaw(1e-3);
        foreach (ConduitFrictionMethod method in BothMethods)
        {
            double previous = Flow(law, Pipe, 0.01, 0.0, method).PressureGradient;
            var regimes = new HashSet<FlowRegime>();
            for (double velocity = 0.0101; velocity <= 0.06; velocity += 1e-4)
            {
                var flow = Flow(law, Pipe, velocity, 0.0, method);
                regimes.Add(flow.Regime);
                Assert.That(flow.PressureGradient, Is.GreaterThanOrEqualTo(previous).And.LessThanOrEqualTo(previous * 1.03), $"{method}, v = {velocity}");
                previous = flow.PressureGradient;
            }
            Assert.That(regimes, Is.EquivalentTo(new[] { FlowRegime.Laminar, FlowRegime.Transitional, FlowRegime.Turbulent }), $"{method}");
        }
    }

    [Test]
    public void TabulatedAndExactCurvesGiveTheSameFriction()
    {
        var law = new HerschelBulkleyLaw(8.0, 0.2, 0.55);
        foreach (Conduit conduit in new[] { Pipe, Annulus })
        {
            var exact = new ExactLaminarFlowCurve(law, conduit.Shape);
            var table = new TabulatedLaminarFlowCurve(law, conduit.Shape);
            foreach (ConduitFrictionMethod method in BothMethods)
            foreach (TurbulentFlowIndexRule rule in BothRules)
            foreach (double velocity in SweepVelocities)
            {
                double a = ConduitFriction.Evaluate(exact, conduit, Density, velocity, 0.0, method, rule).PressureGradient;
                double b = ConduitFriction.Evaluate(table, conduit, Density, velocity, 0.0, method, rule).PressureGradient;
                Assert.That(b, Is.EqualTo(a).Within(1e-4).Percent, $"{conduit.Shape}, {method}, {rule}, v = {velocity}");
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
            foreach (ConduitFrictionMethod method in BothMethods)
            foreach (Conduit conduit in new[] { Pipe, Annulus })
                foreach (double velocity in new[] { 0.5, 3.0, 10.0 })
                {
                    ConduitFlow flow = Flow(law, conduit, velocity, 0.0, method);
                    Assert.That(flow.ReynoldsNumber, Is.GreaterThan(ConduitFriction.ReynoldsNumberLimitTurbulent(2.5)), $"{conduit.Shape}, u = {velocity}");
                    Assert.That(flow.PressureGradient, Is.EqualTo(flow.LaminarPressureGradient), $"{conduit.Shape}, u = {velocity}");
                    Assert.That(flow.Regime, Is.EqualTo(FlowRegime.Laminar), $"{conduit.Shape}, u = {velocity}");
                }
            Assert.That(ConduitFriction.NonLaminarPressureGradient(100.0, 1e5, 2.0, 0.1, Density, 3.0), Is.EqualTo(100.0));
        });
    }

    private static readonly ConduitFrictionMethod[] BothMethods = { ConduitFrictionMethod.ReedPilehvari, ConduitFrictionMethod.HydraulicDiameter };

    private static readonly TurbulentFlowIndexRule[] BothRules = { TurbulentFlowIndexRule.LaminarWallStress, TurbulentFlowIndexRule.WallStress };

    private static IEnumerable<IRheologicalLaw> LawsWithVaryingFlowIndex()
    {
        yield return new HerschelBulkleyLaw(5.0, 0.106, 0.76);
        yield return new HerschelBulkleyLaw(1.5, 0.05, 0.8);
        yield return new BinghamPlasticLaw(8.0, 0.015);
        yield return new RobertsonStiffLaw(0.2, 0.7, 30.0);
        yield return new QuemadaLaw(0.01, 20.0, 0.8, 0.2);
    }

    /// <summary>
    /// The turbulent Fanning factor fT inside the Churchill blend of the Reed–Pilehvari method, recovered from the blended f:
    /// f1 = (f¹² − fL¹²)^(1/12), fT = (f1⁻⁸ − fTr⁻⁸)^(−1/8). Accurate in turbulent flow, where fL ≪ f and fT ≪ fTr.
    /// </summary>
    private static double UnblendedTurbulentFanningFactor(ConduitFlow flow, double density, double velocity)
    {
        double re = flow.ReynoldsNumber;
        double m = Math.Max(flow.FlowBehaviourIndex, ConduitFriction.MinimumDodgeMetznerFlowBehaviourIndex);
        double laminar = 16.0 / re;
        double transitional = ConduitFriction.ReedPilehvariTransitionCoefficient(m) * re * re;
        double blended = 2.0 * Math.Abs(flow.WallShearStress) / (density * velocity * velocity);
        double intermediate = Math.Pow(Math.Pow(blended, 12.0) - Math.Pow(laminar, 12.0), 1.0 / 12.0);
        return Math.Pow(Math.Pow(intermediate, -8.0) - Math.Pow(transitional, -8.0), -1.0 / 8.0);
    }

    /// <summary>The definition of the rule: n′ and K′ = τw/γ̇N^n′ from the laminar flow curve at the stress of the turbulent flow.</summary>
    [Test]
    public void WallStressRuleSolvesDodgeMetznerWithTheFlowIndexAtTheActualWallStress()
    {
        int checkedPoints = 0;
        foreach (ConduitFrictionMethod method in BothMethods)
        foreach (IRheologicalLaw law in LawsWithVaryingFlowIndex())
        foreach (Conduit conduit in new[] { Pipe, Annulus })
        foreach (double roughness in new[] { 0.0, 5e-5 })
        {
            var curve = new ExactLaminarFlowCurve(law, conduit.Shape);
            foreach (double velocity in SweepVelocities)
            {
                ConduitFlow flow = ConduitFriction.Evaluate(curve, conduit, Density, velocity, roughness, method, TurbulentFlowIndexRule.WallStress);
                if (flow.Regime != FlowRegime.Turbulent || flow.PressureGradient <= flow.LaminarPressureGradient)
                {
                    continue;
                }
                bool reedPilehvari = method == ConduitFrictionMethod.ReedPilehvari;
                double stress = reedPilehvari
                    ? UnblendedTurbulentFanningFactor(flow, Density, velocity) * 0.5 * Density * velocity * velocity
                    : flow.WallShearStress;
                double rate = curve.NominalShearRate(stress);
                double index = Math.Max(curve.FlowBehaviourIndex(rate), ConduitFriction.MinimumWallStressFlowBehaviourIndex);
                double consistency = stress / Math.Pow(rate, index);
                double powerLawStress = consistency * Math.Pow(conduit.NominalShearRate(velocity), index);
                double reynolds = reedPilehvari
                    ? ConduitFriction.ReedPilehvariReynoldsNumber(Density, velocity, powerLawStress)
                    : ConduitFriction.MetznerReedReynoldsNumber(conduit.Shape, Density, velocity, powerLawStress);
                double diameter = reedPilehvari ? ConduitFriction.EffectiveDiameter(conduit.Shape, conduit.HydraulicDiameter, index) : conduit.HydraulicDiameter;
                double lambda = ConduitFriction.DarcyFrictionFactor(reynolds, index, roughness / diameter);
                Assert.That(stress, Is.EqualTo(lambda / 8.0 * Density * velocity * velocity).Within(reedPilehvari ? 1e-6 : 1e-8).Percent,
                    $"{method}, {law}, {conduit.Shape}, v = {velocity}");
                checkedPoints++;
            }
        }
        Assert.That(checkedPoints, Is.GreaterThan(1000));
    }

    [Test]
    public void LaminarWallStressRuleUsesTheFlowIndexOfTheLaminarFlow()
    {
        foreach (IRheologicalLaw law in LawsWithVaryingFlowIndex())
        foreach (Conduit conduit in new[] { Pipe, Annulus })
        foreach (double roughness in new[] { 0.0, 5e-5 })
        {
            var curve = new ExactLaminarFlowCurve(law, conduit.Shape);
            foreach (double velocity in SweepVelocities)
            {
                ConduitFlow flow = ConduitFriction.Evaluate(curve, conduit, Density, velocity, roughness, ConduitFrictionMethod.HydraulicDiameter,
                    TurbulentFlowIndexRule.LaminarWallStress);
                double expected = ConduitFriction.NonLaminarPressureGradient(flow.LaminarPressureGradient, flow.ReynoldsNumber,
                    flow.FlowBehaviourIndex, conduit.HydraulicDiameter, Density, velocity, roughness / conduit.HydraulicDiameter);
                Assert.That(flow.PressureGradient, Is.EqualTo(expected).Within(1e-10).Percent, $"{law}, {conduit.Shape}, v = {velocity}");

                // Reed–Pilehvari: f/fL times the laminar gradient, with ε/Deff from the limited n′
                flow = ConduitFriction.Evaluate(curve, conduit, Density, velocity, roughness, ConduitFrictionMethod.ReedPilehvari,
                    TurbulentFlowIndexRule.LaminarWallStress);
                double m = Math.Max(flow.FlowBehaviourIndex, ConduitFriction.MinimumDodgeMetznerFlowBehaviourIndex);
                double lambda = ConduitFriction.ReedPilehvariDarcyFrictionFactor(flow.ReynoldsNumber, flow.FlowBehaviourIndex,
                    roughness / ConduitFriction.EffectiveDiameter(conduit.Shape, conduit.HydraulicDiameter, m));
                Assert.That(flow.PressureGradient, Is.EqualTo(flow.LaminarPressureGradient * lambda * flow.ReynoldsNumber / 64.0).Within(1e-10).Percent,
                    $"{law}, {conduit.Shape}, v = {velocity}");
            }
        }
    }

    [Test]
    public void ReedPilehvariWithTheLaminarWallStressIsTheDefault()
    {
        var curve = new ExactLaminarFlowCurve(new HerschelBulkleyLaw(5.0, 0.106, 0.76), ConduitShape.Pipe);
        Conduit pipe = Conduit.Pipe(0.1086);
        ConduitFlow standard = ConduitFriction.Evaluate(curve, pipe, 1200.0, 3.8);
        ConduitFlow explicitDefault = ConduitFriction.Evaluate(curve, pipe, 1200.0, 3.8, 0.0, ConduitFrictionMethod.ReedPilehvari);
        ConduitFlow wall = ConduitFriction.Evaluate(curve, pipe, 1200.0, 3.8, 0.0, ConduitFrictionMethod.ReedPilehvari, TurbulentFlowIndexRule.WallStress);
        ConduitFlow version13 = ConduitFriction.Evaluate(curve, pipe, 1200.0, 3.8, 0.0, ConduitFrictionMethod.HydraulicDiameter);
        ConduitFlow hydraulicWall = ConduitFriction.Evaluate(curve, pipe, 1200.0, 3.8, 0.0, ConduitFrictionMethod.HydraulicDiameter, TurbulentFlowIndexRule.WallStress);
        Assert.Multiple(() =>
        {
            Assert.That(standard, Is.EqualTo(explicitDefault));
            // 1427.6 Pa/m is the result of version 1.3.0. In a pipe the methods differ only in the transition, so not at this
            // turbulent flow (Re ≈ 2·10⁴); in an annulus the Reed–Pilehvari friction is higher
            Assert.That(version13.PressureGradient, Is.EqualTo(1427.6).Within(0.1));
            Assert.That(standard.PressureGradient, Is.EqualTo(1427.6).Within(0.1));
            Assert.That(hydraulicWall.PressureGradient, Is.EqualTo(1786.1).Within(0.1));
            Assert.That(wall.PressureGradient, Is.EqualTo(1786.1).Within(0.1));
            Assert.That(wall.Regime, Is.EqualTo(standard.Regime));
            Assert.That(wall.ReynoldsNumber, Is.EqualTo(standard.ReynoldsNumber));
            Assert.That(wall.FlowBehaviourIndex, Is.EqualTo(standard.FlowBehaviourIndex));
            Assert.That(wall.LaminarPressureGradient, Is.EqualTo(standard.LaminarPressureGradient));
        });
    }

    [Test]
    public void BothRulesAgreeForAConstantFlowIndex()
    {
        foreach (ConduitFrictionMethod method in BothMethods)
        foreach (IRheologicalLaw law in new IRheologicalLaw[] { new NewtonianLaw(1e-3), new PowerLaw(0.3, 0.4), new PowerLaw(0.1, 0.7), new PowerLaw(1e-3, 1.2) })
        foreach (Conduit conduit in new[] { Pipe, Annulus })
        foreach (double roughness in new[] { 0.0, 5e-5 })
        {
            var curve = new ExactLaminarFlowCurve(law, conduit.Shape);
            foreach (double velocity in SweepVelocities)
            {
                double[] gradients = BothRules.Select(rule => ConduitFriction.Evaluate(curve, conduit, Density, velocity, roughness, method, rule).PressureGradient).ToArray();
                Assert.That(gradients[0], Is.EqualTo(gradients[1]).Within(1e-8).Percent, $"{method}, {law}, {conduit.Shape}, v = {velocity}");
            }
        }
    }

    /// <summary>
    /// Muds with a high yield stress. With the limit 0.2 on n′ the wall-stress rule has two solutions for them, and the friction
    /// jumps by 46 and 55 % close to 1.9 and 2.5 m/s.
    /// </summary>
    [Test]
    public void FrictionOfHighYieldMudsIsContinuousWithBothRules()
    {
        foreach (var (law, conduit, density) in new[]
        {
            (new BinghamPlasticLaw(6.2, 0.009), Conduit.Pipe(0.1), 1389.0),
            (new BinghamPlasticLaw(9.8, 0.013), Conduit.Annulus(0.368, 0.184), 1744.0),
        })
        {
            var curve = new ExactLaminarFlowCurve(law, conduit.Shape);
            foreach (ConduitFrictionMethod method in BothMethods)
            foreach (TurbulentFlowIndexRule rule in BothRules)
            {
                var regimes = new HashSet<FlowRegime>();
                double previous = ConduitFriction.Evaluate(curve, conduit, density, 1.0, 0.0, method, rule).PressureGradient;
                for (int i = 1; i <= 4000; i++)
                {
                    ConduitFlow flow = ConduitFriction.Evaluate(curve, conduit, density, 1.0 + i * 1e-3, 0.0, method, rule);
                    regimes.Add(flow.Regime);
                    Assert.That(flow.PressureGradient, Is.GreaterThanOrEqualTo(previous).And.LessThanOrEqualTo(previous * 1.01),
                        $"{conduit.Shape}, {method}, {rule}, v = {1.0 + i * 1e-3}");
                    previous = flow.PressureGradient;
                }
                Assert.That(regimes, Does.Contain(FlowRegime.Turbulent));
            }
        }
    }

    [Test]
    public void AllMethodsAndRulesArePositiveNotBelowLaminarAndMonotonic()
    {
        foreach (ConduitFrictionMethod method in BothMethods)
        foreach (TurbulentFlowIndexRule rule in BothRules)
        foreach (IRheologicalLaw law in LawsWithVaryingFlowIndex())
        foreach (Conduit conduit in new[] { Pipe, Annulus })
        foreach (double roughness in new[] { 0.0, 5e-5 })
        {
            var curve = new ExactLaminarFlowCurve(law, conduit.Shape);
            double previous = 0.0;
            foreach (double velocity in SweepVelocities)
            {
                ConduitFlow flow = ConduitFriction.Evaluate(curve, conduit, Density, velocity, roughness, method, rule);
                Assert.That(flow.PressureGradient, Is.GreaterThanOrEqualTo(Math.Max(previous, flow.LaminarPressureGradient)),
                    $"{method}, {rule}, {law}, {conduit.Shape}, ε = {roughness}, v = {velocity}");
                previous = flow.PressureGradient;
            }
        }
    }

    [Test]
    public void UnknownMethodOrFlowIndexRuleIsRejected()
    {
        var curve = new ExactLaminarFlowCurve(new NewtonianLaw(1e-3), ConduitShape.Pipe);
        Assert.Throws<ArgumentOutOfRangeException>(() => ConduitFriction.Evaluate(curve, Pipe, Density, 1.0, 0.0, ConduitFrictionMethod.ReedPilehvari, (TurbulentFlowIndexRule)7));
        Assert.Throws<ArgumentOutOfRangeException>(() => ConduitFriction.Evaluate(curve, Pipe, Density, 1.0, 0.0, (ConduitFrictionMethod)7));
    }

    /// <summary>Reed and Pilehvari (1993): the transition criterion f·Re = 16.1 reduces to Re = 2100 for a Newtonian fluid in a pipe.</summary>
    [Test]
    public void ReedPilehvariTransitionStartsAtReynoldsNumber2100InANewtonianPipeFlow()
    {
        double FanningTimesReynolds(double re) => ConduitFriction.ReedPilehvariDarcyFrictionFactor(re, 1.0) / 4.0 * re;
        Assert.Multiple(() =>
        {
            Assert.That(FanningTimesReynolds(2100.0), Is.EqualTo(ConduitFriction.ReedPilehvariTransitionStart).Within(0.01));
            Assert.That(FanningTimesReynolds(2000.0), Is.LessThan(ConduitFriction.ReedPilehvariTransitionStart));
            Assert.That(FanningTimesReynolds(2200.0), Is.GreaterThan(ConduitFriction.ReedPilehvariTransitionStart));
            Assert.That(FanningTimesReynolds(500.0), Is.EqualTo(16.0));
            var water = new NewtonianLaw(1e-3);
            Assert.That(Flow(water, Pipe, 0.0205).Regime, Is.EqualTo(FlowRegime.Laminar));
            Assert.That(Flow(water, Pipe, 0.0215).Regime, Is.EqualTo(FlowRegime.Transitional));
        });
    }

    [Test]
    public void ReedPilehvariTreatsTheAnnulusAsAPipeOfTheEffectiveDiameter()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConduitFriction.EffectiveDiameter(ConduitShape.Pipe, 0.1, 1.0), Is.EqualTo(0.1).Within(1e-15));
            Assert.That(ConduitFriction.EffectiveDiameter(ConduitShape.Annulus, 0.1, 1.0), Is.EqualTo(0.1 * 2.0 / 3.0).Within(1e-15));
            Assert.That(ConduitFriction.EffectiveDiameter(ConduitShape.Pipe, 0.1, 0.5), Is.EqualTo(0.08).Within(1e-15));
            Assert.That(ConduitFriction.EffectiveDiameter(ConduitShape.Annulus, 0.1, 0.5), Is.EqualTo(0.05).Within(1e-15));
            foreach (IRheologicalLaw law in LawsWithVaryingFlowIndex())
            foreach (double velocity in new[] { 0.1, 1.0, 5.0 })
            {
                ConduitFlow pipe = Flow(law, Pipe, velocity);
                ConduitFlow annulus = Flow(law, Annulus, velocity);
                Assert.That(pipe.ReynoldsNumber, Is.EqualTo(Flow(law, Pipe, velocity, 0.0, ConduitFrictionMethod.HydraulicDiameter).ReynoldsNumber).Within(1e-12).Percent);
                Assert.That(annulus.ReynoldsNumber, Is.EqualTo(2.0 / 3.0 * Flow(law, Annulus, velocity, 0.0, ConduitFrictionMethod.HydraulicDiameter).ReynoldsNumber).Within(1e-12).Percent);
                // Re = ρ·v·Deff/μw with μw = τw/(8v/Deff)
                double effective = ConduitFriction.EffectiveDiameter(ConduitShape.Annulus, Annulus.HydraulicDiameter, annulus.FlowBehaviourIndex);
                double stress = annulus.LaminarPressureGradient * Annulus.HydraulicDiameter / 4.0;
                Assert.That(annulus.ReynoldsNumber, Is.EqualTo(Density * velocity * effective / (stress / (8.0 * velocity / effective))).Within(1e-12).Percent);
            }
        });
    }

    /// <summary>
    /// The regime limits of the method: laminar while f·Re ≤ 16.1, turbulent once f is within 1 % of the turbulent factor; regimes
    /// follow each other in order, and the turbulence weight 1 − (fL/f)¹² is small in laminar flow and does not decrease.
    /// </summary>
    [Test]
    public void ReedPilehvariRegimesAndTurbulenceWeightFollowTheFrictionFactors()
    {
        foreach (IRheologicalLaw law in LawsWithVaryingFlowIndex().Append(new NewtonianLaw(1e-3)).Append(new NewtonianLaw(0.03)))
        foreach (Conduit conduit in new[] { Pipe, Annulus })
        {
            var curve = new ExactLaminarFlowCurve(law, conduit.Shape);
            FlowRegime previousRegime = FlowRegime.Laminar;
            double previousWeight = 0.0;
            for (double velocity = 0.01; velocity <= 10.0; velocity *= 1.02)
            {
                ConduitFlow flow = ConduitFriction.Evaluate(curve, conduit, Density, velocity);
                string at = $"{law}, {conduit.Shape}, v = {velocity}";
                double fanning = 2.0 * flow.WallShearStress / (Density * velocity * velocity);
                double m = Math.Max(flow.FlowBehaviourIndex, ConduitFriction.MinimumDodgeMetznerFlowBehaviourIndex);
                double turbulent = ConduitFriction.DarcyFrictionFactor(flow.ReynoldsNumber, m) / 4.0;
                Assert.That(flow.Regime, Is.GreaterThanOrEqualTo(previousRegime), at);
                Assert.That(flow.Regime == FlowRegime.Laminar, Is.EqualTo(fanning * flow.ReynoldsNumber <= ConduitFriction.ReedPilehvariTransitionStart), at);
                if (flow.Regime == FlowRegime.Turbulent)
                {
                    Assert.That(fanning, Is.EqualTo(turbulent).Within(1).Percent, at);
                }
                Assert.That(flow.TurbulenceWeight, Is.EqualTo(1.0 - Math.Pow(16.0 / (fanning * flow.ReynoldsNumber), 12.0)).Within(1e-9), at);
                if (flow.Regime == FlowRegime.Laminar)
                {
                    Assert.That(flow.TurbulenceWeight, Is.LessThanOrEqualTo(0.072), at);
                }
                Assert.That(flow.TurbulenceWeight, Is.InRange(0.0, 1.0).And.GreaterThanOrEqualTo(previousWeight - 1e-12), at);
                previousRegime = flow.Regime;
                previousWeight = flow.TurbulenceWeight;
            }
            Assert.That(previousRegime, Is.EqualTo(FlowRegime.Turbulent), $"{law}, {conduit.Shape}");
            Assert.That(previousWeight, Is.GreaterThan(0.95), $"{law}, {conduit.Shape}");
        }
    }

    [Test]
    public void TurbulenceWeightOfTheHydraulicDiameterMethodIsLinearInTheReynoldsNumber()
    {
        var law = new HerschelBulkleyLaw(5.0, 0.106, 0.76);
        foreach (Conduit conduit in new[] { Pipe, Annulus })
        foreach (double velocity in SweepVelocities)
        {
            ConduitFlow flow = Flow(law, conduit, velocity, 0.0, ConduitFrictionMethod.HydraulicDiameter);
            double low = ConduitFriction.ReynoldsNumberLimitLaminar(flow.FlowBehaviourIndex);
            double high = ConduitFriction.ReynoldsNumberLimitTurbulent(flow.FlowBehaviourIndex);
            double expected = flow.Regime switch
            {
                FlowRegime.Laminar => 0.0,
                FlowRegime.Turbulent => 1.0,
                _ => (flow.ReynoldsNumber - low) / (high - low),
            };
            Assert.That(flow.TurbulenceWeight, Is.EqualTo(expected).Within(1e-12), $"{conduit.Shape}, v = {velocity}");
        }
    }

    /// <summary>
    /// The example mud of Reed and Pilehvari (1993): τ = 14 + 0.281·γ̇^0.792 lbf/100 ft², 12 ppg. They give the start of the
    /// transition in a 12-1/4 in by 5 in annulus at 1910 gpm (with the Exlog correlation for the annulus where this package uses the
    /// slot), and 0.099 psi/ft in a 5 in drill pipe of 4.276 in inner diameter at 600 gpm.
    /// </summary>
    [Test]
    public void ReedPilehvariMethodReproducesTheExampleOfThePaper()
    {
        const double inch = 0.0254, stressUnit = 0.4788026, gallonPerMinute = 6.30902e-5, psiPerFoot = 22620.6;
        var law = new HerschelBulkleyLaw(14.0 * stressUnit, 0.281 * stressUnit, 0.792);
        const double density = 1438.0;

        Conduit annulus = Conduit.Annulus(12.25 * inch, 5.0 * inch);
        var annularCurve = new ExactLaminarFlowCurve(law, annulus.Shape);
        double annularArea = Math.PI / 4.0 * (annulus.OuterDiameter * annulus.OuterDiameter - annulus.InnerDiameter * annulus.InnerDiameter);
        double start = 0.0;
        for (double rate = 1500.0; rate <= 2500.0 && start == 0.0; rate += 1.0)
        {
            if (ConduitFriction.Evaluate(annularCurve, annulus, density, rate * gallonPerMinute / annularArea).Regime != FlowRegime.Laminar)
            {
                start = rate;
            }
        }

        Conduit pipe = Conduit.Pipe(4.276 * inch);
        double pipeVelocity = 600.0 * gallonPerMinute / (Math.PI / 4.0 * pipe.OuterDiameter * pipe.OuterDiameter);
        double gradient = ConduitFriction.Evaluate(new ExactLaminarFlowCurve(law, pipe.Shape), pipe, density, pipeVelocity).PressureGradient / psiPerFoot;
        Assert.Multiple(() =>
        {
            Assert.That(start, Is.EqualTo(1910.0).Within(5).Percent);
            Assert.That(gradient, Is.EqualTo(0.099).Within(5).Percent);
        });
    }
}

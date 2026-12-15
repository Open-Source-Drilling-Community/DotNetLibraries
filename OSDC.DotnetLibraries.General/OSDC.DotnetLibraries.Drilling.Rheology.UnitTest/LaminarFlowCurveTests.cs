using OSDC.DotnetLibraries.Drilling.Rheology;

namespace OSDC.DotnetLibraries.Drilling.Rheology.UnitTest;

/// <summary>Laminar pipe and slot flow curves against analytical solutions, and the tabulated curve against the exact one.</summary>
public class LaminarFlowCurveTests
{
    private static readonly double[] NominalRates = Enumerable.Range(0, 41).Select(i => Math.Pow(10.0, -2.0 + 0.15 * i)).ToArray();

    private static IEnumerable<TestCaseData> LawsAndShapes()
    {
        foreach (TestCaseData law in RheologicalLawTests.Laws())
        {
            foreach (ConduitShape shape in new[] { ConduitShape.Pipe, ConduitShape.Annulus })
            {
                yield return new TestCaseData(law.Arguments[0], shape).SetArgDisplayNames(law.TestName ?? law.Arguments[0]!.ToString()!, shape.ToString());
            }
        }
    }

    [TestCaseSource(nameof(LawsAndShapes))]
    public void EvaluateEqualsTheSeparateCalls(IRheologicalLaw law, ConduitShape shape)
    {
        var curves = new ILaminarFlowCurve[] { new ExactLaminarFlowCurve(law, shape), new TabulatedLaminarFlowCurve(law, shape) };
        foreach (ILaminarFlowCurve curve in curves)
        {
            foreach (double rate in NominalRates.Concat(new[] { 0.0 }).SelectMany(r => new[] { r, -r }))
            {
                LaminarFlowCurvePoint point = curve.Evaluate(rate);
                Assert.That(point.WallShearStress, Is.EqualTo(curve.WallShearStress(rate)), $"{curve.GetType().Name}, γ̇N = {rate}");
                Assert.That(point.FlowBehaviourIndex, Is.EqualTo(curve.FlowBehaviourIndex(rate)), $"{curve.GetType().Name}, γ̇N = {rate}");
            }
            LaminarFlowCurvePoint undefined = curve.Evaluate(double.NaN);
            Assert.That(undefined.WallShearStress, Is.NaN);
            Assert.That(undefined.FlowBehaviourIndex, Is.NaN);
        }
    }

    [Test]
    public void NewtonianPipeIsHagenPoiseuille()
    {
        const double viscosity = 0.05, velocity = 0.5, diameter = 0.1;
        var conduit = Conduit.Pipe(diameter);
        var curve = new ExactLaminarFlowCurve(new NewtonianLaw(viscosity), ConduitShape.Pipe);
        double gradient = 4.0 * curve.WallShearStress(conduit.NominalShearRate(velocity)) / diameter;
        Assert.That(gradient, Is.EqualTo(32.0 * viscosity * velocity / (diameter * diameter)).Within(1e-12).Percent);
    }

    [Test]
    public void NewtonianSlotIsPlanePoiseuille()
    {
        const double viscosity = 0.05, velocity = 0.5;
        var conduit = Conduit.Annulus(0.2, 0.1);
        double gap = 0.05;
        var curve = new ExactLaminarFlowCurve(new NewtonianLaw(viscosity), ConduitShape.Annulus);
        double gradient = 4.0 * curve.WallShearStress(conduit.NominalShearRate(velocity)) / conduit.HydraulicDiameter;
        Assert.That(gradient, Is.EqualTo(12.0 * viscosity * velocity / (gap * gap)).Within(1e-12).Percent);
    }

    [Test]
    public void BinghamPipeIsBuckinghamReiner()
    {
        var law = new BinghamPlasticLaw(10.0, 0.03);
        var curve = new ExactLaminarFlowCurve(law, ConduitShape.Pipe);
        foreach (double tauW in new[] { 10.001, 10.5, 12.0, 20.0, 100.0 })
        {
            double xi = law.YieldStress / tauW;
            double expected = tauW / 0.03 * (1.0 - 4.0 / 3.0 * xi + Math.Pow(xi, 4) / 3.0);
            Assert.That(curve.NominalShearRate(tauW), Is.EqualTo(expected).Within(1e-6).Percent, $"τw = {tauW}"); // the analytical form cancels near the plug limit
        }
    }

    [Test]
    public void BinghamSlotMatchesTheAnalyticalSolution()
    {
        var law = new BinghamPlasticLaw(10.0, 0.03);
        var curve = new ExactLaminarFlowCurve(law, ConduitShape.Annulus);
        foreach (double tauW in new[] { 10.001, 10.5, 12.0, 20.0, 100.0 })
        {
            double xi = law.YieldStress / tauW;
            double expected = tauW / 0.03 * (1.0 - 1.5 * xi + 0.5 * Math.Pow(xi, 3));
            Assert.That(curve.NominalShearRate(tauW), Is.EqualTo(expected).Within(1e-6).Percent, $"τw = {tauW}"); // the analytical form cancels near the plug limit
        }
    }

    [TestCase(0.3)]
    [TestCase(0.6)]
    [TestCase(1.0)]
    [TestCase(1.5)]
    public void PowerLawPipeAndSlotMatchTheAnalyticalSolutions(double n)
    {
        var law = new PowerLaw(0.4, n);
        var pipe = new ExactLaminarFlowCurve(law, ConduitShape.Pipe);
        var slot = new ExactLaminarFlowCurve(law, ConduitShape.Annulus);
        foreach (double rate in NominalRates)
        {
            Assert.That(pipe.WallShearStress(rate), Is.EqualTo(0.4 * Math.Pow((3 * n + 1) / (4 * n) * rate, n)).Within(1e-9).Percent);
            Assert.That(slot.WallShearStress(rate), Is.EqualTo(0.4 * Math.Pow((2 * n + 1) / (3 * n) * rate, n)).Within(1e-9).Percent);
            Assert.That(pipe.FlowBehaviourIndex(rate), Is.EqualTo(n).Within(1e-9));
            Assert.That(slot.FlowBehaviourIndex(rate), Is.EqualTo(n).Within(1e-9));
        }
    }

    [TestCaseSource(nameof(LawsAndShapes))]
    public void WallShearStressRoundTripsAndIsOdd(IRheologicalLaw law, ConduitShape shape)
    {
        var curve = new ExactLaminarFlowCurve(law, shape);
        Assert.That(curve.WallShearStress(0.0), Is.EqualTo(0.0));
        double previous = law.YieldStress;
        foreach (double rate in NominalRates)
        {
            double tauW = curve.WallShearStress(rate);
            Assert.That(tauW, Is.GreaterThan(previous), $"γ̇N = {rate}");
            Assert.That(curve.NominalShearRate(tauW), Is.EqualTo(rate).Within(1e-9).Percent, $"γ̇N = {rate}");
            Assert.That(curve.WallShearStress(-rate), Is.EqualTo(-tauW));
            previous = tauW;
        }
    }

    [TestCaseSource(nameof(LawsAndShapes))]
    public void FlowBehaviourIndexIsTheLogarithmicSlope(IRheologicalLaw law, ConduitShape shape)
    {
        var curve = new ExactLaminarFlowCurve(law, shape);
        foreach (double rate in NominalRates)
        {
            double h = 1e-5;
            double slope = (Math.Log(curve.WallShearStress(rate * (1 + h))) - Math.Log(curve.WallShearStress(rate * (1 - h)))) /
                           (Math.Log(1 + h) - Math.Log(1 - h));
            Assert.That(curve.FlowBehaviourIndex(rate), Is.EqualTo(slope).Within(1e-5 + 1e-4 * slope), $"γ̇N = {rate}");
        }
    }

    [Test]
    public void PlugLimitApproachesTheYieldStress()
    {
        // commonlib's base-class solver returned NaN for strongly plastic fluids (τ0 up to 20 Pa, K = 0.001, n = 0.3)
        foreach (double tauY in new[] { 2.0, 10.0, 20.0 })
        {
            var law = new HerschelBulkleyLaw(tauY, 0.001, 0.3);
            foreach (ConduitShape shape in new[] { ConduitShape.Pipe, ConduitShape.Annulus })
            {
                var curve = new ExactLaminarFlowCurve(law, shape);
                double tauW = curve.WallShearStress(1e-8);
                Assert.That(tauW, Is.GreaterThan(tauY));
                Assert.That(tauW, Is.EqualTo(tauY).Within(1e-2).Percent);
                Assert.That(curve.FlowBehaviourIndex(1e-8), Is.LessThan(0.01));
                Assert.That(curve.FlowBehaviourIndex(0.0), Is.EqualTo(0.0));
                foreach (double velocity in new[] { 0.01, 0.5, 2.0 })
                {
                    double rate = 8.0 * velocity / 0.1;
                    double stress = curve.WallShearStress(rate);
                    Assert.That(double.IsFinite(stress) && stress > tauY, $"τy = {tauY}, v = {velocity}: {stress}");
                    Assert.That(curve.NominalShearRate(stress), Is.EqualTo(rate).Within(1e-8).Percent);
                }
            }
        }
    }

    [TestCaseSource(nameof(LawsAndShapes))]
    public void TabulatedCurveMatchesTheExactOne(IRheologicalLaw law, ConduitShape shape)
    {
        var exact = new ExactLaminarFlowCurve(law, shape);
        var table = new TabulatedLaminarFlowCurve(law, shape);
        double previous = 0.0;
        // inside the table, between nodes, and beyond both ends
        foreach (double rate in Enumerable.Range(0, 120).Select(i => Math.Pow(10.0, -5.0 + 0.0937 * i)))
        {
            double tauW = table.WallShearStress(rate);
            bool inside = rate >= table.MinimumNominalShearRate && rate <= table.MaximumNominalShearRate;
            double tolerance = inside ? 1e-5 : 1.0; // percent; beyond the table the tails are power laws
            Assert.That(tauW, Is.EqualTo(exact.WallShearStress(rate)).Within(tolerance).Percent, $"γ̇N = {rate}");
            if (inside)
            {
                Assert.That(table.FlowBehaviourIndex(rate), Is.EqualTo(exact.FlowBehaviourIndex(rate)).Within(1e-3), $"n′ at γ̇N = {rate}");
            }
            Assert.That(tauW, Is.GreaterThanOrEqualTo(previous), $"monotone at γ̇N = {rate}");
            Assert.That(table.WallShearStress(-rate), Is.EqualTo(-tauW));
            previous = tauW;
        }
    }

    /// <summary>A law seen only through the interface, so the flow curve cannot use a law's internal fast path.</summary>
    private sealed class InterfaceOnlyLaw : IRheologicalLaw
    {
        private readonly IRheologicalLaw _inner;
        public InterfaceOnlyLaw(IRheologicalLaw inner) => _inner = inner;
        public double YieldStress => _inner.YieldStress;
        public double ShearStress(double shearRate) => _inner.ShearStress(shearRate);
        public double ShearStressDerivative(double shearRate) => _inner.ShearStressDerivative(shearRate);
        public double ApparentViscosity(double shearRate) => _inner.ApparentViscosity(shearRate);
        public double ShearRate(double shearStress) => _inner.ShearRate(shearStress);
        public double ShearStressMoment(int order, double wallShearStress) => _inner.ShearStressMoment(order, wallShearStress);
    }

    [TestCaseSource(nameof(LawsAndShapes))]
    public void SolveIsAccurateOverSixteenDecadesWithAndWithoutTheFastPath(IRheologicalLaw law, ConduitShape shape)
    {
        double c = shape == ConduitShape.Pipe ? 4.0 : 3.0;
        bool numerical = law is QuemadaLaw; // numerical moments, accurate to about 1e-12
        double low = numerical ? -4.0 : -8.0;
        double high = numerical ? 6.0 : 8.0;
        foreach (IRheologicalLaw variant in new[] { law, new InterfaceOnlyLaw(law) })
        {
            var curve = new ExactLaminarFlowCurve(variant, shape);
            for (double exponent = low; exponent <= high; exponent += 0.25)
            {
                double rate = Math.Pow(10.0, exponent);
                LaminarFlowCurvePoint point = curve.Evaluate(rate);
                double tauW = point.WallShearStress;
                double nPrime = point.FlowBehaviourIndex;
                string where = $"{variant.GetType().Name}, γ̇N = {rate}: τw = {tauW}, n′ = {nPrime}";
                Assert.That(double.IsFinite(tauW) && tauW > law.YieldStress, where);
                Assert.That(nPrime > 0.0, where);
                // The relative stress error that the γ̇N residual implies, d ln τw = n′·d ln γ̇N. The residual itself is not a fair
                // measure close to the plug: there γ̇N(τw) jitters by up to ~1e-12 between neighbouring doubles of τw (the
                // Robertson–Stiff closed form cancels, and below γ̇w = C/100 the moment is numerical), while τw is still exact.
                bool numericalHere = numerical || (law is RobertsonStiffLaw robertsonStiff && law.ShearRate(tauW) < 0.01 * robertsonStiff.C);
                double stressError = Math.Abs(curve.NominalShearRate(tauW) - rate) / rate * nPrime;
                Assert.That(stressError, Is.LessThanOrEqualTo(numericalHere ? 1e-11 : 1e-13), where);
                // n′ is that of the solved stress
                double expected = 1.0 / (c * law.ShearRate(tauW) / rate - (c - 1.0));
                Assert.That(nPrime, Is.EqualTo(expected).Within(1e-9 * expected), where);
            }
        }
    }

    [Test]
    public void AWallStressBeyondTheDoubleRangeIsUndefined()
    {
        // τw = μ·γ̇w overflows: no finite stress carries the rate, so the result is NaN rather than a wrong finite value
        foreach (ConduitShape shape in new[] { ConduitShape.Pipe, ConduitShape.Annulus })
        {
            var curve = new ExactLaminarFlowCurve(new NewtonianLaw(double.MaxValue), shape);
            Assert.That(curve.WallShearStress(100.0), Is.NaN, $"{shape}");
        }
    }
}

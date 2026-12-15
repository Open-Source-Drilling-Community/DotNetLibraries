using OSDC.DotnetLibraries.Drilling.Rheology;

namespace OSDC.DotnetLibraries.Drilling.Rheology.UnitTest;

/// <summary>Contract and validation of every law.</summary>
public class RheologicalLawTests
{
    /// <summary>The same τ(γ̇) as another law, with the base class's numerical inverse and moments.</summary>
    internal sealed class NumericalCopy : RheologicalLaw
    {
        private readonly IRheologicalLaw _inner;

        public NumericalCopy(IRheologicalLaw inner)
        {
            _inner = inner;
        }

        public override double YieldStress => _inner.YieldStress;

        protected override double ShearStressOfNonNegativeRate(double shearRate) =>
            shearRate == 0.0 ? _inner.YieldStress : _inner.ShearStress(shearRate);

        protected override double DerivativeOfNonNegativeRate(double shearRate) => _inner.ShearStressDerivative(shearRate);
    }

    internal static IEnumerable<TestCaseData> Laws()
    {
        yield return new TestCaseData(new NewtonianLaw(0.02)).SetArgDisplayNames("Newtonian");
        yield return new TestCaseData(new BinghamPlasticLaw(8.0, 0.03)).SetArgDisplayNames("Bingham");
        yield return new TestCaseData(new PowerLaw(0.5, 0.45)).SetArgDisplayNames("PowerLaw shear thinning");
        yield return new TestCaseData(new PowerLaw(0.001, 1.6)).SetArgDisplayNames("PowerLaw shear thickening");
        yield return new TestCaseData(new PowerLaw(1e-5, 2.5)).SetArgDisplayNames("PowerLaw strongly shear thickening");
        yield return new TestCaseData(new HerschelBulkleyLaw(5.0, 0.3, 0.6)).SetArgDisplayNames("HerschelBulkley");
        yield return new TestCaseData(new HerschelBulkleyLaw(20.0, 0.01, 0.3)).SetArgDisplayNames("HerschelBulkley plastic");
        yield return new TestCaseData(new RobertsonStiffLaw(0.4, 0.55, 0.0)).SetArgDisplayNames("RobertsonStiff C=0");
        yield return new TestCaseData(new RobertsonStiffLaw(0.4, 0.55, 30.0)).SetArgDisplayNames("RobertsonStiff");
        yield return new TestCaseData(new RobertsonStiffLaw(1e-4, 2.5, 5.0)).SetArgDisplayNames("RobertsonStiff shear thickening");
        yield return new TestCaseData(new QuemadaLaw(0.01, 20.0, 0.8, 0.2)).SetArgDisplayNames("Quemada shear thinning");
        yield return new TestCaseData(new QuemadaLaw(0.01, 20.0, 0.5, 0.0)).SetArgDisplayNames("Quemada Casson");
        yield return new TestCaseData(new QuemadaLaw(0.02, 5.0, -0.4, 3.0)).SetArgDisplayNames("Quemada negative exponent");
    }

    private static readonly double[] Rates = Enumerable.Range(0, 71).Select(i => Math.Pow(10.0, -3.0 + 0.1 * i)).ToArray();

    [TestCaseSource(nameof(Laws))]
    public void ShearStressIsNonDecreasingAndStartsAtTheYieldStress(IRheologicalLaw law)
    {
        Assert.That(law.ShearStress(1e-12), Is.EqualTo(law.YieldStress).Within(1e-3 * Math.Max(1.0, law.YieldStress)));
        double previous = law.YieldStress;
        foreach (double rate in Rates)
        {
            double tau = law.ShearStress(rate);
            Assert.That(tau, Is.GreaterThanOrEqualTo(previous * (1 - 1e-14)), $"γ̇ = {rate}");
            Assert.That(law.ShearStress(rate * (1 + 1e-9)), Is.EqualTo(tau).Within(1e-6).Percent, $"continuity at γ̇ = {rate}");
            previous = tau;
        }
    }

    [TestCaseSource(nameof(Laws))]
    public void ApparentViscosityIsPositiveAndConsistent(IRheologicalLaw law)
    {
        foreach (double rate in Rates)
        {
            double eta = law.ApparentViscosity(rate);
            Assert.That(eta, Is.GreaterThan(0.0));
            Assert.That(eta * rate, Is.EqualTo(law.ShearStress(rate)).Within(1e-9).Percent);
            Assert.That(law.ApparentViscosity(-rate), Is.EqualTo(eta));
        }
    }

    [TestCaseSource(nameof(Laws))]
    public void ShearStressIsOddAndZeroAtRest(IRheologicalLaw law)
    {
        Assert.That(law.ShearStress(0.0), Is.EqualTo(0.0));
        foreach (double rate in Rates)
        {
            Assert.That(law.ShearStress(-rate), Is.EqualTo(-law.ShearStress(rate)));
        }
    }

    [TestCaseSource(nameof(Laws))]
    public void ShearRateInvertsShearStress(IRheologicalLaw law)
    {
        foreach (double rate in Rates)
        {
            double tau = law.ShearStress(rate);
            Assert.That(law.ShearRate(tau), Is.EqualTo(rate).Within(1e-8).Percent, $"γ̇ = {rate}");
            Assert.That(law.ShearRate(-tau), Is.EqualTo(-law.ShearRate(tau)));
        }
        Assert.That(law.ShearRate(0.5 * law.YieldStress), Is.EqualTo(0.0));
    }

    [TestCaseSource(nameof(Laws))]
    public void DerivativeMatchesFiniteDifferences(IRheologicalLaw law)
    {
        foreach (double rate in Rates)
        {
            double h = 1e-6 * rate;
            double difference = (law.ShearStress(rate + h) - law.ShearStress(rate - h)) / (2 * h);
            // the difference loses about ε·τ/h to rounding when the yield stress dominates τ
            double tolerance = 1e-6 * Math.Abs(difference) + 1e-14 * law.ShearStress(rate) / h;
            Assert.That(law.ShearStressDerivative(rate), Is.EqualTo(difference).Within(tolerance), $"γ̇ = {rate}");
        }
    }

    [TestCaseSource(nameof(Laws))]
    public void ClosedFormMomentsMatchTheNumericalOnes(IRheologicalLaw law)
    {
        var numerical = new NumericalCopy(law);
        foreach (int order in new[] { 1, 2 })
        {
            foreach (double rate in new[] { 1e-3, 0.1, 1.0, 10.0, 300.0, 5000.0 })
            {
                double tauW = law.ShearStress(rate);
                Assert.That(law.ShearStressMoment(order, tauW),
                    Is.EqualTo(numerical.ShearStressMoment(order, tauW)).Within(1e-8).Percent, $"k = {order}, γ̇w = {rate}");
            }
            Assert.That(law.ShearStressMoment(order, 0.5 * law.YieldStress), Is.EqualTo(0.0));
        }
    }

    [TestCaseSource(nameof(Laws))]
    public void NominalShearRateIsTheRabinowitschMooneyRelationOfTheNumericalMoment(IRheologicalLaw law)
    {
        // the reference is (k + 2)·I_k/τw^(k+1) with the numerical moment; 0.31 and 0.5 put Robertson–Stiff C = 30
        // just above and below its closed-form switch at γ̇w = C/100
        var numerical = new NumericalCopy(law);
        foreach (int order in new[] { 1, 2 })
        {
            foreach (double rate in new[] { 1e-3, 0.1, 0.31, 0.5, 1.0, 10.0, 300.0, 5000.0 })
            {
                double tauW = law.ShearStress(rate);
                double expected = (order + 2) * numerical.ShearStressMoment(order, tauW) / Math.Pow(tauW, order + 1);
                Assert.That(law.NominalShearRate(order, tauW), Is.EqualTo(expected).Within(1e-8).Percent, $"k = {order}, γ̇w = {rate}");
            }
            Assert.That(law.NominalShearRate(order, 0.5 * law.YieldStress), Is.EqualTo(0.0));
            Assert.That(law.NominalShearRate(order, double.NaN), Is.NaN);
        }
    }

    [Test]
    public void HerschelBulkleyMomentsMatchTheDefinition()
    {
        // I_k = ∫ τ^k·((τ − τy)/K)^(1/n) dτ over [τy, τw] by brute-force midpoint sums
        var law = new HerschelBulkleyLaw(5.0, 0.3, 0.6);
        double tauW = 25.0;
        foreach (int order in new[] { 1, 2 })
        {
            const int steps = 200000;
            double h = (tauW - law.YieldStress) / steps;
            double sum = 0.0;
            for (int i = 0; i < steps; i++)
            {
                double tau = law.YieldStress + (i + 0.5) * h;
                sum += Math.Pow(tau, order) * law.ShearRate(tau) * h;
            }
            Assert.That(law.ShearStressMoment(order, tauW), Is.EqualTo(sum).Within(1e-6).Percent);
        }
    }

    [Test]
    public void CassonLimitOfQuemadaHasTheCassonYieldStress()
    {
        var law = new QuemadaLaw(0.01, 25.0, 0.5, 0.0);
        Assert.That(law.YieldStress, Is.EqualTo(0.25).Within(1e-15));
        foreach (double rate in new[] { 0.1, 10.0, 1000.0 })
        {
            double casson = 0.01 * Math.Pow(Math.Sqrt(rate) + 5.0, 2);
            Assert.That(law.ShearStress(rate), Is.EqualTo(casson).Within(1e-12).Percent);
        }
    }

    [Test]
    public void QuemadaWithPositiveExponentFallsFromTheZeroShearToTheInfiniteShearViscosity()
    {
        var law = new QuemadaLaw(0.01, 20.0, 0.8, 0.2);
        Assert.That(law.ApparentViscosity(0.0), Is.EqualTo(0.01 / 0.04).Within(1e-12).Percent);
        Assert.That(law.ApparentViscosity(1e-8), Is.EqualTo(0.25).Within(1e-4).Percent);
        Assert.That(law.ApparentViscosity(1e12), Is.EqualTo(0.01).Within(1e-4).Percent);
    }

    [Test]
    public void SpecialCasesEqualTheirHerschelBulkleyForm()
    {
        var bingham = new BinghamPlasticLaw(4.0, 0.02);
        var powerLaw = new PowerLaw(0.3, 0.7);
        var newtonian = new NewtonianLaw(0.001);
        foreach (double rate in Rates)
        {
            Assert.That(bingham.ShearStress(rate), Is.EqualTo(new HerschelBulkleyLaw(4.0, 0.02, 1.0).ShearStress(rate)));
            Assert.That(powerLaw.ShearStress(rate), Is.EqualTo(new HerschelBulkleyLaw(0.0, 0.3, 0.7).ShearStress(rate)));
            Assert.That(newtonian.ShearStress(rate), Is.EqualTo(0.001 * rate).Within(1e-14).Percent);
        }
    }

    [Test]
    public void RobertsonStiffWithZeroShearRateCorrectionIsAPowerLaw()
    {
        var rs = new RobertsonStiffLaw(0.4, 0.55, 0.0);
        var powerLaw = new PowerLaw(0.4, 0.55);
        Assert.That(rs.YieldStress, Is.EqualTo(0.0));
        foreach (double rate in Rates)
        {
            Assert.That(rs.ShearStress(rate), Is.EqualTo(powerLaw.ShearStress(rate)).Within(1e-12).Percent);
        }
    }

    [Test]
    public void RobertsonStiffFromYieldStressUsesTheDrillingFluidParametrization()
    {
        // DrillingFluid: τ = τy·(1 + γ̇/C)^B
        var law = RobertsonStiffLaw.FromYieldStress(6.0, 40.0, 0.5);
        Assert.That(law.YieldStress, Is.EqualTo(6.0).Within(1e-12).Percent);
        Assert.That(law.A, Is.EqualTo(6.0 / Math.Sqrt(40.0)).Within(1e-12).Percent);
        foreach (double rate in Rates)
        {
            Assert.That(law.ShearStress(rate), Is.EqualTo(6.0 * Math.Pow(1.0 + rate / 40.0, 0.5)).Within(1e-12).Percent);
        }
    }

    [Test]
    public void NegligibleNegativeYieldStressIsZero()
    {
        // fitting roundoff of -1.29e-11 Pa made commonlib's pipe gradient undefined
        var law = new HerschelBulkleyLaw(-1.29e-11, 1.0, 0.6);
        Assert.That(law.YieldStress, Is.EqualTo(0.0));
    }

    [Test]
    public void InvalidParametersAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new HerschelBulkleyLaw(-1e-3, 1.0, 0.6));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HerschelBulkleyLaw(1.0, 0.0, 0.6));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HerschelBulkleyLaw(1.0, 1.0, 0.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HerschelBulkleyLaw(1.0, 1.0, double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HerschelBulkleyLaw(double.NaN, 1.0, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BinghamPlasticLaw(-1.0, 0.02));
        Assert.Throws<ArgumentOutOfRangeException>(() => new NewtonianLaw(0.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PowerLaw(1.0, -0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RobertsonStiffLaw(0.0, 0.5, 1.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RobertsonStiffLaw(1.0, 0.0, 1.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RobertsonStiffLaw(1.0, 0.5, -1.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => RobertsonStiffLaw.FromYieldStress(5.0, 0.0, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => new QuemadaLaw(0.0, 10.0, 0.5, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => new QuemadaLaw(0.01, 0.0, 0.5, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => new QuemadaLaw(0.01, 10.0, 0.5, -0.5));
        // χ = 0.04: p must not exceed (1 + 0.2)/(2·0.8) = 0.75
        Assert.Throws<ArgumentOutOfRangeException>(() => new QuemadaLaw(0.01, 10.0, 0.8, 0.04));
        Assert.DoesNotThrow(() => new QuemadaLaw(0.01, 10.0, 0.75, 0.04));
        // χ = 0: p ≤ ½
        Assert.Throws<ArgumentOutOfRangeException>(() => new QuemadaLaw(0.01, 10.0, 0.6, 0.0));
    }
}

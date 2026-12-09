using OSDC.DotnetLibraries.Drilling.Rheology;

namespace OSDC.DotnetLibraries.Drilling.Rheology.UnitTest;

/// <summary>Level A rheogram fits. Noisy data uses a fixed seed that the RHEOLOGY_TEST_SEED environment variable overrides.</summary>
public class RheogramFittingTests
{
    private static readonly double[] FannRates = { 5.11, 10.22, 170.3, 340.6, 510.9, 1021.8 };

    private static Random CreateRandom()
    {
        string? setting = Environment.GetEnvironmentVariable("RHEOLOGY_TEST_SEED");
        int seed = int.TryParse(setting, out int parsed) ? parsed : 1;
        TestContext.WriteLine($"RHEOLOGY_TEST_SEED = {seed}");
        return new Random(seed);
    }

    private static double[] Stresses(IRheologicalLaw law, double[] rates, Random? random = null, double relativeNoise = 0.0) =>
        rates.Select(rate => law.ShearStress(rate) * (1.0 + relativeNoise * (random == null ? 0.0 : 2.0 * random.NextDouble() - 1.0))).ToArray();

    [Test]
    public void ExactDataRecoverTheParameters()
    {
        var newtonian = (NewtonianLaw)RheogramFitting.FitNewtonian(FannRates, Stresses(new NewtonianLaw(0.03), FannRates)).Law;
        Assert.That(newtonian.Viscosity, Is.EqualTo(0.03).Within(1e-10).Percent);

        var bingham = (BinghamPlasticLaw)RheogramFitting.FitBingham(FannRates, Stresses(new BinghamPlasticLaw(7.0, 0.025), FannRates)).Law;
        Assert.That(bingham.YieldStress, Is.EqualTo(7.0).Within(1e-9).Percent);
        Assert.That(bingham.PlasticViscosity, Is.EqualTo(0.025).Within(1e-9).Percent);

        var powerLaw = (PowerLaw)RheogramFitting.FitPowerLaw(FannRates, Stresses(new PowerLaw(0.8, 0.55), FannRates))!.Law;
        Assert.That(powerLaw.Consistency, Is.EqualTo(0.8).Within(1e-6).Percent);
        Assert.That(powerLaw.FlowBehaviourIndex, Is.EqualTo(0.55).Within(1e-8));

        var hb = (HerschelBulkleyLaw)RheogramFitting.FitHerschelBulkley(FannRates, Stresses(new HerschelBulkleyLaw(4.0, 0.3, 0.7), FannRates))!.Law;
        Assert.That(hb.YieldStress, Is.EqualTo(4.0).Within(1e-5).Percent);
        Assert.That(hb.Consistency, Is.EqualTo(0.3).Within(1e-5).Percent);
        Assert.That(hb.FlowBehaviourIndex, Is.EqualTo(0.7).Within(1e-8));
    }

    [Test]
    public void NewtonianDataGiveAHerschelBulkleyFitWithNEqualToOne()
    {
        // commonlib's bracket test failed when the root is exactly n = 1
        var fit = RheogramFitting.FitHerschelBulkley(FannRates, Stresses(new BinghamPlasticLaw(3.0, 0.02), FannRates));
        Assert.That(fit, Is.Not.Null);
        var hb = (HerschelBulkleyLaw)fit!.Law;
        Assert.That(hb.FlowBehaviourIndex, Is.EqualTo(1.0).Within(1e-8));
        Assert.That(hb.YieldStress, Is.EqualTo(3.0).Within(1e-5).Percent);
    }

    [Test]
    public void NoisyDataRecoverTheParametersApproximately()
    {
        var random = CreateRandom();
        var truth = new HerschelBulkleyLaw(5.0, 0.25, 0.65);
        double[] rates = Enumerable.Range(0, 25).Select(i => Math.Pow(10.0, 0.5 + 0.1 * i)).ToArray();
        for (int repeat = 0; repeat < 20; repeat++)
        {
            double[] stresses = Stresses(truth, rates, random, 0.01);
            var fit = RheogramFitting.FitHerschelBulkley(rates, stresses);
            Assert.That(fit, Is.Not.Null);
            foreach (double rate in rates)
            {
                Assert.That(fit!.Law.ShearStress(rate), Is.EqualTo(truth.ShearStress(rate)).Within(2).Percent);
            }
            Assert.That(fit!.Law.YieldStress, Is.GreaterThanOrEqualTo(0.0));
        }
    }

    [Test]
    public void NegativeInterceptIsConstrainedToTheLeastSquaresPowerLaw()
    {
        // τ = −0.5 + γ̇^0.6 has an unconstrained fit with τ0 ≈ −0.5 Pa, outside the model
        var rates = new List<double>();
        for (double rate = 5.0; rate <= 1000.0; rate *= 1.5)
        {
            rates.Add(rate);
        }
        double[] stresses = rates.Select(rate => -0.5 + Math.Pow(rate, 0.6)).ToArray();
        var fit = RheogramFitting.FitHerschelBulkley(rates, stresses);
        Assert.That(fit, Is.Not.Null);
        var hb = (HerschelBulkleyLaw)fit!.Law;
        Assert.That(hb.YieldStress, Is.EqualTo(0.0));

        double SquaredResidual(double k, double n) => rates.Select((rate, i) => Math.Pow(stresses[i] - k * Math.Pow(rate, n), 2)).Sum();
        double optimum = SquaredResidual(hb.Consistency, hb.FlowBehaviourIndex);
        Assert.That(fit.ChiSquare, Is.EqualTo(optimum).Within(1e-9).Percent);
        foreach (double dk in new[] { -1e-4, 1e-4 })
        {
            foreach (double dn in new[] { -1e-4, 0.0, 1e-4 })
            {
                Assert.That(SquaredResidual(hb.Consistency * (1 + dk), hb.FlowBehaviourIndex + dn), Is.GreaterThanOrEqualTo(optimum));
            }
        }

        // and the pressure drops are defined
        foreach (var conduit in new[] { Conduit.Pipe(0.02), Conduit.Annulus(0.03, 0.02) })
        {
            double velocity = 10.0 / 60000.0 / conduit.FlowArea;
            double gradient = ConduitFriction.Evaluate(new ExactLaminarFlowCurve(hb, conduit.Shape), conduit, 1000.0, velocity).PressureGradient;
            Assert.That(gradient > 0 && double.IsFinite(gradient));
        }
    }

    [TestCase(0.3)]
    [TestCase(0.6)]
    [TestCase(0.75)]
    [TestCase(1.0)]
    public void PowerLawDataFitThenCalculateMatchesThePowerLaw(double n)
    {
        // commonlib's HB fit to exact power-law data gave τ0 ≈ −1e-11 Pa and undefined pressure drops
        var powerLaw = new PowerLaw(1.0, n);
        var rates = new List<double>();
        for (double rate = 0.1; rate <= 200.0; rate *= 1.5)
        {
            rates.Add(rate);
        }
        var fit = RheogramFitting.FitHerschelBulkley(rates, Stresses(powerLaw, rates.ToArray()));
        Assert.That(fit, Is.Not.Null);
        Assert.That(fit!.Law.YieldStress, Is.GreaterThanOrEqualTo(0.0).And.LessThan(1e-6));
        foreach (var conduit in new[] { Conduit.Pipe(0.02), Conduit.Annulus(0.03, 0.02) })
        {
            for (int litresPerMinute = 1; litresPerMinute <= 50; litresPerMinute++)
            {
                double velocity = litresPerMinute / 60000.0 / conduit.FlowArea;
                var fitted = ConduitFriction.Evaluate(new ExactLaminarFlowCurve(fit.Law, conduit.Shape), conduit, 1000.0, velocity);
                var exact = ConduitFriction.Evaluate(new ExactLaminarFlowCurve(powerLaw, conduit.Shape), conduit, 1000.0, velocity);
                Assert.That(fitted.PressureGradient > 0 && double.IsFinite(fitted.PressureGradient));
                Assert.That(fitted.PressureGradient, Is.EqualTo(exact.PressureGradient).Within(1e-4).Percent);
            }
        }
    }

    [Test]
    public void BinghamFitWithNegativeInterceptFallsBackToNewtonian()
    {
        double[] stresses = FannRates.Select(rate => -1.0 + 0.02 * rate).ToArray();
        var bingham = (BinghamPlasticLaw)RheogramFitting.FitBingham(FannRates, stresses).Law;
        Assert.That(bingham.YieldStress, Is.EqualTo(0.0));
        Assert.That(bingham.PlasticViscosity, Is.EqualTo(FannRates.Zip(stresses, (g, t) => g * t).Sum() / FannRates.Sum(g => g * g)).Within(1e-12).Percent);
    }

    [Test]
    public void ChiSquareUsesTheStandardDeviations()
    {
        var law = new NewtonianLaw(0.01);
        double[] rates = { 1.0, 2.0 };
        double[] stresses = { 0.02, 0.02 };
        Assert.That(RheogramFitting.ChiSquare(law, rates, stresses), Is.EqualTo(0.0001).Within(1e-15));
        Assert.That(RheogramFitting.ChiSquare(law, rates, stresses, new[] { 0.01, 1.0 }), Is.EqualTo(1.0).Within(1e-12));
    }

    [Test]
    public void InvalidInputIsRejected()
    {
        Assert.Throws<ArgumentException>(() => RheogramFitting.FitHerschelBulkley(new[] { 1.0, 2.0 }, new[] { 1.0, 2.0 }));
        Assert.Throws<ArgumentException>(() => RheogramFitting.FitBingham(new[] { 1.0, 2.0 }, new[] { 1.0 }));
        Assert.Throws<ArgumentException>(() => RheogramFitting.FitPowerLaw(new[] { 0.0, 2.0 }, new[] { 1.0, 2.0 }));
        Assert.Throws<ArgumentException>(() => RheogramFitting.FitNewtonian(new[] { 1.0 }, new[] { double.NaN }));
        Assert.Throws<ArgumentException>(() => RheogramFitting.FitBingham(new[] { 3.0, 3.0 }, new[] { 1.0, 2.0 }));
    }
}

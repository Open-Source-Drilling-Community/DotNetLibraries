namespace OSDC.DotnetLibraries.Drilling.Rheology.UnitTest;

/// <summary>
/// <see cref="RheogramFitting.FitRobertsonStiff"/> and <see cref="RheogramFitting.FitQuemada"/>. Noisy data uses a fixed seed that the
/// RHEOLOGY_TEST_SEED environment variable overrides.
/// </summary>
public class NonlinearRheogramFittingTests
{
    private static readonly double[] SixSpeeds = { 5.11, 10.22, 170.3, 340.6, 510.9, 1021.8 };
    private static readonly double[] EightSpeeds = new[] { 3.0, 6.0, 30.0, 60.0, 100.0, 200.0, 300.0, 600.0 }.Select(speed => speed * 1.703).ToArray();

    private static Random CreateRandom()
    {
        string? setting = Environment.GetEnvironmentVariable("RHEOLOGY_TEST_SEED");
        int seed = int.TryParse(setting, out int parsed) ? parsed : 1;
        TestContext.WriteLine($"RHEOLOGY_TEST_SEED = {seed}");
        return new Random(seed);
    }

    private static double[] Stresses(IRheologicalLaw law, double[] rates) => rates.Select(law.ShearStress).ToArray();

    private static double[] NoisyStresses(IRheologicalLaw law, double[] rates, Random random, double noise) =>
        rates.Select(rate => law.ShearStress(rate) * (1.0 + noise * (2.0 * random.NextDouble() - 1.0))).ToArray();

    private static IRheologicalLaw RandomLaw(Random random)
    {
        double exponent = 0.3 + 0.7 * random.NextDouble();
        double consistency = Math.Pow(10.0, -2.0 + 2.0 * random.NextDouble());
        return random.Next(4) switch
        {
            0 => new HerschelBulkleyLaw(10.0 * random.NextDouble(), consistency, exponent),
            1 => new RobertsonStiffLaw(consistency, exponent, 100.0 * random.NextDouble()),
            2 => new PowerLaw(consistency, exponent),
            _ => new QuemadaLaw(0.1 * consistency, Math.Pow(10.0, 4.0 * random.NextDouble()), 0.1 + 0.4 * random.NextDouble(), random.NextDouble()),
        };
    }

    [TestCase(0.3, 0.65, 8.0)]
    [TestCase(1.2, 0.45, 2.0)]
    [TestCase(0.05, 1.0, 20.0)]
    [TestCase(0.5, 0.7, 0.0)]
    [TestCase(0.002, 1.5, 5.0)]
    [TestCase(1e-4, 0.8, 40.0)]
    public void RobertsonStiffRecoversExactData(double a, double b, double c)
    {
        var truth = new RobertsonStiffLaw(a, b, c);
        // in any order
        var fit = RheogramFitting.FitRobertsonStiff(SixSpeeds.Reverse().ToArray(), Stresses(truth, SixSpeeds).Reverse().ToArray());
        Assert.That(fit, Is.Not.Null);
        var law = (RobertsonStiffLaw)fit!.Law;
        Assert.That(law.A, Is.EqualTo(a).Within(1e-5).Percent);
        Assert.That(law.B, Is.EqualTo(b).Within(1e-5).Percent);
        Assert.That(law.C, Is.EqualTo(c).Within(1e-6 * (c + 1.0)));
        Assert.That(fit.Converged, Is.True);
    }

    [Test]
    public void RobertsonStiffIsNeverWorseThanThePowerLawOrBinghamFit()
    {
        var random = CreateRandom();
        int compared = 0;
        for (int repeat = 0; repeat < 300; repeat++)
        {
            double[] rates = repeat % 2 == 0 ? SixSpeeds : EightSpeeds;
            double[] stresses = NoisyStresses(RandomLaw(random), rates, random, 0.1);
            if (stresses[^1] < 1.5 * stresses[0])
            {
                continue; // nearly flat: the Bingham fit has no positive viscosity
            }
            compared++;
            double chiSquare = RheogramFitting.FitRobertsonStiff(rates, stresses)!.ChiSquare;
            double limit = 1e-9 * stresses.Sum(stress => stress * stress);
            Assert.That(chiSquare, Is.LessThanOrEqualTo(RheogramFitting.FitPowerLaw(rates, stresses)!.ChiSquare + limit));
            Assert.That(chiSquare, Is.LessThanOrEqualTo(RheogramFitting.FitBingham(rates, stresses).ChiSquare + limit));
        }
        Assert.That(compared, Is.GreaterThan(200));
    }

    [Test]
    public void RobertsonStiffReachesTheLowestChiSquareOfARandomSearch()
    {
        var random = CreateRandom();
        for (int repeat = 0; repeat < 60; repeat++)
        {
            double[] rates = repeat % 2 == 0 ? SixSpeeds : EightSpeeds;
            double[] stresses = NoisyStresses(RandomLaw(random), rates, random, repeat % 3 == 0 ? 0.0 : 0.05);
            var fit = RheogramFitting.FitRobertsonStiff(rates, stresses);
            Assert.That(fit, Is.Not.Null);
            double lowest = double.MaxValue;
            for (int i = 0; i < 2000; i++)
            {
                double shift = i % 10 == 0 ? 0.0 : Math.Pow(10.0, -1.0 + 6.0 * random.NextDouble());
                var shape = new RobertsonStiffLaw(1.0, 0.01 + 1.99 * random.NextDouble(), shift);
                double consistency = rates.Zip(stresses, (rate, stress) => stress * shape.ShearStress(rate)).Sum()
                    / rates.Sum(rate => Math.Pow(shape.ShearStress(rate), 2));
                lowest = Math.Min(lowest, rates.Zip(stresses, (rate, stress) => Math.Pow(stress - consistency * shape.ShearStress(rate), 2)).Sum());
            }
            Assert.That(fit!.ChiSquare, Is.LessThanOrEqualTo(lowest + 1e-6 * stresses.Sum(stress => stress * stress)), $"repeat {repeat}");
        }
    }

    [TestCase(0.00226, 2901.0, 0.437, 0.0)]
    [TestCase(0.02, 150.0, 0.6, 0.15)]
    [TestCase(0.01, 400.0, 0.4, 0.02)]
    [TestCase(0.03, 60.0, 1.0, 0.3)]
    public void QuemadaRecoversExactData(double viscosity, double characteristicRate, double exponent, double chi)
    {
        double[] rates = Enumerable.Range(0, 21).Select(i => 0.1 * Math.Pow(10.0, i / 5.0)).ToArray();
        foreach (double[] set in new[] { rates, SixSpeeds })
        {
            var fit = RheogramFitting.FitQuemada(set, Stresses(new QuemadaLaw(viscosity, characteristicRate, exponent, chi), set));
            Assert.That(fit, Is.Not.Null);
            var law = (QuemadaLaw)fit!.Law;
            Assert.That(law.InfiniteShearViscosity, Is.EqualTo(viscosity).Within(1e-3).Percent);
            Assert.That(law.CharacteristicShearRate, Is.EqualTo(characteristicRate).Within(1e-3).Percent);
            Assert.That(law.Exponent, Is.EqualTo(exponent).Within(1e-5));
            Assert.That(law.Chi, Is.EqualTo(chi).Within(1e-5));
        }
    }

    [Test]
    public void QuemadaKeepsTheYieldStressOfCassonData()
    {
        var casson = new QuemadaLaw(0.015, 400.0, 0.5, 0.0);
        var law = (QuemadaLaw)RheogramFitting.FitQuemada(SixSpeeds, Stresses(casson, SixSpeeds))!.Law;
        Assert.That(law.Exponent, Is.EqualTo(0.5));
        Assert.That(law.Chi, Is.EqualTo(0.0));
        Assert.That(law.YieldStress, Is.EqualTo(6.0).Within(1e-3).Percent);
    }

    [Test]
    public void QuemadaIsAtLeastAsGoodAsCommonlib()
    {
        // The stresses differ by up to 1 %, within the 2 % noise.
        // χ² of commonlib's QuemadaInfiniteZeroViscosityModel.FitTo and QuemadaModel.FitTo, computed 2026-12-16
        var truth = new QuemadaLaw(0.00226, 2901.0, 0.437, 0.0);
        double[] rates = Enumerable.Range(0, 19).Select(i => 0.1 * Math.Pow(1.5, i)).ToArray();
        double[] stresses = rates.Select((rate, i) => (i % 2 == 1 ? 1.02 : 0.98) * truth.ShearStress(rate)).ToArray();
        var fit = RheogramFitting.FitQuemada(rates, stresses)!;
        Assert.That(fit.ChiSquare, Is.LessThan(0.1129662).And.GreaterThan(0.112));
        var commonlib = new QuemadaLaw(0.0022415650510452276, 2915.6693259023132, 0.43727716256859089, 0.0);
        foreach (double rate in rates)
        {
            Assert.That(fit.Law.ShearStress(rate), Is.EqualTo(commonlib.ShearStress(rate)).Within(1.0).Percent);
        }
    }

    [Test]
    public void QuemadaStaysMonotoneWhereTheUnconstrainedFitDoesNot()
    {
        // The Quemada formula with p = 0.55 and χ = 0 fits these stresses exactly, but its stress falls with γ̇ at low rates
        double[] stresses = EightSpeeds.Select(rate => 0.02 * rate * Math.Pow(1.0 + Math.Pow(rate / 200.0, -0.55), 2)).ToArray();
        Assert.Throws<ArgumentOutOfRangeException>(() => new QuemadaLaw(0.02, 200.0, 0.55, 0.0));
        var fit = RheogramFitting.FitQuemada(EightSpeeds, stresses)!;
        Assert.That(fit.ChiSquare, Is.GreaterThan(0.0));
        for (int i = 0; i < stresses.Length; i++)
        {
            Assert.That(fit.Law.ShearStress(EightSpeeds[i]), Is.EqualTo(stresses[i]).Within(5).Percent);
        }
        for (double rate = 1e-6; rate < 1e6; rate *= 1.5)
        {
            Assert.That(fit.Law.ShearStressDerivative(rate), Is.GreaterThanOrEqualTo(-1e-9 * fit.Law.ShearStress(rate) / rate));
        }
    }

    [Test]
    public void QuemadaReachesTheLowestChiSquareOfARandomSearch()
    {
        var random = CreateRandom();
        for (int repeat = 0; repeat < 60; repeat++)
        {
            double[] rates = repeat % 2 == 0 ? SixSpeeds : EightSpeeds;
            double[] stresses = NoisyStresses(RandomLaw(random), rates, random, repeat % 3 == 0 ? 0.0 : 0.05);
            var fit = RheogramFitting.FitQuemada(rates, stresses);
            Assert.That(fit, Is.Not.Null);
            double lowest = double.MaxValue;
            for (int i = 0; i < 2000; i++)
            {
                double rootChi = random.NextDouble();
                double limit = rootChi < 1.0 / 3.0 ? (1.0 + rootChi) / (2.0 * (1.0 - rootChi)) : 1.0;
                double exponent = i % 3 == 0 ? limit : Math.Max(0.01, limit * random.NextDouble());
                var shape = new QuemadaLaw(1.0, Math.Pow(10.0, -1.0 + 8.0 * random.NextDouble()), exponent, rootChi * rootChi);
                double viscosity = rates.Zip(stresses, (rate, stress) => stress * shape.ShearStress(rate)).Sum()
                    / rates.Sum(rate => Math.Pow(shape.ShearStress(rate), 2));
                lowest = Math.Min(lowest, rates.Zip(stresses, (rate, stress) => Math.Pow(stress - viscosity * shape.ShearStress(rate), 2)).Sum());
            }
            Assert.That(fit!.ChiSquare, Is.LessThanOrEqualTo(lowest + 1e-6 * stresses.Sum(stress => stress * stress)), $"repeat {repeat}");
        }
    }

    [TestCase(0.3)]
    [TestCase(0.6)]
    [TestCase(0.9)]
    public void QuemadaDescribesPowerLawDataInTheMeasuredRange(double n)
    {
        var powerLaw = new PowerLaw(0.5, n);
        var law = RheogramFitting.FitQuemada(EightSpeeds, Stresses(powerLaw, EightSpeeds))!.Law;
        foreach (double rate in EightSpeeds)
        {
            Assert.That(law.ShearStress(rate), Is.EqualTo(powerLaw.ShearStress(rate)).Within(0.5).Percent);
        }
    }

    [Test]
    public void ShearThickeningDataGiveANewtonianLikeQuemadaLaw()
    {
        double[] stresses = Stresses(new PowerLaw(0.002, 1.5), SixSpeeds);
        double newtonian = RheogramFitting.FitNewtonian(SixSpeeds, stresses).ChiSquare;
        Assert.That(RheogramFitting.FitQuemada(SixSpeeds, stresses)!.ChiSquare, Is.EqualTo(newtonian).Within(0.1).Percent);
    }

    [Test]
    public void InvalidInputIsRejected()
    {
        Assert.Throws<ArgumentException>(() => RheogramFitting.FitRobertsonStiff(new[] { 1.0, 2.0, 2.0 }, new[] { 1.0, 2.0, 3.0 }));
        Assert.Throws<ArgumentException>(() => RheogramFitting.FitQuemada(new[] { 1.0, 2.0, 3.0, 3.0 }, new[] { 1.0, 2.0, 3.0, 4.0 }));
        Assert.Throws<ArgumentException>(() => RheogramFitting.FitQuemada(new[] { 1.0, 2.0, 3.0 }, new[] { 1.0, 2.0, 3.0 }));
        double[] rates = { 1.0, 2.0, 3.0, 4.0 };
        double[] negative = { -1.0, -2.0, -3.0, -4.0 };
        Assert.That(RheogramFitting.FitQuemada(rates, negative), Is.Null);
        Assert.That(RheogramFitting.FitRobertsonStiff(rates, negative), Is.Null);
    }
}

namespace OSDC.DotnetLibraries.Drilling.Rheology.UnitTest;

/// <summary>
/// <see cref="CouetteRheometer"/> and <see cref="RheometerCorrection"/>. Random data uses a fixed seed that the RHEOLOGY_TEST_SEED
/// environment variable overrides.
/// </summary>
public class RheometerCorrectionTests
{
    private static readonly double[] AngularSpeeds = new[] { 3.0, 6.0, 100.0, 200.0, 300.0, 600.0 }.Select(rpm => rpm * Math.PI / 30.0).ToArray();

    private static readonly CouetteRheometer Fann = CouetteRheometer.FannR1B1;

    private static Random CreateRandom()
    {
        string? setting = Environment.GetEnvironmentVariable("RHEOLOGY_TEST_SEED");
        int seed = int.TryParse(setting, out int parsed) ? parsed : 1;
        TestContext.WriteLine($"RHEOLOGY_TEST_SEED = {seed}");
        return new Random(seed);
    }

    private static HerschelBulkleyLaw RandomMud(Random random) =>
        new(0.5 + 9.5 * random.NextDouble(), Math.Pow(10.0, -1.3 + 1.3 * random.NextDouble()), 0.4 + 0.5 * random.NextDouble());

    /// <summary>
    /// The stress at the bob from the angular velocity across the gap, Ω = ∫γ̇ dr/r, by the midpoint rule in ln r and bisection. It
    /// shares no code with the package.
    /// </summary>
    private static double ShearStressByIntegration(CouetteRheometer rheometer, HerschelBulkleyLaw law, double angularSpeed)
    {
        const int steps = 2000;
        double AngularSpeed(double bobStress)
        {
            double yielded = law.YieldStress > 0.0
                ? Math.Min(rheometer.RotorRadius, rheometer.BobRadius * Math.Sqrt(bobStress / law.YieldStress))
                : rheometer.RotorRadius;
            double width = Math.Log(yielded / rheometer.BobRadius) / steps;
            double sum = 0.0;
            for (int i = 0; i < steps; i++)
            {
                double stress = bobStress * Math.Exp(-2.0 * (i + 0.5) * width);
                sum += Math.Pow(Math.Max(0.0, stress - law.YieldStress) / law.Consistency, 1.0 / law.FlowBehaviourIndex);
            }
            return sum * width;
        }

        double low = law.YieldStress;
        double high = law.YieldStress + law.Consistency * Math.Pow(1000.0 * angularSpeed, law.FlowBehaviourIndex) + 1.0;
        for (int i = 0; i < 60; i++)
        {
            double middle = 0.5 * (low + high);
            if (AngularSpeed(middle) < angularSpeed)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }
        return 0.5 * (low + high);
    }

    private static double[] Torques(HerschelBulkleyLaw law, Random? random = null, double noise = 0.0) =>
        AngularSpeeds.Select(speed => Fann.Torque(ShearStressByIntegration(Fann, law, speed), Fann.EndEffect(law, speed))
            * (random == null ? 1.0 : 1.0 + noise * (2.0 * random.NextDouble() - 1.0))).ToArray();

    [Test]
    public void NewtonianShearRateIsTheFannFactor()
    {
        Assert.That(Fann.NewtonianShearRate(Math.PI / 30.0), Is.EqualTo(1.7023).Within(1e-4));
        Assert.That(Fann.AngularSpeedOfNewtonianShearRate(Fann.NewtonianShearRate(12.0)), Is.EqualTo(12.0).Within(1e-12));
        Assert.That(Fann.ShearRate(new NewtonianLaw(0.02), 12.0), Is.EqualTo(Fann.NewtonianShearRate(12.0)).Within(1e-10));
    }

    [TestCase(5.0, 0.3, 0.65)]
    [TestCase(5.0, 1.0, 0.45)]
    [TestCase(0.0, 0.5, 0.5)]
    [TestCase(2.0, 0.02, 1.0)]
    [TestCase(0.01, 0.1, 0.8)]
    [TestCase(15.0, 0.005, 1.3)]
    public void ShearRateMatchesAnIndependentIntegration(double yieldStress, double consistency, double exponent)
    {
        var law = new HerschelBulkleyLaw(yieldStress, consistency, exponent);
        foreach (double speed in AngularSpeeds)
        {
            Assert.That(law.ShearStress(Fann.ShearRate(law, speed)), Is.EqualTo(ShearStressByIntegration(Fann, law, speed)).Within(1e-4).Percent);
        }
    }

    [Test]
    public void ShearRateIsContinuousAtZeroYieldStress()
    {
        foreach (double speed in AngularSpeeds)
        {
            double withoutYieldStress = Fann.ShearRate(new HerschelBulkleyLaw(0.0, 0.5, 0.6), speed);
            Assert.That(Fann.ShearRate(new HerschelBulkleyLaw(1e-10, 0.5, 0.6), speed), Is.EqualTo(withoutYieldStress).Within(1e-7).Percent);
        }
    }

    // nearly all of the gap unyielded, and nearly no dependence of the stress on the rate
    [TestCase(50.0, 1e-4, 1.0)]
    [TestCase(50.0, 1e-6, 0.2)]
    [TestCase(1.0, 0.5, 0.01)]
    [TestCase(5.0, 1e-4, 2.0)]
    public void ShearRateIsFiniteAndIncreasesWithSpeedForExtremeLaws(double yieldStress, double consistency, double exponent)
    {
        var law = new HerschelBulkleyLaw(yieldStress, consistency, exponent);
        double[] rates = AngularSpeeds.Select(speed => Fann.ShearRate(law, speed)).ToArray();
        Assert.That(rates, Has.All.Matches<double>(double.IsFinite));
        Assert.That(rates, Is.Ordered.Ascending);
        Assert.That(rates[0], Is.GreaterThan(Fann.NewtonianShearRate(AngularSpeeds[0])));
    }

    /// <summary>Corrected shear rates that Cayeux and Pelfrene published (OSDC presentation, 27 March 2023, slide 22).</summary>
    [Test]
    public void ShearRateReproducesThePublishedExample()
    {
        var law = new HerschelBulkleyLaw(2.5947, 0.7419, 0.636);
        double[] newtonian = { 1.08, 2.16, 4.33, 8.65, 17.30, 34.60, 69.20, 138.40, 276.80, 553.61 };
        double[] corrected = { 1.51, 2.74, 5.12, 9.79, 18.99, 37.23, 73.50, 145.77, 289.95, 577.86 };
        for (int i = 0; i < newtonian.Length; i++)
        {
            Assert.That(Fann.ShearRate(law, Fann.AngularSpeedOfNewtonianShearRate(newtonian[i])), Is.EqualTo(corrected[i]).Within(0.02));
        }
    }

    /// <summary>Simulated values read from the graph of Lac and Parry (2017) for R1B1 at low Reynolds number.</summary>
    [TestCase(1.0, 0.01, 0.097)]
    [TestCase(1.0, 1.0, 0.111)]
    [TestCase(1.0, 10.0, 0.188)]
    [TestCase(1.0, 33.0, 0.242)]
    [TestCase(0.5, 0.01, 0.164)]
    [TestCase(0.5, 1.0, 0.193)]
    [TestCase(0.5, 10.0, 0.255)]
    [TestCase(0.2, 1000.0, 0.27)]
    public void EndEffectMatchesTheGraphOfLacAndParry(double exponent, double binghamNumber, double expected)
    {
        // at any speed: the end effect depends on the speed only through B = τy/(K·Ωⁿ)
        foreach (double speed in AngularSpeeds)
        {
            var law = new HerschelBulkleyLaw(binghamNumber * 0.4 * Math.Pow(speed, exponent), 0.4, exponent);
            Assert.That(Fann.EndEffect(law, speed), Is.EqualTo(expected).Within(0.004));
        }
    }

    /// <summary>
    /// The end effect of a Newtonian fluid, calculated from the creeping-flow equation around a bob with one flat and one 30° conical end.
    /// The geometry is simplified, so the values are only good to about 0.02, but Lac and Parry's function must agree with them alone, not
    /// when multiplied by the conventional 1.064.
    /// </summary>
    [Test]
    public void EndEffectOfANewtonianFluidIsTheWholeEndEffect()
    {
        var water = new NewtonianLaw(0.001);
        Assert.That(CouetteRheometer.FannR1B1.EndEffect(water, 10.0), Is.EqualTo(0.10).Within(0.02));
        Assert.That(CouetteRheometer.FannR1B5.EndEffect(water, 10.0), Is.EqualTo(0.15).Within(0.02));
        Assert.That(CouetteRheometer.FannR1B2.EndEffect(water, 10.0), Is.EqualTo(0.21).Within(0.03));
    }

    [Test]
    public void EndEffectFunctionIsChosenByTheDimensions()
    {
        var law = new HerschelBulkleyLaw(5.0, 0.3, 0.65);
        var measured = new CouetteRheometer(0.017245, 0.017245 + 0.00117, 0.0381, 0.1);
        Assert.That(measured.HasEndEffectFunction, Is.True);
        Assert.That(measured.EndEffect(law, 10.0), Is.EqualTo(Fann.EndEffect(law, 10.0)));
        var other = new CouetteRheometer(0.0133, 0.01443, 0.04, 0.1);
        Assert.That(other.HasEndEffectFunction, Is.False);
        Assert.That(other.EndEffect(law, 10.0), Is.EqualTo(0.1));
        Assert.That(new CouetteRheometer(0.017245, 0.018415, 0.06).HasEndEffectFunction, Is.False, "the end effect depends on the length");
    }

    [Test]
    public void CorrectionRecoversTheMud()
    {
        var random = CreateRandom();
        for (int repeat = 0; repeat < 100; repeat++)
        {
            HerschelBulkleyLaw mud = RandomMud(random);
            CorrectedRheogram? corrected = RheometerCorrection.Correct(Fann, AngularSpeeds, Torques(mud));
            Assert.That(corrected, Is.Not.Null);
            Assert.That(corrected!.Fit.Converged, Is.True);
            Assert.That(corrected.Law.YieldStress, Is.EqualTo(mud.YieldStress).Within(0.01).Percent);
            Assert.That(corrected.Law.Consistency, Is.EqualTo(mud.Consistency).Within(0.01).Percent);
            Assert.That(corrected.Law.FlowBehaviourIndex, Is.EqualTo(mud.FlowBehaviourIndex).Within(0.01).Percent);
            for (int i = 0; i < AngularSpeeds.Length; i++)
            {
                Assert.That(corrected.ShearStresses[i], Is.EqualTo(ShearStressByIntegration(Fann, mud, AngularSpeeds[i])).Within(0.001).Percent);
                Assert.That(mud.ShearStress(corrected.ShearRates[i]), Is.EqualTo(corrected.ShearStresses[i]).Within(0.001).Percent);
            }
        }
    }

    // with and without a yield stress, including Newtonian fluids
    [TestCase(0.0, 0.02, 1.0)]
    [TestCase(0.0, 0.3, 0.7)]
    [TestCase(0.0, 1.0, 0.4)]
    [TestCase(1.0, 0.02, 1.0)]
    [TestCase(5.0, 0.3, 0.65)]
    public void CorrectionGivesAResultForNoisyReadings(double yieldStress, double consistency, double exponent)
    {
        var random = CreateRandom();
        var fluid = new HerschelBulkleyLaw(yieldStress, consistency, exponent);
        double[] exact = AngularSpeeds.Select(speed => ShearStressByIntegration(Fann, fluid, speed)).ToArray();
        double[] torques = Torques(fluid);
        for (int repeat = 0; repeat < 100; repeat++)
        {
            double[] noisy = torques.Select(torque => torque * (1.0 + 0.02 * (2.0 * random.NextDouble() - 1.0))).ToArray();
            CorrectedRheogram? corrected = RheometerCorrection.Correct(Fann, AngularSpeeds, noisy);
            Assert.That(corrected, Is.Not.Null);
            Assert.That(corrected!.Fit.Converged, Is.True);
            Assert.That(corrected.Law.YieldStress, Is.GreaterThanOrEqualTo(0.0));
            for (int i = 0; i < exact.Length; i++)
            {
                Assert.That(corrected.ShearStresses[i], Is.EqualTo(exact[i]).Within(10.0).Percent);
            }
        }
    }

    [Test]
    public void CorrectionKeepsTheOrderOfTheReadings()
    {
        double[] torques = Torques(new HerschelBulkleyLaw(5.0, 0.3, 0.65));
        CorrectedRheogram ascending = RheometerCorrection.Correct(Fann, AngularSpeeds, torques)!;
        CorrectedRheogram descending = RheometerCorrection.Correct(Fann, AngularSpeeds.Reverse().ToArray(), torques.Reverse().ToArray())!;
        for (int i = 0; i < torques.Length; i++)
        {
            Assert.That(descending.ShearRates[^(i + 1)], Is.EqualTo(ascending.ShearRates[i]).Within(1e-5).Percent);
            Assert.That(descending.ShearStresses[^(i + 1)], Is.EqualTo(ascending.ShearStresses[i]).Within(1e-5).Percent);
        }
    }

    [Test]
    public void CorrectionUsesTheConstantEndEffectOfOtherRheometers()
    {
        var rheometer = new CouetteRheometer(0.0133, 0.01443, 0.04, 0.1);
        var mud = new HerschelBulkleyLaw(5.0, 0.3, 0.65);
        double[] torques = AngularSpeeds.Select(speed => rheometer.Torque(ShearStressByIntegration(rheometer, mud, speed), 0.1)).ToArray();
        HerschelBulkleyLaw law = RheometerCorrection.Correct(rheometer, AngularSpeeds, torques)!.Law;
        Assert.That(law.YieldStress, Is.EqualTo(5.0).Within(0.01).Percent);
        Assert.That(law.Consistency, Is.EqualTo(0.3).Within(0.01).Percent);
        Assert.That(law.FlowBehaviourIndex, Is.EqualTo(0.65).Within(0.01).Percent);
    }

    [Test]
    public void EachCorrectionCanBeLeftOut()
    {
        var mud = new HerschelBulkleyLaw(5.0, 0.3, 0.65);
        double[] torques = Torques(mud);
        CorrectedRheogram ratesOnly = RheometerCorrection.Correct(Fann, AngularSpeeds, torques, correctEndEffects: false)!;
        CorrectedRheogram stressesOnly = RheometerCorrection.Correct(Fann, AngularSpeeds, torques, correctShearRates: false)!;
        for (int i = 0; i < torques.Length; i++)
        {
            Assert.That(ratesOnly.ShearStresses[i], Is.EqualTo(Fann.ShearStress(torques[i], 0.064)).Within(1e-9).Percent);
            Assert.That(ratesOnly.ShearRates[i], Is.GreaterThan(Fann.NewtonianShearRate(AngularSpeeds[i])));
            Assert.That(stressesOnly.ShearRates[i], Is.EqualTo(Fann.NewtonianShearRate(AngularSpeeds[i])).Within(1e-9).Percent);
            Assert.That(stressesOnly.ShearStresses[i], Is.LessThan(ratesOnly.ShearStresses[i]));
        }
    }

    [Test]
    public void StandardDeviationsOnlyScaleChiSquare()
    {
        double[] torques = Torques(new HerschelBulkleyLaw(5.0, 0.3, 0.65), new Random(1), 0.02);
        CorrectedRheogram plain = RheometerCorrection.Correct(Fann, AngularSpeeds, torques)!;
        CorrectedRheogram weighted = RheometerCorrection.Correct(Fann, AngularSpeeds, torques, Enumerable.Repeat(0.25, 6).ToArray())!;
        Assert.That(weighted.Law.YieldStress, Is.EqualTo(plain.Law.YieldStress));
        Assert.That(weighted.Fit.ChiSquare, Is.EqualTo(16.0 * plain.Fit.ChiSquare).Within(1e-9).Percent);
    }

    [Test]
    public void FallingTorquesGiveNoResult()
    {
        Assert.That(RheometerCorrection.Correct(Fann, AngularSpeeds, new[] { 6e-4, 5e-4, 4e-4, 3e-4, 2e-4, 1e-4 }), Is.Null);
    }

    [Test]
    public void InvalidInputIsRejected()
    {
        double[] torques = { 1e-4, 2e-4, 3e-4 };
        Assert.Throws<ArgumentException>(() => RheometerCorrection.Correct(Fann, new[] { 1.0, 2.0 }, torques));
        Assert.Throws<ArgumentException>(() => RheometerCorrection.Correct(Fann, new[] { 0.0, 1.0, 2.0 }, torques));
        Assert.Throws<ArgumentException>(() => RheometerCorrection.Correct(Fann, new[] { 1.0, 1.0, 2.0 }, torques));
        Assert.Throws<ArgumentException>(() => RheometerCorrection.Correct(Fann, new[] { 1.0, 2.0, 3.0 }, new[] { 1e-4, double.NaN, 3e-4 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CouetteRheometer(0.02, 0.02, 0.04));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CouetteRheometer(0.017, 0.018, 0.04, -0.1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Fann.ShearRate(new NewtonianLaw(1.0), 0.0));
    }
}

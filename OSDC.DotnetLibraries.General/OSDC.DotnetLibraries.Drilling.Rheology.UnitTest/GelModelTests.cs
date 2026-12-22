namespace OSDC.DotnetLibraries.Drilling.Rheology.UnitTest;

/// <summary><see cref="GelModel"/> against the published measurements it is based on.</summary>
public class GelModelTests
{
    private const double Minute = 60.0;

    // SPE/IADC 79843, Table 2: 10 g/l Laponite at 6 rpm. Initial stress [Pa] after a gelling time [min]; mean final stress 19.65 Pa
    private static readonly double[] LaponiteTimes = new[] { 0.5, 1.0, 2.0, 4.0, 8.0, 16.0, 32.0 }.Select(t => t * Minute).ToArray();
    private static readonly double[] LaponiteGel = new[] { 38.3, 39.9, 41.4, 41.9, 44.5, 47.0, 46.5 }.Select(s => s - 19.65).ToArray();

    // SPE/IADC 105881, Table 6: K, the gel strength after 10 min [Pa], of fluid B at temperatures in °F. The value at 50 °F is out of
    // line with the others and with the law of the paper (16.1 Pa), possibly a misprint
    private static readonly double[] ParaffinTemperatures = new[] { 40.0, 50.0, 60.0, 70.0, 80.0, 90.0, 130.0 }.Select(f => (f - 32.0) / 1.8 + 273.15).ToArray();
    private static readonly double[] ParaffinGel = { 17.86, 18.86, 14.93, 12.88, 11.21, 10.17, 6.11 };

    private static GelModel Model(double exponent = 0.0) => new(2.2, 0.01, 0.7, 10.0, 100.0, 277.6, exponent);

    [Test]
    public void BuildUpFitGivesThePublishedLogarithmicLaw()
    {
        (double slope, double time) = GelModel.FitBuildUp(LaponiteTimes, LaponiteGel);
        double atOneMinute = slope * Math.Log(1.0 + Minute / time);
        TestContext.WriteLine($"C = {slope:F2} Pa (paper 2.2 ± 0.2), strength after 1 min {atOneMinute:F2} Pa (paper 20.1 ± 0.4), tb = {time:G3} s");
        Assert.Multiple(() =>
        {
            Assert.That(slope, Is.EqualTo(2.2).Within(0.2));
            Assert.That(atOneMinute, Is.EqualTo(20.1).Within(0.4));
            var model = new GelModel(slope, time, 0.7, 10.0, 100.0);
            for (int i = 0; i < LaponiteTimes.Length; i++)
            {
                Assert.That(model.Strength(model.AfterRest(LaponiteTimes[i])), Is.EqualTo(LaponiteGel[i]).Within(1.5));
            }
        });
    }

    [Test]
    public void TemperatureFitGivesThePublishedExponent()
    {
        double exponent = GelModel.FitTemperatureExponent(ParaffinTemperatures, ParaffinGel);
        TestContext.WriteLine($"b = {exponent:F3} (paper −6.705)");
        // The published law, a = 18.41 Pa at 277.6 K
        GelState state = Model().AfterRest(10.0 * Minute);
        double reference = Model(-6.7049).Strength(state, 277.6);
        Assert.Multiple(() =>
        {
            Assert.That(exponent, Is.EqualTo(-6.7049).Within(0.35));
            for (int i = 0; i < ParaffinGel.Length; i++)
            {
                double predicted = 18.41 * Model(-6.7049).Strength(state, ParaffinTemperatures[i]) / reference;
                Assert.That(predicted, Is.EqualTo(ParaffinGel[i]).Within(i == 1 ? 15.0 : 6.0).Percent, $"{ParaffinTemperatures[i]:F1} K");
            }
        });
    }

    [Test]
    public void LongRestIsPredictedFromShortOnes()
    {
        // Ghofrani, Bosch and Strahl, J. Can. Pet. Tech. 39 (2000) no. 5, Tables 4 and 5: gel strength [dPa] of two bentonite muds up
        // to two days. Fitted to the first two; the paper's own extrapolation is 24.5 and 43.3 % low at the end
        (double[] Times, double[] Strengths)[] muds =
        {
            (new[] { 30.0, 60.0, 125.0, 505.0, 1510.0, 2930.0 }, new[] { 938.0, 1135.0, 1240.0, 1553.0, 1718.0, 1892.0 }),
            (new[] { 30.0, 65.0, 128.0, 458.0, 1440.0, 2880.0 }, new[] { 528.0, 747.0, 946.0, 1519.0, 1917.0, 2019.0 })
        };
        foreach ((double[] times, double[] strengths) in muds)
        {
            double[] seconds = times.Select(t => t * Minute).ToArray(), pascals = strengths.Select(s => 0.1 * s).ToArray();
            (double slope, double time) = GelModel.FitBuildUp(seconds[..2], pascals[..2]);
            double[] errors = seconds.Select((t, i) => 100.0 * (slope * Math.Log(1.0 + t / time) / pascals[i] - 1.0)).ToArray();
            TestContext.WriteLine($"C = {slope:F2} Pa, tb = {time:F1} s; errors [%] {string.Join(", ", errors.Select(e => e.ToString("F1")))}");
            Assert.Multiple(() =>
            {
                Assert.That(Math.Abs(errors[0]), Is.LessThan(1e-3));
                Assert.That(Math.Abs(errors[1]), Is.LessThan(1e-3));
                Assert.That(errors.Max(Math.Abs), Is.LessThan(25.0));
            });
        }
    }

    [Test]
    public void FitRecoversTheLawAndTakesGelsThatDoNotGrow()
    {
        Assert.Multiple(() =>
        {
            foreach (double time in new[] { 1e-6, 1.0, 100.0, 3000.0 })
            {
                double[] times = { 10.0, 600.0, 1800.0 };
                (double slope, double fitted) = GelModel.FitBuildUp(times, times.Select(t => 3.0 * Math.Log(1.0 + t / time)).ToArray());
                Assert.That(slope, Is.EqualTo(3.0).Within(1e-4), $"tb = {time}");
                Assert.That(Math.Log(fitted), Is.EqualTo(Math.Log(time)).Within(1e-4), $"tb = {time}");
            }
            // Flat gels, and a reading that falls
            foreach (double second in new[] { 8.0, 7.5 })
            {
                (double slope, double time) = GelModel.FitBuildUp(new[] { 10.0, 600.0 }, new[] { 8.0, second });
                var flat = new GelModel(slope, time, 0.7, 10.0, 100.0);
                Assert.That(flat.Strength(flat.AfterRest(10.0)), Is.EqualTo(0.5 * (8.0 + second)).Within(1.0).Percent);
                Assert.That(flat.Strength(flat.AfterRest(600.0)), Is.EqualTo(0.5 * (8.0 + second)).Within(1.0).Percent);
            }
        });
    }

    [Test]
    public void StepsDoNotDependOnTheirLength()
    {
        GelModel model = Model();
        GelState built = default;
        for (int i = 0; i < 10000; i++)
        {
            built = model.Rest(built, 0.06);
        }
        GelState broken = built;
        for (int i = 0; i < 1000; i++)
        {
            broken = model.Flow(broken, 0.05);
        }
        Assert.Multiple(() =>
        {
            Assert.That(model.Strength(built), Is.EqualTo(model.Strength(model.AfterRest(600.0))).Within(1e-9));
            Assert.That(model.Strength(broken), Is.EqualTo(model.Strength(model.Flow(built, 50.0))).Within(1e-9));
            // The sum of the two exponentials
            Assert.That(model.Strength(broken), Is.EqualTo(model.Strength(built) * (0.7 * Math.Exp(-5.0) + 0.3 * Math.Exp(-0.5))).Within(1e-9));
            Assert.That(model.Strength(model.Rest(default, 0.0)), Is.EqualTo(0.0));
        });
    }

    [Test]
    public void APartlyBrokenGelIsAtLeastAsStrongAsANewOne()
    {
        GelModel model = Model();
        GelState rested = model.AfterRest(3600.0);
        foreach (double flow in new[] { 0.0, 5.0, 30.0, 300.0, 1e5 })
        {
            foreach (double rest in new[] { 0.01, 1.0, 60.0, 3600.0 })
            {
                double again = model.Strength(model.Rest(model.Flow(rested, flow), rest));
                Assert.That(again, Is.GreaterThanOrEqualTo(model.Strength(model.AfterRest(rest)) - 1e-12));
                Assert.That(again, Is.LessThanOrEqualTo(model.Strength(model.AfterRest(3600.0 + rest)) + 1e-12));
            }
        }
    }

    [Test]
    public void TemperatureOnlyScalesTheStrength()
    {
        GelState state = Model().AfterRest(600.0);
        Assert.Multiple(() =>
        {
            Assert.That(Model().Strength(state, 350.0), Is.EqualTo(Model().Strength(state)));
            Assert.That(Model(-6.7).Strength(state, 277.6), Is.EqualTo(Model().Strength(state)).Within(1e-12));
            Assert.That(Model(-6.7).Strength(state, 300.0), Is.LessThan(Model().Strength(state)));
            Assert.That(Model(2.0).Strength(state, 300.0), Is.GreaterThan(Model().Strength(state)));
        });
    }

    [Test]
    public void InvalidInputIsRejected()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new GelModel(0.0, 1.0, 0.7, 10.0, 100.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new GelModel(1.0, double.NaN, 0.7, 10.0, 100.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new GelModel(1.0, 1.0, 1.1, 10.0, 100.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new GelModel(1.0, 1.0, 0.7, 100.0, 10.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new GelModel(1.0, 1.0, 0.7, 10.0, 100.0, 0.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => Model().Rest(default, -1.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => Model().Flow(default, double.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => Model().Strength(default, 0.0));
            Assert.Throws<ArgumentException>(() => GelModel.FitBuildUp(new[] { 10.0, 10.0 }, new[] { 5.0, 6.0 }));
            Assert.Throws<ArgumentException>(() => GelModel.FitBuildUp(new[] { 10.0, 600.0 }, new[] { 5.0 }));
            Assert.Throws<ArgumentOutOfRangeException>(() => GelModel.FitBuildUp(new[] { 10.0, 600.0 }, new[] { 0.0, 6.0 }));
        });
    }
}

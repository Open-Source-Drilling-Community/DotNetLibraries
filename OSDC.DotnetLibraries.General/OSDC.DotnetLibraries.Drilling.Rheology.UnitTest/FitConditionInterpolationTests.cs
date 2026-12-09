using OSDC.DotnetLibraries.Drilling.Rheology;

namespace OSDC.DotnetLibraries.Drilling.Rheology.UnitTest;

/// <summary>
/// Ported from NORCE Models' <c>RheologyGridInterpolationTests</c>, plus fits that do not form a grid and friction
/// interpolated over fits.
/// </summary>
public class FitConditionInterpolationTests
{
    private static readonly double[] Pressures = { 100.0, 200.0, 400.0 };
    private static readonly double[] Temperatures = { 300.0, 350.0 };

    // Values grow with pressure and fall with temperature.
    private static readonly double[,] Values =
    {
        { 10.0, 8.0 },
        { 14.0, 11.0 },
        { 22.0, 15.0 },
    };

    /// <summary>Fit i at pressure index i / 2 and temperature index i % 2, listed in a shuffled order.</summary>
    private static readonly int[] Order = { 3, 0, 5, 1, 4, 2 };

    private static readonly FitConditionInterpolation Grid =
        new(Order.Select(i => (Pressures[i / 2], Temperatures[i % 2])).ToList());

    private static double Evaluate(double pressure, double temperature) =>
        Grid.Interpolate(0, (_, fit) => Values[Order[fit] / 2, Order[fit] % 2], pressure, temperature);

    private static void AssertContinuous(Func<double, double> function, double x)
    {
        double below = function(x);
        double above = function(Math.BitIncrement(x));
        Assert.That(above, Is.EqualTo(below).Within(1e-12).Percent);
    }

    [Test]
    public void InsideABlockIsBilinear()
    {
        double low = 0.75 * 10.0 + 0.25 * 14.0;
        double high = 0.75 * 8.0 + 0.25 * 11.0;
        Assert.That(Evaluate(125.0, 325.0), Is.EqualTo(0.5 * low + 0.5 * high).Within(1e-12));
    }

    [Test]
    public void SecondPressureBlockUsesItsOwnNodes()
    {
        Assert.That(Evaluate(300.0, 350.0), Is.EqualTo(0.5 * 11.0 + 0.5 * 15.0).Within(1e-12));
        Assert.That(Evaluate(300.0, 300.0), Is.EqualTo(0.5 * 14.0 + 0.5 * 22.0).Within(1e-12));
    }

    [Test]
    public void NodesReturnTheirValues()
    {
        for (int ip = 0; ip < Pressures.Length; ip++)
        {
            for (int it = 0; it < Temperatures.Length; it++)
            {
                Assert.That(Evaluate(Pressures[ip], Temperatures[it]), Is.EqualTo(Values[ip, it]));
            }
        }
    }

    [Test]
    public void OnlyTheBlockIsEvaluated()
    {
        var requested = new HashSet<(int, int)>();
        Grid.Interpolate(0, (_, fit) =>
        {
            requested.Add((Order[fit] / 2, Order[fit] % 2));
            return 1.0;
        }, 150.0, 320.0);
        Assert.That(requested, Is.EquivalentTo(new[] { (0, 0), (1, 0), (0, 1), (1, 1) }));
        Assert.That(Grid.FitsUsed(150.0, 320.0).Select(fit => (Order[fit] / 2, Order[fit] % 2)), Is.EquivalentTo(requested));
    }

    [Test]
    public void ExtrapolationExtendsByOneSpacingAndIsConstantBeyond()
    {
        Assert.That(Evaluate(500.0, 300.0), Is.EqualTo(26.0).Within(1e-12));
        Assert.That(Evaluate(600.0, 300.0), Is.EqualTo(30.0).Within(1e-12));
        Assert.That(Evaluate(1e9, 300.0), Is.EqualTo(30.0).Within(1e-12));
        Assert.That(Evaluate(100.0, 275.0), Is.EqualTo(11.0).Within(1e-12));
        Assert.That(Evaluate(100.0, 250.0), Is.EqualTo(12.0).Within(1e-12));
        Assert.That(Evaluate(100.0, 100.0), Is.EqualTo(12.0).Within(1e-12));
        Assert.That(Evaluate(100.0, 375.0), Is.EqualTo(7.0).Within(1e-12));
        Assert.That(Evaluate(100.0, 1000.0), Is.EqualTo(6.0).Within(1e-12));
        Assert.That(Evaluate(50.0, 300.0), Is.EqualTo(8.0).Within(1e-12));
    }

    [Test]
    public void SegmentClampsAroundTheEndValue()
    {
        Assert.That(FitConditionInterpolation.InterpolateSegment(0.0, 30.0, 1.0, 10.0, 2.0), Is.EqualTo(5.0));
        Assert.That(FitConditionInterpolation.InterpolateSegment(1.0, 10.0, 2.0, 30.0, 0.0), Is.EqualTo(5.0));
        Assert.That(FitConditionInterpolation.InterpolateSegment(1.0, 10.0, 2.0, -10.0, 0.0), Is.EqualTo(20.0));
        Assert.That(FitConditionInterpolation.InterpolateSegment(0.0, -10.0, 1.0, 10.0, 2.0), Is.EqualTo(20.0));
        Assert.That(FitConditionInterpolation.InterpolateSegment(0.0, -30.0, 1.0, -10.0, 2.0), Is.EqualTo(-5.0));
        Assert.That(FitConditionInterpolation.InterpolateSegment(0.0, -1.0, 1.0, -10.0, 2.0), Is.EqualTo(-19.0));
        Assert.That(FitConditionInterpolation.InterpolateSegment(0.0, 10.0, 1.0, -10.0, 2.0), Is.EqualTo(-20.0));
        Assert.That(FitConditionInterpolation.InterpolateSegment(0.0, 5.0, 1.0, 0.0, 2.0), Is.EqualTo(0.0));
        Assert.That(FitConditionInterpolation.InterpolateSegment(0.1, 3.3, 0.7, 9.9, 0.1), Is.EqualTo(3.3));
        Assert.That(FitConditionInterpolation.InterpolateSegment(0.1, 3.3, 0.7, 9.9, 0.7), Is.EqualTo(9.9));
    }

    [Test]
    public void DegenerateAxesUseOrderZero()
    {
        var row = new FitConditionInterpolation(new[] { (1e5, 300.0), (1e5, 350.0), (1e5, 450.0) });
        double[] rowValues = { 4.0, 6.0, 10.0 };
        Assert.That(row.Interpolate(0, (_, fit) => rowValues[fit], 5e7, 325.0), Is.EqualTo(5.0).Within(1e-12));

        var column = new FitConditionInterpolation(new[] { (1e5, 300.0), (2e5, 300.0) });
        double[] columnValues = { 4.0, 8.0 };
        Assert.That(column.Interpolate(0, (_, fit) => columnValues[fit], 1.5e5, 999.0), Is.EqualTo(6.0).Within(1e-12));

        var single = new FitConditionInterpolation(new[] { (1e5, 300.0) });
        Assert.That(single.Interpolate(0, (_, _) => 7.0, 9e9, -5.0), Is.EqualTo(7.0));
    }

    [Test]
    public void NegativePressureEqualsZeroPressure()
    {
        Assert.That(Evaluate(-30.0, 320.0), Is.EqualTo(Evaluate(0.0, 320.0)));
    }

    [Test]
    public void LocateBlockPlacesValuesOnTheAxis()
    {
        double[] axis = { 10.0, 20.0, 30.0 };
        Assert.That(FitConditionInterpolation.LocateBlock(axis, 5.0), Is.EqualTo((0, 1)));
        Assert.That(FitConditionInterpolation.LocateBlock(axis, 20.0), Is.EqualTo((0, 1)));
        Assert.That(FitConditionInterpolation.LocateBlock(axis, 25.0), Is.EqualTo((1, 1)));
        Assert.That(FitConditionInterpolation.LocateBlock(axis, 35.0), Is.EqualTo((1, 1)));
        Assert.That(FitConditionInterpolation.LocateBlock(new[] { 10.0 }, 99.0), Is.EqualTo((0, 0)));
    }

    [Test]
    public void ContinuousAcrossNodeLinesAndCaps()
    {
        AssertContinuous(pressure => Evaluate(pressure, 320.0), 200.0);
        AssertContinuous(pressure => Evaluate(pressure, 320.0), 600.0);
        AssertContinuous(temperature => Evaluate(150.0, temperature), 250.0);
        AssertContinuous(temperature => Evaluate(150.0, temperature), 400.0);
        AssertContinuous(x => FitConditionInterpolation.InterpolateSegment(0.0, 10.0, 1.0, 30.0, x), -0.25);
        AssertContinuous(x => FitConditionInterpolation.InterpolateSegment(0.0, 30.0, 1.0, 10.0, x), 1.25);
    }

    [Test]
    public void PressureLevelsNeedNotShareTemperatures()
    {
        // level 1e5 Pa: 300 and 400 K; level 3e5 Pa: 320, 360 and 420 K. Value = p/1e5 + T/100 is linear, so it is reproduced.
        var conditions = new[] { (1e5, 300.0), (1e5, 400.0), (3e5, 320.0), (3e5, 360.0), (3e5, 420.0) };
        var interpolation = new FitConditionInterpolation(conditions);
        double Value(int fit) => conditions[fit].Item1 / 1e5 + conditions[fit].Item2 / 100.0;
        foreach (double p in new[] { 1e5, 1.5e5, 2.9e5, 3e5 })
        {
            foreach (double t in new[] { 320.0, 350.0, 380.0, 400.0 })
            {
                Assert.That(interpolation.Interpolate(0, (_, fit) => Value(fit), p, t), Is.EqualTo(p / 1e5 + t / 100.0).Within(1e-12));
            }
        }
    }

    [Test]
    public void DuplicateConditionsAreRejected()
    {
        Assert.Throws<ArgumentException>(() => new FitConditionInterpolation(new[] { (1e5, 300.0), (1e5, 300.0) }));
        Assert.Throws<ArgumentException>(() => new FitConditionInterpolation(Array.Empty<(double, double)>()));
        Assert.Throws<ArgumentException>(() => new FitConditionInterpolation(new[] { (double.NaN, 300.0) }));
    }

    /// <summary>Herschel–Bulkley fits thinning with temperature and thickening with pressure, as muds do.</summary>
    private static (List<(double, double)> Conditions, List<IRheologicalLaw> Laws) MudFits()
    {
        var conditions = new List<(double, double)>();
        var laws = new List<IRheologicalLaw>();
        foreach (double p in new[] { 1e5, 5e7 })
        {
            foreach (double t in new[] { 300.0, 350.0, 420.0 })
            {
                double thinning = Math.Exp(-(t - 300.0) / 80.0) * (1.0 + p / 2e8);
                conditions.Add((p, t));
                laws.Add(new HerschelBulkleyLaw(6.0 * thinning, 0.4 * thinning, 0.65 + (t - 300.0) / 2000.0));
            }
        }
        return (conditions, laws);
    }

    private static readonly double[] Velocities = Enumerable.Range(1, 200).Select(i => 0.05 * i).ToArray();

    /// <summary>The largest relative fall of the interpolated gradient between successive velocities; 0 if it never falls.</summary>
    private static double LargestFall(FitConditionInterpolation interpolation, Func<int, double, double> gradient, double p, double t)
    {
        double previous = 0.0;
        double largest = 0.0;
        foreach (double velocity in Velocities)
        {
            double g = interpolation.Interpolate(velocity, (v, i) => gradient(i, v), p, t);
            largest = Math.Max(largest, (previous - g) / previous);
            previous = g;
        }
        return largest;
    }

    [TestCase(FitExtrapolation.CappedLinear)]
    [TestCase(FitExtrapolation.HoldEndValue)]
    public void InterpolatedFrictionReproducesEachFitAndDoesNotDecreaseWithVelocity(FitExtrapolation extrapolation)
    {
        var (conditions, laws) = MudFits();
        var interpolation = new FitConditionInterpolation(conditions, extrapolation);
        foreach (Conduit conduit in new[] { Conduit.Pipe(0.1086), Conduit.Annulus(0.2159, 0.127) })
        {
            var curves = laws.Select(law => (ILaminarFlowCurve)new TabulatedLaminarFlowCurve(law, conduit.Shape)).ToArray();
            double Gradient(int fit, double velocity) => ConduitFriction.Evaluate(curves[fit], conduit, 1400.0, velocity).PressureGradient;

            for (int fit = 0; fit < laws.Count; fit++)
            {
                var (p, t) = conditions[fit];
                Assert.That(interpolation.Interpolate(1.0, (v, i) => Gradient(i, v), p, t), Is.EqualTo(Gradient(fit, 1.0)));
            }

            // inside the measured range for both rules; beyond it as well when the end values are held
            bool everywhere = extrapolation == FitExtrapolation.HoldEndValue;
            double[] pressures = everywhere ? new[] { -1e5, 1e5, 2e7, 5e7, 9e7, 1.5e8 } : new[] { 1e5, 2e7, 5e7 };
            double[] temperatures = everywhere ? new[] { 250.0, 300.0, 330.0, 420.0, 460.0, 600.0 } : new[] { 300.0, 330.0, 420.0 };
            foreach (double p in pressures)
            {
                foreach (double t in temperatures)
                {
                    Assert.That(LargestFall(interpolation, Gradient, p, t), Is.EqualTo(0.0), $"{conduit.Shape} p = {p}, T = {t}");
                }
            }
        }
    }

    [Test]
    public void CappedLinearExtrapolationCanDecreaseWithVelocity()
    {
        // Documents the phase 5 finding: 50 K below the coldest fit, the extrapolated pipe gradient falls by about 4.6 %
        // between two velocities 0.05 m/s apart, where the 300 K fit enters the transition before the 350 K fit (weights 2 and −1).
        var (conditions, laws) = MudFits();
        var conduit = Conduit.Pipe(0.1086);
        var curves = laws.Select(law => (ILaminarFlowCurve)new TabulatedLaminarFlowCurve(law, conduit.Shape)).ToArray();
        double Gradient(int fit, double velocity) => ConduitFriction.Evaluate(curves[fit], conduit, 1400.0, velocity).PressureGradient;

        double fall = LargestFall(new FitConditionInterpolation(conditions, FitExtrapolation.CappedLinear), Gradient, 1e5, 250.0);
        TestContext.WriteLine($"largest relative fall with capped linear extrapolation: {fall}");
        Assert.That(fall, Is.GreaterThan(0.0).And.LessThan(0.1));
        Assert.That(LargestFall(new FitConditionInterpolation(conditions, FitExtrapolation.HoldEndValue), Gradient, 1e5, 250.0), Is.EqualTo(0.0));
    }

    [Test]
    public void HoldEndValueIsConstantOutsideTheMeasuredRange()
    {
        Assert.That(FitConditionInterpolation.InterpolateSegment(0.0, 30.0, 1.0, 10.0, 2.0, FitExtrapolation.HoldEndValue), Is.EqualTo(10.0));
        Assert.That(FitConditionInterpolation.InterpolateSegment(0.0, 30.0, 1.0, 10.0, -5.0, FitExtrapolation.HoldEndValue), Is.EqualTo(30.0));
        Assert.That(FitConditionInterpolation.InterpolateSegment(0.0, 30.0, 1.0, 10.0, 0.5, FitExtrapolation.HoldEndValue), Is.EqualTo(20.0));
    }
}

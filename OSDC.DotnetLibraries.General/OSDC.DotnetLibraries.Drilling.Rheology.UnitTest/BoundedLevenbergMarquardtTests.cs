namespace OSDC.DotnetLibraries.Drilling.Rheology.UnitTest;

/// <summary>The bounded least-squares search behind the Robertson–Stiff and Quemada fits.</summary>
public class BoundedLevenbergMarquardtTests
{
    private static readonly double[] Unbounded2Low = { double.NegativeInfinity, double.NegativeInfinity };
    private static readonly double[] Unbounded2High = { double.PositiveInfinity, double.PositiveInfinity };

    // y = a·exp(b·t)
    private static readonly double[] Times = { 0.0, 1.0, 2.0, 3.0, 4.0 };

    private static Func<double[], double[]> ExponentialResiduals(double[] values) =>
        p => Times.Select((t, i) => values[i] - p[0] * Math.Exp(p[1] * t)).ToArray();

    private static double[,] ExponentialJacobian(double[] p)
    {
        var jacobian = new double[Times.Length, 2];
        for (int i = 0; i < Times.Length; i++)
        {
            jacobian[i, 0] = -Math.Exp(p[1] * Times[i]);
            jacobian[i, 1] = -p[0] * Times[i] * Math.Exp(p[1] * Times[i]);
        }
        return jacobian;
    }

    [Test]
    public void KnownParametersAreRecovered()
    {
        double[] values = Times.Select(t => 3.0 * Math.Exp(-0.7 * t)).ToArray();
        var result = BoundedLevenbergMarquardt.Minimize(ExponentialResiduals(values), ExponentialJacobian, new[] { 1.0, 0.0 }, Unbounded2Low, Unbounded2High);
        Assert.That(result.Parameters[0], Is.EqualTo(3.0).Within(1e-9));
        Assert.That(result.Parameters[1], Is.EqualTo(-0.7).Within(1e-9));
        Assert.That(result.Stop, Is.Not.EqualTo(LeastSquaresStop.IterationLimit));
    }

    [Test]
    public void TheOptimumOnABoundIsFoundWhenTheParametersAreCoupled()
    {
        // r = (x + y − 1, 0.1·(x − y − 3)): minimum at x = 2, y = −1. With y ≥ 0 it is at x = (1 + 0.01·3)/1.01, y = 0.
        // A step that only clamps y after solving for both parameters moves x towards 2.
        var result = BoundedLevenbergMarquardt.Minimize(
            p => new[] { p[0] + p[1] - 1.0, 0.1 * (p[0] - p[1] - 3.0) },
            _ => new[,] { { 1.0, 1.0 }, { 0.1, -0.1 } },
            new[] { 5.0, 4.0 }, new[] { double.NegativeInfinity, 0.0 }, Unbounded2High);
        Assert.That(result.Parameters[1], Is.EqualTo(0.0));
        Assert.That(result.Parameters[0], Is.EqualTo(1.03 / 1.01).Within(1e-9));
    }

    [Test]
    public void AParameterStartingAtZeroOnItsBoundCanLeaveIt()
    {
        var result = BoundedLevenbergMarquardt.Minimize(
            p => new[] { p[0] - 2.0, p[1] - 3.0 }, _ => new[,] { { 1.0, 0.0 }, { 0.0, 1.0 } },
            new[] { 0.0, 0.0 }, new[] { 0.0, 0.0 }, Unbounded2High);
        Assert.That(result.Parameters[0], Is.EqualTo(2.0).Within(1e-9));
        Assert.That(result.Parameters[1], Is.EqualTo(3.0).Within(1e-9));
    }

    [Test]
    public void AParameterWithoutEffectKeepsItsValue()
    {
        var result = BoundedLevenbergMarquardt.Minimize(
            p => new[] { p[0] - 2.0, 1.0 }, _ => new[,] { { 1.0, 0.0 }, { 0.0, 0.0 } },
            new[] { 0.0, 7.0 }, Unbounded2Low, Unbounded2High);
        Assert.That(result.Parameters[0], Is.EqualTo(2.0).Within(1e-9));
        Assert.That(result.Parameters[1], Is.EqualTo(7.0));
        Assert.That(result.Objective, Is.EqualTo(1.0).Within(1e-12));
    }

    [Test]
    public void TheStartIsClampedAndTheIterationLimitIsReported()
    {
        double[] values = Times.Select(t => 3.0 * Math.Exp(-0.7 * t)).ToArray();
        var none = BoundedLevenbergMarquardt.Minimize(ExponentialResiduals(values), ExponentialJacobian, new[] { 9.0, 0.0 },
            new[] { 0.0, -2.0 }, new[] { 4.0, 2.0 }, 0);
        Assert.That(none.Parameters, Is.EqualTo(new[] { 4.0, 0.0 }));
        Assert.That(none.Stop, Is.EqualTo(LeastSquaresStop.IterationLimit));

        var one = BoundedLevenbergMarquardt.Minimize(ExponentialResiduals(values), ExponentialJacobian, new[] { 4.0, 0.0 },
            new[] { 0.0, -2.0 }, new[] { 4.0, 2.0 }, 1);
        Assert.That(one.Objective, Is.LessThan(none.Objective));
        Assert.That(one.Stop, Is.EqualTo(LeastSquaresStop.IterationLimit));
    }

    [Test]
    public void NonFiniteResidualsEndTheSearchWithoutAnException()
    {
        var result = BoundedLevenbergMarquardt.Minimize(
            p => new[] { Math.Sqrt(p[0]) + 1.0 }, p => new[,] { { 0.5 / Math.Sqrt(p[0]) } },
            new[] { 1.0 }, new[] { double.NegativeInfinity }, new[] { double.PositiveInfinity });
        Assert.That(double.IsFinite(result.Parameters[0]) && double.IsFinite(result.Objective));
        Assert.That(result.Objective, Is.LessThanOrEqualTo(4.0));
    }
}

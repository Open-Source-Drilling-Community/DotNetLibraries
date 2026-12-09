using OSDC.DotnetLibraries.General.Common;

namespace OSDC.DotnetLibraries.Drilling.Rheology;

/// <summary>
/// Interpolation of a quantity between rheological fits measured at several pressures [Pa] and temperatures [K].
/// <para>
/// The quantity is computed with each neighbouring fit and the results are interpolated, rather than the fit parameters:
/// for friction, compute the gradient or wall stress with each fit at the same velocity and interpolate those.
/// The fits need not form a rectangular grid: the value is interpolated linearly in temperature along each measured
/// pressure level, then linearly in pressure between the two neighbouring levels. When the fits form a grid this is bilinear.
/// </para>
/// <para>
/// Outside the measured range each one-dimensional step extends the end segment by at most one spacing and holds the result
/// within ½ to 2 times the nearest end value, constant beyond (the rule of NORCE Models' <c>RheologyGridInterpolation</c>, from
/// Wemod's PTIND/INPOL2), unless <see cref="FitExtrapolation.HoldEndValue"/> is chosen. The pressure is floored at 0.
/// A level with a single fit is constant in temperature, and a single pressure level is constant in pressure.
/// </para>
/// <para>
/// Inside the measured range the weights are non-negative, so a quantity that does not decrease with velocity for every fit
/// (friction) does not decrease after interpolation. The capped linear extension gives the far fit a negative weight, and the
/// interpolated friction can then decrease with velocity, for example where the near fit enters the transition before the far
/// one. <see cref="FitExtrapolation.HoldEndValue"/> keeps the weights non-negative everywhere.
/// </para>
/// </summary>
public sealed class FitConditionInterpolation
{
    private readonly double[] _pressures;
    private readonly double[][] _temperatures;
    private readonly int[][] _fitIndices;
    private readonly FitExtrapolation _extrapolation;

    /// <summary>
    /// Builds the interpolation for fits measured at the given conditions, in the caller's fit order.
    /// Fits whose pressures agree within <see cref="Numeric.DOUBLE_ACCURACY"/> belong to the same pressure level.
    /// Two fits at the same pressure and temperature are rejected.
    /// </summary>
    public FitConditionInterpolation(IReadOnlyList<(double Pressure, double Temperature)> fitConditions,
        FitExtrapolation extrapolation = FitExtrapolation.CappedLinear)
    {
        _extrapolation = extrapolation;
        ArgumentNullException.ThrowIfNull(fitConditions);
        if (fitConditions.Count == 0)
        {
            throw new ArgumentException("At least one fit is needed.", nameof(fitConditions));
        }
        for (int i = 0; i < fitConditions.Count; i++)
        {
            var (p, t) = fitConditions[i];
            if (double.IsNaN(p) || double.IsInfinity(p) || double.IsNaN(t) || double.IsInfinity(t))
            {
                throw new ArgumentException($"Fit {i} has a pressure or temperature that is not finite.", nameof(fitConditions));
            }
        }
        var order = Enumerable.Range(0, fitConditions.Count)
            .OrderBy(i => fitConditions[i].Pressure)
            .ThenBy(i => fitConditions[i].Temperature)
            .ToList();
        var levels = new List<List<int>>();
        foreach (int index in order)
        {
            if (levels.Count > 0 && Numeric.EQ(fitConditions[levels[^1][0]].Pressure, fitConditions[index].Pressure))
            {
                var level = levels[^1];
                if (Numeric.EQ(fitConditions[level[^1]].Temperature, fitConditions[index].Temperature))
                {
                    throw new ArgumentException(
                        $"Fits {level[^1]} and {index} have the same pressure and temperature.", nameof(fitConditions));
                }
                level.Add(index);
            }
            else
            {
                levels.Add(new List<int> { index });
            }
        }
        _pressures = levels.Select(level => fitConditions[level[0]].Pressure).ToArray();
        _temperatures = levels.Select(level => level.Select(i => fitConditions[i].Temperature).ToArray()).ToArray();
        _fitIndices = levels.Select(level => level.ToArray()).ToArray();
    }

    /// <summary>Number of fits.</summary>
    public int FitCount => _fitIndices.Sum(level => level.Length);

    /// <summary>
    /// Interpolates at a pressure [Pa] and temperature [K]. <paramref name="fitValue"/> maps (state, fit index) to the quantity
    /// computed with that fit; it is called for at most four fits. Pass inputs through <paramref name="state"/> so that
    /// <paramref name="fitValue"/> can be a static lambda without closure allocations.
    /// </summary>
    public double Interpolate<TState>(TState state, Func<TState, int, double> fitValue, double pressure, double temperature)
    {
        ArgumentNullException.ThrowIfNull(fitValue);
        // Rheology has no meaning extrapolated to negative pressure (Wemod's PTIND floors it at 0).
        pressure = Math.Max(pressure, 0.0);
        var (start, order) = LocateBlock(_pressures, pressure);
        double low = AlongTemperature(start, state, fitValue, temperature);
        if (order == 0)
        {
            return low;
        }
        double high = AlongTemperature(start + 1, state, fitValue, temperature);
        return Segment(_pressures[start], low, _pressures[start + 1], high, pressure);
    }

    /// <summary>
    /// The fits that <see cref="Interpolate{TState}"/> calls at this pressure and temperature, at most four.
    /// Lets a caller prepare (for example tabulate) only those fits.
    /// </summary>
    public IReadOnlyList<int> FitsUsed(double pressure, double temperature)
    {
        var used = new List<int>(4);
        pressure = Math.Max(pressure, 0.0);
        var (start, order) = LocateBlock(_pressures, pressure);
        for (int level = start; level <= start + order; level++)
        {
            var (tStart, tOrder) = LocateBlock(_temperatures[level], temperature);
            for (int k = tStart; k <= tStart + tOrder; k++)
            {
                used.Add(_fitIndices[level][k]);
            }
        }
        return used;
    }

    private double AlongTemperature<TState>(int level, TState state, Func<TState, int, double> fitValue, double temperature)
    {
        double[] temperatures = _temperatures[level];
        int[] fits = _fitIndices[level];
        var (start, order) = LocateBlock(temperatures, temperature);
        double low = fitValue(state, fits[start]);
        if (order == 0)
        {
            return low;
        }
        double high = fitValue(state, fits[start + 1]);
        return Segment(temperatures[start], low, temperatures[start + 1], high, temperature);
    }

    /// <summary>
    /// Finds the interpolation block of x on an ascending axis: order 0 for a single-node axis, otherwise 1, and start the
    /// first i with x ≤ axis[i + 1], or the last block when x lies above the axis.
    /// </summary>
    public static (int Start, int Order) LocateBlock(IReadOnlyList<double> axis, double x)
    {
        ArgumentNullException.ThrowIfNull(axis);
        if (axis.Count <= 1)
        {
            return (0, 0);
        }
        for (int index = 0; index < axis.Count - 1; index++)
        {
            if (x <= axis[index + 1])
            {
                return (index, 1);
            }
        }
        return (axis.Count - 2, 1);
    }

    /// <summary>
    /// Linear interpolation between (x0, y0) and (x1, y1), x0 &lt; x1. Outside [x0, x1] the line is extended by at most one
    /// spacing, and the result is held within ½ to 2 times the nearest end value (for a negative end value, within 2 to ½ times).
    /// </summary>
    public static double InterpolateSegment(double x0, double y0, double x1, double y1, double x)
    {
        return InterpolateSegment(x0, y0, x1, y1, x, FitExtrapolation.CappedLinear);
    }

    /// <summary>
    /// Linear interpolation between (x0, y0) and (x1, y1), x0 &lt; x1, with the given rule outside [x0, x1].
    /// </summary>
    public static double InterpolateSegment(double x0, double y0, double x1, double y1, double x, FitExtrapolation extrapolation)
    {
        if (extrapolation == FitExtrapolation.HoldEndValue)
        {
            if (x <= x0)
            {
                return y0;
            }
            if (x >= x1)
            {
                return y1;
            }
        }
        if (x >= x0 && x <= x1)
        {
            double fraction = (x - x0) / (x1 - x0);
            return (1.0 - fraction) * y0 + fraction * y1;
        }
        double endValue;
        double extrapolatedX;
        if (x < x0)
        {
            endValue = y0;
            extrapolatedX = Math.Max(x, 2.0 * x0 - x1);
        }
        else
        {
            endValue = y1;
            extrapolatedX = Math.Min(x, 2.0 * x1 - x0);
        }
        double ratio = (extrapolatedX - x0) / (x1 - x0);
        double value = (1.0 - ratio) * y0 + ratio * y1;
        return ClampAroundEndValue(value, endValue);
    }

    private double Segment(double x0, double y0, double x1, double y1, double x) =>
        InterpolateSegment(x0, y0, x1, y1, x, _extrapolation);

    private static double ClampAroundEndValue(double value, double endValue)
    {
        double half = 0.5 * endValue;
        double twice = 2.0 * endValue;
        return endValue > 0.0
            ? Math.Min(twice, Math.Max(half, value))
            : Math.Max(twice, Math.Min(half, value));
    }
}

/// <summary>How <see cref="FitConditionInterpolation"/> treats conditions outside the measured pressures and temperatures.</summary>
public enum FitExtrapolation
{
    /// <summary>
    /// NORCE Models' rule: the end segment extended by at most one spacing, held within ½ to 2 times the nearest end value,
    /// constant beyond. Interpolated friction may decrease with velocity outside the measured range.
    /// </summary>
    CappedLinear,

    /// <summary>
    /// The value at the nearest end of each axis. Interpolated friction then never decreases with velocity.
    /// </summary>
    HoldEndValue,
}

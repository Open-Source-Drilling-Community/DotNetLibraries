namespace OSDC.DotnetLibraries.Drilling.Rheology;

/// <summary>
/// The gel of a fluid element: the strengths [Pa] on the build-up curve of a <see cref="GelModel"/> that its fast-breaking and
/// its slow-breaking part have reached, at the reference temperature. They are equal in a gel that has only rested; flow brings
/// the fast one down first. The default value is a fluid without gel. When fluids of the same model mix, or an element moves
/// through a grid, both numbers can be averaged by mass.
/// </summary>
/// <param name="Fast">Strength reached by the fast-breaking part [Pa].</param>
/// <param name="Slow">Strength reached by the slow-breaking part [Pa].</param>
public readonly record struct GelState(double Fast, double Slow);

/// <summary>
/// Gel strength that builds up at rest and breaks down in flow, after Bjørkevoll, Rommetveit, Aas, Gjeraldstveit and Merlo
/// (SPE/IADC 79843, 2003). The gel strength is the stress that the gel adds to the yield stress of the fluid.
/// </summary>
/// <remarks>
/// <para><b>Build-up.</b> The paper measured a gel strength that grows with the logarithm of the time at rest, τ0 + C·ln(t/1 min).
/// That law is negative for short times, so it is used here as C·ln(1 + t/tb), tb = 1 min·exp(−τ0/C): zero at the start and the
/// law of the paper for t ≫ tb.</para>
/// <para><b>Break-down.</b> In flow the gel falls as the sum of a fast and a slow exponential, whose times did not depend on the
/// shear rate (measured from 3 to 10 1/s, and reported up to 50 1/s). The two parts share the gel in a constant ratio here; in
/// the paper the fast part had 60 to 85 % of the strength.</para>
/// <para><b>Interrupted rest and flow.</b> The paper gives no law for a gel that is only partly broken when the flow stops. Here
/// each part goes on along its own build-up curve from the strength it has left, so a partly broken gel is never weaker than one
/// that starts from nothing.</para>
/// <para><b>Temperature.</b> The strength is multiplied by (T/Tref)^b, after Gandelman, Leal, Gonçalves, Aragão, Lomba and Martins
/// (SPE/IADC 105881, 2007), who found nearly the same growth with time at all temperatures. b is about −6.7 for their n-paraffin mud
/// from 4 to 54 °C and must be measured for each mud; clay muds can gel more when hot. The times are taken as independent of the
/// temperature. Pressure had little influence in that work, which gives no law for it, and is left out.</para>
/// </remarks>
public class GelModel
{
    /// <summary>Creates the model.</summary>
    /// <param name="buildUpSlope">C, the growth of the strength per unit of ln t [Pa], &gt; 0.</param>
    /// <param name="buildUpTime">tb, the time at rest from which the growth is logarithmic [s], &gt; 0.</param>
    /// <param name="fastFraction">Share of the strength that breaks down fast, 0 to 1.</param>
    /// <param name="fastBreakTime">Time constant of the fast break-down [s], &gt; 0.</param>
    /// <param name="slowBreakTime">Time constant of the slow break-down [s], ≥ <paramref name="fastBreakTime"/>.</param>
    /// <param name="referenceTemperature">Tref, the temperature of the build-up parameters [K]; only needed with an exponent.</param>
    /// <param name="temperatureExponent">b of (T/Tref)^b; 0 for a strength that does not depend on temperature.</param>
    public GelModel(double buildUpSlope, double buildUpTime, double fastFraction, double fastBreakTime, double slowBreakTime,
        double referenceTemperature = 293.15, double temperatureExponent = 0.0)
    {
        BuildUpSlope = RequirePositive(buildUpSlope, nameof(buildUpSlope));
        BuildUpTime = RequirePositive(buildUpTime, nameof(buildUpTime));
        if (!(fastFraction >= 0.0 && fastFraction <= 1.0))
        {
            throw new ArgumentOutOfRangeException(nameof(fastFraction), fastFraction, "The fast fraction must be from 0 to 1.");
        }
        FastFraction = fastFraction;
        FastBreakTime = RequirePositive(fastBreakTime, nameof(fastBreakTime));
        SlowBreakTime = RequirePositive(slowBreakTime, nameof(slowBreakTime));
        if (slowBreakTime < fastBreakTime)
        {
            throw new ArgumentOutOfRangeException(nameof(slowBreakTime), slowBreakTime, "The slow break-down time must not be shorter than the fast one.");
        }
        ReferenceTemperature = RequirePositive(referenceTemperature, nameof(referenceTemperature));
        if (!double.IsFinite(temperatureExponent))
        {
            throw new ArgumentOutOfRangeException(nameof(temperatureExponent), temperatureExponent, "The temperature exponent must be finite.");
        }
        TemperatureExponent = temperatureExponent;
    }

    /// <summary>C, the growth of the strength per unit of ln t [Pa].</summary>
    public double BuildUpSlope { get; }

    /// <summary>tb, the time at rest from which the growth is logarithmic [s].</summary>
    public double BuildUpTime { get; }

    /// <summary>Share of the strength that breaks down fast [-].</summary>
    public double FastFraction { get; }

    /// <summary>Time constant of the fast break-down [s].</summary>
    public double FastBreakTime { get; }

    /// <summary>Time constant of the slow break-down [s].</summary>
    public double SlowBreakTime { get; }

    /// <summary>Tref [K].</summary>
    public double ReferenceTemperature { get; }

    /// <summary>b of the factor (T/Tref)^b on the strength [-].</summary>
    public double TemperatureExponent { get; }

    /// <summary>
    /// Least-squares fit of the build-up to two or more gel strengths, for example at 10 s, 10 min and 30 min. Two are met exactly
    /// when the law can: the strength must grow, but less than in proportion to the time.
    /// </summary>
    /// <param name="restTimes">Times at rest [s], &gt; 0, at least two different ones.</param>
    /// <param name="gelStrengths">
    /// Gel strengths [Pa] at the reference temperature, &gt; 0. A gel reading of a rheometer is the whole stress: subtract the stress
    /// of the broken fluid at the same speed first.
    /// </param>
    /// <returns>C [Pa] and tb [s]. A gel that does not grow gives a very short tb and a nearly constant strength.</returns>
    public static (double BuildUpSlope, double BuildUpTime) FitBuildUp(IReadOnlyList<double> restTimes, IReadOnlyList<double> gelStrengths)
    {
        RequireSeries(restTimes, gelStrengths, nameof(restTimes), nameof(gelStrengths));
        double shortest = restTimes.Min(), longest = restTimes.Max();

        // For a given tb the law is linear in C, which leaves a search over ln tb. The bounds are a constant strength (short tb) and
        // one in proportion to the time (long tb), to about 0.3 % and 0.01 %
        (double Slope, double Error) At(double logTime)
        {
            double time = Math.Exp(logTime), cross = 0.0, square = 0.0;
            for (int i = 0; i < restTimes.Count; i++)
            {
                double x = LogOnePlus(restTimes[i] / time);
                cross += x * gelStrengths[i];
                square += x * x;
            }
            double slope = cross / square, error = 0.0;
            for (int i = 0; i < restTimes.Count; i++)
            {
                double residual = slope * LogOnePlus(restTimes[i] / time) - gelStrengths[i];
                error += residual * residual;
            }
            return (slope, error);
        }

        double lower = Math.Log(shortest) - 300.0, upper = Math.Log(longest) + 9.0;
        int steps = (int)Math.Ceiling(2.0 * (upper - lower));
        double step = (upper - lower) / steps, best = lower, bestError = double.PositiveInfinity;
        for (int i = 0; i <= steps; i++)
        {
            double error = At(lower + i * step).Error;
            if (error < bestError)
            {
                best = lower + i * step;
                bestError = error;
            }
        }
        double a = Math.Max(lower, best - step), b = Math.Min(upper, best + step);
        double ratio = 0.5 * (Math.Sqrt(5.0) - 1.0);
        double c = b - ratio * (b - a), d = a + ratio * (b - a);
        double errorC = At(c).Error, errorD = At(d).Error;
        while (b - a > 1e-10 * (1.0 + Math.Abs(a)))
        {
            if (errorC < errorD)
            {
                (b, d, errorD) = (d, c, errorC);
                c = b - ratio * (b - a);
                errorC = At(c).Error;
            }
            else
            {
                (a, c, errorC) = (c, d, errorD);
                d = a + ratio * (b - a);
                errorD = At(d).Error;
            }
        }
        double middle = 0.5 * (a + b);
        if (At(middle).Error < bestError)
        {
            best = middle;
        }
        return (At(best).Slope, Math.Exp(best));
    }

    /// <summary>
    /// Least-squares fit of the temperature exponent b, ln τ = const + b·ln T, to gel strengths after the same time at rest.
    /// </summary>
    /// <param name="temperatures">Temperatures [K], &gt; 0, at least two different ones.</param>
    /// <param name="gelStrengths">Gel strengths [Pa], &gt; 0.</param>
    public static double FitTemperatureExponent(IReadOnlyList<double> temperatures, IReadOnlyList<double> gelStrengths)
    {
        RequireSeries(temperatures, gelStrengths, nameof(temperatures), nameof(gelStrengths));
        double meanX = temperatures.Average(Math.Log), meanY = gelStrengths.Average(Math.Log);
        double cross = 0.0, square = 0.0;
        for (int i = 0; i < temperatures.Count; i++)
        {
            double x = Math.Log(temperatures[i]) - meanX;
            cross += x * (Math.Log(gelStrengths[i]) - meanY);
            square += x * x;
        }
        return cross / square;
    }

    /// <summary>The gel after a time at rest [s], ≥ 0, from no gel.</summary>
    public GelState AfterRest(double restTime) => Rest(default, restTime);

    /// <summary>The gel after another <paramref name="duration"/> [s], ≥ 0, at rest. Exact for any duration.</summary>
    public GelState Rest(GelState state, double duration)
    {
        RequireDuration(duration);
        return new GelState(Build(state.Fast, duration), Build(state.Slow, duration));
    }

    /// <summary>The gel after another <paramref name="duration"/> [s], ≥ 0, in flow. Exact for any duration.</summary>
    public GelState Flow(GelState state, double duration)
    {
        RequireDuration(duration);
        return new GelState(state.Fast * Math.Exp(-duration / FastBreakTime), state.Slow * Math.Exp(-duration / SlowBreakTime));
    }

    /// <summary>Gel strength at the reference temperature [Pa], to be added to the yield stress.</summary>
    public double Strength(GelState state) => FastFraction * state.Fast + (1.0 - FastFraction) * state.Slow;

    /// <summary>Gel strength at a temperature [K] [Pa], to be added to the yield stress.</summary>
    public double Strength(GelState state, double temperature)
    {
        RequirePositive(temperature, nameof(temperature));
        double strength = Strength(state);
        return TemperatureExponent == 0.0 ? strength : strength * Math.Pow(temperature / ReferenceTemperature, TemperatureExponent);
    }

    // S = C·ln(1 + t/tb) gives 1 + (t + Δt)/tb = exp(S/C) + Δt/tb; written so that exp(S/C) cannot overflow
    private double Build(double strength, double duration) =>
        strength + BuildUpSlope * LogOnePlus(duration / BuildUpTime * Math.Exp(-strength / BuildUpSlope));

    // ln(1 + x) without the loss of digits for a small x (W. Kahan)
    private static double LogOnePlus(double x)
    {
        double sum = 1.0 + x;
        return sum == 1.0 ? x : double.IsPositiveInfinity(sum) ? sum : Math.Log(sum) * (x / (sum - 1.0));
    }

    private static double RequirePositive(double value, string name) => value > 0.0 && double.IsFinite(value)
        ? value
        : throw new ArgumentOutOfRangeException(name, value, "The value must be positive and finite.");

    private static void RequireDuration(double duration)
    {
        if (!(duration >= 0.0) || double.IsInfinity(duration))
        {
            throw new ArgumentOutOfRangeException(nameof(duration), duration, "The duration must be finite and not negative.");
        }
    }

    private static void RequireSeries(IReadOnlyList<double> x, IReadOnlyList<double> y, string nameX, string nameY)
    {
        ArgumentNullException.ThrowIfNull(x, nameX);
        ArgumentNullException.ThrowIfNull(y, nameY);
        if (x.Count != y.Count)
        {
            throw new ArgumentException("The two series must have the same length.", nameY);
        }
        for (int i = 0; i < x.Count; i++)
        {
            RequirePositive(x[i], nameX);
            RequirePositive(y[i], nameY);
        }
        if (x.Distinct().Count() < 2)
        {
            throw new ArgumentException("At least two different values are needed.", nameX);
        }
    }
}

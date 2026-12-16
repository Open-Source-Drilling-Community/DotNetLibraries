namespace OSDC.DotnetLibraries.Drilling.Rheology;

/// <summary>
/// Least-squares fit of the Robertson–Stiff law, written as τ = τr·((γ̇ + C)/(γ̇r + C))^B with γ̇r the geometric mean of the rates.
/// <para>
/// The stress τr at the reference rate is well determined by the data. A = τr/(γ̇r + C)^B is not: it changes by decades along with
/// B and C while the curve hardly changes, which would slow the search down.
/// </para>
/// </summary>
internal static class RobertsonStiffFitting
{
    // C beyond this many times the highest rate only flattens the curve
    private const double HighestShiftRatio = 1e6;

    private static readonly double[] StartExponents = { 0.1, 0.2, 0.35, 0.5, 0.65, 0.8, 1.0, 1.3, 1.7 };

    /// <summary>
    /// The best law with B between the given limits and C ≥ 0, and whether its search converged; null when no positive stress fits.
    /// The input must be valid.
    /// </summary>
    internal static (RobertsonStiffLaw Law, bool Converged)? Fit(IReadOnlyList<double> shearRates, IReadOnlyList<double> shearStresses,
        double minimumExponent, double maximumExponent)
    {
        double[] rates = shearRates.ToArray();
        double[] stresses = shearStresses.ToArray();
        double reference = Math.Exp(rates.Average(Math.Log));

        // C = 0, the power law, and four values per decade around the measured rates
        var shifts = new List<double> { 0.0 };
        for (double shift = 0.1 * rates.Min(); shift < 100.0 * rates.Max(); shift *= Math.Pow(10.0, 0.25))
        {
            shifts.Add(shift);
        }

        // ln τr, C, B
        double Stress(double rate, double[] p) => Math.Exp(p[0] + p[2] * Math.Log((rate + p[1]) / (reference + p[1])));

        double[] Residuals(double[] p) => rates.Select((rate, k) => stresses[k] - Stress(rate, p)).ToArray();

        double[,] Jacobian(double[] p)
        {
            var jacobian = new double[rates.Length, 3];
            for (int k = 0; k < rates.Length; k++)
            {
                double stress = Stress(rates[k], p);
                jacobian[k, 0] = -stress;
                jacobian[k, 1] = -stress * p[2] * (1.0 / (rates[k] + p[1]) - 1.0 / (reference + p[1]));
                jacobian[k, 2] = -stress * Math.Log((rates[k] + p[1]) / (reference + p[1]));
            }
            return jacobian;
        }

        LeastSquaresResult? best = LeastSquaresGridSearch.Search(
            from shift in shifts from exponent in StartExponents select new[] { 0.0, shift, exponent },
            Residuals, Jacobian,
            new[] { double.NegativeInfinity, 0.0, minimumExponent },
            new[] { double.PositiveInfinity, HighestShiftRatio * rates.Max(), maximumExponent },
            _ => true, stresses);
        if (best is not LeastSquaresResult found)
        {
            return null;
        }
        double[] parameters = found.Parameters;
        double consistency = Math.Exp(parameters[0] - parameters[2] * Math.Log(reference + parameters[1]));
        return (new RobertsonStiffLaw(consistency, parameters[2], parameters[1]), found.Stop != LeastSquaresStop.IterationLimit);
    }
}

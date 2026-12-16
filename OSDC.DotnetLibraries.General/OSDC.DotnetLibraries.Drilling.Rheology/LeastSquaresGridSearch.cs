namespace OSDC.DotnetLibraries.Drilling.Rheology;

/// <summary>
/// Least-squares search for laws of the form τ = e^(p₀)·f(γ̇; p₁, p₂, …), started from the best points of a coarse grid, since χ²
/// can have several minima when the rates are few. The first parameter is the logarithm of the scale.
/// </summary>
internal static class LeastSquaresGridSearch
{
    private const int StartCount = 6;

    /// <summary>
    /// The best admissible result of the searches from the <see cref="StartCount"/> grid points with the lowest χ², at most one for
    /// each combination of the parameters from p₂ on. Each grid point gets its best scale, whatever p₀ it has. Null when no
    /// grid point has a positive scale, or no result is admissible.
    /// </summary>
    internal static LeastSquaresResult? Search(IEnumerable<double[]> grid, Func<double[], double[]> residuals,
        Func<double[], double[,]> jacobian, double[] lowerBounds, double[] upperBounds, Func<double[], bool> admissible, double[] stresses)
    {
        var starts = new List<(double Objective, double[] Parameters)>();
        foreach (double[] point in grid)
        {
            // at scale 1 the residual is τ − f, so f = τ − r and the best scale is Σ τf / Σ f²
            point[0] = 0.0;
            double[] unit = residuals(point);
            double sumTauF = 0.0;
            double sumF2 = 0.0;
            for (int k = 0; k < unit.Length; k++)
            {
                double f = stresses[k] - unit[k];
                sumTauF += stresses[k] * f;
                sumF2 += f * f;
            }
            double scale = sumTauF / sumF2;
            if (!(scale > 0.0) || double.IsInfinity(scale))
            {
                continue;
            }
            point[0] = Math.Log(scale);
            double objective = residuals(point).Sum(r => r * r);
            if (double.IsFinite(objective))
            {
                starts.Add((objective, point));
            }
        }

        LeastSquaresResult? best = null;
        foreach (var (_, start) in starts
            .GroupBy(s => string.Join(";", s.Parameters.Skip(2)))
            .Select(group => group.MinBy(s => s.Objective))
            .OrderBy(s => s.Objective)
            .Take(StartCount))
        {
            LeastSquaresResult result = BoundedLevenbergMarquardt.Minimize(residuals, jacobian, start, lowerBounds, upperBounds);
            if (admissible(result.Parameters) && !(result.Objective >= best?.Objective))
            {
                best = result;
            }
        }
        return best;
    }
}

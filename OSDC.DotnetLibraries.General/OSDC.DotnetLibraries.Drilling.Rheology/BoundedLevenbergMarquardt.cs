namespace OSDC.DotnetLibraries.Drilling.Rheology;

/// <summary>Why a least-squares search stopped.</summary>
internal enum LeastSquaresStop
{
    /// <summary>The objective is zero, its relative change is within the tolerance, or every parameter is held at a bound.</summary>
    Converged,

    /// <summary>The damping exceeded its maximum without an accepted step: no step lowers the objective any more.</summary>
    DampingExhausted,

    /// <summary>The search took its largest number of accepted steps.</summary>
    IterationLimit,
}

/// <summary>The last accepted parameters of a search, the sum of squared residuals there, and why it stopped.</summary>
internal readonly record struct LeastSquaresResult(double[] Parameters, double Objective, LeastSquaresStop Stop);

/// <summary>
/// Levenberg–Marquardt minimization of Σ rᵢ² with a lower and an upper bound on each parameter (±∞ for none).
/// <para>
/// Each step solves (JᵀJ + λ·diag(JᵀJ))·δ = −Jᵀr and is clamped into the bounds. A parameter at a bound whose gradient points
/// out of the range is held there for the step, and so is one that does not affect the residuals. Without this, the step of the
/// other parameters would assume a change that the clamping removes, and the search could stall away from the optimum.
/// </para>
/// </summary>
internal static class BoundedLevenbergMarquardt
{
    private const double InitialDamping = 1e-3;
    private const double MinimumDamping = 1e-12;
    private const double MaximumDamping = 1e12;
    private const double RelativeTolerance = 1e-12;

    /// <summary>The default largest number of accepted steps.</summary>
    internal const int DefaultMaximumIterations = 500;

    /// <summary>
    /// Minimizes the sum of squared residuals from <paramref name="start"/>, which is clamped into the bounds first.
    /// The search never returns a point worse than that start, and never throws for a singular or non-finite step.
    /// </summary>
    /// <param name="residuals">r(p).</param>
    /// <param name="jacobian">∂rᵢ/∂pⱼ, indexed [residual, parameter].</param>
    /// <param name="start">Starting point.</param>
    /// <param name="lowerBounds">One lower bound per parameter.</param>
    /// <param name="upperBounds">One upper bound per parameter.</param>
    /// <param name="maximumIterations">Largest number of accepted steps.</param>
    internal static LeastSquaresResult Minimize(Func<double[], double[]> residuals, Func<double[], double[,]> jacobian,
        double[] start, double[] lowerBounds, double[] upperBounds, int maximumIterations = DefaultMaximumIterations)
    {
        int count = start.Length;
        var parameters = new double[count];
        for (int i = 0; i < count; i++)
        {
            parameters[i] = Math.Min(Math.Max(start[i], lowerBounds[i]), upperBounds[i]);
        }
        double[] current = residuals(parameters);
        double objective = SumOfSquares(current);
        double damping = InitialDamping;
        for (int accepted = 0; accepted < maximumIterations; accepted++)
        {
            if (objective == 0.0)
            {
                return new LeastSquaresResult(parameters, objective, LeastSquaresStop.Converged);
            }
            double[,] slopes = jacobian(parameters);
            var normal = new double[count, count];
            var gradient = new double[count];
            for (int row = 0; row < count; row++)
            {
                for (int k = 0; k < current.Length; k++)
                {
                    gradient[row] += slopes[k, row] * current[k];
                    for (int column = 0; column < count; column++)
                    {
                        normal[row, column] += slopes[k, row] * slopes[k, column];
                    }
                }
            }
            int[] free = Enumerable.Range(0, count)
                .Where(i => normal[i, i] > 0.0
                    && !(parameters[i] <= lowerBounds[i] && gradient[i] >= 0.0)
                    && !(parameters[i] >= upperBounds[i] && gradient[i] <= 0.0))
                .ToArray();
            if (free.Length == 0)
            {
                return new LeastSquaresResult(parameters, objective, LeastSquaresStop.Converged);
            }

            double[]? trial;
            double[] trialResiduals = current;
            double trialObjective = double.NaN;
            while (true)
            {
                trial = TrialPoint(normal, gradient, free, damping, parameters, lowerBounds, upperBounds);
                if (trial != null)
                {
                    trialResiduals = residuals(trial);
                    trialObjective = SumOfSquares(trialResiduals);
                    if (trialObjective < objective)
                    {
                        break;
                    }
                }
                damping *= 10.0;
                if (damping > MaximumDamping)
                {
                    return new LeastSquaresResult(parameters, objective, LeastSquaresStop.DampingExhausted);
                }
            }
            damping = Math.Max(damping / 10.0, MinimumDamping);
            double relativeChange = (objective - trialObjective) / objective;
            parameters = trial;
            current = trialResiduals;
            objective = trialObjective;
            if (relativeChange <= RelativeTolerance)
            {
                return new LeastSquaresResult(parameters, objective, LeastSquaresStop.Converged);
            }
        }
        return new LeastSquaresResult(parameters, objective,
            objective == 0.0 ? LeastSquaresStop.Converged : LeastSquaresStop.IterationLimit);
    }

    private static double SumOfSquares(double[] values)
    {
        double sum = 0.0;
        foreach (double value in values)
        {
            sum += value * value;
        }
        return sum;
    }

    /// <summary>
    /// The damped step of the free parameters, clamped into the bounds; null when the system is singular or the step not finite.
    /// The system is scaled to a unit diagonal and solved by Cholesky factorization, since the parameters differ by many decades.
    /// </summary>
    private static double[]? TrialPoint(double[,] normal, double[] gradient, int[] free, double damping,
        double[] parameters, double[] lowerBounds, double[] upperBounds)
    {
        int count = free.Length;
        double[] scale = free.Select(i => Math.Sqrt(normal[i, i])).ToArray();
        var factor = new double[count, count];
        var step = new double[count];
        for (int row = 0; row < count; row++)
        {
            double sum = -gradient[free[row]] / scale[row];
            for (int column = 0; column <= row; column++)
            {
                double value = row == column ? 1.0 + damping : normal[free[row], free[column]] / (scale[row] * scale[column]);
                for (int k = 0; k < column; k++)
                {
                    value -= factor[row, k] * factor[column, k];
                }
                if (row == column)
                {
                    if (!(value > 0.0))
                    {
                        return null;
                    }
                    factor[row, row] = Math.Sqrt(value);
                }
                else
                {
                    factor[row, column] = value / factor[column, column];
                    sum -= factor[row, column] * step[column];
                }
            }
            step[row] = sum / factor[row, row];
        }
        for (int row = count - 1; row >= 0; row--)
        {
            for (int k = row + 1; k < count; k++)
            {
                step[row] -= factor[k, row] * step[k];
            }
            step[row] /= factor[row, row];
        }

        double[] trial = (double[])parameters.Clone();
        for (int row = 0; row < count; row++)
        {
            double value = parameters[free[row]] + step[row] / scale[row];
            if (!double.IsFinite(value))
            {
                return null;
            }
            trial[free[row]] = Math.Min(Math.Max(value, lowerBounds[free[row]]), upperBounds[free[row]]);
        }
        return trial;
    }
}

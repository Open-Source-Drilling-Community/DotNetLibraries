namespace OSDC.DotnetLibraries.Drilling.Rheology;

/// <summary>A law fitted to a rheogram, with the χ² of the fit.</summary>
/// <param name="Law">The fitted law.</param>
/// <param name="ChiSquare">Σ((τi − τ(γ̇i))/σi)², with σi = 1 Pa when no standard deviations are given (the residual sum of squares).</param>
public sealed record RheogramFit(IRheologicalLaw Law, double ChiSquare)
{
    /// <summary>False only when an iterative fit stopped at its iteration limit. The other fits always converge.</summary>
    public bool Converged { get; init; } = true;
}

/// <summary>
/// Deterministic least-squares fits to rheograms, pairs of shear rate γ̇ &gt; 0 [1/s] and shear stress τ [Pa]
/// for the six laws of the package. Every fit minimizes the unweighted sum of
/// squared shear-stress residuals; standard deviations, when given, only enter the reported χ².
/// No fit returns a negative yield stress: when the unconstrained optimum has τy &lt; 0, the constrained optimum lies on
/// τy = 0 and the fit without yield stress is returned.
/// </summary>
public static class RheogramFitting
{
    private const double MinimumFlowBehaviourIndex = 0.01;
    private const double MaximumFlowBehaviourIndex = 2.0;

    /// <summary>Newtonian fit through the origin, μ = Σ τγ̇ / Σ γ̇². Needs one point.</summary>
    public static RheogramFit FitNewtonian(IReadOnlyList<double> shearRates, IReadOnlyList<double> shearStresses,
        IReadOnlyList<double>? standardDeviations = null)
    {
        Validate(shearRates, shearStresses, standardDeviations, 1);
        double viscosity = BestScale(shearRates, shearStresses, 1.0);
        if (!(viscosity > 0.0))
        {
            throw new ArgumentException("The rheogram gives a non-positive Newtonian viscosity.", nameof(shearStresses));
        }
        var law = new NewtonianLaw(viscosity);
        return new RheogramFit(law, ChiSquare(law, shearRates, shearStresses, standardDeviations));
    }

    /// <summary>
    /// Bingham fit: the least-squares line τ = τy + μp·γ̇. When the line gives τy &lt; 0, the Newtonian fit is returned as a
    /// Bingham law with τy = 0. Needs two distinct shear rates.
    /// </summary>
    public static RheogramFit FitBingham(IReadOnlyList<double> shearRates, IReadOnlyList<double> shearStresses,
        IReadOnlyList<double>? standardDeviations = null)
    {
        Validate(shearRates, shearStresses, standardDeviations, 2);
        if (!LinearLeastSquares(shearRates, shearStresses, 1.0, out double intercept, out double slope))
        {
            throw new ArgumentException("The rheogram needs at least two distinct shear rates.", nameof(shearRates));
        }
        if (intercept < 0.0)
        {
            intercept = 0.0;
            slope = BestScale(shearRates, shearStresses, 1.0);
        }
        if (!(slope > 0.0))
        {
            throw new ArgumentException("The rheogram gives a non-positive plastic viscosity.", nameof(shearStresses));
        }
        var law = new BinghamPlasticLaw(intercept, slope);
        return new RheogramFit(law, ChiSquare(law, shearRates, shearStresses, standardDeviations));
    }

    /// <summary>
    /// Power-law fit τ = K·γ̇ⁿ by least squares in τ (not in ln τ): for each n, K(n) = Σ τγ̇ⁿ / Σ γ̇²ⁿ, and the residual is
    /// minimized over n in [0.01, 2] on a grid of 400 steps refined by golden-section search to 1e-12 in n.
    /// Needs two distinct shear rates. Returns null when no positive K is found.
    /// </summary>
    public static RheogramFit? FitPowerLaw(IReadOnlyList<double> shearRates, IReadOnlyList<double> shearStresses,
        IReadOnlyList<double>? standardDeviations = null)
    {
        Validate(shearRates, shearStresses, standardDeviations, 2);
        if (!FitPowerLawLeastSquares(shearRates, shearStresses, out double k, out double n))
        {
            return null;
        }
        var law = new PowerLaw(k, n);
        return new RheogramFit(law, ChiSquare(law, shearRates, shearStresses, standardDeviations));
    }

    /// <summary>
    /// Herschel–Bulkley fit by Mullineux (2008), as commonlib's <c>HerschelBulkleyModel.FitToFast</c>:
    /// n is the root of Mullineux's determinant F(n), searched in [0.01, 1] and, only when F has no sign change there, in [1, 2];
    /// τy and K are then the least-squares line of τ against γ̇ⁿ. When that line gives τy &lt; 0, the least-squares power law
    /// is returned as a Herschel–Bulkley law with τy = 0.
    /// Needs three distinct shear rates. Returns null when F has no root or no positive K is found.
    /// <para>
    /// commonlib takes the line from <c>DataModelling.LinearCurveFitting</c>, which can split the data into segments and use
    /// the first one; this fit uses all points. For data that one line describes, the two agree.
    /// </para>
    /// </summary>
    public static RheogramFit? FitHerschelBulkley(IReadOnlyList<double> shearRates, IReadOnlyList<double> shearStresses,
        IReadOnlyList<double>? standardDeviations = null)
    {
        Validate(shearRates, shearStresses, standardDeviations, 3);
        if (!FindFlowBehaviourIndex(shearRates, shearStresses, MinimumFlowBehaviourIndex, 1.0, out double n)
            && !FindFlowBehaviourIndex(shearRates, shearStresses, 1.0, MaximumFlowBehaviourIndex, out n))
        {
            return null;
        }
        if (!LinearLeastSquares(shearRates, shearStresses, n, out double yieldStress, out double consistency))
        {
            return null;
        }
        if (yieldStress < 0.0)
        {
            // A negative yield stress is outside the model and makes the pressure drops undefined. Constrained to τy ≥ 0, the
            // least-squares optimum is then on τy = 0: the best power law.
            if (!FitPowerLawLeastSquares(shearRates, shearStresses, out consistency, out n))
            {
                return null;
            }
            yieldStress = 0.0;
        }
        if (!(consistency > 0.0) || double.IsInfinity(consistency))
        {
            return null;
        }
        var law = new HerschelBulkleyLaw(yieldStress, consistency, n);
        return new RheogramFit(law, ChiSquare(law, shearRates, shearStresses, standardDeviations));
    }

    /// <summary>
    /// Robertson–Stiff fit τ = A·(γ̇ + C)^B by least squares over all points, with 0.01 ≤ B ≤ 2 and C ≥ 0.
    /// Bounded Levenberg–Marquardt searches run from the best points of a coarse grid, without random numbers.
    /// Needs three distinct shear rates. Returns null when no positive A is found.
    /// </summary>
    public static RheogramFit? FitRobertsonStiff(IReadOnlyList<double> shearRates, IReadOnlyList<double> shearStresses,
        IReadOnlyList<double>? standardDeviations = null)
    {
        Validate(shearRates, shearStresses, standardDeviations, 3);
        RequireDistinctRates(shearRates, 3);
        if (RobertsonStiffFitting.Fit(shearRates, shearStresses, MinimumFlowBehaviourIndex, MaximumFlowBehaviourIndex)
            is not (RobertsonStiffLaw law, bool converged))
        {
            return null;
        }
        return new RheogramFit(law, ChiSquare(law, shearRates, shearStresses, standardDeviations)) { Converged = converged };
    }

    /// <summary>
    /// Quemada fit τ = η∞·γ̇·((1 + x)/(χ + x))², x = (γ̇/γ̇c)^p, by least squares in η∞, γ̇c, p and χ, with 0 ≤ χ ≤ 1 and
    /// 0.01 ≤ p ≤ 1, within the limit where τ does not decrease with γ̇. It therefore describes shear-thinning fluids; for a
    /// shear-thickening rheogram it gives a Newtonian-like law. Bounded Levenberg–Marquardt searches run from the best points of a
    /// coarse grid, without random numbers.
    /// Needs four distinct shear rates. Returns null when no positive viscosity is found.
    /// <para>
    /// The parameters can be poorly determined although the curve is not: γ̇c, p and η∞ trade off when the rates cover few
    /// decades, χ needs rates low enough to show the viscosity at rest, and for a power law γ̇c runs off towards infinity.
    /// Judge the fit by its stresses in the measured range, not by the parameters.
    /// </para>
    /// </summary>
    public static RheogramFit? FitQuemada(IReadOnlyList<double> shearRates, IReadOnlyList<double> shearStresses,
        IReadOnlyList<double>? standardDeviations = null)
    {
        Validate(shearRates, shearStresses, standardDeviations, 4);
        RequireDistinctRates(shearRates, 4);
        if (QuemadaFitting.Fit(shearRates, shearStresses) is not (QuemadaLaw law, bool converged))
        {
            return null;
        }
        return new RheogramFit(law, ChiSquare(law, shearRates, shearStresses, standardDeviations)) { Converged = converged };
    }

    /// <summary>Σ((τi − τ(γ̇i))/σi)², with σi = 1 when no standard deviations are given.</summary>
    public static double ChiSquare(IRheologicalLaw law, IReadOnlyList<double> shearRates, IReadOnlyList<double> shearStresses,
        IReadOnlyList<double>? standardDeviations = null)
    {
        ArgumentNullException.ThrowIfNull(law);
        Validate(shearRates, shearStresses, standardDeviations, 1);
        double sum = 0.0;
        for (int i = 0; i < shearRates.Count; i++)
        {
            double residual = (shearStresses[i] - law.ShearStress(shearRates[i])) / (standardDeviations?[i] ?? 1.0);
            sum += residual * residual;
        }
        return sum;
    }

    private static void Validate(IReadOnlyList<double> shearRates, IReadOnlyList<double> shearStresses,
        IReadOnlyList<double>? standardDeviations, int minimumCount)
    {
        ArgumentNullException.ThrowIfNull(shearRates);
        ArgumentNullException.ThrowIfNull(shearStresses);
        if (shearRates.Count != shearStresses.Count)
        {
            throw new ArgumentException("There must be as many shear stresses as shear rates.", nameof(shearStresses));
        }
        if (standardDeviations != null && standardDeviations.Count != shearRates.Count)
        {
            throw new ArgumentException("There must be as many standard deviations as shear rates.", nameof(standardDeviations));
        }
        if (shearRates.Count < minimumCount)
        {
            throw new ArgumentException($"At least {minimumCount} points are needed.", nameof(shearRates));
        }
        for (int i = 0; i < shearRates.Count; i++)
        {
            if (!(shearRates[i] > 0.0) || double.IsInfinity(shearRates[i]))
            {
                throw new ArgumentException($"Shear rate {i} must be positive and finite.", nameof(shearRates));
            }
            if (double.IsNaN(shearStresses[i]) || double.IsInfinity(shearStresses[i]))
            {
                throw new ArgumentException($"Shear stress {i} must be finite.", nameof(shearStresses));
            }
            if (standardDeviations != null && (!(standardDeviations[i] > 0.0) || double.IsInfinity(standardDeviations[i])))
            {
                throw new ArgumentException($"Standard deviation {i} must be positive and finite.", nameof(standardDeviations));
            }
        }
    }

    private static void RequireDistinctRates(IReadOnlyList<double> shearRates, int count)
    {
        if (shearRates.Distinct().Count() < count)
        {
            throw new ArgumentException($"The rheogram needs at least {count} distinct shear rates.", nameof(shearRates));
        }
    }

    /// <summary>K minimizing Σ(τ − K·γ̇ⁿ)²: Σ τγ̇ⁿ / Σ γ̇²ⁿ.</summary>
    private static double BestScale(IReadOnlyList<double> shearRates, IReadOnlyList<double> shearStresses, double n)
    {
        double sumTauGamma = 0.0;
        double sumGamma2 = 0.0;
        for (int i = 0; i < shearRates.Count; i++)
        {
            double gammaPow = Math.Pow(shearRates[i], n);
            sumTauGamma += shearStresses[i] * gammaPow;
            sumGamma2 += gammaPow * gammaPow;
        }
        return sumTauGamma / sumGamma2;
    }

    /// <summary>Least-squares line τ = a + b·x with x = γ̇ⁿ. False when the x values do not vary.</summary>
    private static bool LinearLeastSquares(IReadOnlyList<double> shearRates, IReadOnlyList<double> shearStresses, double n,
        out double intercept, out double slope)
    {
        int count = shearRates.Count;
        double meanX = 0.0;
        double meanY = 0.0;
        for (int i = 0; i < count; i++)
        {
            meanX += Math.Pow(shearRates[i], n);
            meanY += shearStresses[i];
        }
        meanX /= count;
        meanY /= count;
        double sxx = 0.0;
        double sxy = 0.0;
        for (int i = 0; i < count; i++)
        {
            double dx = Math.Pow(shearRates[i], n) - meanX;
            sxx += dx * dx;
            sxy += dx * (shearStresses[i] - meanY);
        }
        if (!(sxx > 0.0))
        {
            intercept = double.NaN;
            slope = double.NaN;
            return false;
        }
        slope = sxy / sxx;
        intercept = meanY - slope * meanX;
        return true;
    }

    private static bool FitPowerLawLeastSquares(IReadOnlyList<double> shearRates, IReadOnlyList<double> shearStresses,
        out double k, out double n)
    {
        double Residual(double m)
        {
            double kOfM = BestScale(shearRates, shearStresses, m);
            double sum = 0.0;
            for (int i = 0; i < shearRates.Count; i++)
            {
                double error = shearStresses[i] - kOfM * Math.Pow(shearRates[i], m);
                sum += error * error;
            }
            return double.IsNaN(sum) ? double.MaxValue : sum;
        }

        const int steps = 400;
        double step = (MaximumFlowBehaviourIndex - MinimumFlowBehaviourIndex) / steps;
        int best = 0;
        double bestResidual = double.MaxValue;
        for (int i = 0; i <= steps; i++)
        {
            double r = Residual(MinimumFlowBehaviourIndex + i * step);
            if (r < bestResidual)
            {
                bestResidual = r;
                best = i;
            }
        }
        // golden-section search around the best grid point
        double a = MinimumFlowBehaviourIndex + Math.Max(best - 1, 0) * step;
        double b = MinimumFlowBehaviourIndex + Math.Min(best + 1, steps) * step;
        double ratio = (Math.Sqrt(5.0) - 1.0) / 2.0;
        double c = b - ratio * (b - a);
        double d = a + ratio * (b - a);
        double fc = Residual(c);
        double fd = Residual(d);
        for (int count = 0; count < 200 && b - a > 1e-12; count++)
        {
            if (fc < fd)
            {
                b = d;
                d = c;
                fd = fc;
                c = b - ratio * (b - a);
                fc = Residual(c);
            }
            else
            {
                a = c;
                c = d;
                fc = fd;
                d = a + ratio * (b - a);
                fd = Residual(d);
            }
        }
        n = 0.5 * (a + b);
        k = BestScale(shearRates, shearStresses, n);
        return k > 0.0 && !double.IsInfinity(k);
    }

    /// <summary>
    /// Root of <see cref="MullineuxDeterminant"/> in [nLow, nHigh] by bisection to a width of 1e-10. A root at an end is
    /// accepted. False when F has the same sign at both ends.
    /// </summary>
    private static bool FindFlowBehaviourIndex(IReadOnlyList<double> shearRates, IReadOnlyList<double> shearStresses,
        double nLow, double nHigh, out double n)
    {
        n = double.NaN;
        double fLow = MullineuxDeterminant(shearRates, shearStresses, nLow);
        double fHigh = MullineuxDeterminant(shearRates, shearStresses, nHigh);
        if (fLow == 0.0)
        {
            n = nLow;
            return true;
        }
        if (fHigh == 0.0)
        {
            n = nHigh;
            return true;
        }
        if (!(fLow * fHigh < 0.0))
        {
            return false;
        }
        int count = 0;
        while (nHigh - nLow > 1e-10 && count++ < 100)
        {
            double nMid = 0.5 * (nLow + nHigh);
            double fMid = MullineuxDeterminant(shearRates, shearStresses, nMid);
            if (fMid == 0.0)
            {
                n = nMid;
                return true;
            }
            if (fLow * fMid < 0.0)
            {
                nHigh = nMid;
            }
            else
            {
                nLow = nMid;
                fLow = fMid;
            }
        }
        n = 0.5 * (nLow + nHigh);
        return true;
    }

    /// <summary>
    /// Mullineux's function F(n): the determinant of the stationarity conditions of Σ(τ − τy − K·γ̇ⁿ)² in τy, K and n,
    /// with τy and K eliminated. Its root is the least-squares flow-behaviour index.
    /// </summary>
    private static double MullineuxDeterminant(IReadOnlyList<double> shearRates, IReadOnlyList<double> shearStresses, double n)
    {
        double a00 = shearRates.Count;
        double a01 = 0.0, a02 = 0.0, a11 = 0.0, a12 = 0.0, a20 = 0.0, a21 = 0.0, a22 = 0.0;
        for (int i = 0; i < shearRates.Count; i++)
        {
            double gamma = shearRates[i];
            double tau = shearStresses[i];
            double logGamma = Math.Log(gamma);
            double gammaN = Math.Pow(gamma, n);
            double gamma2N = Math.Pow(gamma, 2.0 * n);
            a01 += gammaN;
            a02 += logGamma * gammaN;
            a11 += gamma2N;
            a12 += logGamma * gamma2N;
            a20 += tau;
            a21 += gammaN * tau;
            a22 += logGamma * gammaN * tau;
        }
        double a10 = a01;
        return a00 * a11 * a22 + a10 * a21 * a02 + a20 * a01 * a12 - (a20 * a11 * a02 + a00 * a21 * a12 + a10 * a01 * a22);
    }
}

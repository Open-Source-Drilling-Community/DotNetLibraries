namespace OSDC.DotnetLibraries.Drilling.Rheology;

/// <summary>
/// Least-squares fit of the Quemada law τ = η∞·γ̇·((1 + x)/(χ + x))², x = (γ̇/γ̇c)^p, for shear-thinning fluids: 0 ≤ χ ≤ 1, 0 &lt; p ≤ 1.
/// <para>
/// τ must not decrease with γ̇, so p ≤ (1 + √χ)/(2(1 − √χ)). The best parameters are either inside this limit or on it, and
/// both cases are searched: the four parameters in the box above, whose result is discarded when it breaks the limit, and the
/// three parameters η∞, γ̇c and √χ with p on the limit.
/// </para>
/// <para>
/// Each search starts from the best points of a coarse grid (<see cref="LeastSquaresGridSearch"/>).
/// </para>
/// </summary>
internal static class QuemadaFitting
{
    private const double MinimumExponent = 0.01;
    private const double MaximumExponent = 1.0;

    // γ̇c may lie far outside the measured rates: a power law is the limit γ̇c → ∞ with χ = 0
    private const double LowestRateRatio = 1e-4;
    private const double HighestRateRatio = 1e10;

    // √χ at which the monotonicity limit reaches p = 1
    private const double MaximumRootChiOnLimit = 1.0 / 3.0;

    // relative to Σ τ²
    private const double TieTolerance = 1e-14;

    private const double RootChiRoundoff = 1e-7;

    private static readonly double[] StartExponents = { 0.1, 0.2, 0.3, 0.4, 0.5, 0.7, 1.0 };
    private static readonly double[] StartChis = { 0.0, 0.003, 0.03, 0.15, 0.5 };
    private static readonly double[] StartRootChis = { 0.0, 0.05, 0.12, 0.2, 0.3 };

    /// <summary>
    /// The best law and whether its search converged; null when no positive viscosity fits. The input must be valid.
    /// </summary>
    internal static (QuemadaLaw Law, bool Converged)? Fit(IReadOnlyList<double> shearRates, IReadOnlyList<double> shearStresses)
    {
        double[] rates = shearRates.ToArray();
        double[] stresses = shearStresses.ToArray();
        double lowestRate = Math.Log(rates.Min() * LowestRateRatio);
        double highestRate = Math.Log(rates.Max() * HighestRateRatio);

        // four rates per decade over the measured range and two decades beyond it, then one per decade
        var rateStarts = new List<double>();
        double fineEnd = Math.Log(rates.Max() * 100.0);
        for (double logRate = Math.Log(rates.Min() * 0.01); logRate < highestRate;
            logRate += logRate < fineEnd ? Math.Log(10.0) / 4.0 : Math.Log(10.0))
        {
            rateStarts.Add(logRate);
        }

        // inside the limit: ln η∞, ln γ̇c, p, χ
        LeastSquaresResult? inside = LeastSquaresGridSearch.Search(
            from logRate in rateStarts from p in StartExponents from chi in StartChis
            where p <= MaximumMonotonicExponent(Math.Sqrt(chi))
            select new[] { 0.0, logRate, p, chi },
            parameters => Residuals(rates, stresses, parameters[0], parameters[1], parameters[2], parameters[3]),
            parameters => InsideJacobian(rates, parameters),
            new[] { double.NegativeInfinity, lowestRate, MinimumExponent, 0.0 },
            new[] { double.PositiveInfinity, highestRate, MaximumExponent, 1.0 },
            parameters => parameters[2] <= MaximumMonotonicExponent(Math.Sqrt(parameters[3])),
            stresses);

        // on the limit: ln η∞, ln γ̇c, √χ
        LeastSquaresResult? onLimit = LeastSquaresGridSearch.Search(
            from logRate in rateStarts from rootChi in StartRootChis select new[] { 0.0, logRate, rootChi },
            parameters => Residuals(rates, stresses, parameters[0], parameters[1],
                MaximumMonotonicExponent(parameters[2]), parameters[2] * parameters[2]),
            parameters => LimitJacobian(rates, parameters),
            new[] { double.NegativeInfinity, lowestRate, 0.0 },
            new[] { double.PositiveInfinity, highestRate, MaximumRootChiOnLimit },
            _ => true,
            stresses);

        // Near ties go to the limit: for Casson data the search inside can end at p = 0.49999999, which has no yield stress.
        double tie = TieTolerance * stresses.Sum(stress => stress * stress);
        if (inside is LeastSquaresResult i && !(onLimit?.Objective <= i.Objective + tie))
        {
            double[] p = i.Parameters;
            return (new QuemadaLaw(Math.Exp(p[0]), Math.Exp(p[1]), p[2], p[3]), i.Stop != LeastSquaresStop.IterationLimit);
        }
        if (onLimit is LeastSquaresResult l)
        {
            double[] p = l.Parameters;
            // roundoff in √χ must not cost Casson's law its yield stress, which needs χ = 0
            double rootChi = p[2] < RootChiRoundoff ? 0.0 : p[2];
            return (new QuemadaLaw(Math.Exp(p[0]), Math.Exp(p[1]), MaximumMonotonicExponent(rootChi), rootChi * rootChi),
                l.Stop != LeastSquaresStop.IterationLimit);
        }
        return null;
    }

    /// <summary>The largest p for which τ does not decrease with γ̇, (1 + √χ)/(2(1 − √χ)), and at most 1.</summary>
    private static double MaximumMonotonicExponent(double rootChi) =>
        rootChi >= MaximumRootChiOnLimit ? MaximumExponent : (1.0 + rootChi) / (2.0 * (1.0 - rootChi));

    private static double[] Residuals(double[] rates, double[] stresses, double logViscosity, double logCharacteristicRate, double p, double chi)
    {
        var residuals = new double[rates.Length];
        for (int k = 0; k < rates.Length; k++)
        {
            double x = Math.Exp(p * (Math.Log(rates[k]) - logCharacteristicRate));
            residuals[k] = stresses[k] - Stress(rates[k], logViscosity, x, chi);
        }
        return residuals;
    }

    private static double Stress(double rate, double logViscosity, double x, double chi)
    {
        double ratio = (1.0 + x) / (chi + x);
        return Math.Exp(logViscosity) * rate * ratio * ratio;
    }

    private static double[,] InsideJacobian(double[] rates, double[] parameters)
    {
        double p = parameters[2];
        double chi = parameters[3];
        var jacobian = new double[rates.Length, 4];
        for (int k = 0; k < rates.Length; k++)
        {
            var (stress, byLogX, logRateRatio, x) = Derivatives(rates[k], parameters[0], parameters[1], p, chi);
            jacobian[k, 0] = -stress;
            jacobian[k, 1] = p * byLogX;
            jacobian[k, 2] = -logRateRatio * byLogX;
            jacobian[k, 3] = 2.0 * stress / (chi + x);
        }
        return jacobian;
    }

    private static double[,] LimitJacobian(double[] rates, double[] parameters)
    {
        double rootChi = parameters[2];
        double p = MaximumMonotonicExponent(rootChi);
        double chi = rootChi * rootChi;
        double exponentByRootChi = 1.0 / ((1.0 - rootChi) * (1.0 - rootChi));
        var jacobian = new double[rates.Length, 3];
        for (int k = 0; k < rates.Length; k++)
        {
            var (stress, byLogX, logRateRatio, x) = Derivatives(rates[k], parameters[0], parameters[1], p, chi);
            jacobian[k, 0] = -stress;
            jacobian[k, 1] = p * byLogX;
            jacobian[k, 2] = -logRateRatio * byLogX * exponentByRootChi + 4.0 * rootChi * stress / (chi + x);
        }
        return jacobian;
    }

    /// <summary>τ, ∂τ/∂(ln x) = 2τ·x·(χ − 1)/((1 + x)(χ + x)), ln(γ̇/γ̇c) and x.</summary>
    private static (double Stress, double ByLogX, double LogRateRatio, double X) Derivatives(
        double rate, double logViscosity, double logCharacteristicRate, double p, double chi)
    {
        double logRateRatio = Math.Log(rate) - logCharacteristicRate;
        double x = Math.Exp(p * logRateRatio);
        double stress = Stress(rate, logViscosity, x, chi);
        return (stress, 2.0 * stress * (chi - 1.0) / (1.0 + x) * (x / (chi + x)), logRateRatio, x);
    }
}

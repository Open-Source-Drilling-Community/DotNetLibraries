using OSDC.DotnetLibraries.General.Common;

namespace OSDC.DotnetLibraries.Drilling.Rheology;

/// <summary>
/// Laminar flow curve of a law in a conduit shape: the wall shear stress τw [Pa] as a function of the nominal wall shear rate
/// γ̇N [1/s] (8v/D in a pipe, 12v/Dh in a narrow slot). The relation does not depend on the conduit size.
/// All functions are odd in their argument; the flow-behaviour index is even.
/// </summary>
public interface ILaminarFlowCurve
{
    /// <summary>The rheological law.</summary>
    IRheologicalLaw Law { get; }

    /// <summary>Pipe or narrow slot (annulus).</summary>
    ConduitShape Shape { get; }

    /// <summary>
    /// Nominal wall shear rate γ̇N [1/s] at the wall shear stress τw [Pa]; zero for |τw| ≤ τy.
    /// </summary>
    double NominalShearRate(double wallShearStress);

    /// <summary>
    /// Wall shear stress τw [Pa] at the nominal wall shear rate γ̇N [1/s]. τw → τy as γ̇N → 0⁺; at γ̇N = 0 it returns 0
    /// (a fluid at rest can carry any wall stress up to the yield stress; the caller decides how to treat it).
    /// </summary>
    double WallShearStress(double nominalShearRate);

    /// <summary>Local flow-behaviour index n′ = d ln τw / d ln γ̇N [-] at the nominal wall shear rate γ̇N [1/s].</summary>
    double FlowBehaviourIndex(double nominalShearRate);

    /// <summary>
    /// <see cref="WallShearStress"/> and <see cref="FlowBehaviourIndex"/> at the nominal wall shear rate γ̇N [1/s] together.
    /// Use it when both are needed: the exact and tabulated curves then solve or interpolate once instead of twice.
    /// </summary>
    LaminarFlowCurvePoint Evaluate(double nominalShearRate) =>
        new(WallShearStress(nominalShearRate), FlowBehaviourIndex(nominalShearRate));
}

/// <summary>A point of a laminar flow curve.</summary>
/// <param name="WallShearStress">Wall shear stress τw [Pa], with the sign of the nominal wall shear rate.</param>
/// <param name="FlowBehaviourIndex">Local flow-behaviour index n′ = d ln τw / d ln γ̇N [-].</param>
public readonly record struct LaminarFlowCurvePoint(double WallShearStress, double FlowBehaviourIndex);

/// <summary>
/// Exact laminar flow curve by the Rabinowitsch–Mooney relations, for any law:
/// pipe γ̇N = 4·I₂/τw³, slot γ̇N = 3·I₁/τw², with I_k the law's <see cref="IRheologicalLaw.ShearStressMoment"/>,
/// evaluated through the law's <see cref="IRheologicalLaw.NominalShearRate"/>.
/// The inverse is solved for the excess s = τw − τy by Newton's method with the analytic derivative
/// dγ̇N/dτw = (c·γ̇w − (c − 1)·γ̇N)/τw (c = 4 pipe, 3 slot), safeguarded by bisection, from the law's starting estimate
/// (a power-law Rabinowitsch–Mooney estimate for the Robertson–Stiff and Herschel–Bulkley laws).
/// It stops when the relative residual in γ̇N is below 1e-15 or the Newton step is below 1e-12 of s; the convergence is then
/// quadratic, so the stress is accurate to roundoff. n′ = 1/(c·γ̇w/γ̇N − (c − 1)), with γ̇w from the last iteration.
/// </summary>
public sealed class ExactLaminarFlowCurve : ILaminarFlowCurve
{
    private const int MaximumIterations = 2300;
    private const double ResidualTolerance = 1e-15;
    private const double StepTolerance = 1e-12;

    private readonly double _c;
    private readonly int _order;
    // The law's internal fast path, when it derives from RheologicalLaw; otherwise the public interface is used
    private readonly RheologicalLaw? _law;

    /// <summary>Creates the flow curve of a law in a conduit shape.</summary>
    public ExactLaminarFlowCurve(IRheologicalLaw law, ConduitShape shape)
    {
        Law = law ?? throw new ArgumentNullException(nameof(law));
        _law = law as RheologicalLaw;
        Shape = shape;
        _c = shape == ConduitShape.Pipe ? 4.0 : 3.0;
        _order = shape == ConduitShape.Pipe ? 2 : 1;
    }

    /// <inheritdoc/>
    public IRheologicalLaw Law { get; }

    /// <inheritdoc/>
    public ConduitShape Shape { get; }

    /// <inheritdoc/>
    public double NominalShearRate(double wallShearStress)
    {
        if (double.IsNaN(wallShearStress))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        double rate = NominalOfStress(Math.Abs(wallShearStress));
        return wallShearStress < 0.0 ? -rate : rate;
    }

    /// <inheritdoc/>
    public double WallShearStress(double nominalShearRate)
    {
        if (double.IsNaN(nominalShearRate))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        if (nominalShearRate == 0.0)
        {
            return 0.0;
        }
        double stress = Law.YieldStress + SolveExcess(Math.Abs(nominalShearRate), out _);
        return nominalShearRate < 0.0 ? -stress : stress;
    }

    /// <inheritdoc/>
    public double FlowBehaviourIndex(double nominalShearRate)
    {
        if (double.IsNaN(nominalShearRate))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        double rate = Math.Abs(nominalShearRate);
        if (rate == 0.0)
        {
            if (Law.YieldStress > 0.0)
            {
                return 0.0;
            }
            rate = 1e-9;
        }
        SolveExcess(rate, out double flowBehaviourIndex);
        return flowBehaviourIndex;
    }

    /// <inheritdoc/>
    /// <remarks>One solve: n′ comes from the solved wall shear stress, so this costs half of the two separate calls.</remarks>
    public LaminarFlowCurvePoint Evaluate(double nominalShearRate)
    {
        if (double.IsNaN(nominalShearRate))
        {
            return new LaminarFlowCurvePoint(Numeric.UNDEF_DOUBLE, Numeric.UNDEF_DOUBLE);
        }
        if (nominalShearRate == 0.0)
        {
            return new LaminarFlowCurvePoint(0.0, FlowBehaviourIndex(0.0));
        }
        double stress = Law.YieldStress + SolveExcess(Math.Abs(nominalShearRate), out double flowBehaviourIndex);
        return new LaminarFlowCurvePoint(nominalShearRate < 0.0 ? -stress : stress, flowBehaviourIndex);
    }

    /// <summary>
    /// Excess s = τw − τy [Pa] at the nominal rate γ̇N &gt; 0, and n′ there. The bracket starts open above, (0, ∞): a Newton
    /// step above the largest stress tried so far is taken as is, and the stress doubles when the step is unusable.
    /// </summary>
    internal double SolveExcess(double nominalShearRate, out double flowBehaviourIndex)
    {
        double tauY = Law.YieldStress;
        double estimate = _law != null ? _law.WallShearStressEstimate(_order, nominalShearRate) : Law.ShearStress(nominalShearRate);
        double s = estimate - tauY;
        if (!(s > 0.0) || double.IsInfinity(s))
        {
            s = Math.Max(1e-6, 1e-6 * tauY);
        }
        double low = 0.0;
        double high = double.PositiveInfinity;
        double wallRate = 0.0;
        for (int count = 0; count < MaximumIterations; count++)
        {
            // No finite stress carries the rate, for example when the stress overflows: undefined rather than a wrong value
            if (double.IsInfinity(s))
            {
                flowBehaviourIndex = Numeric.UNDEF_DOUBLE;
                return Numeric.UNDEF_DOUBLE;
            }
            double stress = tauY + s;
            double nominal = NominalAndWallShearRate(stress, out wallRate);
            double residual = nominal - nominalShearRate;
            if (residual == 0.0 || Math.Abs(residual) <= ResidualTolerance * nominalShearRate)
            {
                flowBehaviourIndex = FlowBehaviourIndexOf(wallRate, nominalShearRate);
                return s;
            }
            if (residual < 0.0)
            {
                low = s;
            }
            else
            {
                high = s;
            }
            double slope = (_c * wallRate - (_c - 1.0) * nominal) / stress;
            double step = residual / slope;
            double next = slope > 0.0 && !double.IsInfinity(slope) ? s - step : double.NaN;
            if (next > low && next < high)
            {
                // Quadratic convergence: the step after a step this small is below roundoff
                if (Math.Abs(step) <= StepTolerance * s)
                {
                    flowBehaviourIndex = FlowBehaviourIndexOf(wallRate, nominalShearRate);
                    return next;
                }
            }
            else if (double.IsPositiveInfinity(high))
            {
                next = 2.0 * s;
            }
            else
            {
                next = 0.5 * (low + high);
                if (high - low <= ResidualTolerance * high)
                {
                    flowBehaviourIndex = FlowBehaviourIndexOf(wallRate, nominalShearRate);
                    return next;
                }
            }
            s = next;
        }
        flowBehaviourIndex = FlowBehaviourIndexOf(wallRate, nominalShearRate);
        return s;
    }

    /// <summary>
    /// n′ and γ̇N at a wall stress τw above the yield stress, without solving: the Rabinowitsch–Mooney relations give both directly.
    /// </summary>
    internal double FlowBehaviourIndexAtStress(double wallShearStress, out double nominalShearRate)
    {
        nominalShearRate = NominalAndWallShearRate(wallShearStress, out double wallShearRate);
        return FlowBehaviourIndexOf(wallShearRate, nominalShearRate);
    }

    /// <summary>n′ from the wall shear rate γ̇w and the nominal rate γ̇N.</summary>
    private double FlowBehaviourIndexOf(double wallShearRate, double nominalShearRate)
    {
        double denominator = _c * wallShearRate / nominalShearRate - (_c - 1.0);
        return denominator > 0.0 ? 1.0 / denominator : Numeric.UNDEF_DOUBLE;
    }

    /// <summary>γ̇N and γ̇w at a wall stress τw, through the law's fast path when it has one.</summary>
    private double NominalAndWallShearRate(double wallShearStress, out double wallShearRate)
    {
        if (wallShearStress <= Law.YieldStress)
        {
            wallShearRate = 0.0;
            return 0.0;
        }
        if (_law != null)
        {
            return _law.NominalAndWallShearRate(_order, wallShearStress, out wallShearRate);
        }
        wallShearRate = Law.ShearRate(wallShearStress);
        return Law.NominalShearRate(_order, wallShearStress);
    }

    private double NominalOfStress(double wallShearStress)
    {
        if (wallShearStress <= Law.YieldStress)
        {
            return 0.0;
        }
        return Law.NominalShearRate(_order, wallShearStress);
    }
}

/// <summary>
/// Tabulated laminar flow curve for repeated evaluation, built once from an exact curve. It stores ln(τw − τy) against
/// ln γ̇N on a logarithmic grid together with the exact slopes, and interpolates with monotone cubic Hermite polynomials
/// (Fritsch–Carlson limiter). Beyond the grid the end slopes are extended (power-law tails), so the curve stays monotone.
/// n′ is taken from the same interpolant, so it is consistent with τw.
/// </summary>
public sealed class TabulatedLaminarFlowCurve : ILaminarFlowCurve
{
    private readonly ExactLaminarFlowCurve _exact;
    private readonly double[] _logRate;
    private readonly double[] _logExcess;
    private readonly double[] _slope;
    private readonly double _step;

    /// <summary>
    /// Tabulates the exact curve of a law between <paramref name="minimumNominalShearRate"/> and
    /// <paramref name="maximumNominalShearRate"/> [1/s] with <paramref name="pointsPerDecade"/> nodes per decade.
    /// </summary>
    public TabulatedLaminarFlowCurve(IRheologicalLaw law, ConduitShape shape,
        double minimumNominalShearRate = 1e-6, double maximumNominalShearRate = 1e6, int pointsPerDecade = 20)
    {
        if (!(minimumNominalShearRate > 0.0) || !(maximumNominalShearRate > minimumNominalShearRate) || double.IsInfinity(maximumNominalShearRate))
        {
            throw new ArgumentOutOfRangeException(nameof(minimumNominalShearRate), "The tabulation range must satisfy 0 < minimum < maximum < ∞.");
        }
        if (pointsPerDecade < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(pointsPerDecade), pointsPerDecade, "At least two points per decade are needed.");
        }
        _exact = new ExactLaminarFlowCurve(law, shape);
        double logMin = Math.Log(minimumNominalShearRate);
        double logMax = Math.Log(maximumNominalShearRate);
        int intervals = Math.Max(1, (int)Math.Ceiling((logMax - logMin) / Math.Log(10.0) * pointsPerDecade));
        _step = (logMax - logMin) / intervals;
        _logRate = new double[intervals + 1];
        _logExcess = new double[intervals + 1];
        _slope = new double[intervals + 1];
        double tauY = law.YieldStress;
        for (int i = 0; i <= intervals; i++)
        {
            double logRate = logMin + i * _step;
            double rate = Math.Exp(logRate);
            double excess = _exact.SolveExcess(rate, out double nPrime);
            double stress = tauY + excess;
            _logRate[i] = logRate;
            _logExcess[i] = Math.Log(excess);
            // d ln s / d ln γ̇N = (τw / s)·n′
            _slope[i] = stress / excess * nPrime;
        }
        LimitSlopes();
    }

    /// <inheritdoc/>
    public IRheologicalLaw Law => _exact.Law;

    /// <inheritdoc/>
    public ConduitShape Shape => _exact.Shape;

    /// <summary>Lower end of the tabulated range [1/s].</summary>
    public double MinimumNominalShearRate => Math.Exp(_logRate[0]);

    /// <summary>Upper end of the tabulated range [1/s].</summary>
    public double MaximumNominalShearRate => Math.Exp(_logRate[^1]);

    /// <summary>Exact inverse; not tabulated.</summary>
    public double NominalShearRate(double wallShearStress) => _exact.NominalShearRate(wallShearStress);

    /// <inheritdoc/>
    public double WallShearStress(double nominalShearRate)
    {
        if (double.IsNaN(nominalShearRate))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        if (nominalShearRate == 0.0)
        {
            return 0.0;
        }
        Interpolate(Math.Log(Math.Abs(nominalShearRate)), out double logExcess, out _);
        double stress = Law.YieldStress + Math.Exp(logExcess);
        return nominalShearRate < 0.0 ? -stress : stress;
    }

    /// <inheritdoc/>
    public double FlowBehaviourIndex(double nominalShearRate)
    {
        if (double.IsNaN(nominalShearRate))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        double rate = Math.Abs(nominalShearRate);
        if (rate == 0.0)
        {
            return Law.YieldStress > 0.0 ? 0.0 : _slope[0];
        }
        Interpolate(Math.Log(rate), out double logExcess, out double slope);
        double excess = Math.Exp(logExcess);
        return excess / (Law.YieldStress + excess) * slope;
    }

    /// <inheritdoc/>
    /// <remarks>One interpolation gives both.</remarks>
    public LaminarFlowCurvePoint Evaluate(double nominalShearRate)
    {
        if (double.IsNaN(nominalShearRate))
        {
            return new LaminarFlowCurvePoint(Numeric.UNDEF_DOUBLE, Numeric.UNDEF_DOUBLE);
        }
        if (nominalShearRate == 0.0)
        {
            return new LaminarFlowCurvePoint(0.0, FlowBehaviourIndex(0.0));
        }
        Interpolate(Math.Log(Math.Abs(nominalShearRate)), out double logExcess, out double slope);
        double excess = Math.Exp(logExcess);
        double stress = Law.YieldStress + excess;
        return new LaminarFlowCurvePoint(nominalShearRate < 0.0 ? -stress : stress, excess / stress * slope);
    }

    private void Interpolate(double logRate, out double logExcess, out double slope)
    {
        int last = _logRate.Length - 1;
        if (logRate <= _logRate[0])
        {
            slope = _slope[0];
            logExcess = _logExcess[0] + slope * (logRate - _logRate[0]);
            return;
        }
        if (logRate >= _logRate[last])
        {
            slope = _slope[last];
            logExcess = _logExcess[last] + slope * (logRate - _logRate[last]);
            return;
        }
        int i = Math.Min(last - 1, (int)((logRate - _logRate[0]) / _step));
        double h = _logRate[i + 1] - _logRate[i];
        double t = (logRate - _logRate[i]) / h;
        double y0 = _logExcess[i];
        double y1 = _logExcess[i + 1];
        double m0 = _slope[i] * h;
        double m1 = _slope[i + 1] * h;
        double t2 = t * t;
        double t3 = t2 * t;
        logExcess = (2 * t3 - 3 * t2 + 1) * y0 + (t3 - 2 * t2 + t) * m0 + (-2 * t3 + 3 * t2) * y1 + (t3 - t2) * m1;
        double derivative = (6 * t2 - 6 * t) * y0 + (3 * t2 - 4 * t + 1) * m0 + (-6 * t2 + 6 * t) * y1 + (3 * t2 - 2 * t) * m1;
        slope = derivative / h;
    }

    /// <summary>Fritsch–Carlson limiter, so the Hermite interpolant is monotone between nodes.</summary>
    private void LimitSlopes()
    {
        for (int i = 0; i < _logRate.Length - 1; i++)
        {
            double secant = (_logExcess[i + 1] - _logExcess[i]) / (_logRate[i + 1] - _logRate[i]);
            if (!(secant > 0.0))
            {
                _slope[i] = 0.0;
                _slope[i + 1] = 0.0;
                continue;
            }
            double alpha = _slope[i] / secant;
            double beta = _slope[i + 1] / secant;
            double norm = alpha * alpha + beta * beta;
            if (norm > 9.0)
            {
                double tau = 3.0 / Math.Sqrt(norm);
                _slope[i] = tau * alpha * secant;
                _slope[i + 1] = tau * beta * secant;
            }
        }
    }
}

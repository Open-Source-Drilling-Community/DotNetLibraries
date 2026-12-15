using OSDC.DotnetLibraries.General.Common;

namespace OSDC.DotnetLibraries.Drilling.Rheology;

/// <summary>
/// Base class for the rheological laws. Derived classes give τ(γ̇) and dτ/dγ̇ for γ̇ ≥ 0; this class makes them odd and
/// supplies a numerical inverse and numerical Rabinowitsch–Mooney moments, which laws with closed forms override.
/// </summary>
public abstract class RheologicalLaw : IRheologicalLaw
{
    /// <inheritdoc/>
    public abstract double YieldStress { get; }

    /// <summary>τ(γ̇) for γ̇ ≥ 0, with τ(0) the yield stress.</summary>
    protected abstract double ShearStressOfNonNegativeRate(double shearRate);

    /// <summary>dτ/dγ̇ for γ̇ ≥ 0.</summary>
    protected abstract double DerivativeOfNonNegativeRate(double shearRate);

    /// <inheritdoc/>
    public double ShearStress(double shearRate)
    {
        if (double.IsNaN(shearRate))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        if (shearRate == 0.0)
        {
            return 0.0;
        }
        return shearRate > 0.0
            ? ShearStressOfNonNegativeRate(shearRate)
            : -ShearStressOfNonNegativeRate(-shearRate);
    }

    /// <inheritdoc/>
    public double ShearStressDerivative(double shearRate)
    {
        if (double.IsNaN(shearRate))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        return DerivativeOfNonNegativeRate(Math.Abs(shearRate));
    }

    /// <inheritdoc/>
    public double ApparentViscosity(double shearRate)
    {
        if (double.IsNaN(shearRate))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        double rate = Math.Abs(shearRate);
        if (rate > 0.0)
        {
            return ShearStressOfNonNegativeRate(rate) / rate;
        }
        return YieldStress > 0.0 ? double.PositiveInfinity : DerivativeOfNonNegativeRate(0.0);
    }

    /// <inheritdoc/>
    public double ShearRate(double shearStress)
    {
        if (double.IsNaN(shearStress))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        double stress = Math.Abs(shearStress);
        if (stress <= YieldStress)
        {
            return 0.0;
        }
        double rate = ShearRateAboveYield(stress);
        return shearStress > 0.0 ? rate : -rate;
    }

    /// <summary>
    /// γ̇ for τ &gt; τy. The default solves τ(γ̇) = τ by a bracketed Newton iteration with bisection fallback,
    /// to a relative width of 1e-14 in γ̇.
    /// </summary>
    protected virtual double ShearRateAboveYield(double shearStress)
    {
        double low = 0.0;
        double high = 1.0;
        int count = 0;
        while (ShearStressOfNonNegativeRate(high) < shearStress && count++ < 2000)
        {
            low = high;
            high *= 2.0;
        }
        if (ShearStressOfNonNegativeRate(high) < shearStress)
        {
            return Numeric.UNDEF_DOUBLE;
        }
        double rate = 0.5 * (low + high);
        for (count = 0; count < 300; count++)
        {
            double residual = ShearStressOfNonNegativeRate(rate) - shearStress;
            if (residual == 0.0)
            {
                return rate;
            }
            if (residual < 0.0)
            {
                low = rate;
            }
            else
            {
                high = rate;
            }
            double slope = DerivativeOfNonNegativeRate(rate);
            double next = slope > 0.0 && !double.IsInfinity(slope) ? rate - residual / slope : double.NaN;
            if (!(next > low && next < high))
            {
                next = 0.5 * (low + high);
            }
            if (Math.Abs(next - rate) <= 1e-14 * next || high - low <= 1e-14 * high)
            {
                return next;
            }
            rate = next;
        }
        return rate;
    }

    /// <inheritdoc/>
    public virtual double ShearStressMoment(int order, double wallShearStress)
    {
        ValidateMomentOrder(order);
        if (double.IsNaN(wallShearStress) || wallShearStress < 0.0)
        {
            return Numeric.UNDEF_DOUBLE;
        }
        if (wallShearStress <= YieldStress)
        {
            return 0.0;
        }
        // Integration by parts gives I_k = (1/(k+1))·∫ from 0 to γ̇w of (τw^(k+1) − τ(γ̇)^(k+1)) dγ̇, which needs only one
        // inverse solve (γ̇w) and has a non-negative integrand. γ̇ = γ̇w·u² smooths the power-law behaviour at γ̇ = 0.
        double wallRate = ShearRateAboveYield(wallShearStress);
        if (Numeric.IsUndefined(wallRate))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        int power = order + 1;
        double wallPower = Math.Pow(wallShearStress, power);
        double integral = Quadrature.Integrate(u =>
        {
            double rate = wallRate * u * u;
            return (wallPower - Math.Pow(ShearStressOfNonNegativeRate(rate), power)) * 2.0 * u;
        }, 0.0, 1.0, 1e-12);
        return wallRate * integral / power;
    }

    /// <inheritdoc/>
    public virtual double NominalShearRate(int order, double wallShearStress)
    {
        ValidateMomentOrder(order);
        if (double.IsNaN(wallShearStress) || wallShearStress < 0.0)
        {
            return Numeric.UNDEF_DOUBLE;
        }
        if (wallShearStress <= YieldStress)
        {
            return 0.0;
        }
        return (order + 2) * ShearStressMoment(order, wallShearStress) / Math.Pow(wallShearStress, order + 1);
    }

    /// <summary>
    /// Nominal wall shear rate γ̇N [1/s] and wall shear rate γ̇w [1/s] at a wall shear stress τw &gt; τy, for the laminar
    /// flow-curve solve, which needs both in every iteration. The moment order is 1 or 2; the caller guarantees it.
    /// Laws whose closed form gives γ̇w on the way to γ̇N override it, so an iteration costs one power function.
    /// </summary>
    internal virtual double NominalAndWallShearRate(int order, double wallShearStress, out double wallShearRate)
    {
        wallShearRate = ShearRateAboveYield(wallShearStress);
        return NominalShearRate(order, wallShearStress);
    }

    /// <summary>
    /// Starting estimate of the wall shear stress τw [Pa] at a nominal wall shear rate γ̇N &gt; 0 [1/s] for the laminar
    /// flow-curve solve; any positive value is safe, and a close one saves iterations. The default is τ(γ̇N).
    /// </summary>
    internal virtual double WallShearStressEstimate(int order, double nominalShearRate)
    {
        return ShearStressOfNonNegativeRate(nominalShearRate);
    }

    /// <summary>Throws unless the moment order is 1 or 2.</summary>
    protected static void ValidateMomentOrder(int order)
    {
        if (order != 1 && order != 2)
        {
            throw new ArgumentOutOfRangeException(nameof(order), order, "The Rabinowitsch–Mooney moment order must be 1 (slot) or 2 (pipe).");
        }
    }

    /// <summary>Throws unless the value is finite.</summary>
    protected static void RequireFinite(double value, string name)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            throw new ArgumentOutOfRangeException(name, value, $"{name} must be a finite number.");
        }
    }

    /// <summary>
    /// Returns a yield stress that is not negative. A value below zero by no more than <see cref="Numeric.DOUBLE_ACCURACY"/>
    /// (fitting roundoff) is taken as zero; a clearly negative value is rejected, because it is outside the law and makes the
    /// pressure drops undefined.
    /// </summary>
    protected static double RequireNonNegativeYieldStress(double yieldStress, string name)
    {
        RequireFinite(yieldStress, name);
        if (Numeric.LT(yieldStress, 0.0))
        {
            throw new ArgumentOutOfRangeException(name, yieldStress, $"{name} must not be negative.");
        }
        return Math.Max(0.0, yieldStress);
    }
}

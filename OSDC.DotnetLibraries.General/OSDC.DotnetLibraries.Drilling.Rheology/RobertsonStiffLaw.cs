using OSDC.DotnetLibraries.General.Common;

namespace OSDC.DotnetLibraries.Drilling.Rheology;

/// <summary>
/// Robertson–Stiff law τ = A·(γ̇ + C)^B, with A &gt; 0 [Pa·s^B], B &gt; 0 and C ≥ 0 [1/s].
/// The yield stress is τy = A·C^B. The inverse and the Rabinowitsch–Mooney moments are exact.
/// </summary>
public sealed class RobertsonStiffLaw : RheologicalLaw
{
    /// <summary>Creates the law after validating A &gt; 0, B &gt; 0 and C ≥ 0, all finite.</summary>
    public RobertsonStiffLaw(double a, double b, double c)
    {
        RequireFinite(a, nameof(a));
        RequireFinite(b, nameof(b));
        RequireFinite(c, nameof(c));
        if (!(a > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(a), a, "The Robertson–Stiff consistency A must be positive.");
        }
        if (!(b > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(b), b, "The Robertson–Stiff exponent B must be positive.");
        }
        if (Numeric.LT(c, 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(c), c, "The Robertson–Stiff shear-rate correction C must not be negative.");
        }
        A = a;
        B = b;
        C = Math.Max(0.0, c);
        YieldStress = A * Math.Pow(C, B);
    }

    /// <summary>
    /// Creates the law from the yield stress τy [Pa], the characteristic shear rate C &gt; 0 [1/s] and the exponent B,
    /// as the DrillingFluid microservice stores it (τ = τy·(1 + γ̇/C)^B), so A = τy / C^B.
    /// </summary>
    public static RobertsonStiffLaw FromYieldStress(double yieldStress, double characteristicShearRate, double exponent)
    {
        double tauY = RequireNonNegativeYieldStress(yieldStress, nameof(yieldStress));
        RequireFinite(characteristicShearRate, nameof(characteristicShearRate));
        if (!(characteristicShearRate > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(characteristicShearRate), characteristicShearRate, "The characteristic shear rate must be positive.");
        }
        RequireFinite(exponent, nameof(exponent));
        if (!(tauY > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(yieldStress), yieldStress, "With this parametrization the yield stress must be positive, since A = τy / C^B.");
        }
        return new RobertsonStiffLaw(tauY / Math.Pow(characteristicShearRate, exponent), exponent, characteristicShearRate);
    }

    /// <summary>Consistency A [Pa·s^B].</summary>
    public double A { get; }

    /// <summary>Exponent B [-].</summary>
    public double B { get; }

    /// <summary>Shear-rate correction C [1/s].</summary>
    public double C { get; }

    /// <inheritdoc/>
    public override double YieldStress { get; }

    /// <inheritdoc/>
    protected override double ShearStressOfNonNegativeRate(double shearRate)
    {
        return A * Math.Pow(shearRate + C, B);
    }

    /// <inheritdoc/>
    protected override double DerivativeOfNonNegativeRate(double shearRate)
    {
        double u = shearRate + C;
        if (u == 0.0)
        {
            if (B == 1.0)
            {
                return A;
            }
            return B < 1.0 ? double.PositiveInfinity : 0.0;
        }
        return A * B * Math.Pow(u, B - 1.0);
    }

    /// <inheritdoc/>
    protected override double ShearRateAboveYield(double shearStress)
    {
        return Math.Max(0.0, Math.Pow(shearStress / A, 1.0 / B) - C);
    }

    /// <summary>
    /// Exact moments: with U = C + γ̇w and β = B(k + 1),
    /// I_k = A^(k+1)·B·((U^(β+1) − C^(β+1))/(β+1) − C·(U^β − C^β)/β).
    /// Close to the plug limit (γ̇w &lt; C/100) the two terms nearly cancel, so the numerical moment is used there.
    /// </summary>
    public override double ShearStressMoment(int order, double wallShearStress)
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
        double wallRate = ShearRateAboveYield(wallShearStress);
        if (wallRate < 0.01 * C)
        {
            return base.ShearStressMoment(order, wallShearStress);
        }
        double beta = B * (order + 1);
        double u = C + wallRate;
        double first = (Math.Pow(u, beta + 1.0) - Math.Pow(C, beta + 1.0)) / (beta + 1.0);
        double second = C * (Math.Pow(u, beta) - Math.Pow(C, beta)) / beta;
        return Math.Pow(A, order + 1) * B * (first - second);
    }

    /// <summary>
    /// Closed-form nominal wall shear rate, the moment formula divided by τw^(k+1): with U = C + γ̇w = (τw/A)^(1/B),
    /// r = τy/τw and β = B(k + 1), γ̇N = (k + 2)·B·((U − C·r^(k+1))/(β + 1) − C·(1 − r^(k+1))/β).
    /// It uses r^(1/B) = C/U, so one power function replaces the seven of the moment route; the flow-curve solve calls it in
    /// every iteration. Close to the plug limit (γ̇w &lt; C/100) the terms nearly cancel and the numerical moment is used, as in
    /// <see cref="ShearStressMoment"/>.
    /// </summary>
    public override double NominalShearRate(int order, double wallShearStress)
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
        return NominalShearRateAboveYield(order, wallShearStress, Math.Pow(wallShearStress / A, 1.0 / B));
    }

    /// <summary>One power function gives U, hence both γ̇w = U − C and the closed-form γ̇N.</summary>
    internal override double NominalAndWallShearRate(int order, double wallShearStress, out double wallShearRate)
    {
        double u = Math.Pow(wallShearStress / A, 1.0 / B);
        wallShearRate = Math.Max(0.0, u - C);
        return NominalShearRateAboveYield(order, wallShearStress, u);
    }

    /// <summary>
    /// Power-law Rabinowitsch–Mooney estimate with a yield correction: γ̇w ≈ ((k + 1) + 1/B)/(k + 2)·γ̇N + C/((k + 1)·B),
    /// then τw = A·(γ̇w + C)^B. It is exact for the Newtonian and power-law cases (C = 0).
    /// </summary>
    internal override double WallShearStressEstimate(int order, double nominalShearRate)
    {
        double wallRate = (order + 1.0 + 1.0 / B) / (order + 2.0) * nominalShearRate + C / ((order + 1.0) * B);
        return A * Math.Pow(wallRate + C, B);
    }

    // γ̇N at τw > τy from U = (τw/A)^(1/B)
    private double NominalShearRateAboveYield(int order, double wallShearStress, double u)
    {
        if (u - C < 0.01 * C)
        {
            return base.NominalShearRate(order, wallShearStress);
        }
        double r = YieldStress / wallShearStress;
        double rPower = order == 2 ? r * r * r : r * r;
        double beta = B * (order + 1);
        return (order + 2) * B * ((u - C * rPower) / (beta + 1.0) - C * (1.0 - rPower) / beta);
    }

    /// <inheritdoc/>
    public override string ToString()
    {
        return $"Robertson–Stiff(A = {A} Pa·s^B, B = {B}, C = {C} 1/s, τy = {YieldStress} Pa)";
    }
}

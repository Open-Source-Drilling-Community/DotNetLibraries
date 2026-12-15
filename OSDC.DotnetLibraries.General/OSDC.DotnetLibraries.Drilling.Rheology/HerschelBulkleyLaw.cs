using OSDC.DotnetLibraries.General.Common;

namespace OSDC.DotnetLibraries.Drilling.Rheology;

/// <summary>
/// Herschel–Bulkley law τ = τy + K·γ̇ⁿ, with yield stress τy ≥ 0 [Pa], consistency K &gt; 0 [Pa·sⁿ] and flow-behaviour index
/// n &gt; 0. Bingham (n = 1), power law (τy = 0) and Newtonian (τy = 0, n = 1) are special cases with their own classes.
/// The inverse and the Rabinowitsch–Mooney moments are exact.
/// </summary>
public class HerschelBulkleyLaw : RheologicalLaw
{
    /// <summary>Creates the law after validating τy ≥ 0, K &gt; 0 and n &gt; 0, all finite.</summary>
    public HerschelBulkleyLaw(double yieldStress, double consistency, double flowBehaviourIndex)
    {
        YieldStress = RequireNonNegativeYieldStress(yieldStress, nameof(yieldStress));
        RequireFinite(consistency, nameof(consistency));
        RequireFinite(flowBehaviourIndex, nameof(flowBehaviourIndex));
        if (!(consistency > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(consistency), consistency, "The consistency K must be positive.");
        }
        if (!(flowBehaviourIndex > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(flowBehaviourIndex), flowBehaviourIndex, "The flow-behaviour index n must be positive.");
        }
        Consistency = consistency;
        FlowBehaviourIndex = flowBehaviourIndex;
    }

    /// <inheritdoc/>
    public override double YieldStress { get; }

    /// <summary>Consistency K [Pa·sⁿ].</summary>
    public double Consistency { get; }

    /// <summary>Flow-behaviour index n [-].</summary>
    public double FlowBehaviourIndex { get; }

    /// <inheritdoc/>
    protected override double ShearStressOfNonNegativeRate(double shearRate)
    {
        return YieldStress + Consistency * Math.Pow(shearRate, FlowBehaviourIndex);
    }

    /// <inheritdoc/>
    protected override double DerivativeOfNonNegativeRate(double shearRate)
    {
        if (shearRate == 0.0)
        {
            if (FlowBehaviourIndex == 1.0)
            {
                return Consistency;
            }
            return FlowBehaviourIndex < 1.0 ? double.PositiveInfinity : 0.0;
        }
        return FlowBehaviourIndex * Consistency * Math.Pow(shearRate, FlowBehaviourIndex - 1.0);
    }

    /// <inheritdoc/>
    protected override double ShearRateAboveYield(double shearStress)
    {
        return Math.Pow((shearStress - YieldStress) / Consistency, 1.0 / FlowBehaviourIndex);
    }

    /// <summary>
    /// Exact moments. With s = τ − τy and m = 1/n, γ̇ = (s/K)^m and
    /// I_1 = K^(−m)·(s^(m+2)/(m+2) + τy·s^(m+1)/(m+1)),
    /// I_2 = K^(−m)·(s^(m+3)/(m+3) + 2τy·s^(m+2)/(m+2) + τy²·s^(m+1)/(m+1)).
    /// The excess s is formed once, so the plug limit τw → τy has no cancellation.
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
        double m = 1.0 / FlowBehaviourIndex;
        double s = wallShearStress - YieldStress;
        double ty = YieldStress;
        // s^(m+1)/K^m, the common factor, written as s·(s/K)^m to stay finite for large m.
        double baseTerm = s * Math.Pow(s / Consistency, m);
        if (order == 1)
        {
            return baseTerm * (s / (m + 2.0) + ty / (m + 1.0));
        }
        return baseTerm * (s * s / (m + 3.0) + 2.0 * ty * s / (m + 2.0) + ty * ty / (m + 1.0));
    }

    /// <inheritdoc/>
    /// <remarks>The closed-form moment divided by τw^(k+1), with the power of τw written as a product.</remarks>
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
        return NominalAndWallShearRate(order, wallShearStress, out _);
    }

    /// <summary>The wall shear rate (s/K)^(1/n), s = τw − τy, is the power function the moment needs, so one gives both.</summary>
    internal override double NominalAndWallShearRate(int order, double wallShearStress, out double wallShearRate)
    {
        double m = 1.0 / FlowBehaviourIndex;
        double s = wallShearStress - YieldStress;
        double ty = YieldStress;
        wallShearRate = Math.Pow(s / Consistency, m);
        double ratio = s / wallShearStress;
        double yieldRatio = ty / wallShearStress;
        // (k + 2)·I_k / τw^(k+1) with I_k = s·γ̇w·(...), as in ShearStressMoment
        if (order == 1)
        {
            return 3.0 * wallShearRate * ratio * (ratio / (m + 2.0) + yieldRatio / (m + 1.0));
        }
        return 4.0 * wallShearRate * ratio * (ratio * ratio / (m + 3.0) + 2.0 * yieldRatio * ratio / (m + 2.0) + yieldRatio * yieldRatio / (m + 1.0));
    }

    /// <summary>
    /// τw ≈ (k + 2)/(k + 1)·τy + K·(((k + 1) + 1/n)/(k + 2)·γ̇N)^n: exact for the power law and the Buckingham asymptote of a
    /// Bingham plastic at high rates.
    /// </summary>
    internal override double WallShearStressEstimate(int order, double nominalShearRate)
    {
        double wallRate = (order + 1.0 + 1.0 / FlowBehaviourIndex) / (order + 2.0) * nominalShearRate;
        return (order + 2.0) / (order + 1.0) * YieldStress + Consistency * Math.Pow(wallRate, FlowBehaviourIndex);
    }

    /// <inheritdoc/>
    public override string ToString()
    {
        return $"Herschel–Bulkley(τy = {YieldStress} Pa, K = {Consistency} Pa·s^n, n = {FlowBehaviourIndex})";
    }
}

/// <summary>Bingham plastic law τ = τy + μp·γ̇ [Pa], with τy ≥ 0 and plastic viscosity μp &gt; 0 [Pa·s].</summary>
public sealed class BinghamPlasticLaw : HerschelBulkleyLaw
{
    /// <summary>Creates the law after validating τy ≥ 0 and μp &gt; 0.</summary>
    public BinghamPlasticLaw(double yieldStress, double plasticViscosity)
        : base(yieldStress, plasticViscosity, 1.0)
    {
    }

    /// <summary>Plastic viscosity μp [Pa·s].</summary>
    public double PlasticViscosity => Consistency;

    /// <inheritdoc/>
    public override string ToString()
    {
        return $"Bingham(τy = {YieldStress} Pa, μp = {PlasticViscosity} Pa·s)";
    }
}

/// <summary>Ostwald–de Waele power law τ = K·γ̇ⁿ, with K &gt; 0 [Pa·sⁿ] and n &gt; 0.</summary>
public sealed class PowerLaw : HerschelBulkleyLaw
{
    /// <summary>Creates the law after validating K &gt; 0 and n &gt; 0.</summary>
    public PowerLaw(double consistency, double flowBehaviourIndex)
        : base(0.0, consistency, flowBehaviourIndex)
    {
    }

    /// <inheritdoc/>
    public override string ToString()
    {
        return $"Power law(K = {Consistency} Pa·s^n, n = {FlowBehaviourIndex})";
    }
}

/// <summary>Newtonian law τ = μ·γ̇, with dynamic viscosity μ &gt; 0 [Pa·s].</summary>
public sealed class NewtonianLaw : HerschelBulkleyLaw
{
    /// <summary>Creates the law after validating μ &gt; 0.</summary>
    public NewtonianLaw(double viscosity)
        : base(0.0, viscosity, 1.0)
    {
    }

    /// <summary>Dynamic viscosity μ [Pa·s].</summary>
    public double Viscosity => Consistency;

    /// <inheritdoc/>
    public override string ToString()
    {
        return $"Newtonian(μ = {Viscosity} Pa·s)";
    }
}

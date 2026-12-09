using OSDC.DotnetLibraries.General.Common;

namespace OSDC.DotnetLibraries.Drilling.Rheology;

/// <summary>
/// Quemada law τ = η∞·γ̇·((1 + x)/(χ + x))², with x = (γ̇/γ̇c)^p, in the parametrization of the DrillingFluid microservice:
/// viscosity coefficient η∞ &gt; 0 [Pa·s], characteristic shear rate γ̇c &gt; 0 [1/s], exponent p [-] and χ ≥ 0 [-].
/// <para>
/// For p &gt; 0 and χ &gt; 0 the viscosity falls from η∞/χ² at rest to η∞ at high shear rates (commonlib's χ = √(η∞/η0)).
/// With χ = 0 and p = ½ the law is Casson's, τ = η∞·(√γ̇ + √γ̇c)², with yield stress η∞·γ̇c; otherwise there is no yield stress.
/// </para>
/// <para>
/// τ is non-decreasing in γ̇ only if 1 + 2p·(√χ − 1)/(√χ + 1) ≥ 0, that is p ≤ (1 + √χ)/(2(1 − √χ)) for χ &lt; 1 and
/// p ≥ −(√χ + 1)/(2(√χ − 1)) for χ &gt; 1. The constructor rejects parameters that violate it.
/// The inverse and the Rabinowitsch–Mooney moments are numerical.
/// </para>
/// <para>
/// Note that the DrillingFluid microservice's own Quemada fit and display evaluate η∞·((1 + x)/(χ + x))², without the factor γ̇.
/// Parameters fitted with that expression do not describe this law.
/// </para>
/// </summary>
public sealed class QuemadaLaw : RheologicalLaw
{
    /// <summary>Creates the law after validating η∞ &gt; 0, γ̇c &gt; 0, χ ≥ 0 and monotonicity.</summary>
    public QuemadaLaw(double infiniteShearViscosity, double characteristicShearRate, double exponent, double chi)
    {
        RequireFinite(infiniteShearViscosity, nameof(infiniteShearViscosity));
        RequireFinite(characteristicShearRate, nameof(characteristicShearRate));
        RequireFinite(exponent, nameof(exponent));
        RequireFinite(chi, nameof(chi));
        if (!(infiniteShearViscosity > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(infiniteShearViscosity), infiniteShearViscosity, "The Quemada viscosity η∞ must be positive.");
        }
        if (!(characteristicShearRate > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(characteristicShearRate), characteristicShearRate, "The Quemada characteristic shear rate must be positive.");
        }
        if (Numeric.LT(chi, 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(chi), chi, "The Quemada parameter χ must not be negative.");
        }
        chi = Math.Max(0.0, chi);
        double rootChi = Math.Sqrt(chi);
        double minimumLogSlope = 1.0 + 2.0 * exponent * (rootChi - 1.0) / (rootChi + 1.0);
        if (Numeric.LT(minimumLogSlope, 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(exponent), exponent,
                $"The Quemada shear stress decreases with the shear rate for p = {exponent} and χ = {chi}: 1 + 2p(√χ − 1)/(√χ + 1) must not be negative.");
        }
        InfiniteShearViscosity = infiniteShearViscosity;
        CharacteristicShearRate = characteristicShearRate;
        Exponent = exponent;
        Chi = chi;
        YieldStress = chi == 0.0 && Numeric.EQ(exponent, 0.5) ? infiniteShearViscosity * characteristicShearRate : 0.0;
    }

    /// <summary>Viscosity coefficient η∞ [Pa·s].</summary>
    public double InfiniteShearViscosity { get; }

    /// <summary>Characteristic shear rate γ̇c [1/s].</summary>
    public double CharacteristicShearRate { get; }

    /// <summary>Exponent p [-].</summary>
    public double Exponent { get; }

    /// <summary>χ [-].</summary>
    public double Chi { get; }

    /// <inheritdoc/>
    public override double YieldStress { get; }

    /// <inheritdoc/>
    protected override double ShearStressOfNonNegativeRate(double shearRate)
    {
        if (shearRate == 0.0)
        {
            return YieldStress;
        }
        return InfiniteShearViscosity * shearRate * SquaredRatio(shearRate);
    }

    /// <summary>
    /// dτ/dγ̇ = η∞·R²·(1 + 2p·x·(χ − 1)/((1 + x)(χ + x))), R = (1 + x)/(χ + x).
    /// </summary>
    protected override double DerivativeOfNonNegativeRate(double shearRate)
    {
        if (shearRate == 0.0)
        {
            // limits for γ̇ → 0⁺
            if (Exponent == 0.0)
            {
                double r0 = 2.0 / (Chi + 1.0);
                return InfiniteShearViscosity * r0 * r0;
            }
            if (Exponent < 0.0)
            {
                return InfiniteShearViscosity;
            }
            return Chi > 0.0 ? InfiniteShearViscosity / (Chi * Chi) : double.PositiveInfinity;
        }
        double x = Math.Pow(shearRate / CharacteristicShearRate, Exponent);
        double logSlope;
        if (double.IsInfinity(x))
        {
            logSlope = 1.0;
        }
        else
        {
            // x/((1 + x)(χ + x)); its limit for x → 0 is 0 when χ > 0 and 1 when χ = 0
            double t = x == 0.0 ? (Chi > 0.0 ? 0.0 : 1.0) : x / ((1.0 + x) * (Chi + x));
            logSlope = 1.0 + 2.0 * Exponent * (Chi - 1.0) * t;
        }
        return InfiniteShearViscosity * SquaredRatio(shearRate) * logSlope;
    }

    private double SquaredRatio(double shearRate)
    {
        double x = Math.Pow(shearRate / CharacteristicShearRate, Exponent);
        double ratio;
        if (x > 1.0)
        {
            double inverse = 1.0 / x;
            ratio = (inverse + 1.0) / (Chi * inverse + 1.0);
        }
        else
        {
            ratio = (1.0 + x) / (Chi + x);
        }
        return ratio * ratio;
    }

    /// <inheritdoc/>
    public override string ToString()
    {
        return $"Quemada(η∞ = {InfiniteShearViscosity} Pa·s, γ̇c = {CharacteristicShearRate} 1/s, p = {Exponent}, χ = {Chi})";
    }
}

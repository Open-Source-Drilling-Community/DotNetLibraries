namespace OSDC.DotnetLibraries.Drilling.Rheology;

/// <summary>
/// A generalized Newtonian constitutive law τ(γ̇) in SI units: shear rate in 1/s, shear stress in Pa, viscosity in Pa·s.
/// <para>
/// τ is an odd, continuous, non-decreasing function of γ̇. For γ̇ &gt; 0 it is at least <see cref="YieldStress"/>,
/// and τ(0⁺) equals the yield stress. Implementations are immutable and thread-safe.
/// </para>
/// </summary>
public interface IRheologicalLaw
{
    /// <summary>Yield stress τy [Pa], the limit of τ(γ̇) as γ̇ → 0⁺. Zero for a fluid without yield stress.</summary>
    double YieldStress { get; }

    /// <summary>Shear stress τ [Pa] at the shear rate γ̇ [1/s]. Odd in γ̇; ShearStress(0) is 0.</summary>
    double ShearStress(double shearRate);

    /// <summary>
    /// Derivative dτ/dγ̇ [Pa·s] at the shear rate γ̇ [1/s]. Even in γ̇. May be +∞ at γ̇ = 0 (for example a power law with n &lt; 1).
    /// </summary>
    double ShearStressDerivative(double shearRate);

    /// <summary>
    /// Apparent viscosity η = τ/γ̇ [Pa·s]. Even in γ̇. At γ̇ = 0 it is the limit for γ̇ → 0⁺, which is +∞ with a yield stress.
    /// </summary>
    double ApparentViscosity(double shearRate);

    /// <summary>
    /// Inverse of <see cref="ShearStress"/>: the shear rate γ̇ [1/s] at the shear stress τ [Pa].
    /// Zero for |τ| ≤ τy, odd in τ.
    /// </summary>
    double ShearRate(double shearStress);

    /// <summary>
    /// Rabinowitsch–Mooney moment I_k(τw) = ∫ from τy to τw of τ^k·γ̇(τ) dτ [Pa^(k+1)/s], for k = 1 (narrow slot) or k = 2 (pipe).
    /// Zero for τw ≤ τy. Defined for τw ≥ 0.
    /// </summary>
    double ShearStressMoment(int order, double wallShearStress);
}

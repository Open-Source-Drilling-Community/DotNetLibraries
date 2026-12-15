using OSDC.DotnetLibraries.General.Common;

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

    /// <summary>
    /// Nominal wall shear rate γ̇N = (k + 2)·I_k(τw)/τw^(k+1) [1/s] at the wall shear stress τw [Pa], by the Rabinowitsch–Mooney
    /// relation for k = 1 (narrow slot, 12v/Dh) or k = 2 (pipe, 8v/D). Zero for τw ≤ τy. Defined for τw ≥ 0.
    /// Laws with a cheaper closed form than the moment override it; <see cref="ExactLaminarFlowCurve"/> evaluates it in every iteration.
    /// </summary>
    double NominalShearRate(int order, double wallShearStress)
    {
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
}

using OSDC.DotnetLibraries.General.Common;

namespace OSDC.DotnetLibraries.Drilling.Rheology;

/// <summary>Flow regime of a conduit flow. The limits depend on the <see cref="ConduitFrictionMethod"/>.</summary>
public enum FlowRegime
{
    /// <summary>
    /// <see cref="ConduitFrictionMethod.ReedPilehvari"/>: f·Re ≤ 16.1. <see cref="ConduitFrictionMethod.HydraulicDiameter"/> and
    /// <see cref="ConduitFrictionMethod.ApparentPowerLaw"/>: Re ≤ ReL.
    /// </summary>
    Laminar,

    /// <summary>Between the two other regimes.</summary>
    Transitional,

    /// <summary>
    /// <see cref="ConduitFrictionMethod.ReedPilehvari"/>: the friction factor is within 1 % of the turbulent one.
    /// <see cref="ConduitFrictionMethod.HydraulicDiameter"/> and <see cref="ConduitFrictionMethod.ApparentPowerLaw"/>: Re ≥ ReT.
    /// </summary>
    Turbulent,
}

/// <summary>
/// Frictional flow of a fluid in a conduit at one mean velocity. All values have the sign of the velocity except the
/// Reynolds number, n′ and the turbulence weight.
/// </summary>
/// <param name="PressureGradient">Frictional pressure gradient dp/ds [Pa/m], positive in the flow direction's loss sense.</param>
/// <param name="WallShearStress">Mean wall shear stress τw = (Dh/4)·dp/ds [Pa].</param>
/// <param name="Regime">Flow regime by the limits of the method.</param>
/// <param name="ReynoldsNumber">
/// Generalized Reynolds number [-] of the method from the laminar wall shear stress, 0 at rest: 8ρv²/τw in pipes and annuli with
/// <see cref="ConduitFrictionMethod.ReedPilehvari"/>; 8ρv²/τw in a pipe and 12ρv²/τw in an annulus with
/// <see cref="ConduitFrictionMethod.HydraulicDiameter"/>, and with <see cref="ConduitFrictionMethod.ApparentPowerLaw"/> from the stress of
/// its apparent power law.
/// </param>
/// <param name="FlowBehaviourIndex">
/// Local flow-behaviour index n′ [-] of the laminar flow curve; the exponent n of the apparent power law with
/// <see cref="ConduitFrictionMethod.ApparentPowerLaw"/>.
/// </param>
/// <param name="LaminarPressureGradient">
/// Laminar pressure gradient at the same velocity [Pa/m]; that of the apparent power law with
/// <see cref="ConduitFrictionMethod.ApparentPowerLaw"/>.
/// </param>
public readonly record struct ConduitFlow(
    double PressureGradient,
    double WallShearStress,
    FlowRegime Regime,
    double ReynoldsNumber,
    double FlowBehaviourIndex,
    double LaminarPressureGradient)
{
    /// <summary>
    /// Share of turbulent friction [-], from 0 in laminar flow to 1 in turbulent flow, for blending other correlations (such as
    /// eccentricity factors) between their laminar and turbulent forms. <see cref="ConduitFrictionMethod.ReedPilehvari"/>: the
    /// share f1¹²/f¹² = 1 − (fL/f)¹² of the non-laminar factor f1 in the Churchill blend f¹² = fL¹² + f1¹², which rises continuously
    /// with the flow rate, is at most 1 − (16/16.1)¹² ≈ 0.072 in laminar flow and close to 1 in turbulent flow. (The ratio
    /// (f − fL)/(fT − fL) is not used: it is ill-conditioned where fT is close to fL, as for plug-like flow with a small n′.)
    /// <see cref="ConduitFrictionMethod.HydraulicDiameter"/> and <see cref="ConduitFrictionMethod.ApparentPowerLaw"/>: (Re − ReL)/(ReT − ReL),
    /// limited to [0, 1].
    /// </summary>
    public double TurbulenceWeight { get; init; }
}

/// <summary>
/// How the friction of a conduit relates the annulus to a pipe, and how the laminar and turbulent friction are joined. Laminar
/// flow is the same with <see cref="ReedPilehvari"/> and <see cref="HydraulicDiameter"/>: the exact or tabulated flow curve of the
/// law. <see cref="ApparentPowerLaw"/> is a faster, reduced method that uses the law without its flow curve.
/// </summary>
public enum ConduitFrictionMethod
{
    /// <summary>
    /// Reed and Pilehvari (1993), "A new model for laminar, transitional, and turbulent flow of drilling muds", SPE 25456, with
    /// the narrow-slot form of the annulus. The default.
    /// <list type="bullet">
    /// <item>The annulus is treated as a pipe of the effective diameter Deff = Dh·2n′/(2n′ + 1); a pipe of diameter D has
    /// Deff = D·4n′/(3n′ + 1). The generalized Reynolds number ρ·v·Deff/μw, with μw the apparent viscosity τw/(8v/Deff) at the
    /// wall, is Re = 8ρv²/τw in both, and laminar flow gives the Fanning factor f = 16/Re in both. In an annulus this Reynolds
    /// number is 2/3 of the one on the hydraulic diameter, as with the "equivalent diameter" of Jones and Leung (1981) for
    /// Newtonian flow.</item>
    /// <item>Turbulent: the Reed–Pilehvari form of the Dodge–Metzner equation, with the relative roughness ε/Deff.</item>
    /// <item>Transition: the blend of Churchill (1977) as extended by Reed and Pilehvari, of fL = 16/Re, the transitional
    /// fTr = C(n′)·Re² with C(n′) = 9.4·10⁻⁹/(4.767 − 2.167n′)², and the turbulent fT:
    /// f1 = (fTr⁻⁸ + fT⁻⁸)^(−1/8), f = (fL¹² + f1¹²)^(1/12). Transition starts at f·Re = 16.1, which is Re = 2100 for a
    /// Newtonian fluid in a pipe, and ends when f is within 1 % of fT.</item>
    /// <item>The friction factor is based on the hydraulic diameter: dp/ds = 2f·ρv²/Dh, so f = 16/Re gives the exact laminar
    /// gradient.</item>
    /// </list>
    /// </summary>
    ReedPilehvari,

    /// <summary>
    /// The method of this package up to version 1.3.0, on the hydraulic diameter: Re = 8ρv²/τw in a pipe and 12ρv²/τw in an
    /// annulus (Darcy factor 64/Re and 96/Re in laminar flow), the Reed–Pilehvari form of the Dodge–Metzner equation with the
    /// relative roughness ε/Dh, the regime limits of Guillot (1990), ReL = 3250 − 1150n′ and ReT = 4150 − 1150n′, and a linear
    /// blend of the gradients in between. In an annulus the turbulent friction is typically about 10 % lower than with
    /// <see cref="ReedPilehvari"/>, and the effect of roughness smaller.
    /// </summary>
    HydraulicDiameter,

    /// <summary>
    /// The reduced method of <c>HerschelBulkleyWallLoss</c> in the package OSDC.DotNetLibraries.Drilling.SimplifiedTransientModel,
    /// written for speed. It uses the law, not its flow curve, and needs no iteration:
    /// <list type="bullet">
    /// <item>The law is replaced by a power law Ka·γ̇ⁿ through its stress at the wall shear rate of that power law,
    /// γ̇w = γ̇N·(3n + 1)/(4n) in a pipe and γ̇N·(2n + 1)/(3n) in a slot, with γ̇N the nominal wall shear rate. n is the
    /// flow-behaviour index of a Herschel–Bulkley law (1 for the Bingham and Newtonian laws), so that Ka = K + τy/γ̇wⁿ. For other
    /// laws, which the reduced method does not cover, n is the local slope d ln τ/d ln γ̇ of the law at γ̇N, at least
    /// <see cref="ConduitFriction.MinimumDodgeMetznerFlowBehaviourIndex"/>. The laminar wall shear stress is τ(γ̇w), which for a
    /// fluid with a yield stress is lower than that of the flow curve.</item>
    /// <item>The Metzner–Reed Reynolds number on the hydraulic diameter, Re = 8ρv²/τw in a pipe and 12ρv²/τw in an annulus, with
    /// the laminar Darcy factors 64/Re and 96/Re.</item>
    /// <item>Turbulent: the Dodge–Metzner equation for smooth walls with the constant 0.395 instead of 0.40,
    /// 1/√f = (4/n^0.75)·log10(Re·f^(1 − n/2)) − 0.395/n^1.2 for the Fanning factor f, with n at least
    /// <see cref="ConduitFriction.MinimumDodgeMetznerFlowBehaviourIndex"/>, from 1/√f = 10 with three Newton steps. The wall
    /// roughness is not used.</item>
    /// <item>The regime limits of Guillot (1990) with n; between them the Darcy factor is linear in Re, from the laminar factor at
    /// ReL to the turbulent one at ReT.</item>
    /// </list>
    /// It costs about a third of <see cref="ReedPilehvari"/> in turbulent flow. Unlike the other methods it does not keep the
    /// friction at or above the laminar friction at the same velocity: in an annulus the turbulent factor of a pipe is joined to
    /// 96/Re, so with n ≤ 0.5 the friction can fall as the flow rate rises between the regime limits, and with n = 0.3 be up to
    /// about 20 % below the laminar friction.
    /// </summary>
    ApparentPowerLaw,
}

/// <summary>
/// Where on the laminar flow curve the Dodge–Metzner equation takes the flow-behaviour index n′ and the matching consistency K′.
/// The choice only matters in transitional and turbulent flow, and only when n′ varies along the flow curve, as with a yield
/// stress. A Newtonian fluid, or a power law with n ≥ 0.36, gives the same friction with both.
/// </summary>
public enum TurbulentFlowIndexRule
{
    /// <summary>
    /// At the wall shear stress the flow would have if it were laminar at the same mean velocity. It needs no iteration on n′.
    /// Pilehvari, Serth and Lagad (2001), SPE 71403, recommend it because it matched most of their flow-loop data better; it is
    /// also used by Karimi Vajargah et al. (2017), AADE-17-NTCE-042, and by this package up to version 1.3.0. The default.
    /// </summary>
    LaminarWallStress,

    /// <summary>
    /// At the actual wall shear stress of the turbulent flow, found together with the friction factor. This is how the method of
    /// Dodge and Metzner (1959) is described by Reed and Pilehvari (1993), and by Guillot in Nelson and Guillot, Well Cementing
    /// (2nd ed., 2006), eq. 4-140 to 4-143: the shear close to the wall determines the friction. Kelessidis et al. (2011),
    /// J. Petroleum Science and Engineering 77, 305–312, use it for Herschel–Bulkley fluids in annuli. The turbulent wall stress is
    /// higher than the laminar one, so with a yield stress n′ is higher and the turbulent friction normally higher than with
    /// <see cref="LaminarWallStress"/>, typically by 10 to 20 %, and more just above the transition. n′ is at least
    /// <see cref="ConduitFriction.MinimumWallStressFlowBehaviourIndex"/>.
    /// </summary>
    WallStress,
}

/// <summary>
/// Laminar, transitional and turbulent friction of generalized Newtonian fluids in pipes and narrow slots.
/// <list type="bullet">
/// <item>Laminar: the exact or tabulated flow curve of the law (Rabinowitsch–Mooney), except with the reduced
/// <see cref="ConduitFrictionMethod.ApparentPowerLaw"/>.</item>
/// <item>Transitional and turbulent: Dodge–Metzner (1959) in the form of Reed and Pilehvari (1993), which includes the wall
/// roughness. <see cref="ConduitFrictionMethod"/> selects the Reynolds number of the annulus, the diameter of the relative
/// roughness and the transition; <see cref="TurbulentFlowIndexRule"/> selects where n′ is taken, and with it the smallest n′
/// used. The defaults are <see cref="ConduitFrictionMethod.ReedPilehvari"/> and
/// <see cref="TurbulentFlowIndexRule.LaminarWallStress"/>.</item>
/// <item>The result is never below the laminar gradient at the same velocity, except with
/// <see cref="ConduitFrictionMethod.ApparentPowerLaw"/>.</item>
/// </list>
/// Gradients are converted to wall stress by τw = (Dh/4)·dp/ds.
/// </summary>
public static class ConduitFriction
{
    /// <summary>
    /// Smallest n′ in the transitional and turbulent friction factors, the floor used with the Reed–Pilehvari method. Smaller n′
    /// (plug-dominated flow) is raised to it, also in the effective diameter of the relative roughness, which keeps ε/Deff bounded.
    /// Dodge and Metzner measured n′ from 0.36 to 1 and extrapolated their chart to 0.2. Below n′ ≈ 0.02 their equation gives a
    /// friction factor that decreases with increasing n′, so the turbulent gradient would fall with increasing flow rate.
    /// Up to 1.4.0 the floor was 0.2.
    /// </summary>
    public const double MinimumDodgeMetznerFlowBehaviourIndex = 0.1;

    /// <summary>
    /// Smallest n′ used with <see cref="TurbulentFlowIndexRule.WallStress"/>: the lowest of the fluids Dodge and Metzner tested
    /// (0.36 to 1.0, according to Nelson and Guillot, Well Cementing, 2nd ed., 2006). With a lower limit the equation has two
    /// solutions for some muds with a high yield stress, since n′ grows along their flow curve, and the friction would jump by up
    /// to about 50 % at one velocity.
    /// </summary>
    public const double MinimumWallStressFlowBehaviourIndex = 0.36;

    /// <summary>Coefficient of the relative roughness in the Reed–Pilehvari (1993) equation.</summary>
    public const double ReedPilehvariRoughnessFactor = 0.27;

    /// <summary>
    /// f·Re at which the transition starts with <see cref="ConduitFrictionMethod.ReedPilehvari"/>, Reed and Pilehvari (1993); laminar
    /// flow has 16.
    /// </summary>
    public const double ReedPilehvariTransitionStart = 16.1;

    /// <summary>
    /// Effective diameter [m] of Reed and Pilehvari (1993) for the flow-behaviour index n′: D·4n′/(3n′ + 1) in a pipe of diameter D,
    /// and Dh·2n′/(2n′ + 1) in an annulus (narrow slot) of hydraulic diameter Dh. A Newtonian fluid in a pipe has Deff = D, and in a
    /// slot Deff = 2/3·Dh. The wall shear rate of laminar flow is 8v/Deff in both.
    /// </summary>
    public static double EffectiveDiameter(ConduitShape shape, double hydraulicDiameter, double flowBehaviourIndex)
    {
        double n = flowBehaviourIndex;
        return hydraulicDiameter * (shape == ConduitShape.Pipe ? 4.0 * n / (3.0 * n + 1.0) : 2.0 * n / (2.0 * n + 1.0));
    }

    /// <summary>
    /// Generalized Reynolds number of Reed and Pilehvari (1993), ρ·v·Deff/μw with μw = τw/(8v/Deff), from the laminar wall shear
    /// stress τw: 8ρv²/τw in pipes and annuli. Zero when v = 0; undefined when τw is not positive at a non-zero velocity.
    /// </summary>
    public static double ReedPilehvariReynoldsNumber(double density, double meanVelocity, double laminarWallShearStress) =>
        MetznerReedReynoldsNumber(ConduitShape.Pipe, density, meanVelocity, laminarWallShearStress);

    /// <summary>
    /// Coefficient C(n′) = 9.4·10⁻⁹/(4.767 − 2.167n′)² of the transitional Fanning friction factor C(n′)·Re² of Reed and Pilehvari
    /// (1993), eq. A-58, fitted to the friction factors of Dodge and Metzner for n′ from 0.4 to 1.
    /// </summary>
    public static double ReedPilehvariTransitionCoefficient(double flowBehaviourIndex)
    {
        double denominator = 4.767 - 2.167 * flowBehaviourIndex;
        return 9.4e-9 / (denominator * denominator);
    }

    /// <summary>
    /// Darcy–Weisbach friction factor λ = 4f in all regimes with <see cref="ConduitFrictionMethod.ReedPilehvari"/>, from the
    /// generalized Reynolds number Re = 8ρv²/τw (<see cref="ReedPilehvariReynoldsNumber"/>), n′, and the relative roughness ε/Deff
    /// (<see cref="EffectiveDiameter"/>). The Fanning factors are fL = 16/Re, fTr = C(n′)·Re² and fT from
    /// <see cref="DarcyFrictionFactor"/>, joined by f1 = (fTr⁻⁸ + fT⁻⁸)^(−1/8) and f = (fL¹² + f1¹²)^(1/12). n′ is raised to
    /// <see cref="MinimumDodgeMetznerFlowBehaviourIndex"/>; for n′ ≥ 2 the result is the laminar 64/Re. Returns
    /// <see cref="Numeric.UNDEF_DOUBLE"/> where <see cref="DarcyFrictionFactor"/> does.
    /// </summary>
    public static double ReedPilehvariDarcyFrictionFactor(double reynoldsNumber, double flowBehaviourIndex, double relativeRoughness = 0.0)
    {
        if (!(reynoldsNumber > 0.0) || double.IsInfinity(reynoldsNumber) || !(flowBehaviourIndex > 0.0))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        double laminar = 16.0 / reynoldsNumber;
        if (!(flowBehaviourIndex < 2.0))
        {
            return 4.0 * laminar;
        }
        double m = Math.Max(flowBehaviourIndex, MinimumDodgeMetznerFlowBehaviourIndex);
        double transitional = ReedPilehvariTransitionCoefficient(m) * reynoldsNumber * reynoldsNumber;
        if (transitional <= LaminarShortcut * laminar)
        {
            return 4.0 * laminar;
        }
        double turbulent = 0.25 * DarcyFrictionFactor(reynoldsNumber, m, relativeRoughness);
        return 4.0 * ChurchillBlend(laminar, transitional, turbulent);
    }

    /// <summary>
    /// fTr/fL up to which the friction factor is the laminar fL, so the turbulent factor fT is not needed. Below it the result of
    /// the Churchill blend is exactly fL, so the shortcut only saves time and changes no result:
    /// <list type="bullet">
    /// <item>f1 = (fTr⁻⁸ + fT⁻⁸)^(−1/8) ≤ fTr, whatever fT is.</item>
    /// <item>f = fL·(1 + (f1/fL)¹²)^(1/12), and with f1/fL ≤ 0.046 the term (f1/fL)¹² ≤ 9·10⁻¹⁷ is below half the spacing of doubles
    /// at 1 (2⁻⁵³ ≈ 1.1·10⁻¹⁶). 1 + (f1/fL)¹² therefore rounds to exactly 1, and f to exactly fL. The bound would be 2^(−53/12) ≈ 0.0468;
    /// 0.046 leaves room for the rounding of the powers.</item>
    /// </list>
    /// fT needs an iterative Dodge–Metzner solve, about ten times the cost of the rest of a call with a tabulated flow curve.
    /// Since fTr/fL = C(n′)·Re³/16, this limit moves the first solve from Re ≈ 590 to Re ≈ 980 for n′ = 0.6 (0.01 up to 1.4.0).
    /// Above it fT matters to the result, although only slightly until near the end of laminar flow.
    /// </summary>
    private const double LaminarShortcut = 0.046;

    /// <summary>
    /// The blend of Churchill (1977) as Reed and Pilehvari (1993) use it, eq. A-55 and A-56, of the laminar, transitional and
    /// turbulent Fanning factors: f1 = (fTr⁻⁸ + fT⁻⁸)^(−1/8), f = (fL¹² + f1¹²)^(1/12). Written with ratios not above 1, so no power
    /// overflows.
    /// </summary>
    private static double ChurchillBlend(double laminar, double transitional, double turbulent)
    {
        double low = Math.Min(transitional, turbulent);
        double ratio = low / Math.Max(transitional, turbulent);
        double r2 = ratio * ratio, r4 = r2 * r2;
        double intermediate = low / Math.Pow(1.0 + r4 * r4, 0.125);
        double high = Math.Max(laminar, intermediate);
        ratio = Math.Min(laminar, intermediate) / high;
        r2 = ratio * ratio;
        double r6 = r2 * r2 * r2;
        return high * Math.Pow(1.0 + r6 * r6, 1.0 / 12.0);
    }

    /// <summary>Guillot (1990) upper Reynolds number of laminar flow, 3250 − 1150n′.</summary>
    public static double ReynoldsNumberLimitLaminar(double flowBehaviourIndex) => 3250.0 - 1150.0 * flowBehaviourIndex;

    /// <summary>Guillot (1990) lower Reynolds number of turbulent flow, 4150 − 1150n′.</summary>
    public static double ReynoldsNumberLimitTurbulent(double flowBehaviourIndex) => 4150.0 - 1150.0 * flowBehaviourIndex;

    /// <summary>
    /// Metzner–Reed Reynolds number from the laminar wall shear stress: 8ρv²/τw in a pipe, 12ρv²/τw in a slot.
    /// Zero when v = 0; undefined when τw is not positive at a non-zero velocity.
    /// </summary>
    public static double MetznerReedReynoldsNumber(ConduitShape shape, double density, double meanVelocity, double laminarWallShearStress)
    {
        if (meanVelocity == 0.0)
        {
            return 0.0;
        }
        double stress = Math.Abs(laminarWallShearStress);
        if (!(stress > 0.0))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        return Conduit.NominalShearRateFactorOf(shape) * density * meanVelocity * meanVelocity / stress;
    }

    /// <summary>
    /// Darcy–Weisbach friction factor λ = 4f from the Reed–Pilehvari form of the Dodge–Metzner equation for the Fanning factor f,
    /// 1/√f = −4·log10(0.27·ε/Dh + 10^(0.1/m^1.2)·(Re·f^(1 − m/2))^(−1/m^0.75)), which reduces to Dodge–Metzner,
    /// 1/√f = (4/m^0.75)·log10(Re·f^(1 − m/2)) − 0.4/m^1.2, for ε = 0.
    /// <para>
    /// m is n′ raised to <see cref="MinimumDodgeMetznerFlowBehaviourIndex"/>. Solved in x = 1/√f: G(x) = x + 4·log10(r + E(x)) with
    /// E(x) = 10^(0.1/m^1.2)·Re^(−1/m^0.75)·x^((2 − m)/m^0.75) is strictly increasing for 0 &lt; m &lt; 2 and 0 ≤ r &lt; 1, so the
    /// root is unique. It is found by Newton's method with the analytic derivative, from the Hanks–Ricks estimate. The iterates
    /// keep a bracket of the root; a step that leaves it is replaced by bisection, or by doubling while no iterate lies above the
    /// root. A step to x ≤ 0 is taken in ln x instead. Up to 1.4.1 the bracket was found before the first step, which cost more than the Newton steps themselves.
    /// </para>
    /// Returns <see cref="Numeric.UNDEF_DOUBLE"/> when n′ is not in (0, 2), Re is not positive and finite, the relative
    /// roughness is not in [0, 1/0.27), or the root is not found or gives a factor above the range of doubles.
    /// </summary>
    public static double DarcyFrictionFactor(double reynoldsNumber, double flowBehaviourIndex, double relativeRoughness = 0.0)
    {
        double m = flowBehaviourIndex;
        if (!(m > 0.0 && m < 2.0) || !(reynoldsNumber > 0.0) || double.IsInfinity(reynoldsNumber))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        double r = ReedPilehvariRoughnessFactor * relativeRoughness;
        if (!(r >= 0.0 && r < 1.0))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        m = Math.Max(m, MinimumDodgeMetznerFlowBehaviourIndex);
        const double ln10 = 2.302585092994046;
        const double c = 4.0 / ln10;
        double inverse = Math.Sqrt(Math.Sqrt(m)) / m; // m^(−0.75)
        double exponent = (2.0 - m) * inverse;
        // ln E(x) = lnE0 + exponent·ln x
        double lnE0 = 0.1 / Math.Pow(m, 1.2) * ln10 - Math.Log(reynoldsNumber) * inverse;

        // Hanks and Ricks (1975) as initial value
        double fGuess = 0.0682 / Math.Sqrt(m) * Math.Pow(reynoldsNumber, -1.0 / (1.87 + 2.38 * m));
        double x = fGuess > 0.0 && !double.IsInfinity(fGuess) ? 1.0 / Math.Sqrt(fGuess) : 10.0;

        double xLow = 0.0;
        double xHigh = double.PositiveInfinity;
        double root = Numeric.UNDEF_DOUBLE;
        for (int count = 0; count < 200; count++)
        {
            double g;
            double slope;
            if (r == 0.0)
            {
                // log10 E(x) directly: one logarithm per step
                g = x + c * (lnE0 + exponent * Math.Log(x));
                slope = 1.0 + c * exponent / x;
            }
            else
            {
                double e = Math.Exp(lnE0 + exponent * Math.Log(x));
                g = x + c * Math.Log(r + e);
                slope = 1.0 + c * (e * exponent / x) / (r + e);
            }
            if (g == 0.0)
            {
                root = x;
                break;
            }
            if (g < 0.0)
            {
                xLow = x;
            }
            else
            {
                xHigh = x;
            }
            double next = x - g / slope;
            if (!(next > 0.0) && xLow == 0.0)
            {
                // The root lies far below x: the Newton step in ln x stays positive
                next = x * Math.Exp(-g / (x * slope));
            }
            if (next > xLow && next < xHigh)
            {
                // Newton converges quadratically here: after a step below 10⁻⁷·x the error of the new iterate is of the
                // order of 10⁻¹⁴·x, so the step that would confirm it is not taken
                if (Math.Abs(next - x) <= 1e-7 * next)
                {
                    root = next;
                    break;
                }
            }
            else
            {
                next = double.IsPositiveInfinity(xHigh) ? 2.0 * x : 0.5 * (xLow + xHigh);
                if (xHigh - xLow <= 1e-12 * xLow)
                {
                    root = next;
                    break;
                }
            }
            x = next;
        }
        double lambda = 4.0 / (root * root);
        return root > 0.0 && !double.IsInfinity(lambda) ? lambda : Numeric.UNDEF_DOUBLE;
    }

    /// <summary>
    /// Pressure gradient [Pa/m] for |Re| above the laminar limit, from the laminar gradient L at the same velocity and the
    /// turbulent gradient T = λ·ρv²/(2Dh): L for Re ≤ ReL; L + w·max(0, T − L) otherwise, with w = (Re − ReL)/(ReT − ReL) in [0, 1].
    /// T uses λ at Re for Re ≥ ReT and at ReT below, so the result is continuous at both limits, never below L, and does not
    /// decrease with the flow rate as long as L, T and w do not. Magnitudes only: pass |v| and a non-negative L.
    /// The Dodge–Metzner correlation covers n′ &lt; 2 only: for a strongly shear-thickening flow with n′ ≥ 2 the result is L.
    /// n′ is used as given; with n′ from the laminar flow at the same velocity this is <see cref="ConduitFrictionMethod.HydraulicDiameter"/>
    /// with <see cref="TurbulentFlowIndexRule.LaminarWallStress"/>.
    /// </summary>
    public static double NonLaminarPressureGradient(double laminarPressureGradient, double reynoldsNumber, double flowBehaviourIndex,
        double hydraulicDiameter, double density, double meanVelocity, double relativeRoughness = 0.0)
    {
        return NonLaminarPressureGradient(laminarPressureGradient, reynoldsNumber, flowBehaviourIndex, hydraulicDiameter, density,
            meanVelocity, relativeRoughness, out _);
    }

    private static double NonLaminarPressureGradient(double laminarPressureGradient, double reynoldsNumber, double flowBehaviourIndex,
        double hydraulicDiameter, double density, double meanVelocity, double relativeRoughness, out FlowRegime regime)
    {
        double reynoldsLaminar = ReynoldsNumberLimitLaminar(flowBehaviourIndex);
        double reynoldsTurbulent = ReynoldsNumberLimitTurbulent(flowBehaviourIndex);
        if (Numeric.LE(reynoldsNumber, reynoldsLaminar) || !(flowBehaviourIndex < 2.0))
        {
            regime = FlowRegime.Laminar;
            return laminarPressureGradient;
        }
        bool turbulent = Numeric.GE(reynoldsNumber, reynoldsTurbulent);
        regime = turbulent ? FlowRegime.Turbulent : FlowRegime.Transitional;
        double lambda = DarcyFrictionFactor(turbulent ? reynoldsNumber : reynoldsTurbulent, flowBehaviourIndex, relativeRoughness);
        double turbulentGradient = lambda / hydraulicDiameter * (density / 2.0) * meanVelocity * meanVelocity;
        if (double.IsNaN(turbulentGradient) || double.IsNaN(laminarPressureGradient))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        double excess = Math.Max(0.0, turbulentGradient - laminarPressureGradient);
        if (turbulent)
        {
            return laminarPressureGradient + excess;
        }
        double weight = (reynoldsNumber - reynoldsLaminar) / (reynoldsTurbulent - reynoldsLaminar);
        weight = Math.Min(1.0, Math.Max(0.0, weight));
        return laminarPressureGradient + weight * excess;
    }

    /// <summary>
    /// Pressure gradient [Pa/m] with <see cref="TurbulentFlowIndexRule.WallStress"/>. The regime and the blend in the transition are
    /// those of <see cref="NonLaminarPressureGradient(double, double, double, double, double, double, double)"/>, from Re and n′ of
    /// the laminar flow; only the turbulent gradient T differs.
    /// </summary>
    private static double PressureGradientAtWallStress(ILaminarFlowCurve flowCurve, LaminarFlowCurvePoint laminar, double nominalShearRate,
        double reynoldsNumber, double hydraulicDiameter, double density, double meanVelocity, double relativeRoughness, out FlowRegime regime)
    {
        double laminarGradient = 4.0 * laminar.WallShearStress / hydraulicDiameter;
        double flowBehaviourIndex = laminar.FlowBehaviourIndex;
        double reynoldsLaminar = ReynoldsNumberLimitLaminar(flowBehaviourIndex);
        double reynoldsTurbulent = ReynoldsNumberLimitTurbulent(flowBehaviourIndex);
        if (Numeric.LE(reynoldsNumber, reynoldsLaminar) || !(flowBehaviourIndex < 2.0))
        {
            regime = FlowRegime.Laminar;
            return laminarGradient;
        }
        bool turbulent = Numeric.GE(reynoldsNumber, reynoldsTurbulent);
        regime = turbulent ? FlowRegime.Turbulent : FlowRegime.Transitional;
        // In the transition the friction factor is the one at ReT: the Reynolds number is raised by ReT/Re
        double reynoldsScale = turbulent ? 1.0 : reynoldsTurbulent / reynoldsNumber;
        double turbulentStress = TurbulentWallShearStress(flowCurve, laminar, nominalShearRate, reynoldsNumber * reynoldsScale, density,
            meanVelocity, relativeRoughness, null);
        if (double.IsNaN(turbulentStress) || double.IsNaN(laminarGradient))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        double excess = Math.Max(0.0, 4.0 * turbulentStress / hydraulicDiameter - laminarGradient);
        double weight = turbulent ? 1.0 : Math.Min(1.0, Math.Max(0.0, (reynoldsNumber - reynoldsLaminar) / (reynoldsTurbulent - reynoldsLaminar)));
        return laminarGradient + weight * excess;
    }

    /// <summary>
    /// Wall shear stress [Pa] that satisfies the Reed–Pilehvari form of the Dodge–Metzner equation with n′ and K′ of the laminar flow
    /// curve at that same stress; the laminar wall stress when the turbulent one is not above it. Here m is n′ raised to
    /// <see cref="MinimumWallStressFlowBehaviourIndex"/>, and K′ belongs to the power law with index m through the point of the curve.
    /// The relative roughness is ε/Dh, or ε/Deff with Deff from m when <paramref name="effectiveDiameterShape"/> is given.
    /// <para>
    /// With γ̇N(τ) the nominal rate of laminar flow at the stress τ, and γ̇v, τL those of laminar flow at the velocity v,
    /// K′ = τ/γ̇N^m gives Re(τ) = Re(τL)·(τL/τ)·(γ̇N/γ̇v)^m: constant for a power law. With f = 2τ/(ρv²) and x = 1/√f the equation is
    /// H(τ) = x + 4·log10(0.27·ε/D + 10^(0.1/m^1.2)·(Re·f^(1 − m/2))^(−1/m^0.75)) = 0, where H &gt; 0 below the solution, and D is
    /// Dh or Deff(m).
    /// It is solved in ln τ by the secant method, safeguarded by bisection, so the friction factor needs no iteration of its own.
    /// The exact flow curve gives γ̇N and n′ at a stress directly; other curves are followed in ln γ̇N, where they are cheapest.
    /// </para>
    /// </summary>
    private static double TurbulentWallShearStress(ILaminarFlowCurve flowCurve, LaminarFlowCurvePoint laminar, double laminarRate,
        double laminarReynoldsNumber, double density, double meanVelocity, double relativeRoughness, ConduitShape? effectiveDiameterShape)
    {
        double roughnessTerm = ReedPilehvariRoughnessFactor * relativeRoughness;
        if (!(roughnessTerm >= 0.0) || !(laminarReynoldsNumber > 0.0) || double.IsInfinity(laminarReynoldsNumber) || !(laminar.WallShearStress > 0.0))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        const double ln10 = 2.302585092994046;
        double dynamicStress = 0.5 * density * meanVelocity * meanVelocity;
        double logReynolds = Math.Log(laminarReynoldsNumber);
        double logLaminarStress = Math.Log(laminar.WallShearStress);
        double logLaminarRate = Math.Log(laminarRate);
        var exact = flowCurve as ExactLaminarFlowCurve;

        // H at ln τ (exact curve) or ln γ̇N (others), the stress there, and the slope of H if m were constant
        double Residual(double z, out double stress, out double index, out double slope)
        {
            double logRate;
            double logStress;
            if (exact != null)
            {
                logStress = z;
                stress = Math.Exp(z);
                index = exact.FlowBehaviourIndexAtStress(stress, out double rate);
                logRate = Math.Log(rate);
            }
            else
            {
                logRate = z;
                LaminarFlowCurvePoint point = flowCurve.Evaluate(Math.Exp(z));
                stress = point.WallShearStress;
                index = point.FlowBehaviourIndex;
                logStress = Math.Log(stress);
            }
            double m = Math.Max(index, MinimumWallStressFlowBehaviourIndex);
            double r = effectiveDiameterShape is ConduitShape shape ? roughnessTerm / EffectiveDiameter(shape, 1.0, m) : roughnessTerm;
            if (!(r < 1.0))
            {
                slope = Numeric.UNDEF_DOUBLE;
                return Numeric.UNDEF_DOUBLE;
            }
            double root4 = Math.Sqrt(Math.Sqrt(m));
            double inverse = root4 / m; // m^(−0.75)
            double logFanning = logStress - Math.Log(dynamicStress);
            double logReynoldsAtStress = logReynolds + logLaminarStress - logStress + m * (logRate - logLaminarRate);
            double term = Math.Exp(0.1 * ln10 / Math.Pow(m, 1.2) - inverse * (logReynoldsAtStress + (1.0 - 0.5 * m) * logFanning));
            double x = Math.Sqrt(dynamicStress / stress);
            slope = -(0.5 * x + 4.0 / ln10 * term / (r + term) * inverse * (m / index - 0.5 * m)) * (exact != null ? 1.0 : index);
            return x + 4.0 / ln10 * Math.Log(r + term);
        }

        double low = exact != null ? logLaminarStress : logLaminarRate;
        double value = Residual(low, out _, out _, out double slopeLow);
        if (double.IsNaN(value))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        if (value <= 0.0)
        {
            return laminar.WallShearStress;
        }
        double high = double.PositiveInfinity;
        double previous = low;
        double previousValue = value;
        double current = low - value / slopeLow;
        for (int count = 0; count < 200; count++)
        {
            if (!(current > low && current < high))
            {
                current = double.IsPositiveInfinity(high) ? low + 1.0 : 0.5 * (low + high);
            }
            value = Residual(current, out double stress, out double index, out double slope);
            if (double.IsNaN(value) || double.IsInfinity(stress))
            {
                return Numeric.UNDEF_DOUBLE;
            }
            if (value > 0.0)
            {
                low = current;
            }
            else
            {
                high = current;
            }
            double secant = (value - previousValue) / (current - previous);
            double step = -value / (secant < 0.0 ? secant : slope);
            if (value == 0.0 || Math.Abs(step) <= 1e-9 || high - low <= 1e-12)
            {
                // The secant step after one this small is below roundoff
                stress *= Math.Exp(step * (exact != null ? 1.0 : index));
                return index < 2.0 ? stress : laminar.WallShearStress;
            }
            previous = current;
            previousValue = value;
            current += step;
        }
        return Numeric.UNDEF_DOUBLE;
    }

    /// <summary>
    /// Frictional flow at the mean velocity v [m/s] in a conduit, for a fluid of density ρ [kg/m³] with the given laminar
    /// flow curve, and absolute wall roughness ε [m]. Odd in v.
    /// At v = 0 the result is zero; the static yield limit is <see cref="YieldPressureGradient"/>.
    /// Uses <see cref="ConduitFrictionMethod.ReedPilehvari"/> and <see cref="TurbulentFlowIndexRule.LaminarWallStress"/>.
    /// </summary>
    public static ConduitFlow Evaluate(ILaminarFlowCurve flowCurve, Conduit conduit, double density, double meanVelocity, double roughness = 0.0) =>
        Evaluate(flowCurve, conduit, density, meanVelocity, roughness, ConduitFrictionMethod.ReedPilehvari, TurbulentFlowIndexRule.LaminarWallStress);

    /// <summary>
    /// As the overload without <paramref name="method"/>, with the given method and choice of n′ in turbulent flow.
    /// The Reynolds number and n′ of the result are those of the laminar flow at the same velocity with both choices of n′.
    /// </summary>
    public static ConduitFlow Evaluate(ILaminarFlowCurve flowCurve, Conduit conduit, double density, double meanVelocity, double roughness,
        ConduitFrictionMethod method, TurbulentFlowIndexRule turbulentFlowIndexRule = TurbulentFlowIndexRule.LaminarWallStress)
    {
        ArgumentNullException.ThrowIfNull(flowCurve);
        if (flowCurve.Shape != conduit.Shape)
        {
            throw new ArgumentException($"The flow curve is for a {flowCurve.Shape} and the conduit is a {conduit.Shape}.", nameof(flowCurve));
        }
        if (!(density > 0.0) || double.IsInfinity(density))
        {
            throw new ArgumentOutOfRangeException(nameof(density), density, "The density must be positive and finite.");
        }
        if (!(roughness >= 0.0) || double.IsInfinity(roughness))
        {
            throw new ArgumentOutOfRangeException(nameof(roughness), roughness, "The roughness must be non-negative and finite.");
        }
        if (method is not (ConduitFrictionMethod.ReedPilehvari or ConduitFrictionMethod.HydraulicDiameter or ConduitFrictionMethod.ApparentPowerLaw))
        {
            throw new ArgumentOutOfRangeException(nameof(method), method, "Unknown method.");
        }
        if (turbulentFlowIndexRule is not (TurbulentFlowIndexRule.WallStress or TurbulentFlowIndexRule.LaminarWallStress))
        {
            throw new ArgumentOutOfRangeException(nameof(turbulentFlowIndexRule), turbulentFlowIndexRule, "Unknown rule.");
        }
        if (double.IsNaN(meanVelocity))
        {
            return new ConduitFlow(Numeric.UNDEF_DOUBLE, Numeric.UNDEF_DOUBLE, FlowRegime.Laminar, Numeric.UNDEF_DOUBLE, Numeric.UNDEF_DOUBLE, Numeric.UNDEF_DOUBLE);
        }
        double dh = conduit.HydraulicDiameter;
        double nominalShearRate = conduit.NominalShearRate(meanVelocity);
        if (meanVelocity == 0.0)
        {
            return new ConduitFlow(0.0, 0.0, FlowRegime.Laminar, 0.0, flowCurve.FlowBehaviourIndex(0.0), 0.0);
        }
        if (method == ConduitFrictionMethod.ApparentPowerLaw)
        {
            return ApparentPowerLawFlow(flowCurve.Law, conduit, density, meanVelocity, nominalShearRate);
        }
        double speed = Math.Abs(meanVelocity);
        double rate = Math.Abs(nominalShearRate);
        LaminarFlowCurvePoint laminar = flowCurve.Evaluate(rate);
        double laminarStress = laminar.WallShearStress;
        double laminarGradient = 4.0 * laminarStress / dh;
        double flowBehaviourIndex = laminar.FlowBehaviourIndex;
        double reynolds;
        double gradient;
        FlowRegime regime;
        double weight;
        if (method == ConduitFrictionMethod.ReedPilehvari)
        {
            reynolds = ReedPilehvariReynoldsNumber(density, speed, laminarStress);
            gradient = ReedPilehvariPressureGradient(flowCurve, laminar, rate, reynolds, conduit.Shape, dh, density, speed, roughness,
                turbulentFlowIndexRule, out regime, out weight);
        }
        else
        {
            reynolds = MetznerReedReynoldsNumber(conduit.Shape, density, speed, laminarStress);
            gradient = turbulentFlowIndexRule == TurbulentFlowIndexRule.LaminarWallStress
                ? NonLaminarPressureGradient(laminarGradient, reynolds, flowBehaviourIndex, dh, density, speed, roughness / dh, out regime)
                : PressureGradientAtWallStress(flowCurve, laminar, rate, reynolds, dh, density, speed, roughness / dh, out regime);
            weight = regime switch
            {
                FlowRegime.Laminar => 0.0,
                FlowRegime.Turbulent => 1.0,
                _ => Math.Min(1.0, Math.Max(0.0, (reynolds - ReynoldsNumberLimitLaminar(flowBehaviourIndex))
                    / (ReynoldsNumberLimitTurbulent(flowBehaviourIndex) - ReynoldsNumberLimitLaminar(flowBehaviourIndex)))),
            };
        }
        double sign = meanVelocity > 0.0 ? 1.0 : -1.0;
        return new ConduitFlow(sign * gradient, sign * gradient * dh / 4.0, regime, reynolds, flowBehaviourIndex, sign * laminarGradient)
        {
            TurbulenceWeight = double.IsNaN(gradient) ? Numeric.UNDEF_DOUBLE : weight,
        };
    }

    /// <summary>
    /// The flow with <see cref="ConduitFrictionMethod.ApparentPowerLaw"/> at a velocity v ≠ 0 with the nominal wall shear rate γ̇N.
    /// </summary>
    private static ConduitFlow ApparentPowerLawFlow(IRheologicalLaw law, Conduit conduit, double density, double meanVelocity,
        double nominalShearRate)
    {
        double dh = conduit.HydraulicDiameter;
        double speed = Math.Abs(meanVelocity);
        double rate = Math.Abs(nominalShearRate);
        bool pipe = conduit.Shape == ConduitShape.Pipe;
        double n = law is HerschelBulkleyLaw herschelBulkley
            ? herschelBulkley.FlowBehaviourIndex
            : Math.Max(law.ShearStressDerivative(rate) * rate / law.ShearStress(rate), MinimumDodgeMetznerFlowBehaviourIndex);
        // The wall shear rate of a power law with the index n, and the stress of the law there
        double wallRate = pipe ? rate * (3.0 * n + 1.0) / (4.0 * n) : rate * (2.0 * n + 1.0) / (3.0 * n);
        double stress = law.ShearStress(wallRate);
        double reynolds = MetznerReedReynoldsNumber(conduit.Shape, density, speed, stress);
        double laminarGradient = 4.0 * stress / dh;
        double sign = meanVelocity > 0.0 ? 1.0 : -1.0;
        if (!(n > 0.0) || !(reynolds > 0.0) || double.IsInfinity(reynolds) || double.IsNaN(laminarGradient))
        {
            return new ConduitFlow(Numeric.UNDEF_DOUBLE, Numeric.UNDEF_DOUBLE, FlowRegime.Laminar, Numeric.UNDEF_DOUBLE, n, Numeric.UNDEF_DOUBLE)
            {
                TurbulenceWeight = Numeric.UNDEF_DOUBLE,
            };
        }
        double reynoldsLaminar = ReynoldsNumberLimitLaminar(n);
        double reynoldsTurbulent = ReynoldsNumberLimitTurbulent(n);
        double gradient = laminarGradient;
        FlowRegime regime = FlowRegime.Laminar;
        double weight = 0.0;
        if (n < 2.0 && reynolds > reynoldsLaminar)
        {
            double m = Math.Max(n, MinimumDodgeMetznerFlowBehaviourIndex);
            double darcy;
            if (reynolds >= reynoldsTurbulent)
            {
                regime = FlowRegime.Turbulent;
                weight = 1.0;
                darcy = ThreeStepDodgeMetzner(reynolds, m);
            }
            else
            {
                regime = FlowRegime.Transitional;
                weight = (reynolds - reynoldsLaminar) / (reynoldsTurbulent - reynoldsLaminar);
                double lower = (pipe ? 64.0 : 96.0) / reynoldsLaminar;
                darcy = lower + weight * (ThreeStepDodgeMetzner(reynoldsTurbulent, m) - lower);
            }
            gradient = darcy * density * speed * speed / (2.0 * dh);
        }
        return new ConduitFlow(sign * gradient, sign * gradient * dh / 4.0, regime, reynolds, n, sign * laminarGradient)
        {
            TurbulenceWeight = weight,
        };    }

    /// <summary>
    /// Darcy factor 4f from the Dodge–Metzner equation for smooth walls with the constant 0.395,
    /// x + (4/n^0.75)·(2 − n)·log10(x) = (4/n^0.75)·log10(Re) − 0.395/n^1.2 in x = 1/√f, with three Newton steps from x = 10
    /// (<see cref="ConduitFrictionMethod.ApparentPowerLaw"/>). A step to x ≤ 0 halves x instead.
    /// </summary>
    private static double ThreeStepDodgeMetzner(double reynoldsNumber, double flowBehaviourIndex)
    {
        const double ln10 = 2.302585092994046;
        double coefficient = 4.0 / Math.Pow(flowBehaviourIndex, 0.75);
        double constant = coefficient * Math.Log10(reynoldsNumber) - 0.395 / Math.Pow(flowBehaviourIndex, 1.2);
        double logarithmicCoefficient = coefficient * (2.0 - flowBehaviourIndex);
        double x = 10.0;
        for (int iteration = 0; iteration < 3; iteration++)
        {
            double residual = x + logarithmicCoefficient * Math.Log10(x) - constant;
            double next = x - residual / (1.0 + logarithmicCoefficient / (x * ln10));
            if (!(next > 0.0) || double.IsInfinity(next))
            {
                next = 0.5 * x;
            }
            if (Math.Abs(next - x) <= 1e-12 * Math.Max(1.0, x))
            {
                x = next;
                break;
            }
            x = next;
        }
        return 4.0 / (x * x);
    }

    /// <summary>
    /// Pressure gradient [Pa/m] with <see cref="ConduitFrictionMethod.ReedPilehvari"/>: the laminar gradient times f/fL, since
    /// fL = 16/Re reproduces it. fL and fTr come from Re and n′ of the laminar flow; fT from the same with
    /// <see cref="TurbulentFlowIndexRule.LaminarWallStress"/>, or from the solution at the turbulent wall stress with
    /// <see cref="TurbulentFlowIndexRule.WallStress"/>. Magnitudes only.
    /// </summary>
    private static double ReedPilehvariPressureGradient(ILaminarFlowCurve flowCurve, LaminarFlowCurvePoint laminar, double nominalShearRate,
        double reynoldsNumber, ConduitShape shape, double hydraulicDiameter, double density, double meanVelocity, double roughness,
        TurbulentFlowIndexRule turbulentFlowIndexRule, out FlowRegime regime, out double weight)
    {
        double laminarGradient = 4.0 * laminar.WallShearStress / hydraulicDiameter;
        double flowBehaviourIndex = laminar.FlowBehaviourIndex;
        regime = FlowRegime.Laminar;
        weight = 0.0;
        if (!(reynoldsNumber > 0.0) || double.IsInfinity(reynoldsNumber) || !(flowBehaviourIndex > 0.0))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        double laminarFactor = 16.0 / reynoldsNumber;
        if (!(flowBehaviourIndex < 2.0))
        {
            return laminarGradient;
        }
        double m = Math.Max(flowBehaviourIndex, MinimumDodgeMetznerFlowBehaviourIndex);
        double transitionalFactor = ReedPilehvariTransitionCoefficient(m) * reynoldsNumber * reynoldsNumber;
        if (transitionalFactor <= LaminarShortcut * laminarFactor)
        {
            return laminarGradient;
        }
        double turbulentFactor;
        if (turbulentFlowIndexRule == TurbulentFlowIndexRule.LaminarWallStress)
        {
            turbulentFactor = 0.25 * DarcyFrictionFactor(reynoldsNumber, m, roughness / EffectiveDiameter(shape, hydraulicDiameter, m));
        }
        else
        {
            double stress = TurbulentWallShearStress(flowCurve, laminar, nominalShearRate, reynoldsNumber, density, meanVelocity,
                roughness / hydraulicDiameter, shape);
            turbulentFactor = 2.0 * stress / (density * meanVelocity * meanVelocity);
        }
        if (double.IsNaN(turbulentFactor) || double.IsNaN(laminarGradient))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        double factor = ChurchillBlend(laminarFactor, transitionalFactor, turbulentFactor);
        // Near the start of the transition f can also be close to fT, where the turbulent and laminar factors cross
        if (factor * reynoldsNumber > ReedPilehvariTransitionStart)
        {
            regime = Math.Abs(factor - turbulentFactor) <= 0.01 * turbulentFactor ? FlowRegime.Turbulent : FlowRegime.Transitional;
        }
        double laminarShare = laminarFactor / factor;
        laminarShare *= laminarShare;
        laminarShare *= laminarShare * laminarShare;
        weight = 1.0 - laminarShare * laminarShare;
        return laminarGradient * (factor / laminarFactor);
    }

    /// <summary>
    /// Pressure gradient [Pa/m] needed to start a fluid with yield stress τy from rest: 4τy/Dh.
    /// </summary>
    public static double YieldPressureGradient(IRheologicalLaw law, Conduit conduit)
    {
        ArgumentNullException.ThrowIfNull(law);
        return 4.0 * law.YieldStress / conduit.HydraulicDiameter;
    }
}

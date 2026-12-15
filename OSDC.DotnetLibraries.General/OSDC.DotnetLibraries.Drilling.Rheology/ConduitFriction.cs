using OSDC.DotnetLibraries.General.Common;

namespace OSDC.DotnetLibraries.Drilling.Rheology;

/// <summary>Flow regime of a conduit flow.</summary>
public enum FlowRegime
{
    /// <summary>Re ≤ ReL.</summary>
    Laminar,

    /// <summary>ReL &lt; Re &lt; ReT.</summary>
    Transitional,

    /// <summary>Re ≥ ReT.</summary>
    Turbulent,
}

/// <summary>
/// Frictional flow of a fluid in a conduit at one mean velocity. All values have the sign of the velocity except the
/// Reynolds number and n′.
/// </summary>
/// <param name="PressureGradient">Frictional pressure gradient dp/ds [Pa/m], positive in the flow direction's loss sense.</param>
/// <param name="WallShearStress">Mean wall shear stress τw = (Dh/4)·dp/ds [Pa].</param>
/// <param name="Regime">Flow regime by the Guillot limits.</param>
/// <param name="ReynoldsNumber">Metzner–Reed Reynolds number [-], 0 at rest.</param>
/// <param name="FlowBehaviourIndex">Local flow-behaviour index n′ [-] of the laminar flow curve.</param>
/// <param name="LaminarPressureGradient">Laminar pressure gradient at the same velocity [Pa/m].</param>
public readonly record struct ConduitFlow(
    double PressureGradient,
    double WallShearStress,
    FlowRegime Regime,
    double ReynoldsNumber,
    double FlowBehaviourIndex,
    double LaminarPressureGradient);

/// <summary>
/// Laminar, transitional and turbulent friction of generalized Newtonian fluids in pipes and narrow slots.
/// <list type="bullet">
/// <item>Laminar: the exact or tabulated flow curve of the law (Rabinowitsch–Mooney).</item>
/// <item>Reynolds number: Metzner–Reed, defined so that laminar flow gives λ = 64/Re in a pipe and 96/Re in a slot, that is
/// Re = 8ρv²/τw (pipe) and 12ρv²/τw (slot), with τw the laminar wall shear stress.</item>
/// <item>Regime limits: Guillot (1990), ReL = 3250 − 1150n′, ReT = 4150 − 1150n′.</item>
/// <item>Turbulent: Dodge–Metzner (1959) with the n′ floor 0.2 and Reed–Pilehvari roughness.</item>
/// <item>Transition: gradient blend L + w·max(0, T − L), never below the laminar gradient.</item>
/// </list>
/// Gradients are converted to wall stress by τw = (Dh/4)·dp/ds.
/// </summary>
public static class ConduitFriction
{
    /// <summary>
    /// Lower end of the Dodge–Metzner chart. Smaller n′ (plug-dominated flow) is raised to it: below n′ ≈ 0.02 the friction
    /// factor decreases with increasing n′, which made the turbulent gradient fall with increasing flow rate.
    /// </summary>
    public const double MinimumDodgeMetznerFlowBehaviourIndex = 0.2;

    /// <summary>Coefficient of the relative roughness in the Reed–Pilehvari (1993) equation.</summary>
    public const double ReedPilehvariRoughnessFactor = 0.27;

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
    /// root is unique. It is bracketed from the Hanks–Ricks estimate and found by Newton's method with the analytic derivative,
    /// falling back to bisection whenever a step leaves the bracket.
    /// </para>
    /// Returns <see cref="Numeric.UNDEF_DOUBLE"/> when n′ is not in (0, 2), Re is not positive and finite, the relative
    /// roughness is not in [0, 1/0.27), or the root is not found.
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
        double ln10 = Math.Log(10.0);
        double exponent = (2.0 - m) / Math.Pow(m, 0.75);
        // ln E(x) = lnE0 + exponent·ln x
        double lnE0 = 0.1 / Math.Pow(m, 1.2) * ln10 - Math.Log(reynoldsNumber) / Math.Pow(m, 0.75);
        double G(double x) => x + 4.0 * Math.Log10(r + Math.Exp(lnE0 + exponent * Math.Log(x)));
        double dG(double x)
        {
            double e = Math.Exp(lnE0 + exponent * Math.Log(x));
            return 1.0 + 4.0 / ln10 * (e * exponent / x) / (r + e);
        }

        // Hanks and Ricks (1975) as initial value
        double fGuess = 0.0682 * Math.Pow(m, -0.5) * Math.Pow(reynoldsNumber, -1.0 / (1.87 + 2.38 * m));
        double x0 = fGuess > 0.0 && !double.IsInfinity(fGuess) ? 1.0 / Math.Sqrt(fGuess) : 10.0;

        double xLow = x0;
        double xHigh = x0;
        int count = 0;
        while (G(xLow) > 0.0 && count++ < 200)
        {
            xLow *= 0.5;
        }
        count = 0;
        while (G(xHigh) < 0.0 && count++ < 200)
        {
            xHigh *= 2.0;
        }
        if (!(G(xLow) <= 0.0 && G(xHigh) >= 0.0))
        {
            return Numeric.UNDEF_DOUBLE;
        }

        double root = Numeric.UNDEF_DOUBLE;
        double xCurrent = Math.Min(Math.Max(x0, xLow), xHigh);
        for (count = 0; count < 200; count++)
        {
            double g = G(xCurrent);
            if (g == 0.0)
            {
                root = xCurrent;
                break;
            }
            if (g < 0.0)
            {
                xLow = xCurrent;
            }
            else
            {
                xHigh = xCurrent;
            }
            double next = xCurrent - g / dG(xCurrent);
            if (!(next > xLow && next < xHigh))
            {
                next = 0.5 * (xLow + xHigh);
            }
            if (Math.Abs(next - xCurrent) <= 1e-12 * next || xHigh - xLow <= 1e-12 * xHigh)
            {
                root = next;
                break;
            }
            xCurrent = next;
        }
        if (!(root > 0.0))
        {
            return Numeric.UNDEF_DOUBLE;
        }
        return 4.0 / (root * root);
    }

    /// <summary>
    /// Pressure gradient [Pa/m] for |Re| above the laminar limit, from the laminar gradient L at the same velocity and the
    /// turbulent gradient T = λ·ρv²/(2Dh): L for Re ≤ ReL; L + w·max(0, T − L) otherwise, with w = (Re − ReL)/(ReT − ReL) in [0, 1].
    /// T uses λ at Re for Re ≥ ReT and at ReT below, so the result is continuous at both limits, never below L, and does not
    /// decrease with the flow rate as long as L, T and w do not. Magnitudes only: pass |v| and a non-negative L.
    /// The Dodge–Metzner correlation covers n′ &lt; 2 only: for a strongly shear-thickening flow with n′ ≥ 2 the result is L.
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
    /// Frictional flow at the mean velocity v [m/s] in a conduit, for a fluid of density ρ [kg/m³] with the given laminar
    /// flow curve, and absolute wall roughness ε [m] (relative roughness ε/Dh). Odd in v.
    /// At v = 0 the result is zero; the static yield limit is <see cref="YieldPressureGradient"/>.
    /// </summary>
    public static ConduitFlow Evaluate(ILaminarFlowCurve flowCurve, Conduit conduit, double density, double meanVelocity, double roughness = 0.0)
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
        double speed = Math.Abs(meanVelocity);
        double rate = Math.Abs(nominalShearRate);
        LaminarFlowCurvePoint laminar = flowCurve.Evaluate(rate);
        double laminarStress = laminar.WallShearStress;
        double laminarGradient = 4.0 * laminarStress / dh;
        double flowBehaviourIndex = laminar.FlowBehaviourIndex;
        double reynolds = MetznerReedReynoldsNumber(conduit.Shape, density, speed, laminarStress);
        double gradient = NonLaminarPressureGradient(laminarGradient, reynolds, flowBehaviourIndex, dh, density, speed,
            roughness / dh, out FlowRegime regime);
        double sign = meanVelocity > 0.0 ? 1.0 : -1.0;
        return new ConduitFlow(sign * gradient, sign * gradient * dh / 4.0, regime, reynolds, flowBehaviourIndex, sign * laminarGradient);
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

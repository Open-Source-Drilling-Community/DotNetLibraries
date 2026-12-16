namespace OSDC.DotnetLibraries.Drilling.Rheology;

/// <summary>
/// A concentric-cylinder rheometer that measures the torque on the bob, such as the Fann 35. SI units: lengths in m, angular speed
/// Ω in rad/s, torque in N·m, shear rate in 1/s and shear stress in Pa.
/// <para>
/// Only the relative rotation of the two cylinders enters the equations, so they hold whether the rotor or the bob turns. The fitted
/// end effects of <see cref="EndEffect"/> are for a turning rotor.
/// </para>
/// </summary>
public sealed class CouetteRheometer
{
    private const double FannRotorRadius = 0.018415;
    private const double FannBobLength = 0.0381;
    private const double RadiusTolerance = 1e-5;
    private const double LengthTolerance = 1e-3;

    private const double QuadratureTolerance = 1e-12;
    private const double ShearRateTolerance = 1e-12;
    private const int MaximumIterations = 200;

    private readonly EndEffectFunction? endEffectFunction;

    /// <summary>
    /// Creates the rheometer.
    /// </summary>
    /// <param name="bobRadius">Bob radius r₁ [m].</param>
    /// <param name="rotorRadius">Inner radius r₂ of the rotor or cup [m], larger than <paramref name="bobRadius"/>.</param>
    /// <param name="bobLength">Length L of the cylindrical part of the bob [m].</param>
    /// <param name="constantEndEffect">
    /// End effect φ ≥ 0 [-] that <see cref="EndEffect"/> returns when the geometry is not one of the three it has a function for, for
    /// example the manufacturer's 0.1 for an Anton Paar rheometer.
    /// </param>
    public CouetteRheometer(double bobRadius, double rotorRadius, double bobLength, double constantEndEffect = 0.064)
    {
        RequirePositive(bobRadius, nameof(bobRadius));
        RequirePositive(rotorRadius, nameof(rotorRadius));
        RequirePositive(bobLength, nameof(bobLength));
        if (!(rotorRadius > bobRadius))
        {
            throw new ArgumentOutOfRangeException(nameof(rotorRadius), rotorRadius, "The rotor radius must exceed the bob radius.");
        }
        if (!(constantEndEffect >= 0.0) || double.IsInfinity(constantEndEffect))
        {
            throw new ArgumentOutOfRangeException(nameof(constantEndEffect), constantEndEffect, "The end effect must be finite and not negative.");
        }
        BobRadius = bobRadius;
        RotorRadius = rotorRadius;
        BobLength = bobLength;
        ConstantEndEffect = constantEndEffect;
        if (Math.Abs(rotorRadius - FannRotorRadius) < RadiusTolerance && Math.Abs(bobLength - FannBobLength) < LengthTolerance)
        {
            endEffectFunction = EndEffectFunction.All.FirstOrDefault(f => Math.Abs(bobRadius - f.BobRadius) < RadiusTolerance);
        }
    }

    /// <summary>Fann 35 with rotor R1 and bob B1, the standard combination for drilling fluids.</summary>
    public static CouetteRheometer FannR1B1 { get; } = new(EndEffectFunction.B1.BobRadius, FannRotorRadius, FannBobLength);

    /// <summary>Fann 35 with rotor R1 and bob B2.</summary>
    public static CouetteRheometer FannR1B2 { get; } = new(EndEffectFunction.B2.BobRadius, FannRotorRadius, FannBobLength);

    /// <summary>Fann 35 with rotor R1 and bob B5.</summary>
    public static CouetteRheometer FannR1B5 { get; } = new(EndEffectFunction.B5.BobRadius, FannRotorRadius, FannBobLength);

    /// <summary>Bob radius r₁ [m].</summary>
    public double BobRadius { get; }

    /// <summary>Inner radius r₂ of the rotor or cup [m].</summary>
    public double RotorRadius { get; }

    /// <summary>Length L of the cylindrical part of the bob [m].</summary>
    public double BobLength { get; }

    /// <summary>The end effect φ [-] used for geometries without a function of their own.</summary>
    public double ConstantEndEffect { get; }

    /// <summary>
    /// True for the Fann 35 combinations R1B1, R1B2 and R1B5, recognised by their dimensions. <see cref="EndEffect"/> then depends on the
    /// fluid and the speed; otherwise it is <see cref="ConstantEndEffect"/>.
    /// </summary>
    public bool HasEndEffectFunction => endEffectFunction != null;

    private double SquaredRadiusRatio => BobRadius / RotorRadius * (BobRadius / RotorRadius);

    /// <summary>Shear rate at the bob [1/s] for a Newtonian fluid at the angular speed Ω: 2Ω/(1 − (r₁/r₂)²).</summary>
    public double NewtonianShearRate(double angularSpeed) => 2.0 * angularSpeed / (1.0 - SquaredRadiusRatio);

    /// <summary>Angular speed Ω [rad/s] at which a Newtonian fluid has the given shear rate at the bob.</summary>
    public double AngularSpeedOfNewtonianShearRate(double shearRate) => 0.5 * shearRate * (1.0 - SquaredRadiusRatio);

    /// <summary>
    /// Shear stress at the bob [Pa] from the torque: T/(2π·r₁²·L·(1 + φ)). φ is the whole end effect. A stress or torque that has already
    /// been corrected by another factor, such as 1.064, must first have that factor removed.
    /// </summary>
    public double ShearStress(double torque, double endEffect) =>
        torque / (2.0 * Math.PI * BobRadius * BobRadius * BobLength * (1.0 + endEffect));

    /// <summary>Torque on the bob [N·m] from the shear stress at the bob and the end effect φ, the inverse of <see cref="ShearStress"/>.</summary>
    public double Torque(double shearStress, double endEffect) =>
        shearStress * 2.0 * Math.PI * BobRadius * BobRadius * BobLength * (1.0 + endEffect);

    /// <summary>
    /// Shear rate at the bob [1/s] for the law at the angular speed Ω &gt; 0.
    /// <para>
    /// The stress falls as 1/r² across the gap, so Ω = ½∫γ̇(τ)/τ dτ from the stress at the rotor, or the yield stress when part of the gap
    /// is unyielded, to the stress at the bob (Krieger and Elrod 1953; Skadsem and Saasen 2019). The equation is solved for the shear
    /// rate at the bob. For a power law it has the closed form 2Ω/(n(1 − (r₁/r₂)^(2/n))).
    /// </para>
    /// </summary>
    public double ShearRate(HerschelBulkleyLaw law, double angularSpeed)
    {
        ArgumentNullException.ThrowIfNull(law);
        RequirePositive(angularSpeed, nameof(angularSpeed));
        double n = law.FlowBehaviourIndex;
        if (law.YieldStress == 0.0)
        {
            return 2.0 * angularSpeed / (n * (1.0 - Math.Pow(SquaredRadiusRatio, 1.0 / n)));
        }

        // Newton in ln γ̇b for ln Ω, which is nearly linear, inside a bracket that closes around the root
        double target = Math.Log(angularSpeed);
        double low = double.NegativeInfinity;
        double high = double.PositiveInfinity;
        double logRate = Math.Log(NewtonianShearRate(angularSpeed));
        for (int iteration = 0; iteration < MaximumIterations; iteration++)
        {
            var (logSpeed, slope) = LogAngularSpeed(law, logRate);
            double error = logSpeed - target;
            if (error > 0.0)
            {
                high = logRate;
            }
            else
            {
                low = logRate;
            }
            double next = logRate - error / slope;
            if (!(next > low && next < high))
            {
                next = double.IsInfinity(low) ? high - 1.0 : double.IsInfinity(high) ? low + 1.0 : 0.5 * (low + high);
            }
            double step = next - logRate;
            logRate = next;
            if (Math.Abs(step) < ShearRateTolerance)
            {
                break;
            }
        }
        return Math.Exp(logRate);
    }

    /// <summary>
    /// End effect φ [-] for the law at the angular speed Ω &gt; 0: the torque on the two ends of the bob relative to the torque on its
    /// cylindrical part. It is the whole end effect, and replaces the usual constant 0.064 of the Fann 35.
    /// <para>
    /// For R1B1, R1B2 and R1B5 it is the function that Lac and Parry (2017) fitted to flow simulations at low Reynolds number,
    /// φ = φ∞ + (φ₀ − φ∞)/(1 + (B/B₀)^q), where B = τy/(K·Ωⁿ) is the Bingham number, φ₀ = φ∞₂·e^(−k·n) and B₀ = (α·n² + β)². For R1B1
    /// it runs from 0.10 for a Newtonian fluid to 0.27 when the yield stress dominates. Inertia, which it leaves out, adds up to about
    /// 0.02 for n ≥ 0.5 and 0.04 for n = 0.2 up to a Reynolds number of 250.
    /// </para>
    /// </summary>
    public double EndEffect(HerschelBulkleyLaw law, double angularSpeed)
    {
        ArgumentNullException.ThrowIfNull(law);
        RequirePositive(angularSpeed, nameof(angularSpeed));
        return endEffectFunction?.Evaluate(law, angularSpeed) ?? ConstantEndEffect;
    }

    /// <summary>Torque on the bob [N·m] that the law gives at the angular speed Ω &gt; 0, with the end effect of <see cref="EndEffect"/>.</summary>
    public double Torque(HerschelBulkleyLaw law, double angularSpeed) =>
        Torque(law.ShearStress(ShearRate(law, angularSpeed)), EndEffect(law, angularSpeed));

    /// <summary>
    /// ln Ω and its derivative with respect to ln γ̇b. With the excess stress s = τ − τy relative to its value sb at the bob, z = s/sb,
    /// Ω = ½·γ̇b·∫z^(1/n)/(z + τy/sb) dz from its value at the rotor, or 0, to 1. The relative excess avoids cancellation when the stress
    /// is close to the yield stress, and overflow for small n.
    /// </summary>
    private (double LogSpeed, double Slope) LogAngularSpeed(HerschelBulkleyLaw law, double logRate)
    {
        double n = law.FlowBehaviourIndex;
        double m = 1.0 / n;
        double excess = law.Consistency * Math.Exp(n * logRate);
        double yieldRatio = law.YieldStress / excess;
        double rotorExcess = Math.Max(0.0, SquaredRadiusRatio * (1.0 + yieldRatio) - yieldRatio);
        // z = t² makes the integrand smooth at z = 0 also for n > 1
        double integral = Quadrature.Integrate(t => 2.0 * Math.Pow(t, 2.0 * m + 1.0) / (t * t + yieldRatio),
            Math.Sqrt(rotorExcess), 1.0, QuadratureTolerance);
        double rotorRateRatio = Math.Pow(rotorExcess, m);
        double slope = n * (1.0 - rotorRateRatio) / ((1.0 + yieldRatio) * integral);
        return (Math.Log(0.5 * integral) + logRate, slope);
    }

    private static void RequirePositive(double value, string name)
    {
        if (!(value > 0.0) || double.IsInfinity(value))
        {
            throw new ArgumentOutOfRangeException(name, value, "The value must be positive and finite.");
        }
    }

    /// <summary>The end-effect function of Lac and Parry (2017) with the constants of one bob in the Fann rotor R1.</summary>
    private sealed record EndEffectFunction(
        double BobRadius, double PhiInfinity, double PhiInfinity2, double K, double Alpha, double Beta, double Q)
    {
        internal static EndEffectFunction B1 { get; } = new(0.017245, 0.2693, 0.2693, 1.007, 2.12, 0.9136, 1.195);

        internal static EndEffectFunction B2 { get; } = new(0.012276, 0.225, 0.198, 0.05, 12.48, 7.576, 1.094);

        internal static EndEffectFunction B5 { get; } = new(0.015987, 0.2537, 0.2537, 0.5555, 0.99, 0.8478, 1.269);

        internal static EndEffectFunction[] All { get; } = { B1, B2, B5 };

        internal double Evaluate(HerschelBulkleyLaw law, double angularSpeed)
        {
            double n = law.FlowBehaviourIndex;
            double binghamNumber = law.YieldStress / (law.Consistency * Math.Pow(angularSpeed, n));
            double scale = Math.Pow(Alpha * n * n + Beta, 2.0);
            double phiZero = PhiInfinity2 * Math.Exp(-K * n);
            return PhiInfinity + (phiZero - PhiInfinity) / (1.0 + Math.Pow(binghamNumber / scale, Q));
        }
    }
}

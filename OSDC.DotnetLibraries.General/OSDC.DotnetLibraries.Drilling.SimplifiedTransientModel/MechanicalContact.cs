namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    public enum MechanicalFrictionModel
    {
        RegularizedKineticCoulomb,
        StaticKineticStribeck
    }

    public enum MechanicalDynamicsMode
    {
        Transient,
        SteadyState,
        Disabled
    }

    /// <summary>
    /// Numerical and physical controls for axial and torsional mechanics. Speeds are in m/s,
    /// time is in s, and damping ratios and the Coulomb coefficient are dimensionless.
    /// </summary>
    public sealed record MechanicalOptions(
        double CoulombFrictionCoefficient,
        double AxialRegularizationSpeed,
        double TangentialRegularizationSpeed,
        double SlipSpeedFloor,
        double AxialModalDampingRatio,
        double TorsionalModalDampingRatio,
        int MaximumNonlinearIterations = 20,
        double NonlinearVelocityTolerance = 1.0e-8,
        MechanicalFrictionModel FrictionModel = MechanicalFrictionModel.RegularizedKineticCoulomb,
        double StaticFrictionCoefficient = 0.30,
        double StaticVelocityThreshold = 1.0e-4,
        double StribeckCriticalSlipSpeed = 1.0e-2,
        MechanicalDynamicsMode DynamicsMode = MechanicalDynamicsMode.Transient)
    {
        public static MechanicalOptions Default { get; } = new(
            0.20,
            1.0e-4,
            1.0e-3,
            1.0e-12,
            0.01,
            0.01);

        public ValidationResult Validate()
        {
            ValidationResult result = new();
            if (!ValidationNumbers.IsFinite(CoulombFrictionCoefficient) || CoulombFrictionCoefficient < 0.0)
            {
                result.AddError("MECHANICS_COULOMB_COEFFICIENT", "The common Coulomb coefficient must be finite and nonnegative.");
            }
            if (!Enum.IsDefined(FrictionModel))
            {
                result.AddError("MECHANICS_FRICTION_MODEL", "The mechanical friction model is not supported.");
            }
            if (!Enum.IsDefined(DynamicsMode))
            {
                result.AddError("MECHANICS_DYNAMICS_MODE", "The mechanical dynamics mode is not supported.");
            }
            if (!ValidationNumbers.IsFinite(StaticFrictionCoefficient) || StaticFrictionCoefficient < 0.0 ||
                (FrictionModel == MechanicalFrictionModel.StaticKineticStribeck &&
                 StaticFrictionCoefficient < CoulombFrictionCoefficient))
            {
                result.AddError("MECHANICS_STATIC_FRICTION_COEFFICIENT",
                    "The static friction coefficient must be finite and nonnegative, and for the Stribeck model it must be at least the kinetic Coulomb coefficient.");
            }
            if (!ValidationNumbers.IsFinite(StaticVelocityThreshold) || StaticVelocityThreshold <= 0.0 ||
                !ValidationNumbers.IsFinite(StribeckCriticalSlipSpeed) || StribeckCriticalSlipSpeed <= 0.0)
            {
                result.AddError("MECHANICS_STRIBECK_SPEEDS",
                    "The static velocity threshold and Stribeck critical slip speed must be finite and positive in m/s.");
            }
            if (!ValidationNumbers.IsFinite(AxialRegularizationSpeed) || AxialRegularizationSpeed <= 0.0 ||
                !ValidationNumbers.IsFinite(TangentialRegularizationSpeed) || TangentialRegularizationSpeed <= 0.0 ||
                !ValidationNumbers.IsFinite(SlipSpeedFloor) || SlipSpeedFloor <= 0.0 ||
                SlipSpeedFloor >= System.Math.Min(AxialRegularizationSpeed, TangentialRegularizationSpeed))
            {
                result.AddError("MECHANICS_FRICTION_REGULARIZATION", "Regularization speeds must be positive and the slip-speed floor must be smaller than both, in m/s.");
            }
            if (!IsDampingRatio(AxialModalDampingRatio) || !IsDampingRatio(TorsionalModalDampingRatio))
            {
                result.AddError("MECHANICS_DAMPING_RATIO", "Axial and torsional modal damping ratios must be finite and in [0, 1).");
            }
            if (MaximumNonlinearIterations <= 0 ||
                !ValidationNumbers.IsFinite(NonlinearVelocityTolerance) || NonlinearVelocityTolerance <= 0.0)
            {
                result.AddError("MECHANICS_NONLINEAR_OPTIONS", "The nonlinear iteration count and velocity tolerance must be positive.");
            }
            return result;
        }

        private static bool IsDampingRatio(double value) => ValidationNumbers.IsFinite(value) && value >= 0.0 && value < 1.0;
    }

    /// <summary>
    /// Resultant contact contribution at one node: axial force in N and torque in N.m.
    /// </summary>
    public sealed record ContactFriction(double AxialForce, double Torque, double Regularization, double SlipSpeed);

    public sealed record StaticContactFriction(
        bool IsWithinStaticLimit,
        double AxialForce,
        double Torque,
        double CapacityUtilization);

    public static class CoulombContact
    {
        public static ContactFriction Evaluate(
            double axialVelocity,
            double angularVelocity,
            double contactRadius,
            double normalForce,
            MechanicalOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            if (normalForce <= 0.0 ||
                (options.CoulombFrictionCoefficient == 0.0 &&
                 (options.FrictionModel != MechanicalFrictionModel.StaticKineticStribeck ||
                  options.StaticFrictionCoefficient == 0.0)) ||
                (axialVelocity == 0.0 && angularVelocity == 0.0))
            {
                return new ContactFriction(0.0, 0.0, 0.0, 0.0);
            }

            double tangentialVelocity = contactRadius * angularVelocity;
            double slipSpeed = System.Math.Sqrt(axialVelocity * axialVelocity + tangentialVelocity * tangentialVelocity);
            double chi = System.Math.Sqrt(
                axialVelocity * axialVelocity / (options.AxialRegularizationSpeed * options.AxialRegularizationSpeed) +
                tangentialVelocity * tangentialVelocity / (options.TangentialRegularizationSpeed * options.TangentialRegularizationSpeed));
            double regularization = System.Math.Tanh(chi);
            double denominator = System.Math.Max(slipSpeed, options.SlipSpeedFloor);
            double coefficient = options.FrictionModel == MechanicalFrictionModel.StaticKineticStribeck
                ? StribeckCoefficient(slipSpeed, options)
                : options.CoulombFrictionCoefficient;
            double capacity = coefficient * normalForce * regularization;
            return new ContactFriction(
                -capacity * axialVelocity / denominator,
                -capacity * contactRadius * tangentialVelocity / denominator,
                regularization,
                slipSpeed);
        }

        /// <summary>
        /// Tests a coupled axial/torsional equilibrium demand against one shared static-friction capacity.
        /// The required torque is converted to a circumferential force at the contact radius.
        /// </summary>
        public static StaticContactFriction EvaluateStaticDemand(
            double requiredAxialForce,
            double requiredTorque,
            double contactRadius,
            double normalForce,
            MechanicalOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            double capacity = options.StaticFrictionCoefficient * System.Math.Max(0.0, normalForce);
            double circumferentialDemand = contactRadius > 0.0
                ? requiredTorque / contactRadius
                : (requiredTorque == 0.0 ? 0.0 : double.PositiveInfinity);
            double resultantDemand = System.Math.Sqrt(
                requiredAxialForce * requiredAxialForce + circumferentialDemand * circumferentialDemand);
            double utilization = capacity > 0.0
                ? resultantDemand / capacity
                : (resultantDemand == 0.0 ? 0.0 : double.PositiveInfinity);
            return new StaticContactFriction(
                utilization <= 1.0,
                requiredAxialForce,
                requiredTorque,
                utilization);
        }

        public static double StribeckCoefficient(double slipSpeed, MechanicalOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            double speed = System.Math.Max(0.0, slipSpeed);
            return options.CoulombFrictionCoefficient +
                (options.StaticFrictionCoefficient - options.CoulombFrictionCoefficient) *
                System.Math.Exp(-speed / options.StribeckCriticalSlipSpeed);
        }
    }

    public static class ConstrainedContactLoad
    {
        /// <summary>
        /// Calculates the contact normal load per unit length in N/m of a soft string on the borehole wall:
        /// the magnitude of the vector sum of the transverse weight and the tension-curvature load
        /// (Johancsik, Friesen and Dawson, 1984; Sheppard, Wick and Burgess, 1987).
        /// The measured depth increases downhole. Balancing a curved element gives
        /// N' = |T dt/ds + w (g - (g.t) t)|, with t the unit tangent, T the effective tension (negative in
        /// compression), w the submerged weight per length and g the downward unit vector. In the
        /// inclination and azimuth directions this is
        /// N' = sqrt((T kappaI - w sin(inc))^2 + (T kappaA)^2).
        /// A build (kappaI &gt; 0) under tension therefore relieves the low side, a drop adds to it.
        /// </summary>
        /// <param name="submergedWeight">Submerged weight per unit length in N/m (not multiplied by sin(inc)).</param>
        /// <param name="effectiveTension">Effective tension in N.</param>
        /// <param name="inclination">Inclination in rad.</param>
        /// <param name="inclinationCurvature">Signed rate of change of inclination with measured depth in rad/m.</param>
        /// <param name="azimuthCurvature">Signed rate of change of azimuth with measured depth multiplied by sin(inc) in rad/m.</param>
        public static double PerUnitLength(
            double submergedWeight,
            double effectiveTension,
            double inclination,
            double inclinationCurvature,
            double azimuthCurvature)
        {
            double inPlane = effectiveTension * inclinationCurvature - submergedWeight * System.Math.Sin(inclination);
            double outOfPlane = effectiveTension * azimuthCurvature;
            return System.Math.Sqrt(inPlane * inPlane + outOfPlane * outOfPlane);
        }
    }
}

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    /// <summary>Direction in which the bit can engage a fixed ledge.</summary>
    public enum LedgeDirection
    {
        Upward,
        Downward,
        Both
    }

    /// <summary>
    /// Mechanical-only representation of a ledge at a fixed measured depth. Contact stiffness is
    /// in N/m, damping is in N.s/m, erosion resistance is cutting energy in J, and the effective
    /// cutting radius converts contact force to rock-cutting torque in m.
    /// </summary>
    public sealed record LedgeIncidentOptions(
        double LocationMeasuredDepth,
        LedgeDirection Direction = LedgeDirection.Both,
        double ContactStiffness = 2.0e7,
        double ContactDamping = 1.0e5,
        double ErosionResistance = 2.5e5,
        double EffectiveCuttingRadius = 0.04,
        double DownwardCuttingEfficiency = 0.70,
        double UpwardCuttingEfficiency = 0.10,
        double InitialErodedFraction = 0.0)
    {
        public ValidationResult Validate(double bottomHoleDepth)
        {
            ValidationResult result = new();
            if (!Enum.IsDefined(Direction))
            {
                result.AddError("LEDGE_DIRECTION", "The ledge direction must be upward, downward, or both.");
            }
            if (!ValidationNumbers.IsFinite(LocationMeasuredDepth) || LocationMeasuredDepth <= 0.0 ||
                !ValidationNumbers.IsFinite(bottomHoleDepth) || LocationMeasuredDepth > bottomHoleDepth)
            {
                result.AddError("LEDGE_LOCATION",
                    "The ledge measured depth must be finite, positive, and no deeper than bottom-hole depth.");
            }
            if (!ValidationNumbers.IsFinite(ContactStiffness) || ContactStiffness <= 0.0 ||
                !ValidationNumbers.IsFinite(ContactDamping) || ContactDamping < 0.0)
            {
                result.AddError("LEDGE_CONTACT",
                    "Ledge contact stiffness must be positive and damping nonnegative in SI units.");
            }
            if (!ValidationNumbers.IsFinite(ErosionResistance) || ErosionResistance <= 0.0 ||
                !ValidationNumbers.IsFinite(EffectiveCuttingRadius) || EffectiveCuttingRadius <= 0.0)
            {
                result.AddError("LEDGE_EROSION",
                    "Ledge erosion resistance and effective cutting radius must be finite and positive.");
            }
            if (!ValidFraction(DownwardCuttingEfficiency) || !ValidFraction(UpwardCuttingEfficiency) ||
                !ValidationNumbers.IsFinite(InitialErodedFraction) ||
                InitialErodedFraction < 0.0 || InitialErodedFraction > 1.0)
            {
                result.AddError("LEDGE_EFFICIENCY",
                    "Cutting efficiencies must be in (0, 1] and the initial eroded fraction in [0, 1].");
            }
            return result;
        }

        private static bool ValidFraction(double value) =>
            ValidationNumbers.IsFinite(value) && value > 0.0 && value <= 1.0;
    }

    /// <summary>Accepted mechanical state of the ledge incident.</summary>
    public sealed record LedgeIncidentSnapshot(
        double Time,
        double LocationMeasuredDepth,
        LedgeDirection Direction,
        LedgeDirection? EngagedDirection,
        double RemainingErosionResistance,
        double ErodedFraction,
        double AxialContactForce,
        double CuttingTorque,
        double AccumulatedEffectiveCuttingWork)
    {
        public bool IsEngaged => EngagedDirection.HasValue;
        public bool IsEroded => RemainingErosionResistance <= 0.0;
    }

    internal sealed record LedgeIncidentState(
        double Time,
        LedgeDirection? EngagedDirection,
        double RemainingErosionResistance,
        double AccumulatedEffectiveCuttingWork,
        double AxialContactForce,
        double CuttingTorque,
        bool DownwardArmed,
        bool UpwardArmed);

    internal sealed record LedgeIncidentLoads(double AxialForce, double Torque);

    /// <summary>
    /// Stateful penalty-contact and irreversible erosion model. Positive axial force and velocity
    /// are downward. The model has no hydraulic output or dependency.
    /// </summary>
    internal sealed class LedgeIncidentModel
    {
        private const double DirectionTolerance = 1.0e-12;
        private readonly LedgeIncidentOptions options_;
        private LedgeIncidentState state_;

        public LedgeIncidentModel(LedgeIncidentOptions options, double initialBitDepth, double initialTime)
        {
            options_ = options ?? throw new ArgumentNullException(nameof(options));
            double remaining = options.ErosionResistance * (1.0 - options.InitialErodedFraction);
            state_ = new LedgeIncidentState(
                initialTime,
                null,
                remaining,
                options.ErosionResistance - remaining,
                0.0,
                0.0,
                initialBitDepth <= options.LocationMeasuredDepth,
                initialBitDepth >= options.LocationMeasuredDepth);
        }

        public LedgeIncidentSnapshot GetSnapshot()
        {
            double erodedFraction = 1.0 - state_.RemainingErosionResistance / options_.ErosionResistance;
            return new LedgeIncidentSnapshot(
                state_.Time,
                options_.LocationMeasuredDepth,
                options_.Direction,
                state_.EngagedDirection,
                state_.RemainingErosionResistance,
                System.Math.Clamp(erodedFraction, 0.0, 1.0),
                state_.AxialContactForce,
                state_.CuttingTorque,
                state_.AccumulatedEffectiveCuttingWork);
        }

        public object CaptureState() => state_ with { };

        public void RestoreState(object checkpoint)
        {
            if (checkpoint is not LedgeIncidentState state)
            {
                throw new ArgumentException("The ledge checkpoint has an incompatible type.", nameof(checkpoint));
            }
            state_ = state with { };
        }

        public void RebaseTime() => state_ = state_ with { Time = 0.0 };

        public LedgeIncidentLoads Advance(
            double timeStep,
            double bitDepth,
            double axialVelocity,
            double angularVelocity)
        {
            if (!ValidationNumbers.IsFinite(timeStep) || timeStep <= 0.0 ||
                !ValidationNumbers.IsFinite(bitDepth) ||
                !ValidationNumbers.IsFinite(axialVelocity) ||
                !ValidationNumbers.IsFinite(angularVelocity))
            {
                throw new ArgumentOutOfRangeException(nameof(timeStep),
                    "Ledge step inputs must be finite and the time step positive.");
            }

            if (state_.RemainingErosionResistance <= 0.0)
            {
                state_ = state_ with
                {
                    Time = state_.Time + timeStep,
                    EngagedDirection = null,
                    AxialContactForce = 0.0,
                    CuttingTorque = 0.0
                };
                return new LedgeIncidentLoads(0.0, 0.0);
            }

            bool downwardArmed = state_.DownwardArmed || bitDepth <= options_.LocationMeasuredDepth;
            bool upwardArmed = state_.UpwardArmed || bitDepth >= options_.LocationMeasuredDepth;
            LedgeDirection? engaged = state_.EngagedDirection;
            if (!engaged.HasValue)
            {
                if (AllowsDownward && downwardArmed &&
                    axialVelocity > DirectionTolerance && bitDepth >= options_.LocationMeasuredDepth)
                {
                    engaged = LedgeDirection.Downward;
                }
                else if (AllowsUpward && upwardArmed &&
                    axialVelocity < -DirectionTolerance && bitDepth <= options_.LocationMeasuredDepth)
                {
                    engaged = LedgeDirection.Upward;
                }
            }

            double penetration = engaged switch
            {
                LedgeDirection.Downward => System.Math.Max(0.0, bitDepth - options_.LocationMeasuredDepth),
                LedgeDirection.Upward => System.Math.Max(0.0, options_.LocationMeasuredDepth - bitDepth),
                _ => 0.0
            };
            double approachSpeed = engaged switch
            {
                LedgeDirection.Downward => System.Math.Max(0.0, axialVelocity),
                LedgeDirection.Upward => System.Math.Max(0.0, -axialVelocity),
                _ => 0.0
            };
            bool retreatedFromContact = engaged switch
            {
                LedgeDirection.Downward => bitDepth < options_.LocationMeasuredDepth - DirectionTolerance,
                LedgeDirection.Upward => bitDepth > options_.LocationMeasuredDepth + DirectionTolerance,
                _ => false
            };
            if (retreatedFromContact)
            {
                engaged = null;
            }

            double magnitude = engaged.HasValue
                ? options_.ContactStiffness * penetration + options_.ContactDamping * approachSpeed
                : 0.0;
            double axialForce = engaged switch
            {
                LedgeDirection.Downward => -magnitude,
                LedgeDirection.Upward => magnitude,
                _ => 0.0
            };
            double torque = magnitude > 0.0 && System.Math.Abs(angularVelocity) > DirectionTolerance
                ? -System.Math.Sign(angularVelocity) * options_.EffectiveCuttingRadius * magnitude
                : 0.0;
            double efficiency = engaged == LedgeDirection.Downward
                ? options_.DownwardCuttingEfficiency
                : options_.UpwardCuttingEfficiency;
            double effectiveWork = engaged.HasValue
                ? efficiency * System.Math.Abs(torque * angularVelocity) * timeStep
                : 0.0;
            double remainingResistance = System.Math.Max(0.0, state_.RemainingErosionResistance - effectiveWork);
            if (remainingResistance <= 0.0)
            {
                engaged = null;
            }

            state_ = new LedgeIncidentState(
                state_.Time + timeStep,
                engaged,
                remainingResistance,
                state_.AccumulatedEffectiveCuttingWork + effectiveWork,
                remainingResistance > 0.0 ? axialForce : 0.0,
                remainingResistance > 0.0 ? torque : 0.0,
                downwardArmed,
                upwardArmed);
            return new LedgeIncidentLoads(state_.AxialContactForce, state_.CuttingTorque);
        }

        private bool AllowsDownward =>
            options_.Direction is LedgeDirection.Downward or LedgeDirection.Both;

        private bool AllowsUpward =>
            options_.Direction is LedgeDirection.Upward or LedgeDirection.Both;
    }
}

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    public enum BitRockModelKind
    {
        Mse,
        DetournayStribeck
    }

    public enum DetournayDrillingPhase
    {
        NotApplicable,
        PhaseI,
        PhaseII
    }

    /// <summary>
    /// Confined compressive strength at a measured depth, in Pa and m.
    /// </summary>
    public sealed record FormationStrengthPoint(double MeasuredDepth, double ConfinedCompressiveStrength);

    public sealed class FormationStrengthProfile
    {
        private readonly FormationStrengthPoint[] points_;

        public FormationStrengthProfile(IEnumerable<FormationStrengthPoint> points)
        {
            points_ = (points ?? throw new ArgumentNullException(nameof(points))).ToArray();
            Points = Array.AsReadOnly(points_);
        }

        public IReadOnlyList<FormationStrengthPoint> Points { get; }

        public ValidationResult Validate()
        {
            ValidationResult result = new();
            if (points_.Length == 0)
            {
                result.AddError("FORMATION_STRENGTH_EMPTY", "At least one formation-strength point is required.");
                return result;
            }
            for (int index = 0; index < points_.Length; index++)
            {
                FormationStrengthPoint point = points_[index];
                if (!ValidationNumbers.IsFinite(point.MeasuredDepth) || point.MeasuredDepth < 0.0 ||
                    !ValidationNumbers.IsFinite(point.ConfinedCompressiveStrength) || point.ConfinedCompressiveStrength <= 0.0)
                {
                    result.AddError("FORMATION_STRENGTH_POINT", $"Formation-strength point {index} must contain finite nonnegative depth in m and positive strength in Pa.");
                    return result;
                }
                if (index > 0 && point.MeasuredDepth <= points_[index - 1].MeasuredDepth)
                {
                    result.AddError("FORMATION_STRENGTH_NONMONOTONIC", "Formation-strength measured depths must be strictly increasing.");
                    return result;
                }
            }
            return result;
        }

        public bool TryEvaluate(double measuredDepth, out double strength)
        {
            if (points_.Length == 0 || measuredDepth < points_[0].MeasuredDepth)
            {
                strength = double.NaN;
                return false;
            }
            // Drilling commonly progresses beyond the final sampled formation interval. In that
            // direction the last observed strength remains the best available local assumption.
            if (measuredDepth >= points_[^1].MeasuredDepth)
            {
                strength = points_[^1].ConfinedCompressiveStrength;
                return true;
            }
            if (points_.Length == 1 || measuredDepth == points_[0].MeasuredDepth)
            {
                strength = points_[0].ConfinedCompressiveStrength;
                return true;
            }
            int upper = Array.FindIndex(points_, point => point.MeasuredDepth >= measuredDepth);
            if (upper == 0)
            {
                strength = points_[0].ConfinedCompressiveStrength;
                return true;
            }
            if (points_[upper].MeasuredDepth == measuredDepth)
            {
                strength = points_[upper].ConfinedCompressiveStrength;
                return true;
            }
            FormationStrengthPoint lowerPoint = points_[upper - 1];
            FormationStrengthPoint upperPoint = points_[upper];
            double fraction = (measuredDepth - lowerPoint.MeasuredDepth) /
                (upperPoint.MeasuredDepth - lowerPoint.MeasuredDepth);
            strength = lowerPoint.ConfinedCompressiveStrength + fraction *
                (upperPoint.ConfinedCompressiveStrength - lowerPoint.ConfinedCompressiveStrength);
            return true;
        }
    }

    /// <summary>
    /// MSE bit-rock parameters in SI. The strength-decay coefficient is in 1/Pa,
    /// denominator margin in N, averaging window in s, and maximum ROP in m/s.
    /// </summary>
    public sealed record BitRockSpecification(
        double BitDiameter,
        double BitEfficiency,
        double ReferenceSlidingFrictionCoefficient,
        double StrengthDecayCoefficient,
        double MaximumRateOfPenetration,
        double DenominatorMargin,
        double AngularSpeedAveragingWindow,
        double ContactTolerance,
        FormationStrengthProfile FormationStrength,
        double MseToCcsFactor = 1.0)
    {
        public double BitArea => System.Math.PI * BitDiameter * BitDiameter / 4.0;

        public ValidationResult Validate()
        {
            ValidationResult result = new();
            if (!ValidationNumbers.IsFinite(BitDiameter) || BitDiameter <= 0.0)
            {
                result.AddError("BIT_ROCK_DIAMETER", "Bit diameter must be finite and positive in m.");
            }
            if (!ValidationNumbers.IsFinite(BitEfficiency) || BitEfficiency <= 0.0 || BitEfficiency > 1.0)
            {
                result.AddError("BIT_ROCK_EFFICIENCY", "Bit efficiency must be finite and in (0, 1].");
            }
            if (!ValidationNumbers.IsFinite(ReferenceSlidingFrictionCoefficient) || ReferenceSlidingFrictionCoefficient < 0.0 ||
                !ValidationNumbers.IsFinite(StrengthDecayCoefficient) || StrengthDecayCoefficient < 0.0)
            {
                result.AddError("BIT_ROCK_FRICTION", "Reference bit friction and its strength-decay coefficient must be finite and nonnegative.");
            }
            if (!ValidationNumbers.IsFinite(MseToCcsFactor) || MseToCcsFactor <= 0.0)
            {
                result.AddError("BIT_ROCK_MSE_CCS_FACTOR", "The MSE-to-CCS factor must be finite and positive.");
            }
            if (!ValidationNumbers.IsFinite(MaximumRateOfPenetration) || MaximumRateOfPenetration < 0.0 ||
                !ValidationNumbers.IsFinite(DenominatorMargin) || DenominatorMargin <= 0.0 ||
                !ValidationNumbers.IsFinite(AngularSpeedAveragingWindow) || AngularSpeedAveragingWindow <= 0.0 ||
                !ValidationNumbers.IsFinite(ContactTolerance) || ContactTolerance < 0.0)
            {
                result.AddError("BIT_ROCK_NUMERICAL_OPTIONS", "ROP limit, denominator margin, averaging window, and contact tolerance must be physically admissible SI values.");
            }
            if (FormationStrength == null)
            {
                result.AddError("BIT_ROCK_FORMATION_STRENGTH", "A formation-strength profile is required.");
            }
            else
            {
                result.Merge(FormationStrength.Validate());
            }
            return result;
        }
    }

    public sealed record BitRockSnapshot(
        double Time,
        bool IsOnBottom,
        double BitDepth,
        double BottomHoleDepth,
        double Clearance,
        double WeightOnBit,
        double TorqueOnBit,
        double ReactionAxialForce,
        double ReactionTorque,
        double BitAxialVelocity,
        double BitAngularVelocity,
        double AveragedPositiveAngularVelocity,
        double ConfinedCompressiveStrength,
        double SlidingFrictionCoefficient,
        double MechanicalSpecificEnergy,
        double RateOfPenetration,
        double GeneratedRockVolumeRate,
        double ProtectedDenominator,
        BitRockModelKind ModelKind = BitRockModelKind.Mse,
        DetournayDrillingPhase DetournayPhase = DetournayDrillingPhase.NotApplicable,
        double DepthOfCutPerRevolution = 0.0,
        double ScaledWeight = 0.0,
        double ScaledTorque = 0.0,
        double ScaledCuttingWeight = 0.0,
        double ScaledContactWeight = 0.0,
        double ScaledCuttingTorque = 0.0,
        double ScaledContactTorque = 0.0);

    public sealed record BitRockStepResult(BitRockSnapshot Snapshot, ValidationResult Validation)
    {
        public bool IsSuccess => Validation.IsValid;
    }

    public abstract class BitRockInteractionModel
    {
        public abstract double Time { get; }
        public abstract BitRockSnapshot GetSnapshot();
        public abstract BitRockStepResult Advance(
            double timeStep,
            double bitDepth,
            double bitAxialVelocity,
            double bitAngularVelocity,
            double weightOnBit);
        internal abstract object CaptureState();
        internal abstract BitRockStepResult AdvanceReleased(
            double timeStep, double bitDepth, double bitAxialVelocity, double bitAngularVelocity);
        internal abstract void RestoreState(object state);
        internal abstract void RebaseTime();
        internal abstract ValidationResult ApplySpecification(SimulationSpecification specification);
    }

    /// <summary>
    /// Stateful MSE bit-rock law. Static bit friction and reverse drilling are intentionally outside scope.
    /// </summary>
    public sealed class BitRockInteraction : BitRockInteractionModel
    {
        private BitRockSpecification specification_;
        private readonly LinkedList<AngularSpeedSample> angularHistory_ = new();
        private double angularDuration_;
        private double angularIntegral_;
        private double time_;
        private double bottomHoleDepth_;
        private BitRockSnapshot snapshot_;

        public BitRockInteraction(BitRockSpecification specification, double initialBottomHoleDepth)
            : this(specification, initialBottomHoleDepth, initialBottomHoleDepth)
        {
        }

        public BitRockInteraction(
            BitRockSpecification specification,
            double initialBitDepth,
            double initialBottomHoleDepth)
        {
            specification_ = specification ?? throw new ArgumentNullException(nameof(specification));
            ValidationResult validation = specification.Validate();
            if (!validation.IsValid)
            {
                throw new ArgumentException(string.Join(" ", validation.Issues.Select(issue => issue.Message)), nameof(specification));
            }
            if (!ValidationNumbers.IsFinite(initialBitDepth) || initialBitDepth < 0.0 ||
                !ValidationNumbers.IsFinite(initialBottomHoleDepth) || initialBottomHoleDepth < 0.0 ||
                initialBitDepth > initialBottomHoleDepth + specification.ContactTolerance)
            {
                throw new ArgumentOutOfRangeException(nameof(initialBitDepth), "Initial bit and bottom-hole depths must be finite, nonnegative, and ordered.");
            }
            bottomHoleDepth_ = initialBottomHoleDepth;
            snapshot_ = EmptySnapshot(initialBitDepth, initialBottomHoleDepth);
        }

        public BitRockSpecification Specification => specification_;
        public override double Time => time_;
        public override BitRockSnapshot GetSnapshot() => snapshot_;

        public override BitRockStepResult Advance(
            double timeStep,
            double bitDepth,
            double bitAxialVelocity,
            double bitAngularVelocity,
            double weightOnBit) =>
            AdvanceCore(timeStep, bitDepth, bitAxialVelocity, bitAngularVelocity, weightOnBit, released: false);

        internal override BitRockStepResult AdvanceReleased(
            double timeStep, double bitDepth, double bitAxialVelocity, double bitAngularVelocity) =>
            AdvanceCore(timeStep, bitDepth, bitAxialVelocity, bitAngularVelocity, 0.0, released: true);

        private BitRockStepResult AdvanceCore(
            double timeStep, double bitDepth, double bitAxialVelocity, double bitAngularVelocity,
            double weightOnBit, bool released)
        {
            ValidationResult validation = new();
            if (!ValidationNumbers.IsFinite(timeStep) || timeStep <= 0.0 ||
                !ValidationNumbers.IsFinite(bitDepth) || bitDepth < 0.0 ||
                !ValidationNumbers.IsFinite(bitAxialVelocity) ||
                !ValidationNumbers.IsFinite(bitAngularVelocity) ||
                !ValidationNumbers.IsFinite(weightOnBit) || weightOnBit < 0.0)
            {
                validation.AddError("BIT_ROCK_STEP_INPUT", "Bit-rock step inputs must be finite, with positive time and nonnegative depth and WOB in SI units.");
                return new BitRockStepResult(snapshot_, validation);
            }

            double clearance = bottomHoleDepth_ - bitDepth;
            bool onBottom = !released && clearance <= specification_.ContactTolerance;
            double strength = double.NaN;
            if (onBottom && !specification_.FormationStrength.TryEvaluate(bottomHoleDepth_, out strength))
            {
                validation.AddError("BIT_ROCK_STRENGTH_RANGE", "Bottom-hole depth is outside the configured formation-strength profile.");
                return new BitRockStepResult(snapshot_, validation);
            }

            AddAngularSpeed(timeStep, System.Math.Max(0.0, bitAngularVelocity));
            double averageAngularVelocity = angularDuration_ > 0.0 ? angularIntegral_ / angularDuration_ : 0.0;
            if (!onBottom)
            {
                time_ += timeStep;
                snapshot_ = new BitRockSnapshot(
                    time_, false, bitDepth, bottomHoleDepth_, clearance, 0.0, 0.0, 0.0, 0.0,
                    bitAxialVelocity, bitAngularVelocity, averageAngularVelocity,
                    double.NaN, 0.0, 0.0, 0.0, 0.0, double.NaN);
                return new BitRockStepResult(snapshot_, validation);
            }

            if (bitDepth > bottomHoleDepth_ + specification_.ContactTolerance)
            {
                validation.AddWarning("BIT_ROCK_PENETRATION", "Calculated bit depth penetrates the current bottom-hole depth beyond contact tolerance.");
            }
            strength *= specification_.MseToCcsFactor;
            double friction = specification_.ReferenceSlidingFrictionCoefficient *
                System.Math.Exp(-specification_.StrengthDecayCoefficient * strength);
            double torqueMagnitude = bitAngularVelocity == 0.0 ? 0.0 :
                friction * specification_.BitDiameter * weightOnBit;
            double rawDenominator = strength * specification_.BitArea / specification_.BitEfficiency - weightOnBit;
            double protectedDenominator = rawDenominator;
            if (rawDenominator < specification_.DenominatorMargin)
            {
                protectedDenominator = specification_.DenominatorMargin;
                validation.AddWarning("BIT_ROCK_DENOMINATOR_PROTECTION", "The MSE ROP denominator was raised to its configured positive margin.");
            }
            double drillingAngularVelocity = bitAngularVelocity > 0.0 ? averageAngularVelocity : 0.0;
            double rateOfPenetration = friction * specification_.BitDiameter * weightOnBit *
                drillingAngularVelocity / protectedDenominator;
            if (rateOfPenetration > specification_.MaximumRateOfPenetration)
            {
                rateOfPenetration = specification_.MaximumRateOfPenetration;
                validation.AddWarning("BIT_ROCK_ROP_CLAMP", "Calculated ROP was limited to the configured nonnegative maximum.");
            }
            rateOfPenetration = System.Math.Max(0.0, rateOfPenetration);
            double mechanicalSpecificEnergy = rateOfPenetration > 0.0
                ? torqueMagnitude * drillingAngularVelocity / (rateOfPenetration * specification_.BitArea) +
                    weightOnBit / specification_.BitArea
                : 0.0;
            double advance = rateOfPenetration * timeStep;
            bottomHoleDepth_ += advance;
            double updatedBitDepth = bitDepth + advance;
            time_ += timeStep;
            double torqueSign = System.Math.Sign(bitAngularVelocity);
            snapshot_ = new BitRockSnapshot(
                time_,
                true,
                updatedBitDepth,
                bottomHoleDepth_,
                bottomHoleDepth_ - updatedBitDepth,
                weightOnBit,
                torqueMagnitude,
                -weightOnBit,
                -torqueSign * torqueMagnitude,
                rateOfPenetration,
                bitAngularVelocity,
                averageAngularVelocity,
                strength,
                friction,
                mechanicalSpecificEnergy,
                rateOfPenetration,
                specification_.BitArea * rateOfPenetration,
                protectedDenominator);
            return new BitRockStepResult(snapshot_, validation);
        }

        internal override object CaptureState()
        {
            return new StateCheckpoint(
                angularHistory_.Select(sample => sample with { }).ToArray(),
                angularDuration_, angularIntegral_, time_, bottomHoleDepth_, snapshot_);
        }

        internal override void RestoreState(object state)
        {
            if (state is not StateCheckpoint checkpoint)
            {
                throw new ArgumentException("State checkpoint belongs to a different bit-rock model.", nameof(state));
            }
            angularHistory_.Clear();
            foreach (AngularSpeedSample sample in checkpoint.AngularHistory)
            {
                angularHistory_.AddLast(sample);
            }
            angularDuration_ = checkpoint.AngularDuration;
            angularIntegral_ = checkpoint.AngularIntegral;
            time_ = checkpoint.Time;
            bottomHoleDepth_ = checkpoint.BottomHoleDepth;
            snapshot_ = checkpoint.Snapshot;
        }

        internal override void RebaseTime()
        {
            time_ = 0.0;
            snapshot_ = snapshot_ with { Time = 0.0 };
        }

        internal override ValidationResult ApplySpecification(SimulationSpecification specification)
        {
            ArgumentNullException.ThrowIfNull(specification);
            ValidationResult validation = new();
            if (specification.BitRock == null || specification.DetournayBitRock != null)
            {
                validation.AddError("CALIBRATION_BIT_MODEL", "An MSE simulator requires an MSE calibration.");
                return validation;
            }
            validation.Merge(specification.BitRock.Validate());
            if (validation.IsValid)
            {
                specification_ = specification.BitRock;
            }
            return validation;
        }

        private void AddAngularSpeed(double duration, double angularSpeed)
        {
            double window = specification_.AngularSpeedAveragingWindow;
            if (duration >= window)
            {
                angularHistory_.Clear();
                angularHistory_.AddLast(new AngularSpeedSample(window, angularSpeed));
                angularDuration_ = window;
                angularIntegral_ = window * angularSpeed;
                return;
            }
            angularHistory_.AddLast(new AngularSpeedSample(duration, angularSpeed));
            angularDuration_ += duration;
            angularIntegral_ += duration * angularSpeed;
            while (angularDuration_ > window && angularHistory_.First != null)
            {
                AngularSpeedSample first = angularHistory_.First.Value;
                double excess = angularDuration_ - window;
                if (first.Duration <= excess)
                {
                    angularHistory_.RemoveFirst();
                    angularDuration_ -= first.Duration;
                    angularIntegral_ -= first.Duration * first.AngularSpeed;
                }
                else
                {
                    angularHistory_.First.Value = first with { Duration = first.Duration - excess };
                    angularDuration_ -= excess;
                    angularIntegral_ -= excess * first.AngularSpeed;
                }
            }
        }

        private BitRockSnapshot EmptySnapshot(double bitDepth, double bottomHoleDepth)
        {
            return new BitRockSnapshot(0.0, bottomHoleDepth - bitDepth <= specification_.ContactTolerance,
                bitDepth, bottomHoleDepth, bottomHoleDepth - bitDepth,
                0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, double.NaN, 0.0, 0.0, 0.0, 0.0, double.NaN);
        }

        private sealed record AngularSpeedSample(double Duration, double AngularSpeed);

        private sealed record StateCheckpoint(
            AngularSpeedSample[] AngularHistory,
            double AngularDuration,
            double AngularIntegral,
            double Time,
            double BottomHoleDepth,
            BitRockSnapshot Snapshot);
    }
}

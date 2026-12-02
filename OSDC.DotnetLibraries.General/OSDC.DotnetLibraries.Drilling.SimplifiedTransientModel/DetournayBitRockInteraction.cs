namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    /// <summary>
    /// SI parameters for the phase-I/phase-II Detournay drag-bit response with a Stribeck wear-flat law.
    /// Intrinsic specific energy and contact strength are in Pa; lengths are in m; angular speeds are in rad/s.
    /// </summary>
    public sealed record DetournayBitRockSpecification(
        double BitDiameter,
        double InnerRadiusRatio,
        double IntrinsicSpecificEnergy,
        double CuttingWeightCoefficient,
        double ContactLengthRate,
        double CharacteristicContactLength,
        double ContactStrength,
        double BitConstant,
        double StaticFrictionCoefficient,
        double KineticFrictionCoefficient,
        double StribeckAngularVelocity,
        double StribeckExponent,
        double ViscousFrictionCoefficient,
        double AngularRegularizationSpeed,
        double MaximumDepthOfCutPerRevolution,
        double MaximumRateOfPenetration,
        double AngularSpeedAveragingWindow,
        double ContactTolerance)
    {
        public double BitRadius => 0.5 * BitDiameter;
        public double BitArea => System.Math.PI * BitDiameter * BitDiameter / 4.0;
        public double PhaseOneDrillingStrength =>
            CuttingWeightCoefficient * IntrinsicSpecificEnergy + ContactLengthRate * ContactStrength;
        public double PhaseTransitionDepthOfCut => CharacteristicContactLength / ContactLengthRate;
        public double PhaseTransitionScaledWeight => PhaseOneDrillingStrength * PhaseTransitionDepthOfCut;

        public ValidationResult Validate()
        {
            ValidationResult result = new();
            if (!ValidationNumbers.IsFinite(BitDiameter) || BitDiameter <= 0.0 ||
                !ValidationNumbers.IsFinite(InnerRadiusRatio) || InnerRadiusRatio < 0.0 || InnerRadiusRatio >= 1.0)
            {
                result.AddError("DETOURNAY_GEOMETRY", "Bit diameter must be positive in m and inner-radius ratio must be in [0, 1).");
            }
            if (!ValidationNumbers.IsFinite(IntrinsicSpecificEnergy) || IntrinsicSpecificEnergy <= 0.0 ||
                !ValidationNumbers.IsFinite(CuttingWeightCoefficient) || CuttingWeightCoefficient <= 0.0 ||
                !ValidationNumbers.IsFinite(ContactLengthRate) || ContactLengthRate <= 0.0 ||
                !ValidationNumbers.IsFinite(CharacteristicContactLength) || CharacteristicContactLength <= 0.0 ||
                !ValidationNumbers.IsFinite(ContactStrength) || ContactStrength <= 0.0 ||
                !ValidationNumbers.IsFinite(BitConstant) || BitConstant <= 0.0)
            {
                result.AddError("DETOURNAY_PARAMETERS", "Detournay cutting, contact, and bit parameters must be finite and positive SI values.");
            }
            if (!ValidationNumbers.IsFinite(StaticFrictionCoefficient) || StaticFrictionCoefficient < 0.0 ||
                !ValidationNumbers.IsFinite(KineticFrictionCoefficient) || KineticFrictionCoefficient < 0.0 ||
                StaticFrictionCoefficient < KineticFrictionCoefficient ||
                !ValidationNumbers.IsFinite(StribeckAngularVelocity) || StribeckAngularVelocity <= 0.0 ||
                !ValidationNumbers.IsFinite(StribeckExponent) || StribeckExponent <= 0.0 ||
                !ValidationNumbers.IsFinite(ViscousFrictionCoefficient) || ViscousFrictionCoefficient < 0.0 ||
                !ValidationNumbers.IsFinite(AngularRegularizationSpeed) || AngularRegularizationSpeed <= 0.0)
            {
                result.AddError("DETOURNAY_STRIBECK", "Stribeck coefficients must be finite and nonnegative, static friction must not be below kinetic friction, and characteristic speeds and exponent must be positive.");
            }
            if (!ValidationNumbers.IsFinite(MaximumDepthOfCutPerRevolution) ||
                MaximumDepthOfCutPerRevolution < PhaseTransitionDepthOfCut ||
                !ValidationNumbers.IsFinite(MaximumRateOfPenetration) || MaximumRateOfPenetration < 0.0 ||
                !ValidationNumbers.IsFinite(AngularSpeedAveragingWindow) || AngularSpeedAveragingWindow <= 0.0 ||
                !ValidationNumbers.IsFinite(ContactTolerance) || ContactTolerance < 0.0)
            {
                result.AddError("DETOURNAY_NUMERICAL_OPTIONS", "The phase-III onset depth must be at or above the phase-I/II transition; ROP limit, averaging window, and contact tolerance must be physically admissible SI values.");
            }
            return result;
        }
    }

    /// <summary>
    /// Stateful normal-mode Detournay phase-I/phase-II drag-bit law. The contact torque uses a regularized Stribeck curve.
    /// </summary>
    public sealed class DetournayBitRockInteraction : BitRockInteractionModel
    {
        private DetournayBitRockSpecification specification_;
        private readonly LinkedList<AngularSpeedSample> angularHistory_ = new();
        private double angularDuration_;
        private double angularIntegral_;
        private double time_;
        private double bottomHoleDepth_;
        private BitRockSnapshot snapshot_;

        public DetournayBitRockInteraction(
            DetournayBitRockSpecification specification,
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

        public DetournayBitRockSpecification Specification => specification_;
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
                validation.AddError("DETOURNAY_STEP_INPUT", "Detournay step inputs must be finite, with positive time and nonnegative depth and WOB in SI units.");
                return new BitRockStepResult(snapshot_, validation);
            }

            double clearance = bottomHoleDepth_ - bitDepth;
            bool onBottom = !released && clearance <= specification_.ContactTolerance;
            AddAngularSpeed(timeStep, System.Math.Max(0.0, bitAngularVelocity));
            double averageAngularVelocity = angularDuration_ > 0.0 ? angularIntegral_ / angularDuration_ : 0.0;
            if (!onBottom)
            {
                time_ += timeStep;
                snapshot_ = new BitRockSnapshot(
                    time_, false, bitDepth, bottomHoleDepth_, clearance, 0.0, 0.0, 0.0, 0.0,
                    bitAxialVelocity, bitAngularVelocity, averageAngularVelocity,
                    double.NaN, 0.0, 0.0, 0.0, 0.0, double.NaN,
                    BitRockModelKind.DetournayStribeck);
                return new BitRockStepResult(snapshot_, validation);
            }

            if (bitDepth > bottomHoleDepth_ + specification_.ContactTolerance)
            {
                validation.AddWarning("DETOURNAY_PENETRATION", "Calculated bit depth penetrates the current bottom-hole depth beyond contact tolerance.");
            }

            double radius = specification_.BitRadius;
            double innerRatio = specification_.InnerRadiusRatio;
            double scaledWeight = weightOnBit / (radius * (1.0 - innerRatio));
            double transitionWeight = specification_.PhaseTransitionScaledWeight;
            DetournayDrillingPhase phase;
            double depthOfCut;
            double contactWeight;
            if (scaledWeight <= transitionWeight)
            {
                phase = DetournayDrillingPhase.PhaseI;
                depthOfCut = scaledWeight / specification_.PhaseOneDrillingStrength;
                contactWeight = specification_.ContactLengthRate * specification_.ContactStrength * depthOfCut;
            }
            else
            {
                phase = DetournayDrillingPhase.PhaseII;
                contactWeight = specification_.CharacteristicContactLength * specification_.ContactStrength;
                depthOfCut = (scaledWeight - contactWeight) /
                    (specification_.CuttingWeightCoefficient * specification_.IntrinsicSpecificEnergy);
            }
            depthOfCut = System.Math.Max(0.0, depthOfCut);
            if (depthOfCut > specification_.MaximumDepthOfCutPerRevolution)
            {
                depthOfCut = specification_.MaximumDepthOfCutPerRevolution;
                validation.AddWarning("DETOURNAY_DEPTH_OF_CUT_CLAMP", "Depth of cut per revolution was limited to the configured phase-I/phase-II range.");
            }

            double cuttingWeight = specification_.CuttingWeightCoefficient *
                specification_.IntrinsicSpecificEnergy * depthOfCut;
            double cuttingTorque = specification_.IntrinsicSpecificEnergy * depthOfCut;
            double absoluteAngularVelocity = System.Math.Abs(bitAngularVelocity);
            double stribeckRatio = absoluteAngularVelocity / specification_.StribeckAngularVelocity;
            double friction = specification_.KineticFrictionCoefficient +
                (specification_.StaticFrictionCoefficient - specification_.KineticFrictionCoefficient) *
                System.Math.Exp(-System.Math.Pow(stribeckRatio, specification_.StribeckExponent)) +
                specification_.ViscousFrictionCoefficient * absoluteAngularVelocity;
            double contactTorque = friction * specification_.BitConstant * contactWeight;
            double scaledTorque = cuttingTorque + contactTorque;
            double torqueMagnitude = 0.5 * scaledTorque * radius * radius * (1.0 - innerRatio * innerRatio);
            double torqueRegularization = System.Math.Tanh(bitAngularVelocity / specification_.AngularRegularizationSpeed);
            double drillingAngularVelocity = bitAngularVelocity > 0.0 ? averageAngularVelocity : 0.0;
            double rateOfPenetration = depthOfCut * drillingAngularVelocity / (2.0 * System.Math.PI);
            if (rateOfPenetration > specification_.MaximumRateOfPenetration)
            {
                rateOfPenetration = specification_.MaximumRateOfPenetration;
                validation.AddWarning("DETOURNAY_ROP_CLAMP", "Calculated ROP was limited to the configured nonnegative maximum.");
            }
            rateOfPenetration = System.Math.Max(0.0, rateOfPenetration);
            double effectiveTorque = System.Math.Abs(torqueRegularization) * torqueMagnitude;
            double mechanicalSpecificEnergy = rateOfPenetration > 0.0
                ? effectiveTorque * drillingAngularVelocity / (rateOfPenetration * specification_.BitArea) +
                    weightOnBit / specification_.BitArea
                : 0.0;
            double advance = rateOfPenetration * timeStep;
            bottomHoleDepth_ += advance;
            double updatedBitDepth = bitDepth + advance;
            time_ += timeStep;
            snapshot_ = new BitRockSnapshot(
                time_, true, updatedBitDepth, bottomHoleDepth_, bottomHoleDepth_ - updatedBitDepth,
                weightOnBit, effectiveTorque, -weightOnBit, -torqueRegularization * torqueMagnitude,
                rateOfPenetration, bitAngularVelocity, averageAngularVelocity,
                double.NaN, friction, mechanicalSpecificEnergy, rateOfPenetration,
                specification_.BitArea * rateOfPenetration, double.NaN,
                BitRockModelKind.DetournayStribeck, phase, depthOfCut, scaledWeight, scaledTorque,
                cuttingWeight, contactWeight, cuttingTorque, contactTorque);
            return new BitRockStepResult(snapshot_, validation);
        }

        internal override object CaptureState() => new StateCheckpoint(
            angularHistory_.Select(sample => sample with { }).ToArray(),
            angularDuration_, angularIntegral_, time_, bottomHoleDepth_, snapshot_);

        internal override void RestoreState(object state)
        {
            if (state is not StateCheckpoint checkpoint)
            {
                throw new ArgumentException("State checkpoint belongs to a different Detournay bit-rock model.", nameof(state));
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
            if (specification.DetournayBitRock == null || specification.BitRock != null)
            {
                validation.AddError("CALIBRATION_BIT_MODEL", "A Detournay simulator requires a Detournay calibration.");
                return validation;
            }
            validation.Merge(specification.DetournayBitRock.Validate());
            if (validation.IsValid)
            {
                specification_ = specification.DetournayBitRock;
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

        private BitRockSnapshot EmptySnapshot(double bitDepth, double bottomHoleDepth) => new(
            0.0, bottomHoleDepth - bitDepth <= specification_.ContactTolerance,
            bitDepth, bottomHoleDepth, bottomHoleDepth - bitDepth,
            0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, double.NaN, 0.0, 0.0, 0.0, 0.0, double.NaN,
            BitRockModelKind.DetournayStribeck);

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

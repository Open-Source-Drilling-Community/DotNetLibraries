namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    public enum WarmUpPhase
    {
        InitialRest,
        FlowRamp,
        HydraulicDwell,
        RotationRamp,
        TorqueDwell,
        RotationStop,
        StoppedDwell,
        PickUp,
        PickUpOvertravel,
        SlackOffReturn,
        RestoreRotation,
        FinalDwell,
        Complete,
        Failed
    }

    /// <summary>
    /// Configurable off-bottom preconditioning sequence. Times are in s, axial speed in m/s,
    /// angular speed in rad/s, flow in m3/s, and displacement in m.
    /// </summary>
    public sealed record WarmUpSpecification(
        double RampDuration = 5.0,
        double HydraulicDwellWindow = 10.0,
        double TorqueDwellWindow = 10.0,
        double StoppedDwellWindow = 2.0,
        double HookLoadDwellWindow = 10.0,
        double FinalDwellWindow = 20.0,
        double MaximumDuration = 900.0,
        double PickUpAxialVelocity = -0.05,
        double SlackOffAxialVelocity = 0.05,
        double MinimumPickUpDisplacement = 0.10,
        double ReturnPositionTolerance = 1.0e-3,
        double RelativeTrendTolerance = 1.0e-3,
        double RelativePeakToPeakTolerance = 5.0e-3,
        double PickUpOvertravelFactor = 1.5,
        bool EnableHydraulicConditioning = true,
        bool EnableMechanicalConditioning = true)
    {
        public static WarmUpSpecification Default { get; } = new();

        public ValidationResult Validate()
        {
            ValidationResult result = new();
            double[] positive =
            {
                RampDuration, HydraulicDwellWindow, TorqueDwellWindow, StoppedDwellWindow,
                HookLoadDwellWindow, FinalDwellWindow, MaximumDuration,
                SlackOffAxialVelocity, MinimumPickUpDisplacement, ReturnPositionTolerance,
                RelativeTrendTolerance, RelativePeakToPeakTolerance
            };
            if (positive.Any(value => !ValidationNumbers.IsFinite(value) || value <= 0.0) ||
                !ValidationNumbers.IsFinite(PickUpAxialVelocity) || PickUpAxialVelocity >= 0.0 ||
                !ValidationNumbers.IsFinite(PickUpOvertravelFactor) || PickUpOvertravelFactor < 1.0 ||
                MaximumDuration <= RampDuration)
            {
                result.AddError("WARMUP_OPTIONS", "Warm-up durations, tolerances, speeds, displacement and overtravel factor are invalid SI values.");
            }
            return result;
        }
    }

    public sealed record WarmUpTargets(
        double ProductionInletFlowRate,
        double ProductionAngularVelocity,
        double ProductionAxialVelocity = 0.0);

    public sealed record WarmUpObservation(
        double TopForce,
        double TopTorque,
        double InletPressure,
        double InternalPressureAboveBit,
        double AnnularPressureAboveBit,
        double InletFlowRate,
        double OutletFlowRate);

    public sealed record WarmUpCommand(
        double TopAxialVelocity,
        double TopAngularVelocity,
        double InletFlowRate);

    public sealed record WarmUpStatus(
        WarmUpPhase Phase,
        WarmUpCommand Command,
        double ElapsedTime,
        double PhaseElapsedTime,
        double TopDisplacement,
        double? StablePickUpDisplacement,
        bool IsComplete,
        ValidationResult Validation);

    /// <summary>
    /// Boundary-command state machine for the agreed off-bottom flow, rotation, pick-up,
    /// overtravel, return, and final-dwell sequence. Calibration can consume its accepted plateaus separately.
    /// </summary>
    public sealed class WarmUpStateMachine
    {
        private readonly WarmUpSpecification options_;
        private readonly WarmUpTargets targets_;
        private readonly Queue<TimedObservation> dwell_ = new();
        private WarmUpPhase phase_ = WarmUpPhase.InitialRest;
        private double elapsed_;
        private double phaseElapsed_;
        private double topDisplacement_;
        private double? stablePickUpDisplacement_;
        private ValidationResult validation_ = new();

        public WarmUpStateMachine(WarmUpSpecification options, WarmUpTargets targets)
        {
            options_ = options ?? throw new ArgumentNullException(nameof(options));
            targets_ = targets ?? throw new ArgumentNullException(nameof(targets));
            validation_.Merge(options.Validate());
            if (!ValidationNumbers.IsFinite(targets.ProductionInletFlowRate) || targets.ProductionInletFlowRate < 0.0 ||
                !ValidationNumbers.IsFinite(targets.ProductionAngularVelocity) ||
                !ValidationNumbers.IsFinite(targets.ProductionAxialVelocity))
            {
                validation_.AddError("WARMUP_TARGETS", "Warm-up target speeds and flow must be finite, with nonnegative inlet flow in SI units.");
            }
            if (!validation_.IsValid)
            {
                phase_ = WarmUpPhase.Failed;
            }
            else
            {
                Transition(options_.EnableHydraulicConditioning
                    ? WarmUpPhase.FlowRamp
                    : options_.EnableMechanicalConditioning
                        ? WarmUpPhase.RotationRamp
                        : WarmUpPhase.FinalDwell);
            }
        }

        public WarmUpStatus GetStatus() => new(
            phase_, CurrentCommand(), elapsed_, phaseElapsed_, topDisplacement_, stablePickUpDisplacement_,
            phase_ == WarmUpPhase.Complete, validation_);

        public WarmUpStatus Observe(double timeStep, WarmUpObservation observation)
        {
            ArgumentNullException.ThrowIfNull(observation);
            if (phase_ is WarmUpPhase.Complete or WarmUpPhase.Failed)
            {
                return GetStatus();
            }
            if (!ValidationNumbers.IsFinite(timeStep) || timeStep <= 0.0 ||
                !AllFinite(observation))
            {
                validation_.AddError("WARMUP_OBSERVATION", "Warm-up time step and observed boundary values must be finite SI values.");
                phase_ = WarmUpPhase.Failed;
                return GetStatus();
            }

            WarmUpCommand applied = CurrentCommand();
            elapsed_ += timeStep;
            phaseElapsed_ += timeStep;
            topDisplacement_ += applied.TopAxialVelocity * timeStep;
            if (elapsed_ > options_.MaximumDuration)
            {
                validation_.AddError("WARMUP_TIMEOUT", "Warm-up exceeded its configured maximum duration.");
                phase_ = WarmUpPhase.Failed;
                return GetStatus();
            }

            switch (phase_)
            {
                case WarmUpPhase.FlowRamp when phaseElapsed_ >= options_.RampDuration:
                    Transition(WarmUpPhase.HydraulicDwell);
                    break;
                case WarmUpPhase.HydraulicDwell:
                    AddDwell(observation.InletPressure, observation.InternalPressureAboveBit,
                        observation.AnnularPressureAboveBit,
                        observation.InletFlowRate - observation.OutletFlowRate);
                    if (DwellIsStable(options_.HydraulicDwellWindow))
                    {
                        Transition(options_.EnableMechanicalConditioning
                            ? WarmUpPhase.RotationRamp
                            : WarmUpPhase.FinalDwell);
                    }
                    break;
                case WarmUpPhase.RotationRamp when phaseElapsed_ >= options_.RampDuration:
                    Transition(WarmUpPhase.TorqueDwell);
                    break;
                case WarmUpPhase.TorqueDwell:
                    AddDwell(observation.TopTorque);
                    if (DwellIsStable(options_.TorqueDwellWindow)) Transition(WarmUpPhase.RotationStop);
                    break;
                case WarmUpPhase.RotationStop when phaseElapsed_ >= options_.RampDuration:
                    Transition(WarmUpPhase.StoppedDwell);
                    break;
                case WarmUpPhase.StoppedDwell:
                    AddDwell(observation.TopTorque);
                    if (DwellIsStable(options_.StoppedDwellWindow)) Transition(WarmUpPhase.PickUp);
                    break;
                case WarmUpPhase.PickUp:
                    AddDwell(observation.TopForce);
                    if (-topDisplacement_ >= options_.MinimumPickUpDisplacement &&
                        DwellIsStable(options_.HookLoadDwellWindow))
                    {
                        stablePickUpDisplacement_ = -topDisplacement_;
                        Transition(WarmUpPhase.PickUpOvertravel);
                    }
                    break;
                case WarmUpPhase.PickUpOvertravel when
                    -topDisplacement_ >= options_.PickUpOvertravelFactor * stablePickUpDisplacement_!.Value:
                    Transition(WarmUpPhase.SlackOffReturn);
                    break;
                case WarmUpPhase.SlackOffReturn when topDisplacement_ >= -options_.ReturnPositionTolerance:
                    topDisplacement_ = 0.0;
                    Transition(WarmUpPhase.RestoreRotation);
                    break;
                case WarmUpPhase.RestoreRotation when phaseElapsed_ >= options_.RampDuration:
                    Transition(WarmUpPhase.FinalDwell);
                    break;
                case WarmUpPhase.FinalDwell:
                    AddDwell(observation.TopForce, observation.TopTorque, observation.InletPressure,
                        observation.InternalPressureAboveBit, observation.AnnularPressureAboveBit,
                        observation.InletFlowRate - observation.OutletFlowRate);
                    if (DwellIsStable(options_.FinalDwellWindow)) Transition(WarmUpPhase.Complete);
                    break;
            }
            return GetStatus();
        }

        private WarmUpCommand CurrentCommand()
        {
            double ramp = System.Math.Clamp(phaseElapsed_ / options_.RampDuration, 0.0, 1.0);
            return phase_ switch
            {
                WarmUpPhase.FlowRamp => new(0.0, 0.0, ramp * targets_.ProductionInletFlowRate),
                WarmUpPhase.HydraulicDwell => new(0.0, 0.0, targets_.ProductionInletFlowRate),
                WarmUpPhase.RotationRamp => new(0.0, ramp * targets_.ProductionAngularVelocity, targets_.ProductionInletFlowRate),
                WarmUpPhase.TorqueDwell => new(0.0, targets_.ProductionAngularVelocity, targets_.ProductionInletFlowRate),
                WarmUpPhase.RotationStop => new(0.0, (1.0 - ramp) * targets_.ProductionAngularVelocity, targets_.ProductionInletFlowRate),
                WarmUpPhase.StoppedDwell => new(0.0, 0.0, targets_.ProductionInletFlowRate),
                WarmUpPhase.PickUp or WarmUpPhase.PickUpOvertravel => new(options_.PickUpAxialVelocity, 0.0, targets_.ProductionInletFlowRate),
                WarmUpPhase.SlackOffReturn => new(options_.SlackOffAxialVelocity, 0.0, targets_.ProductionInletFlowRate),
                WarmUpPhase.RestoreRotation => new(0.0, ramp * targets_.ProductionAngularVelocity, targets_.ProductionInletFlowRate),
                WarmUpPhase.FinalDwell => new(targets_.ProductionAxialVelocity, targets_.ProductionAngularVelocity, targets_.ProductionInletFlowRate),
                WarmUpPhase.Complete => new(targets_.ProductionAxialVelocity, targets_.ProductionAngularVelocity, targets_.ProductionInletFlowRate),
                _ => new(0.0, 0.0, 0.0)
            };
        }

        private void Transition(WarmUpPhase next)
        {
            phase_ = next;
            phaseElapsed_ = 0.0;
            dwell_.Clear();
        }

        private void AddDwell(params double[] values)
        {
            dwell_.Enqueue(new TimedObservation(elapsed_, values));
        }

        private bool DwellIsStable(double window)
        {
            while (dwell_.Count > 0 && elapsed_ - dwell_.Peek().Time > window)
            {
                dwell_.Dequeue();
            }
            if (dwell_.Count < 2 || dwell_.Last().Time - dwell_.Peek().Time < window - 1.0e-9)
            {
                return false;
            }
            int width = dwell_.Peek().Values.Length;
            for (int index = 0; index < width; index++)
            {
                double first = dwell_.Peek().Values[index];
                double last = dwell_.Last().Values[index];
                double minimum = dwell_.Min(sample => sample.Values[index]);
                double maximum = dwell_.Max(sample => sample.Values[index]);
                double scale = System.Math.Max(System.Math.Max(System.Math.Abs(minimum), System.Math.Abs(maximum)), 1.0);
                if (System.Math.Abs(last - first) / scale > options_.RelativeTrendTolerance ||
                    (maximum - minimum) / scale > options_.RelativePeakToPeakTolerance)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool AllFinite(WarmUpObservation value) =>
            ValidationNumbers.IsFinite(value.TopForce) && ValidationNumbers.IsFinite(value.TopTorque) &&
            ValidationNumbers.IsFinite(value.InletPressure) && ValidationNumbers.IsFinite(value.InternalPressureAboveBit) &&
            ValidationNumbers.IsFinite(value.AnnularPressureAboveBit) && ValidationNumbers.IsFinite(value.InletFlowRate) &&
            ValidationNumbers.IsFinite(value.OutletFlowRate);

        private sealed record TimedObservation(double Time, double[] Values);
    }
}

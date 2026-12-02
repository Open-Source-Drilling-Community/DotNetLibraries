using System.Threading.Channels;

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel;

public enum CalibrationWindowKind
{
    OffBottomHydraulicPlateau,
    OffBottomMechanicalSliding,
    OnBottomSteadyDrilling,
    OnBottomStickSlip
}

/// <summary>Model-derived terms needed to separate internal, bit, and annular losses.</summary>
public sealed record HydraulicCalibrationBasis(
    double InternalHydrostaticPressureChange,
    double AnnularHydrostaticPressureChange,
    double InternalUnitFrictionPressureLoss,
    double AnnularUnitFrictionPressureLoss,
    double BitRestrictionDensity,
    double KnownBitPressureLossCoefficient = 0.0);

/// <summary>Linearized surface-load sensitivities around the active calibration.</summary>
public sealed record MechanicalCalibrationBasis(
    double? TopTorqueIntercept = null,
    double? TopTorqueSensitivityPerUnitFriction = null,
    double? HookLoadIntercept = null,
    double? HookLoadSensitivityPerUnitFriction = null);

public sealed record CalibrationMeasurementUncertainty(
    double SurfacePressure = 1.0e4,
    double InternalBitPressure = 1.0e4,
    double AnnularBitPressure = 1.0e4,
    double TopTorque = 1.0e3,
    double HookLoad = 1.0e4,
    double WeightOnBit = 1.0e4,
    double TorqueOnBit = 1.0e3,
    double RateOfPenetration = 1.0e-4,
    double BitAngularVelocity = 0.1);

/// <summary>
/// One synchronized SI command/measurement/model frame. Optional downhole measurements are null
/// when unavailable; incomplete frames remain useful for other calibration window types.
/// </summary>
public sealed record CalibrationSignalFrame(
    DateTimeOffset Timestamp,
    double AppliedTopAxialVelocity,
    double AppliedTopAngularVelocity,
    double AppliedInletFlowRate,
    bool OnBottom,
    bool InSlips,
    double BitDepth,
    double BottomHoleDepth,
    double? MeasuredHookLoad = null,
    double? MeasuredTopTorque = null,
    double? MeasuredSurfacePressure = null,
    double? MeasuredInternalPressureAboveBit = null,
    double? MeasuredAnnularPressureAboveBit = null,
    double? MeasuredAnnularOutletPressure = null,
    double? MeasuredWeightOnBit = null,
    double? MeasuredTorqueOnBit = null,
    double? MeasuredRateOfPenetration = null,
    double? MeasuredBitAngularVelocity = null,
    HydraulicCalibrationBasis? HydraulicBasis = null,
    MechanicalCalibrationBasis? MechanicalBasis = null,
    CalibrationMeasurementUncertainty? Uncertainty = null,
    bool MeasurementsValid = true,
    CoupledStepInputs? ReplayInputs = null)
{
    public ValidationResult Validate()
    {
        ValidationResult result = new();
        double[] required =
        {
            AppliedTopAxialVelocity, AppliedTopAngularVelocity, AppliedInletFlowRate,
            BitDepth, BottomHoleDepth
        };
        if (required.Any(value => !ValidationNumbers.IsFinite(value)) ||
            BitDepth < 0.0 || BottomHoleDepth < 0.0)
        {
            result.AddError("CALIBRATION_SIGNAL_FRAME", "Calibration signal frames require finite SI commands and nonnegative depths.");
        }
        double?[] optional =
        {
            MeasuredHookLoad, MeasuredTopTorque, MeasuredSurfacePressure,
            MeasuredInternalPressureAboveBit, MeasuredAnnularPressureAboveBit,
            MeasuredAnnularOutletPressure, MeasuredWeightOnBit, MeasuredTorqueOnBit,
            MeasuredRateOfPenetration, MeasuredBitAngularVelocity
        };
        if (optional.Any(value => value.HasValue && !ValidationNumbers.IsFinite(value.Value)))
        {
            result.AddError("CALIBRATION_SIGNAL_MEASUREMENT", "Present calibration measurements must be finite SI values.");
        }
        CalibrationMeasurementUncertainty uncertainty = Uncertainty ?? new();
        if (new[]
            {
                uncertainty.SurfacePressure, uncertainty.InternalBitPressure,
                uncertainty.AnnularBitPressure, uncertainty.TopTorque, uncertainty.HookLoad,
                uncertainty.WeightOnBit, uncertainty.TorqueOnBit,
                uncertainty.RateOfPenetration, uncertainty.BitAngularVelocity
            }.Any(value => !ValidationNumbers.IsFinite(value) || value <= 0.0))
        {
            result.AddError("CALIBRATION_SIGNAL_UNCERTAINTY", "Measurement uncertainties must be finite and positive.");
        }
        return result;
    }
}

public sealed record CalibrationWindow(
    Guid WindowId,
    CalibrationWindowKind Kind,
    DateTimeOffset Start,
    DateTimeOffset End,
    IReadOnlyList<CalibrationSignalFrame> Frames)
{
    public double Duration => (End - Start).TotalSeconds;
}

public sealed record StreamingCalibrationOptions(
    double MinimumWindowDuration = 5.0,
    int MinimumSamples = 5,
    double FlowStabilityTolerance = 2.5e-5,
    double AxialVelocityStabilityTolerance = 1.0e-3,
    double AngularVelocityStabilityTolerance = 0.1,
    double MinimumCalibrationFlowRate = 1.0e-5,
    double MinimumSlidingAxialVelocity = 1.0e-4,
    double MinimumSlidingAngularVelocity = 0.01,
    double MinimumBitAngularVelocity = 0.1,
    double MinimumWeightOnBit = 100.0,
    double MinimumRateOfPenetration = 1.0e-8,
    double BitRelativeStabilityTolerance = 0.05,
    int QueueCapacity = 32,
    bool AutomaticallyAccept = true,
    bool AutomaticallyActivate = false,
    double? MaximumWindowDuration = null,
    double? MinimumRotaryWindowDuration = null,
    int? MinimumRotarySamples = null)
{
    public ValidationResult Validate()
    {
        ValidationResult result = new();
        if (!ValidationNumbers.IsFinite(MinimumWindowDuration) || MinimumWindowDuration <= 0.0 ||
            (MaximumWindowDuration.HasValue &&
             (!ValidationNumbers.IsFinite(MaximumWindowDuration.Value) ||
              MaximumWindowDuration.Value < MinimumWindowDuration)) ||
            (MinimumRotaryWindowDuration is double rotaryDuration &&
             (!ValidationNumbers.IsFinite(rotaryDuration) || rotaryDuration <= 0.0 ||
              (MaximumWindowDuration.HasValue && rotaryDuration > MaximumWindowDuration.Value))) ||
            MinimumRotarySamples is < 2 ||
            MinimumSamples < 2 || QueueCapacity <= 0 ||
            new[]
            {
                FlowStabilityTolerance, AxialVelocityStabilityTolerance,
                AngularVelocityStabilityTolerance, MinimumCalibrationFlowRate,
                MinimumSlidingAxialVelocity, MinimumSlidingAngularVelocity,
                MinimumBitAngularVelocity, MinimumWeightOnBit,
                MinimumRateOfPenetration, BitRelativeStabilityTolerance
            }.Any(value => !ValidationNumbers.IsFinite(value) || value < 0.0))
        {
            result.AddError("STREAMING_CALIBRATION_OPTIONS", "Streaming calibration durations, sample counts, queue size, and SI tolerances must be positive or nonnegative as applicable.");
        }
        return result;
    }
}

public sealed record StreamingCalibrationResult(
    CalibrationWindow Window,
    SimulationCalibration? Candidate,
    ValidationResult Validation)
{
    public bool IsSuccess => Candidate != null && Validation.IsValid;
}

/// <summary>
/// Detects calibration-quality operating plateaus on the caller thread and evaluates completed
/// windows on one background worker. Simulator mutation, when enabled, is serialized by CoupledSimulation.
/// </summary>
public sealed class StreamingCalibrationEngine : IAsyncDisposable
{
    private readonly object detectorGate_ = new();
    private readonly SimulationSpecification reference_;
    private readonly SimulationCalibrationManager manager_;
    private readonly StreamingCalibrationOptions options_;
    private readonly CalibrationSpecification fitOptions_;
    private readonly Func<SimulationCalibration, ValidationResult>? applyCalibration_;
    private readonly ShadowCalibrationValidator? shadowValidator_;
    private readonly Dictionary<CalibrationWindowKind, WindowAccumulator> accumulators_ = new();
    private readonly Channel<CalibrationWindow> queue_;
    private readonly CancellationTokenSource cancellation_ = new();
    private readonly Task worker_;
    private readonly Guid calibrationId_ = Guid.NewGuid();
    private long nextRevision_;
    private DateTimeOffset? lastTimestamp_;
    private readonly List<DetournaySteadyCalibrationSample> detournayPhaseTwoSamples_ = new();

    public StreamingCalibrationEngine(
        SimulationSpecification reference,
        SimulationCalibrationManager manager,
        StreamingCalibrationOptions? options = null,
        CalibrationSpecification? fitOptions = null,
        Func<SimulationCalibration, ValidationResult>? applyCalibration = null,
        ShadowCalibrationValidator? shadowValidator = null)
    {
        reference_ = reference ?? throw new ArgumentNullException(nameof(reference));
        manager_ = manager ?? throw new ArgumentNullException(nameof(manager));
        options_ = options ?? new StreamingCalibrationOptions();
        fitOptions_ = fitOptions ?? CalibrationSpecification.Default;
        ValidationResult validation = options_.Validate();
        validation.Merge(fitOptions_.Validate());
        if (!validation.IsValid)
        {
            throw new ArgumentException(string.Join(" ", validation.Issues.Select(issue => issue.Message)), nameof(options));
        }
        applyCalibration_ = applyCalibration;
        shadowValidator_ = shadowValidator;
        if (shadowValidator_ != null && options_.AutomaticallyActivate && applyCalibration_ == null)
        {
            throw new ArgumentException(
                "Shadow-validated automatic activation requires a live-simulator calibration callback.",
                nameof(applyCalibration));
        }
        if (shadowValidator_ != null)
        {
            shadowValidator_.ValidationCompleted += HandleShadowValidationCompleted;
        }
        queue_ = Channel.CreateBounded<CalibrationWindow>(new BoundedChannelOptions(options_.QueueCapacity)
        {
            SingleReader = true,
            SingleWriter = false,
            // TryWrite must report saturation so callers receive CALIBRATION_QUEUE_FULL;
            // DropWrite reports success even when the item itself is discarded.
            FullMode = BoundedChannelFullMode.Wait
        });
        worker_ = Task.Run(ProcessWindowsAsync);
    }

    public event Action<CalibrationWindow>? WindowCompleted;
    public event Action<StreamingCalibrationResult>? CalibrationCompleted;
    public event Action<ShadowCalibrationResult>? ShadowValidationCompleted;

    public SimulationCalibration ActiveCalibration => manager_.ActiveCalibration;
    public IReadOnlyList<ManagedCalibration> CalibrationHistory => manager_.History;

    public ValidationResult Push(CalibrationSignalFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ValidationResult validation = frame.Validate();
        if (!validation.IsValid)
        {
            return validation;
        }
        List<CalibrationWindow> completed;
        lock (detectorGate_)
        {
            if (lastTimestamp_ is DateTimeOffset last && frame.Timestamp <= last)
            {
                validation.AddError("CALIBRATION_SIGNAL_TIME_ORDER", "Calibration signal timestamps must be strictly increasing.");
                return validation;
            }
            lastTimestamp_ = frame.Timestamp;
            completed = UpdateAccumulators(frame);
        }
        if (shadowValidator_ != null)
        {
            validation.Merge(shadowValidator_.Observe(frame));
        }
        foreach (CalibrationWindow window in completed)
        {
            WindowCompleted?.Invoke(window);
            if (!queue_.Writer.TryWrite(window))
            {
                validation.AddWarning("CALIBRATION_QUEUE_FULL", "A completed calibration window was dropped because the background queue is full.");
            }
        }
        return validation;
    }

    public ValidationResult Flush()
    {
        ValidationResult validation = new();
        List<CalibrationWindow> completed = new();
        lock (detectorGate_)
        {
            foreach (WindowAccumulator accumulator in accumulators_.Values)
            {
                if (TryComplete(accumulator, out CalibrationWindow? window))
                {
                    completed.Add(window!);
                }
            }
            accumulators_.Clear();
        }
        foreach (CalibrationWindow window in completed)
        {
            WindowCompleted?.Invoke(window);
            if (!queue_.Writer.TryWrite(window))
            {
                validation.AddWarning("CALIBRATION_QUEUE_FULL", "A completed calibration window was dropped because the background queue is full.");
            }
        }
        return validation;
    }

    public async ValueTask DisposeAsync()
    {
        Flush();
        queue_.Writer.TryComplete();
        await worker_.ConfigureAwait(false);
        if (shadowValidator_ != null)
        {
            shadowValidator_.ValidationCompleted -= HandleShadowValidationCompleted;
        }
        cancellation_.Cancel();
        cancellation_.Dispose();
    }

    private List<CalibrationWindow> UpdateAccumulators(CalibrationSignalFrame frame)
    {
        List<CalibrationWindow> completed = new();
        UpdateKind(CalibrationWindowKind.OffBottomHydraulicPlateau,
            IsHydraulicCandidate(frame), frame, completed);
        UpdateKind(CalibrationWindowKind.OffBottomMechanicalSliding,
            IsMechanicalCandidate(frame), frame, completed);
        UpdateKind(CalibrationWindowKind.OnBottomSteadyDrilling,
            IsOnBottomSteadyCandidate(frame), frame, completed);
        return completed;
    }

    private void UpdateKind(CalibrationWindowKind kind, bool eligible,
        CalibrationSignalFrame frame, List<CalibrationWindow> completed)
    {
        if (!accumulators_.TryGetValue(kind, out WindowAccumulator? accumulator))
        {
            if (eligible)
            {
                accumulators_[kind] = new WindowAccumulator(kind, frame);
            }
            return;
        }
        if (!eligible || !IsStable(accumulator, frame))
        {
            if (TryComplete(accumulator, out CalibrationWindow? window))
            {
                completed.Add(window!);
            }
            accumulators_.Remove(kind);
            if (eligible)
            {
                accumulators_[kind] = new WindowAccumulator(kind, frame);
            }
            return;
        }
        accumulator.Add(frame);
        if (options_.MaximumWindowDuration is double maximumDuration &&
            (accumulator.Frames[^1].Timestamp - accumulator.Frames[0].Timestamp).TotalSeconds >= maximumDuration &&
            TryComplete(accumulator, out CalibrationWindow? periodicWindow))
        {
            completed.Add(periodicWindow!);
            accumulators_[kind] = new WindowAccumulator(kind, frame);
        }
    }

    private bool IsHydraulicCandidate(CalibrationSignalFrame frame) =>
        frame.MeasurementsValid && !frame.OnBottom && !frame.InSlips &&
        System.Math.Abs(frame.AppliedInletFlowRate) >= options_.MinimumCalibrationFlowRate &&
        frame.HydraulicBasis != null && frame.MeasuredSurfacePressure.HasValue &&
        frame.MeasuredInternalPressureAboveBit.HasValue &&
        frame.MeasuredAnnularPressureAboveBit.HasValue &&
        frame.MeasuredAnnularOutletPressure.HasValue;

    private bool IsMechanicalCandidate(CalibrationSignalFrame frame) =>
        frame.MeasurementsValid && !frame.OnBottom && !frame.InSlips &&
        (System.Math.Abs(frame.AppliedTopAxialVelocity) >= options_.MinimumSlidingAxialVelocity ||
         System.Math.Abs(frame.AppliedTopAngularVelocity) >= options_.MinimumSlidingAngularVelocity) &&
        frame.MechanicalBasis != null &&
        (frame.MeasuredHookLoad.HasValue || frame.MeasuredTopTorque.HasValue);

    private bool IsOnBottomSteadyCandidate(CalibrationSignalFrame frame) =>
        frame.MeasurementsValid && frame.OnBottom && !frame.InSlips &&
        frame.MeasuredWeightOnBit >= options_.MinimumWeightOnBit &&
        frame.MeasuredTorqueOnBit > 0.0 &&
        frame.MeasuredRateOfPenetration >= options_.MinimumRateOfPenetration &&
        frame.MeasuredBitAngularVelocity >= options_.MinimumBitAngularVelocity;

    private bool IsStable(WindowAccumulator accumulator, CalibrationSignalFrame frame) =>
        System.Math.Abs(frame.AppliedInletFlowRate - accumulator.MeanFlow) <= options_.FlowStabilityTolerance &&
        System.Math.Abs(frame.AppliedTopAxialVelocity - accumulator.MeanAxialVelocity) <= options_.AxialVelocityStabilityTolerance &&
        System.Math.Abs(frame.AppliedTopAngularVelocity - accumulator.MeanAngularVelocity) <= options_.AngularVelocityStabilityTolerance &&
        (accumulator.Kind != CalibrationWindowKind.OnBottomSteadyDrilling ||
         (RelativeDifference(frame.MeasuredWeightOnBit!.Value, accumulator.MeanWeightOnBit) <= options_.BitRelativeStabilityTolerance &&
          RelativeDifference(frame.MeasuredRateOfPenetration!.Value, accumulator.MeanRateOfPenetration) <= options_.BitRelativeStabilityTolerance &&
          RelativeDifference(frame.MeasuredBitAngularVelocity!.Value, accumulator.MeanBitAngularVelocity) <= options_.BitRelativeStabilityTolerance));

    private bool TryComplete(WindowAccumulator accumulator, out CalibrationWindow? window)
    {
        window = null;
        bool rotaryWindow = accumulator.Kind == CalibrationWindowKind.OffBottomMechanicalSliding &&
            accumulator.Frames.All(frame => frame.MeasuredTopTorque.HasValue &&
                frame.MechanicalBasis?.TopTorqueSensitivityPerUnitFriction.HasValue == true &&
                System.Math.Abs(frame.AppliedTopAngularVelocity) >= options_.MinimumSlidingAngularVelocity);
        int minimumSamples = rotaryWindow ? options_.MinimumRotarySamples ?? options_.MinimumSamples : options_.MinimumSamples;
        double minimumDuration = rotaryWindow
            ? options_.MinimumRotaryWindowDuration ?? options_.MinimumWindowDuration
            : options_.MinimumWindowDuration;
        if (accumulator.Frames.Count < minimumSamples ||
            (accumulator.Frames[^1].Timestamp - accumulator.Frames[0].Timestamp).TotalSeconds < minimumDuration)
        {
            return false;
        }
        window = new CalibrationWindow(
            Guid.NewGuid(), accumulator.Kind,
            accumulator.Frames[0].Timestamp,
            accumulator.Frames[^1].Timestamp,
            Array.AsReadOnly(accumulator.Frames.ToArray()));
        return true;
    }

    private async Task ProcessWindowsAsync()
    {
        await foreach (CalibrationWindow window in queue_.Reader.ReadAllAsync(cancellation_.Token).ConfigureAwait(false))
        {
            StreamingCalibrationResult result;
            try
            {
                result = ProcessWindow(window);
            }
            catch (Exception exception)
            {
                ValidationResult validation = new();
                validation.AddError("CALIBRATION_BACKGROUND_FAILURE", exception.Message);
                result = new StreamingCalibrationResult(window, null, validation);
            }
            CalibrationCompleted?.Invoke(result);
        }
    }

    private StreamingCalibrationResult ProcessWindow(CalibrationWindow window)
    {
        ValidationResult validation = new();
        HydraulicCalibrationResult? hydraulic = null;
        MechanicalCalibrationResult? mechanical = null;
        MseSteadyCalibrationResult? mse = null;
        DetournaySteadyCalibrationResult? detournay = null;
        BitRockCalibrationParameters? bitCalibration = null;
        List<CalibrationParameterUncertainty> uncertainty = new();
        if (window.Kind == CalibrationWindowKind.OffBottomHydraulicPlateau)
        {
            hydraulic = ModelCalibration.CalibrateHydraulics(
                new[] { AverageHydraulicSample(window.Frames) }, fitOptions_);
            validation.Merge(hydraulic.Validation);
            if (hydraulic.IsSuccess)
            {
                uncertainty.Add(new("Hydraulics.InternalPressureLossMultiplier", hydraulic.InternalMultiplierStandardUncertainty));
                uncertainty.Add(new("Hydraulics.AnnularPressureLossMultiplier", hydraulic.AnnularMultiplierStandardUncertainty));
                uncertainty.Add(new("Hydraulics.BitPressureLossCoefficient", hydraulic.BitCoefficientStandardUncertainty));
                uncertainty.Add(new("Hydraulics.BhaPressureLossCoefficient", hydraulic.BhaCoefficientStandardUncertainty));
            }
        }
        else if (window.Kind == CalibrationWindowKind.OffBottomMechanicalSliding)
        {
            mechanical = ModelCalibration.CalibrateMechanicalFriction(
                MechanicalSamples(window.Frames), fitOptions_);
            validation.Merge(mechanical.Validation);
            if (mechanical.IsSuccess)
            {
                uncertainty.Add(new("Mechanics.KineticFrictionCoefficient", mechanical.CoefficientStandardUncertainty));
            }
        }
        else if (window.Kind == CalibrationWindowKind.OnBottomSteadyDrilling)
        {
            SimulationSpecification active = manager_.BuildActiveSpecification();
            if (active.BitRock is BitRockSpecification mseSpecification)
            {
                List<MseSteadyCalibrationSample> samples = new();
                foreach (CalibrationSignalFrame frame in window.Frames)
                {
                    if (!mseSpecification.FormationStrength.TryEvaluate(
                            frame.BottomHoleDepth, out double referenceStrength))
                    {
                        validation.AddError("MSE_CALIBRATION_STRENGTH_RANGE",
                            "An on-bottom calibration frame is above the first formation-strength station.");
                        break;
                    }
                    CalibrationMeasurementUncertainty measurement = frame.Uncertainty ?? new();
                    samples.Add(new MseSteadyCalibrationSample(
                        frame.MeasuredWeightOnBit!.Value,
                        frame.MeasuredTorqueOnBit!.Value,
                        frame.MeasuredRateOfPenetration!.Value,
                        frame.MeasuredBitAngularVelocity!.Value,
                        referenceStrength,
                        measurement.TorqueOnBit,
                        measurement.RateOfPenetration));
                }
                if (validation.IsValid)
                {
                    mse = BitModelCalibration.CalibrateMseSteady(mseSpecification, samples, fitOptions_);
                    validation.Merge(mse.Validation);
                }
                if (mse?.IsSuccess == true)
                {
                    bitCalibration = new MseBitRockCalibrationParameters(
                        mse.KineticFrictionCoefficient, mse.MseToCcsFactor);
                    uncertainty.Add(new("BitRock.Mse.KineticFrictionCoefficient", mse.KineticFrictionStandardUncertainty));
                    uncertainty.Add(new("BitRock.Mse.MseToCcsFactor", mse.MseToCcsStandardUncertainty));
                }
            }
            else if (active.DetournayBitRock is DetournayBitRockSpecification detournaySpecification)
            {
                detournayPhaseTwoSamples_.Add(AverageDetournaySample(window.Frames));
                detournay = BitModelCalibration.CalibrateDetournayPhaseTwo(
                    detournaySpecification, detournayPhaseTwoSamples_, fitOptions_);
                validation.Merge(detournay.Validation);
                if (detournay.IsSuccess)
                {
                    DetournayBitRockCalibrationParameters current =
                        (DetournayBitRockCalibrationParameters)manager_.ActiveCalibration.BitRock!;
                    bitCalibration = current with
                    {
                        IntrinsicSpecificEnergy = detournay.IntrinsicSpecificEnergy,
                        CuttingWeightCoefficient = detournay.CuttingWeightCoefficient,
                        CharacteristicContactLength = detournay.CharacteristicContactLength,
                        KineticFrictionCoefficient = detournay.KineticFrictionCoefficient,
                        StaticFrictionCoefficient = System.Math.Max(
                            current.StaticFrictionCoefficient, detournay.KineticFrictionCoefficient)
                    };
                    uncertainty.Add(new("BitRock.Detournay.IntrinsicSpecificEnergy", detournay.IntrinsicSpecificEnergyStandardUncertainty));
                    uncertainty.Add(new("BitRock.Detournay.CuttingWeightCoefficient", detournay.CuttingWeightCoefficientStandardUncertainty));
                    uncertainty.Add(new("BitRock.Detournay.CharacteristicContactLength", detournay.CharacteristicContactLengthStandardUncertainty));
                    uncertainty.Add(new("BitRock.Detournay.KineticFrictionCoefficient", detournay.KineticFrictionStandardUncertainty));
                }
            }
        }
        else
        {
            validation.AddError("CALIBRATION_WINDOW_UNSUPPORTED", "This calibration window type has no estimator yet.");
        }
        if (!validation.IsValid)
        {
            return new StreamingCalibrationResult(window, null, validation);
        }

        SimulationSpecification activeSpecification = manager_.BuildActiveSpecification();
        CalibrationIdentity identity = new(
            calibrationId_, Interlocked.Increment(ref nextRevision_), DateTimeOffset.UtcNow,
            $"Streaming {window.Kind}");
        double normalizedResidual = hydraulic?.NormalizedRootMeanSquareResidual ??
            mechanical?.CombinedNormalizedRootMeanSquareResidual ??
            mse?.NormalizedRootMeanSquareResidual ??
            detournay?.NormalizedRootMeanSquareResidual ?? double.NaN;
        SimulationCalibration candidate = ModelCalibration.CreateCalibration(
            activeSpecification,
            identity,
            hydraulic,
            mechanical,
            // Off-bottom hydraulic and wellbore-friction calibrations retain the active
            // well/bit scope; formation-specific bit estimators will create depth scopes.
            scope: manager_.ActiveCalibration.Scope,
            uncertainty: MergeUncertainty(manager_.ActiveCalibration.Uncertainty, uncertainty),
            provenance: new CalibrationProvenance(
                $"Streaming {window.Kind}",
                new[] { window.WindowId.ToString("D") },
                window.Frames.Count,
                normalizedResidual));
        if (bitCalibration != null)
        {
            candidate = candidate with { BitRock = bitCalibration };
            validation.Merge(candidate.Validate(activeSpecification));
        }
        validation.Merge(manager_.RegisterProposed(candidate));
        if (validation.IsValid && options_.AutomaticallyAccept)
        {
            validation.Merge(manager_.SetStatus(candidate.Identity, CalibrationLifecycleStatus.Accepted));
        }
        if (validation.IsValid && options_.AutomaticallyActivate)
        {
            if (!options_.AutomaticallyAccept)
            {
                validation.AddError("CALIBRATION_ACTIVATION_REQUIRES_ACCEPTANCE",
                    "Automatic activation requires automatic acceptance.");
            }
            else
            {
                if (shadowValidator_ != null)
                {
                    ValidationResult shadowStart = shadowValidator_.BeginValidation(candidate);
                    validation.Merge(shadowStart);
                    if (!shadowStart.IsValid)
                    {
                        manager_.SetStatus(candidate.Identity, CalibrationLifecycleStatus.Rejected,
                            "Candidate could not start shadow validation.");
                    }
                }
                else if (applyCalibration_ != null)
                {
                    ValidationResult application = applyCalibration_(candidate);
                    validation.Merge(application);
                    if (!application.IsValid)
                    {
                        manager_.SetStatus(candidate.Identity, CalibrationLifecycleStatus.Rejected,
                            "Simulator rejected automatic activation.");
                    }
                }
                if (validation.IsValid && shadowValidator_ == null)
                {
                    validation.Merge(manager_.SetStatus(candidate.Identity, CalibrationLifecycleStatus.Active));
                }
            }
        }
        return new StreamingCalibrationResult(window, candidate, validation);
    }

    private void HandleShadowValidationCompleted(ShadowCalibrationResult result)
    {
        ValidationResult validation = result.Validation;
        if (result.Accepted)
        {
            ValidationResult application = applyCalibration_!(result.Candidate);
            validation.Merge(application);
            if (application.IsValid)
            {
                validation.Merge(manager_.SetStatus(
                    result.Candidate.Identity,
                    CalibrationLifecycleStatus.Active,
                    $"Shadow holdout improved normalized RMS from " +
                    $"{result.ActiveNormalizedRootMeanSquareResidual:R} to " +
                    $"{result.CandidateNormalizedRootMeanSquareResidual:R}."));
            }
            else
            {
                manager_.SetStatus(result.Candidate.Identity, CalibrationLifecycleStatus.Rejected,
                    "Live simulator rejected the shadow-validated calibration.");
            }
        }
        else
        {
            manager_.SetStatus(result.Candidate.Identity, CalibrationLifecycleStatus.Rejected,
                "Candidate did not pass shadow holdout validation.");
        }
        ShadowValidationCompleted?.Invoke(result with { Validation = validation });
    }

    private static CalibrationUncertainty MergeUncertainty(
        CalibrationUncertainty existing,
        IReadOnlyList<CalibrationParameterUncertainty> updates)
    {
        Dictionary<string, CalibrationParameterUncertainty> parameters = existing.Parameters
            .ToDictionary(parameter => parameter.Parameter, StringComparer.Ordinal);
        HashSet<string> updatedNames = new(StringComparer.Ordinal);
        foreach (CalibrationParameterUncertainty update in updates)
        {
            parameters[update.Parameter] = update;
            updatedNames.Add(update.Parameter);
        }
        CalibrationParameterCovariance[] retainedCovariances = existing.Covariances
            .Where(covariance =>
                !updatedNames.Contains(covariance.FirstParameter) &&
                !updatedNames.Contains(covariance.SecondParameter))
            .ToArray();
        return new CalibrationUncertainty(
            Array.AsReadOnly(parameters.Values.OrderBy(parameter => parameter.Parameter,
                StringComparer.Ordinal).ToArray()),
            Array.AsReadOnly(retainedCovariances));
    }

    private static HydraulicCalibrationSample AverageHydraulicSample(
        IReadOnlyList<CalibrationSignalFrame> frames)
    {
        HydraulicCalibrationBasis basis = frames[0].HydraulicBasis!;
        CalibrationMeasurementUncertainty uncertainty = frames[0].Uncertainty ?? new();
        return new HydraulicCalibrationSample(
            frames.Average(frame => frame.AppliedInletFlowRate),
            frames.Average(frame => frame.MeasuredSurfacePressure!.Value),
            frames.Average(frame => frame.MeasuredInternalPressureAboveBit!.Value),
            frames.Average(frame => frame.MeasuredAnnularPressureAboveBit!.Value),
            frames.Average(frame => frame.MeasuredAnnularOutletPressure!.Value),
            frames.Average(frame => frame.HydraulicBasis!.InternalHydrostaticPressureChange),
            frames.Average(frame => frame.HydraulicBasis!.AnnularHydrostaticPressureChange),
            frames.Average(frame => frame.HydraulicBasis!.InternalUnitFrictionPressureLoss),
            frames.Average(frame => frame.HydraulicBasis!.AnnularUnitFrictionPressureLoss),
            frames.Average(frame => frame.HydraulicBasis!.BitRestrictionDensity),
            System.Math.Sqrt(uncertainty.SurfacePressure * uncertainty.SurfacePressure +
                uncertainty.InternalBitPressure * uncertainty.InternalBitPressure),
            System.Math.Sqrt(uncertainty.InternalBitPressure * uncertainty.InternalBitPressure +
                uncertainty.AnnularBitPressure * uncertainty.AnnularBitPressure),
            System.Math.Sqrt(uncertainty.AnnularBitPressure * uncertainty.AnnularBitPressure +
                uncertainty.SurfacePressure * uncertainty.SurfacePressure),
            frames.Average(frame => frame.HydraulicBasis!.KnownBitPressureLossCoefficient));
    }

    private static IReadOnlyList<MechanicalCalibrationSample> MechanicalSamples(
        IReadOnlyList<CalibrationSignalFrame> frames)
    {
        List<MechanicalCalibrationSample> samples = new();
        foreach (CalibrationSignalFrame frame in frames)
        {
            MechanicalCalibrationBasis basis = frame.MechanicalBasis!;
            CalibrationMeasurementUncertainty uncertainty = frame.Uncertainty ?? new();
            if (frame.MeasuredTopTorque is double torque &&
                basis.TopTorqueIntercept is double torqueIntercept &&
                basis.TopTorqueSensitivityPerUnitFriction is double torqueSensitivity)
            {
                samples.Add(new MechanicalCalibrationSample(
                    MechanicalCalibrationObservable.TopTorque, torque,
                    torqueIntercept, torqueSensitivity, uncertainty.TopTorque));
            }
            if (frame.MeasuredHookLoad is double hookLoad &&
                basis.HookLoadIntercept is double hookIntercept &&
                basis.HookLoadSensitivityPerUnitFriction is double hookSensitivity)
            {
                samples.Add(new MechanicalCalibrationSample(
                    MechanicalCalibrationObservable.HookLoad, hookLoad,
                    hookIntercept, hookSensitivity, uncertainty.HookLoad));
            }
        }
        return Array.AsReadOnly(samples.ToArray());
    }

    private static DetournaySteadyCalibrationSample AverageDetournaySample(
        IReadOnlyList<CalibrationSignalFrame> frames)
    {
        CalibrationMeasurementUncertainty uncertainty = frames[0].Uncertainty ?? new();
        return new DetournaySteadyCalibrationSample(
            frames.Average(frame => frame.MeasuredWeightOnBit!.Value),
            frames.Average(frame => frame.MeasuredTorqueOnBit!.Value),
            frames.Average(frame => frame.MeasuredRateOfPenetration!.Value),
            frames.Average(frame => frame.MeasuredBitAngularVelocity!.Value),
            uncertainty.WeightOnBit,
            uncertainty.TorqueOnBit);
    }

    private static double RelativeDifference(double value, double reference) =>
        System.Math.Abs(value - reference) / System.Math.Max(System.Math.Abs(reference), 1.0e-12);

    private sealed class WindowAccumulator
    {
        private double flowSum_;
        private double axialSum_;
        private double angularSum_;
        private double weightOnBitSum_;
        private double rateOfPenetrationSum_;
        private double bitAngularVelocitySum_;

        public WindowAccumulator(CalibrationWindowKind kind, CalibrationSignalFrame first)
        {
            Kind = kind;
            Add(first);
        }

        public CalibrationWindowKind Kind { get; }
        public List<CalibrationSignalFrame> Frames { get; } = new();
        public double MeanFlow => flowSum_ / Frames.Count;
        public double MeanAxialVelocity => axialSum_ / Frames.Count;
        public double MeanAngularVelocity => angularSum_ / Frames.Count;
        public double MeanWeightOnBit => weightOnBitSum_ / Frames.Count;
        public double MeanRateOfPenetration => rateOfPenetrationSum_ / Frames.Count;
        public double MeanBitAngularVelocity => bitAngularVelocitySum_ / Frames.Count;

        public void Add(CalibrationSignalFrame frame)
        {
            Frames.Add(frame);
            flowSum_ += frame.AppliedInletFlowRate;
            axialSum_ += frame.AppliedTopAxialVelocity;
            angularSum_ += frame.AppliedTopAngularVelocity;
            weightOnBitSum_ += frame.MeasuredWeightOnBit ?? 0.0;
            rateOfPenetrationSum_ += frame.MeasuredRateOfPenetration ?? 0.0;
            bitAngularVelocitySum_ += frame.MeasuredBitAngularVelocity ?? 0.0;
        }
    }
}

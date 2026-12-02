using System.Threading.Channels;

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel;

public sealed record ShadowCalibrationOptions(
    double MinimumValidationDuration = 5.0,
    int MinimumValidationSamples = 5,
    int MinimumComparableObservations = 10,
    double RequiredRelativeImprovement = 0.02,
    double MinimumAbsoluteNormalizedRootMeanSquareImprovement = 1.0e-6,
    double MaximumCandidateNormalizedRootMeanSquareResidual = 5.0,
    double DefaultAnnularOutletPressure = 101325.0,
    int QueueCapacity = 512)
{
    public ValidationResult Validate()
    {
        ValidationResult result = new();
        if (!ValidationNumbers.IsFinite(MinimumValidationDuration) || MinimumValidationDuration <= 0.0 ||
            MinimumValidationSamples < 1 || MinimumComparableObservations < 1 || QueueCapacity < 1 ||
            !ValidationNumbers.IsFinite(RequiredRelativeImprovement) ||
            RequiredRelativeImprovement < 0.0 || RequiredRelativeImprovement >= 1.0 ||
            !ValidationNumbers.IsFinite(MinimumAbsoluteNormalizedRootMeanSquareImprovement) ||
            MinimumAbsoluteNormalizedRootMeanSquareImprovement < 0.0 ||
            !ValidationNumbers.IsFinite(MaximumCandidateNormalizedRootMeanSquareResidual) ||
            MaximumCandidateNormalizedRootMeanSquareResidual <= 0.0 ||
            !ValidationNumbers.IsFinite(DefaultAnnularOutletPressure) ||
            DefaultAnnularOutletPressure <= 0.0)
        {
            result.AddError("SHADOW_CALIBRATION_OPTIONS",
                "Shadow validation durations, counts, queue size, residual limit, outlet pressure, and relative-improvement threshold are invalid.");
        }
        return result;
    }
}

public sealed record ShadowCalibrationResult(
    SimulationCalibration Candidate,
    bool Accepted,
    double ActiveNormalizedRootMeanSquareResidual,
    double CandidateNormalizedRootMeanSquareResidual,
    int ValidationSamples,
    int ComparableObservations,
    double ValidationDuration,
    ValidationResult Validation);

/// <summary>
/// Runs active and candidate calibrations from independent copies of the current live state, then
/// scores both against subsequent holdout measurements. All construction and replay work is done
/// on a dedicated ordered worker; observing the production signal stream only enqueues a frame.
/// </summary>
public sealed class ShadowCalibrationValidator : IAsyncDisposable
{
    private readonly CoupledSimulation liveSimulation_;
    private readonly Func<CoupledSimulationCheckpoint, CoupledSimulation> shadowFactory_;
    private readonly ShadowCalibrationOptions options_;
    private readonly Channel<ShadowCommand> queue_;
    private readonly Task worker_;
    private DateTimeOffset? lastFrameTimestamp_;
    private ValidationSession? session_;
    private int queueOverflowed_;

    public ShadowCalibrationValidator(
        CoupledSimulation liveSimulation,
        Func<CoupledSimulationCheckpoint, CoupledSimulation> shadowFactory,
        ShadowCalibrationOptions? options = null)
    {
        liveSimulation_ = liveSimulation ?? throw new ArgumentNullException(nameof(liveSimulation));
        shadowFactory_ = shadowFactory ?? throw new ArgumentNullException(nameof(shadowFactory));
        options_ = options ?? new ShadowCalibrationOptions();
        ValidationResult validation = options_.Validate();
        if (!validation.IsValid)
        {
            throw new ArgumentException(string.Join(" ", validation.Issues.Select(issue => issue.Message)), nameof(options));
        }
        queue_ = Channel.CreateBounded<ShadowCommand>(new BoundedChannelOptions(options_.QueueCapacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait
        });
        worker_ = Task.Run(ProcessAsync);
    }

    public event Action<ShadowCalibrationResult>? ValidationCompleted;

    public ValidationResult Observe(CalibrationSignalFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ValidationResult validation = frame.Validate();
        if (validation.IsValid && !queue_.Writer.TryWrite(new FrameCommand(frame)))
        {
            Interlocked.Exchange(ref queueOverflowed_, 1);
            validation.AddError("SHADOW_CALIBRATION_QUEUE_FULL",
                "A shadow-validation signal was dropped because its background queue is full; any active holdout is invalid.");
        }
        return validation;
    }

    public ValidationResult BeginValidation(SimulationCalibration candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ValidationResult validation = new();
        if (!queue_.Writer.TryWrite(new BeginCommand(candidate)))
        {
            validation.AddError("SHADOW_CALIBRATION_QUEUE_FULL",
                "The candidate could not be queued for shadow validation.");
        }
        return validation;
    }

    public async ValueTask DisposeAsync()
    {
        queue_.Writer.TryComplete();
        await worker_.ConfigureAwait(false);
    }

    private async Task ProcessAsync()
    {
        await foreach (ShadowCommand command in queue_.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            switch (command)
            {
                case BeginCommand begin:
                    BeginOnWorker(begin.Candidate);
                    break;
                case FrameCommand frame:
                    ProcessFrame(frame.Frame);
                    break;
            }
        }
    }

    private void BeginOnWorker(SimulationCalibration candidate)
    {
        if (session_ != null)
        {
            ValidationResult superseded = new();
            superseded.AddWarning("SHADOW_CALIBRATION_SUPERSEDED",
                "A newer candidate replaced this candidate before its holdout window completed.");
            Publish(new ShadowCalibrationResult(
                session_.Candidate, false, double.NaN, double.NaN,
                session_.SampleCount, session_.ObservationCount, session_.Duration, superseded));
            session_ = null;
        }
        try
        {
            CoupledSimulationCheckpoint activeCheckpoint = liveSimulation_.CaptureCheckpoint();
            CoupledSimulationCheckpoint candidateCheckpoint = liveSimulation_.CaptureCheckpoint();
            ValidationResult validation = candidate.Validate(activeCheckpoint.Specification);
            CoupledSimulation activeShadow = shadowFactory_(activeCheckpoint);
            CoupledSimulation candidateShadow = shadowFactory_(candidateCheckpoint);
            if (ReferenceEquals(activeShadow, liveSimulation_) ||
                ReferenceEquals(candidateShadow, liveSimulation_) ||
                ReferenceEquals(activeShadow, candidateShadow))
            {
                validation.AddError("SHADOW_CALIBRATION_ISOLATION",
                    "The shadow factory must return two distinct simulators that are also distinct from the production simulator.");
            }
            validation.Merge(activeShadow.RestoreCheckpoint(activeCheckpoint));
            validation.Merge(candidateShadow.RestoreCheckpoint(candidateCheckpoint));
            if (validation.IsValid)
            {
                validation.Merge(candidateShadow.ApplyCalibration(candidate));
            }
            if (!validation.IsValid)
            {
                Publish(Failed(candidate, validation));
                return;
            }
            session_ = new ValidationSession(
                candidate, activeShadow, candidateShadow, lastFrameTimestamp_);
        }
        catch (Exception exception)
        {
            ValidationResult validation = new();
            validation.AddError("SHADOW_CALIBRATION_INITIALIZATION", exception.Message);
            Publish(Failed(candidate, validation));
        }
    }

    private void ProcessFrame(CalibrationSignalFrame frame)
    {
        if (Interlocked.Exchange(ref queueOverflowed_, 0) != 0)
        {
            lastFrameTimestamp_ = frame.Timestamp;
            if (session_ != null)
            {
                ValidationResult overflow = new();
                overflow.AddError("SHADOW_CALIBRATION_SIGNAL_GAP",
                    "Shadow validation stopped because a full replay queue created a gap in the command stream.");
                Publish(Failed(session_.Candidate, overflow, session_));
                session_ = null;
            }
            return;
        }
        DateTimeOffset? previousGlobal = lastFrameTimestamp_;
        lastFrameTimestamp_ = frame.Timestamp;
        ValidationSession? session = session_;
        if (session == null)
        {
            return;
        }
        DateTimeOffset? previous = session.LastTimestamp ?? previousGlobal;
        session.LastTimestamp = frame.Timestamp;
        session.StartTimestamp ??= previous ?? frame.Timestamp;
        if (!previous.HasValue || frame.Timestamp <= previous.Value)
        {
            return;
        }
        double timeStep = (frame.Timestamp - previous.Value).TotalSeconds;
        CoupledStepInputs inputs = frame.ReplayInputs ?? new CoupledStepInputs(
            frame.AppliedTopAxialVelocity,
            frame.AppliedTopAngularVelocity,
            frame.AppliedInletFlowRate,
            frame.MeasuredAnnularOutletPressure ?? options_.DefaultAnnularOutletPressure);
        CoupledStepResult active = session.ActiveShadow.Advance(timeStep, inputs);
        CoupledStepResult candidate = session.CandidateShadow.Advance(timeStep, inputs);
        ValidationResult validation = new();
        validation.Merge(active.Validation);
        validation.Merge(candidate.Validation);
        if (!validation.IsValid)
        {
            validation.AddError("SHADOW_CALIBRATION_REPLAY",
                "Active or candidate shadow simulation failed during the holdout replay.");
            Publish(Failed(session.Candidate, validation, session));
            session_ = null;
            return;
        }
        double activeSquares = session.ActiveSquaredResidual;
        double candidateSquares = session.CandidateSquaredResidual;
        int observations = Score(frame, active.Snapshot,
            ref activeSquares, ref candidateSquares, candidate.Snapshot);
        session.ActiveSquaredResidual = activeSquares;
        session.CandidateSquaredResidual = candidateSquares;
        if (observations > 0)
        {
            session.SampleCount++;
            session.ObservationCount += observations;
        }
        if (session.Duration < options_.MinimumValidationDuration ||
            session.SampleCount < options_.MinimumValidationSamples ||
            session.ObservationCount < options_.MinimumComparableObservations)
        {
            return;
        }
        double activeRms = System.Math.Sqrt(
            session.ActiveSquaredResidual / session.ObservationCount);
        double candidateRms = System.Math.Sqrt(
            session.CandidateSquaredResidual / session.ObservationCount);
        double requiredImprovement = System.Math.Max(
            options_.MinimumAbsoluteNormalizedRootMeanSquareImprovement,
            activeRms * options_.RequiredRelativeImprovement);
        bool accepted = candidateRms <= options_.MaximumCandidateNormalizedRootMeanSquareResidual &&
            activeRms - candidateRms >= requiredImprovement;
        if (!accepted)
        {
            validation.AddWarning("SHADOW_CALIBRATION_NO_IMPROVEMENT",
                "The candidate did not improve the holdout residual enough to replace the active calibration.");
        }
        Publish(new ShadowCalibrationResult(
            session.Candidate, accepted, activeRms, candidateRms,
            session.SampleCount, session.ObservationCount, session.Duration, validation));
        session_ = null;
    }

    private static int Score(
        CalibrationSignalFrame frame,
        CoupledSnapshot active,
        ref double activeSquares,
        ref double candidateSquares,
        CoupledSnapshot candidate)
    {
        CalibrationMeasurementUncertainty uncertainty = frame.Uncertainty ?? new();
        int count = 0;
        Add(frame.MeasuredHookLoad, active.Mechanics.TopForce, candidate.Mechanics.TopForce,
            uncertainty.HookLoad, ref activeSquares, ref candidateSquares, ref count);
        Add(frame.MeasuredTopTorque, active.Mechanics.TopTorque, candidate.Mechanics.TopTorque,
            uncertainty.TopTorque, ref activeSquares, ref candidateSquares, ref count);
        Add(frame.MeasuredSurfacePressure, active.Hydraulics.InletPressure,
            candidate.Hydraulics.InletPressure, uncertainty.SurfacePressure,
            ref activeSquares, ref candidateSquares, ref count);
        Add(frame.MeasuredInternalPressureAboveBit, active.Hydraulics.InternalPressureAboveBit,
            candidate.Hydraulics.InternalPressureAboveBit, uncertainty.InternalBitPressure,
            ref activeSquares, ref candidateSquares, ref count);
        Add(frame.MeasuredAnnularPressureAboveBit, active.Hydraulics.AnnularPressureAboveBit,
            candidate.Hydraulics.AnnularPressureAboveBit, uncertainty.AnnularBitPressure,
            ref activeSquares, ref candidateSquares, ref count);
        if (active.BitRock != null && candidate.BitRock != null)
        {
            Add(frame.MeasuredWeightOnBit, active.BitRock.WeightOnBit, candidate.BitRock.WeightOnBit,
                uncertainty.WeightOnBit, ref activeSquares, ref candidateSquares, ref count);
            Add(frame.MeasuredTorqueOnBit, active.BitRock.TorqueOnBit, candidate.BitRock.TorqueOnBit,
                uncertainty.TorqueOnBit, ref activeSquares, ref candidateSquares, ref count);
            Add(frame.MeasuredRateOfPenetration, active.BitRock.RateOfPenetration,
                candidate.BitRock.RateOfPenetration, uncertainty.RateOfPenetration,
                ref activeSquares, ref candidateSquares, ref count);
            Add(frame.MeasuredBitAngularVelocity, active.BitRock.BitAngularVelocity,
                candidate.BitRock.BitAngularVelocity, uncertainty.BitAngularVelocity,
                ref activeSquares, ref candidateSquares, ref count);
        }
        return count;
    }

    private static void Add(
        double? measured,
        double active,
        double candidate,
        double uncertainty,
        ref double activeSquares,
        ref double candidateSquares,
        ref int count)
    {
        if (!measured.HasValue || !ValidationNumbers.IsFinite(active) ||
            !ValidationNumbers.IsFinite(candidate))
        {
            return;
        }
        activeSquares += Square((active - measured.Value) / uncertainty);
        candidateSquares += Square((candidate - measured.Value) / uncertainty);
        count++;
    }

    private void Publish(ShadowCalibrationResult result) => ValidationCompleted?.Invoke(result);

    private static ShadowCalibrationResult Failed(
        SimulationCalibration candidate,
        ValidationResult validation,
        ValidationSession? session = null) => new(
            candidate, false, double.NaN, double.NaN,
            session?.SampleCount ?? 0,
            session?.ObservationCount ?? 0,
            session?.Duration ?? 0.0,
            validation);

    private static double Square(double value) => value * value;

    private abstract record ShadowCommand;
    private sealed record BeginCommand(SimulationCalibration Candidate) : ShadowCommand;
    private sealed record FrameCommand(CalibrationSignalFrame Frame) : ShadowCommand;

    private sealed class ValidationSession
    {
        public ValidationSession(
            SimulationCalibration candidate,
            CoupledSimulation activeShadow,
            CoupledSimulation candidateShadow,
            DateTimeOffset? lastTimestamp)
        {
            Candidate = candidate;
            ActiveShadow = activeShadow;
            CandidateShadow = candidateShadow;
            LastTimestamp = lastTimestamp;
            StartTimestamp = lastTimestamp;
        }

        public SimulationCalibration Candidate { get; }
        public CoupledSimulation ActiveShadow { get; }
        public CoupledSimulation CandidateShadow { get; }
        public DateTimeOffset? StartTimestamp { get; set; }
        public DateTimeOffset? LastTimestamp { get; set; }
        public int SampleCount { get; set; }
        public int ObservationCount { get; set; }
        public double ActiveSquaredResidual { get; set; }
        public double CandidateSquaredResidual { get; set; }
        public double Duration => StartTimestamp.HasValue && LastTimestamp.HasValue
            ? (LastTimestamp.Value - StartTimestamp.Value).TotalSeconds
            : 0.0;
    }
}

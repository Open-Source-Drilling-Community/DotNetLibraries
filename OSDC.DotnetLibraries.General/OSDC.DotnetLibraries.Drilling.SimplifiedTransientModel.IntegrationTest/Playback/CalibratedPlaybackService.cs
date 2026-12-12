using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel;
using OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest.Simulation;

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest.Playback;

public sealed class CalibratedPlaybackService : IAsyncDisposable
{
    private const int ResultIntervalSeconds = 10;
    private const int CheckpointIntervalSeconds = 60;
    private const double FillConfirmationPressureRise = 5.0e5;
    private const double FillConfirmationPressureHysteresis = 1.0e5;
    private const double FillConfirmationDwellSeconds = 3.0;
    private const double MinimumFillFlow = 1.0e-4;
    private readonly object gate_ = new();
    private readonly string casePath_;
    private readonly double initialBottomHoleDepth_;
    private readonly AnonymizedPlaybackCase playback_;
    private readonly string resultDirectory_;
    private readonly string resultPath_;
    private readonly string statePath_;
    private readonly JsonSerializerOptions json_ = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };
    private readonly List<PlaybackResult> results_ = new();
    private CancellationTokenSource? runCancellation_;
    private Task? runTask_;
    private EightInchRuntime? runtime_;
    private SimulationCalibrationManager? calibrationManager_;
    private StreamingCalibrationEngine? calibrationEngine_;
    private SimulationCalibration? activeCalibration_;
    private int nextIndex_;
    private bool complete_;
    private bool healthy_ = true;
    private string message_ = "Ready. Start from scratch or resume a saved run.";
    private DateTimeOffset? lastSavedAt_;
    private double wallClockSpeed_;
    private double? accumulatedActiveSeconds_;
    private bool activeWallClockIsPartial_;
    private Stopwatch? activeSegmentClock_;
    private readonly SemaphoreSlim playbackControl_ = new(1, 1);
    private double rotatingOffBottomTorqueTare_;
    private bool hasTorqueTare_;
    private bool inSlips_;
    private bool surfaceLineFilled_;
    private double? internalLiquidLevelDepth_;
    private double? annularLiquidLevelDepth_;
    private bool internalFillAwaitingPressureConfirmation_;
    private double fillPressureConfirmationDwell_;
    private double stationaryMeasuredHook_;
    private double stationaryModeledHook_;
    private double stationaryHookBitDepth_;
    private bool hasStationaryHookReference_;
    private readonly Guid massCalibrationId_ = Guid.NewGuid();
    private long massCalibrationRevision_;
    private readonly Dictionary<string, StringMassRegression> massRegressions_ = new(StringComparer.Ordinal);
    private string? observedActiveMassSection_;
    private int loadPathRegime_;
    private bool topDriveConnected_;
    private double? inferredActiveStringLength_;
    private bool standConnectionArmed_;
    private int lastAxialDirection_ = 1;
    private double? lastConnectionBitDepth_;
    private double elevatorHookLoadTare_;
    private double topDriveHookLoadTare_;
    private double lastMassCalibrationTime_ = double.NegativeInfinity;
    private readonly Queue<HydraulicScaleObservation> hydraulicScaleWindow_ = new();
    private readonly Dictionary<(int DepthBand, int FlowBand), PersistedHydraulicReference> hydraulicReferences_ = new();
    private double lastHydraulicScaleCalibrationTime_ = double.NegativeInfinity;
    private bool bitCalibrationInitialized_;
    private readonly Queue<SurfaceHookLoadObservation> surfaceHookLoadWindow_ = new();
    private double lastSurfaceHookLoadCalibrationTime_ = double.NegativeInfinity;
    private readonly Queue<WobReferenceObservation> wobReferences_ = new();
    private readonly Queue<StreamingCalibrationResult> pendingCalibrationResults_ = new();
    private double surfaceWeightOnBitBias_;
    private double surfaceWeightOnBitBiasVariance_ = 20_000.0 * 20_000.0;
    private double slipsEntryDwell_;
    private double slipsReleaseDwell_;
    private WobEstimate latestWobEstimate_ = WobEstimate.OffBottom;

    public CalibratedPlaybackService(string casePath, string playbackPath)
    {
        casePath_ = casePath;
        ExtractedEightInchCase configuredCase = ExtractedEightInchCase.Load(casePath);
        ConfiguredBhaPressureLossCoefficient = configuredCase.BhaPressureLossCoefficient;
        initialBottomHoleDepth_ = configuredCase.BottomHoleDepth;
        BhaPolicy = configuredCase.BhaPlaybackPolicy;
        playback_ = AnonymizedPlaybackCase.Load(playbackPath);
        resultDirectory_ = Path.Combine(AppContext.BaseDirectory, "PlaybackResults");
        resultPath_ = Path.Combine(resultDirectory_, "results-v26.ndjson");
        statePath_ = Path.Combine(resultDirectory_, "state-v26.json");
        LoadPersistedResults();
        if (File.Exists(statePath_))
        {
            message_ = $"Saved progress found at {results_.LastOrDefault()?.Time ?? 0.0:F0} s.";
            try
            {
                using FileStream stream = File.OpenRead(statePath_);
                RestoreActiveTime(JsonSerializer.Deserialize<PersistedPlaybackState>(stream, json_));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                // Timing is optional for the initial view; resume still validates the checkpoint.
            }
        }
    }

    public event Action? Changed;

    public string ResultDirectory => resultDirectory_;
    public bool HasSavedState => File.Exists(statePath_);
    public double? ConfiguredBhaPressureLossCoefficient { get; }
    public BhaPlaybackPolicy BhaPolicy { get; }

    public PlaybackStatus GetStatus(double? fromTime = null, double? toTime = null, int maximumPoints = 900)
    {
        lock (gate_)
        {
            IEnumerable<PlaybackResult> filtered = results_;
            if (fromTime.HasValue)
            {
                filtered = filtered.Where(result => result.Time >= fromTime.Value);
            }
            if (toTime.HasValue)
            {
                filtered = filtered.Where(result => result.Time <= toTime.Value);
            }
            PlaybackResult[] available = filtered.ToArray();
            int stride = System.Math.Max(1, (int)System.Math.Ceiling((double)available.Length / System.Math.Max(1, maximumPoints)));
            PlaybackResult[] display = available.Where((_, index) => index % stride == 0).ToArray();
            bool running = runTask_ is { IsCompleted: false };
            return new PlaybackStatus(
                running, complete_, healthy_, message_, nextIndex_, playback_.Samples.Count,
                nextIndex_ == 0 ? 0.0 : playback_.Samples[System.Math.Min(nextIndex_ - 1, playback_.Samples.Count - 1)].Time,
                playback_.Duration, wallClockSpeed_,
                (int)System.Math.Min(int.MaxValue, activeCalibration_?.Identity.Revision ?? 0),
                ActiveHookLoadTare,
                lastSavedAt_, Array.AsReadOnly(display), ActiveWallClockSeconds(), activeWallClockIsPartial_);
        }
    }

    public Task StartFromScratchAsync() => WithPlaybackControlAsync(StartFromScratchCoreAsync);

    private async Task StartFromScratchCoreAsync()
    {
        await StopAsync(save: false).ConfigureAwait(false);
        lock (gate_)
        {
            Directory.CreateDirectory(resultDirectory_);
            File.Delete(resultPath_);
            File.Delete(statePath_);
            results_.Clear();
            nextIndex_ = 0;
            accumulatedActiveSeconds_ = 0.0;
            activeWallClockIsPartial_ = false;
            complete_ = false;
            healthy_ = true;
            activeCalibration_ = null;
            message_ = "Starting anonymized playback from zero.";
            ResetEstimatorPriors();
            surfaceLineFilled_ = false;
            internalLiquidLevelDepth_ = null;
            annularLiquidLevelDepth_ = null;
            internalFillAwaitingPressureConfirmation_ = false;
            fillPressureConfirmationDwell_ = 0.0;
            inferredActiveStringLength_ = null;
            standConnectionArmed_ = false;
            lastAxialDirection_ = 1;
            lastConnectionBitDepth_ = null;
            elevatorHookLoadTare_ = playback_.InitialHookLoadTare;
            topDriveHookLoadTare_ = playback_.InitialHookLoadTare;
            surfaceWeightOnBitBias_ = 0.0;
            surfaceWeightOnBitBiasVariance_ = 20_000.0 * 20_000.0;
        }
        await StartLoopAsync(null).ConfigureAwait(false);
    }

    public Task ResumeSavedAsync() => WithPlaybackControlAsync(ResumeSavedCoreAsync);

    private async Task ResumeSavedCoreAsync()
    {
        await StopAsync(save: false).ConfigureAwait(false);
        PersistedPlaybackState? persisted = await ReadSavedStateAsync().ConfigureAwait(false);
        lock (gate_)
        {
            nextIndex_ = System.Math.Clamp(persisted?.NextIndex ?? 0, 0, playback_.Samples.Count);
            RestoreActiveTime(persisted);
            complete_ = nextIndex_ >= playback_.Samples.Count;
            healthy_ = true;
            message_ = persisted == null
                ? "No saved state was found; starting from zero."
                : $"Resuming from saved sample {nextIndex_:N0}.";
            ResetEstimatorPriors();
            foreach (PersistedHydraulicReference reference in persisted?.HydraulicReferences ?? [])
            {
                hydraulicReferences_[(reference.DepthBand, reference.FlowBand)] = reference;
            }
            lastHydraulicScaleCalibrationTime_ = persisted?.LastHydraulicReferenceTime ?? double.NegativeInfinity;
            bitCalibrationInitialized_ = persisted?.BitCalibrationInitialized ?? false;
            inSlips_ = persisted?.InSlips ?? false;
            surfaceLineFilled_ = persisted?.SurfaceLineFilled == true || playback_.Samples
                .Take(nextIndex_)
                .Any(sample => (sample.InletFlow ?? 0.0) > 1.0e-6);
            internalLiquidLevelDepth_ = persisted?.InternalLiquidLevelDepth;
            annularLiquidLevelDepth_ = persisted?.AnnularLiquidLevelDepth;
            internalFillAwaitingPressureConfirmation_ = persisted?.InternalFillAwaitingPressureConfirmation ?? false;
            fillPressureConfirmationDwell_ = persisted?.FillPressureConfirmationDwell ?? 0.0;
            inferredActiveStringLength_ = persisted?.InferredActiveStringLength;
            standConnectionArmed_ = persisted?.StandConnectionArmed ?? false;
            lastAxialDirection_ = persisted?.LastAxialDirection ?? 1;
            lastConnectionBitDepth_ = persisted?.LastConnectionBitDepth;
            elevatorHookLoadTare_ = persisted?.ElevatorHookLoadTare ?? playback_.InitialHookLoadTare;
            topDriveHookLoadTare_ = persisted?.TopDriveHookLoadTare ?? playback_.InitialHookLoadTare;
            topDriveConnected_ = persisted?.TopDriveConnected ?? false;
            surfaceWeightOnBitBias_ = persisted?.SurfaceWeightOnBitBias ?? 0.0;
            surfaceWeightOnBitBiasVariance_ = persisted?.SurfaceWeightOnBitBiasVariance ??
                20_000.0 * 20_000.0;
            slipsEntryDwell_ = persisted?.SlipsEntryDwell ?? 0.0;
            slipsReleaseDwell_ = persisted?.SlipsReleaseDwell ?? 0.0;
            wobReferences_.Clear();
            foreach (PersistedWobReference reference in persisted?.WobReferences ??
                Array.Empty<PersistedWobReference>())
            {
                if (double.IsFinite(reference.HookResidual) &&
                    System.Math.Abs(reference.HookResidual) <= 1_000_000.0)
                {
                    wobReferences_.Enqueue(new WobReferenceObservation(
                        reference.Time, reference.BitDepth, reference.AxialVelocity,
                        reference.AngularVelocity, reference.Flow, reference.HookResidual));
                }
            }
        }
        await StartLoopAsync(persisted?.Calibration).ConfigureAwait(false);
    }

    public Task PauseAsync() => WithPlaybackControlAsync(PauseCoreAsync);

    private async Task PauseCoreAsync()
    {
        await StopAsync(save: true).ConfigureAwait(false);
        lock (gate_)
        {
            if (healthy_ && !complete_)
            {
                message_ = "Playback paused. The latest accepted state remains saved.";
            }
        }
        NotifyChanged();
    }

    private Task StartLoopAsync(PersistedCalibration? persisted)
    {
        lock (gate_)
        {
            if (complete_)
            {
                message_ = "Playback is already complete. Restart from scratch to run it again.";
                return Task.CompletedTask;
            }
            var cancellation = new CancellationTokenSource();
            runCancellation_ = cancellation;
            runTask_ = Task.Run(() => RunAsync(persisted, cancellation.Token));
            return Task.CompletedTask;
        }
    }

    private async Task RunAsync(PersistedCalibration? persisted, CancellationToken cancellationToken)
    {
        Stopwatch wall = Stopwatch.StartNew();
        double simulatedAtStart;
        lock (gate_)
        {
            activeSegmentClock_ = wall;
            simulatedAtStart = nextIndex_ == 0 ? 0.0 : playback_.Samples[nextIndex_ - 1].Time;
        }
        try
        {
            await DisposeCalibrationEngineAsync().ConfigureAwait(false);
            InitializeRuntime(persisted);
            while (!cancellationToken.IsCancellationRequested)
            {
                int index;
                lock (gate_)
                {
                    index = nextIndex_;
                }
                if (index >= playback_.Samples.Count)
                {
                    break;
                }
                PlaybackSample sample = playback_.Samples[index];
                PlaybackSample? previous = index == 0 ? null : playback_.Samples[index - 1];
                ProcessSample(sample, previous);
                lock (gate_)
                {
                    nextIndex_ = index + 1;
                    double elapsedSimulation = sample.Time - simulatedAtStart;
                    wallClockSpeed_ = elapsedSimulation / System.Math.Max(wall.Elapsed.TotalSeconds, 1.0e-6);
                }
                if ((int)sample.Time % CheckpointIntervalSeconds == 0)
                {
                    await SaveStateAsync(cancellationToken).ConfigureAwait(false);
                }
                if (index % 250 == 0)
                {
                    NotifyChanged();
                    await Task.Yield();
                }
            }
            if (!cancellationToken.IsCancellationRequested)
            {
                calibrationEngine_?.Flush();
                FinishActiveSegment();
                await SaveStateAsync(CancellationToken.None).ConfigureAwait(false);
                lock (gate_)
                {
                    complete_ = true;
                    message_ = "Playback complete; results and final calibration are saved.";
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            FinishActiveSegment();
            lock (gate_)
            {
                healthy_ = false;
                message_ = $"PLAYBACK_FAILURE: {exception.GetType().Name}: {exception.Message}";
            }
            await SaveFailedRunTimeAsync().ConfigureAwait(false);
        }
        finally
        {
            FinishActiveSegment();
            NotifyChanged();
        }
    }

    // Call under gate_, or while constructing before the service is shared.
    private double? ActiveWallClockSeconds() => activeSegmentClock_ is { } clock
        ? accumulatedActiveSeconds_.GetValueOrDefault() + clock.Elapsed.TotalSeconds
        : accumulatedActiveSeconds_;

    private void RestoreActiveTime(PersistedPlaybackState? state)
    {
        accumulatedActiveSeconds_ = state?.ActiveWallClockSeconds is double seconds &&
            double.IsFinite(seconds) && seconds >= 0.0 ? seconds : null;
        activeWallClockIsPartial_ = state?.ActiveWallClockIsPartial == true ||
            (state?.NextIndex > 0 && !accumulatedActiveSeconds_.HasValue);
    }

    private void FinishActiveSegment()
    {
        lock (gate_)
        {
            if (activeSegmentClock_ is { } clock)
            {
                clock.Stop();
                accumulatedActiveSeconds_ = ActiveWallClockSeconds();
                activeSegmentClock_ = null;
            }
        }
    }

    private void InitializeRuntime(PersistedCalibration? persisted)
    {
        PlaybackSample sample = playback_.Samples[System.Math.Min(nextIndex_, playback_.Samples.Count - 1)];
        runtime_ = CreateRuntime(sample);
        if (persisted == null)
        {
            internalFillAwaitingPressureConfirmation_ = InternalColumnNeedsFill(runtime_);
            fillPressureConfirmationDwell_ = 0.0;
        }
        SimulationCalibration initial = persisted == null
            ? SimulationCalibration.FromSpecification(runtime_.Specification)
            : RestoreCalibration(runtime_.Specification, runtime_.Case.BhaPlaybackPolicy, persisted);
        if (persisted == null)
        {
            initial = initial with
            {
                Mechanics = initial.Mechanics with
                {
                    // Surface pressure reaction depends on the rig load path; it is not the
                    // drill-pipe flow area by definition. Start neutral and identify it only
                    // from stable off-bottom pressure excitation in the measured hook load.
                    SurfaceHookLoadPressureArea = 0.0
                }
            };
        }
        if (persisted != null)
        {
            ValidationResult application = runtime_.Simulation.ApplyCalibration(initial);
            EnsureValid(application, "saved calibration");
        }
        activeCalibration_ = initial;
        SimulationSpecification calibratedReference = initial.ApplyTo(runtime_.Specification);
        calibrationManager_ = new SimulationCalibrationManager(calibratedReference);
        calibrationEngine_ = new StreamingCalibrationEngine(
            calibratedReference,
            calibrationManager_,
            new StreamingCalibrationOptions(
                MinimumWindowDuration: 8.0,
                MinimumSamples: 8,
                FlowStabilityTolerance: 8.0e-4,
                AxialVelocityStabilityTolerance: 0.015,
                AngularVelocityStabilityTolerance: 0.5,
                BitRelativeStabilityTolerance: 0.50,
                QueueCapacity: 128,
                AutomaticallyAccept: true,
                AutomaticallyActivate: false,
                MaximumWindowDuration: 30.0,
                MinimumRotaryWindowDuration: 6.0,
                MinimumRotarySamples: 7),
            new CalibrationSpecification(
                MinimumMechanicalFrictionCoefficient: 0.10,
                MaximumMechanicalFrictionCoefficient: 0.50,
                MaximumNormalizedRootMeanSquareResidual: 3.0),
            applyCalibration: ApplyCalibration);
        calibrationEngine_.CalibrationCompleted += CalibrationCompleted;
    }

    private EightInchRuntime CreateRuntime(PlaybackSample sample)
    {
        double bitDepth = System.Math.Clamp(
            sample.BitDepth ?? 5.0, AnonymizedPlaybackCase.MinimumModeledBitDepth, 2190.0);
        double holeDepth = System.Math.Clamp(PlaybackHoleDepth(sample, bitDepth), bitDepth, 2190.0);
        if (holeDepth - bitDepth < 1.0e-3)
        {
            bitDepth = System.Math.Max(AnonymizedPlaybackCase.MinimumModeledBitDepth, holeDepth - 1.0e-3);
        }
        // BLOCKPOS is travelling-equipment position, not an unconditional pipe-top elevation:
        // top-drive, elevator, and in-slips configurations have different kinematics. Until the
        // engagement state is observable, retain BLOCKPOS as the rebase proxy but never interpret
        // a negative value as a negative active-string length. The upper limit includes more than
        // 3 m margin over the observed block maximum.
        if (!inferredActiveStringLength_.HasValue)
        {
            double elevatorTop = System.Math.Max(0.0,
                (sample.BlockElevation ?? 28.0) - AnonymizedPlaybackCase.EstimatedBailsAndElevatorLength);
            inferredActiveStringLength_ = bitDepth + elevatorTop;
            lastConnectionBitDepth_ ??= bitDepth;
        }
        double elevation = System.Math.Clamp(
            inferredActiveStringLength_.Value - bitDepth,
            AnonymizedPlaybackCase.MinimumModeledTopOfStringElevation,
            AnonymizedPlaybackCase.MaximumModeledTopOfStringElevation);
        EightInchRuntime runtime = EightInchCaseFactory.Create(
            casePath_,
            mechanicalFrictionModel: MechanicalFrictionModel.StaticKineticStribeck,
            rheologyModelKind: RheologyModelKind.PowerLaw,
            includeSubBitGelPressure: true,
            includeTransientHeatTransfer: false,
            mechanicalDynamicsMode: MechanicalDynamicsMode.SteadyState,
            hydraulicDynamicsMode: HydraulicDynamicsMode.Transient,
            cuttingsTransportMode: CuttingsTransportMode.Transient,
            maximumRateOfPenetration: 200.0 / 3600.0,
            initialTopOfStringElevation: elevation,
            maximumTopOfStringElevation: AnonymizedPlaybackCase.MaximumModeledTopOfStringElevation,
            initialInternalLiquidLevelDepth: System.Math.Clamp(
                internalLiquidLevelDepth_ ?? bitDepth, -System.Math.Max(0.0, elevation - 1.0e-6), bitDepth),
            initialAnnularLiquidLevelDepth: System.Math.Clamp(
                annularLiquidLevelDepth_ ?? 0.0, 0.0, holeDepth),
            annulusAutoFill: (sample.InletFlow ?? 0.0) <= 1.0e-6,
            initialBitDepth: bitDepth,
            initialBottomHoleDepth: holeDepth);
        if (activeCalibration_ != null && activeCalibration_.Identity != CalibrationIdentity.Reference)
        {
            EnsureValid(runtime.Simulation.ApplyCalibration(activeCalibration_), "active calibration after a connection rebase");
        }
        return runtime;
    }

    private double PlaybackHoleDepth(PlaybackSample sample, double bitDepth)
    {
        double reported = sample.HoleDepth ?? bitDepth;
        bool measuredOffBottom = (sample.WeightOnBit ?? 0.0) <= 1000.0;
        if (!measuredOffBottom)
        {
            return System.Math.Max(reported, bitDepth);
        }

        // During RIH the source hole-depth channel follows the reconstructed bit depth long
        // before actual tagging. The documented top of cement in the case file is the
        // pre-existing bottom; retain a small clearance while WOB says that the bit is still off bottom.
        return System.Math.Max(
            System.Math.Max(reported, initialBottomHoleDepth_),
            bitDepth + 0.5);
    }

    private double ReconstructAxialVelocity(PlaybackSample sample, PlaybackSample? previous)
    {
        // Backward differences only: a live twin cannot see the next sample.
        if (previous?.BlockElevation is double oldBlock && sample.BlockElevation is double block &&
            sample.Time > previous.Time)
        {
            // BLOCKPOS is positive upward while model axial velocity is positive downward.
            return -(block - oldBlock) / (sample.Time - previous.Time);
        }
        if (previous?.BitDepth is double previousBit && sample.BitDepth is double bit &&
            sample.Time > previous.Time)
        {
            return (bit - previousBit) / (sample.Time - previous.Time);
        }
        return 0.0;
    }

    private static bool BlockTelemetryResumed(PlaybackSample sample, PlaybackSample? previous) =>
        sample.BlockElevation.HasValue && previous is not null &&
        (!previous.BlockElevation.HasValue || sample.Time - previous.Time > 2.0);

    private bool IsRecoveringBlockTelemetry(PlaybackSample sample)
    {
        for (int i = nextIndex_; i > 0 && sample.Time - playback_.Samples[i].Time <= 10.0; i--)
        {
            if (BlockTelemetryResumed(playback_.Samples[i], playback_.Samples[i - 1]))
            {
                return true;
            }
        }
        return false;
    }

    private static double? LocalBlockAxialVelocity(PlaybackSample sample, PlaybackSample? previous)
    {
        if (sample.BlockElevation is not double block ||
            previous?.BlockElevation is not double previousBlock ||
            sample.Time - previous.Time is not (> 0.0 and <= 2.0))
        {
            return null;
        }
        return (previousBlock - block) / (sample.Time - previous.Time);
    }

    internal static double SelectRecoveryAxialVelocity(double reported, double blockVelocity) =>
        System.Math.Abs(reported - blockVelocity) > System.Math.Max(0.10, 2.0 * System.Math.Abs(blockVelocity))
            ? blockVelocity : reported;

    private static bool HasMeasuredDrillingContact(PlaybackSample sample) =>
        sample.WeightOnBit is >= 5_000.0 and <= 250_000.0 &&
        sample.BitDepth is double bitDepth && sample.HoleDepth is double holeDepth &&
        System.Math.Abs(holeDepth - bitDepth) <= AnonymizedPlaybackCase.BitContactClearanceTolerance &&
        sample.TopAngularVelocity is >= 2.0 && sample.InletFlow is >= 5.0e-3;

    private void TryInitializeBitCalibration(PlaybackSample sample, EightInchRuntime runtime, bool inSlips)
    {
        const int sampleCount = 6;
        if (bitCalibrationInitialized_ || inSlips || nextIndex_ < sampleCount - 1 ||
            !HasMeasuredDrillingContact(sample) || runtime.Specification.BitRock is not { } bit ||
            activeCalibration_ is not { BitRock: MseBitRockCalibrationParameters mse } active ||
            calibrationManager_ == null ||
            !bit.FormationStrength.TryEvaluate(sample.HoleDepth!.Value, out double nominalStrength))
        {
            return;
        }

        var observations = playback_.Samples.Skip(nextIndex_ - sampleCount + 1).Take(sampleCount).ToArray();
        double duration = sample.Time - observations[0].Time;
        if (duration is < 4.0 or > 8.0 || observations.Any(point => !HasMeasuredDrillingContact(point)))
        {
            return;
        }

        double depthRop = (sample.HoleDepth.Value - observations[0].HoleDepth!.Value) / duration;
        double reportedRop = Median(observations.Select(point => point.RateOfPenetration ?? 0.0).ToArray());
        double rop = reportedRop > 0.0 ? reportedRop : depthRop;
        if (depthRop < 2.0e-3 || rop < 2.0e-3 || rop > bit.MaximumRateOfPenetration)
        {
            return;
        }

        // Surface WOB and depth advance are independent of the model's initial hook-load error.
        double wob = Median(observations.Select(point => point.WeightOnBit!.Value).ToArray()) - surfaceWeightOnBitBias_;
        double angularVelocity = Median(observations.Select(point => point.TopAngularVelocity!.Value).ToArray());
        if (wob < 5_000.0)
        {
            return;
        }
        double factor = FitStartupMseFactor(bit, nominalStrength, mse.KineticFrictionCoefficient, wob, angularVelocity, rop);
        long revision = System.Math.Max(active.Identity.Revision + 1, ++massCalibrationRevision_);
        massCalibrationRevision_ = revision;
        SimulationCalibration candidate = active with
        {
            Identity = new CalibrationIdentity(massCalibrationId_, revision,
                DateTimeOffset.UnixEpoch.AddSeconds(sample.Time + 1.0), "Measured first-contact MSE initialization"),
            BitRock = mse with { MseToCcsFactor = factor },
            Provenance = new CalibrationProvenance("Measured WOB, rotation, and penetration at first drilling contact",
                AcceptedSampleCount: sampleCount)
        };
        ValidationResult validation = calibrationManager_.RegisterProposed(candidate);
        if (validation.IsValid)
        {
            validation.Merge(calibrationManager_.SetStatus(candidate.Identity, CalibrationLifecycleStatus.Accepted));
        }
        if (validation.IsValid)
        {
            validation.Merge(ApplyCalibration(candidate));
        }
        if (validation.IsValid)
        {
            validation.Merge(calibrationManager_.SetStatus(candidate.Identity, CalibrationLifecycleStatus.Active));
        }
        EnsureValid(validation, "first-contact bit calibration");
        bitCalibrationInitialized_ = true;
        message_ = $"Initialized MSE-to-CCS to {factor:F3} from the first measured drilling interval.";
    }

    internal static double FitStartupMseFactor(BitRockSpecification bit, double nominalStrength,
        double frictionCoefficient, double wob, double angularVelocity, double rop)
    {
        double low = 0.05;
        double high = 3.00;
        for (int i = 0; i < 40; i++)
        {
            double middle = 0.5 * (low + high);
            double strength = nominalStrength * middle;
            double friction = frictionCoefficient * System.Math.Exp(-bit.StrengthDecayCoefficient * strength);
            double denominator = System.Math.Max(bit.DenominatorMargin, strength * bit.BitArea / bit.BitEfficiency - wob);
            if (friction * bit.BitDiameter * wob * angularVelocity / denominator > rop)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }
        return 0.5 * (low + high);
    }

    private void ProcessSample(PlaybackSample sample, PlaybackSample? previous)
    {
        ApplyPendingCalibrationResults();
        if (!surfaceLineFilled_ && (sample.InletFlow ?? 0.0) > 1.0e-6)
        {
            surfaceLineFilled_ = true;
        }
        if ((sample.InletFlow ?? 0.0) > 1.0e-6 && internalLiquidLevelDepth_ is null)
        {
            // Dry and filled hook loads are different physical regimes. Never let a baseline
            // from the dry string be interpreted as a friction response after filling.
            hasStationaryHookReference_ = false;
        }
        EightInchRuntime runtime = runtime_ ?? throw new InvalidOperationException("Playback runtime is not initialized.");
        CoupledSnapshot before = runtime.Simulation.GetSnapshot();
        double timeStep = previous == null ? 1.0 : System.Math.Clamp(sample.Time - previous.Time, 0.1, 2.0);
        double observedAngular = System.Math.Clamp(sample.TopAngularVelocity ?? 0.0, -40.0, 40.0);
        double flow = System.Math.Clamp(sample.InletFlow ?? 0.0, 0.0, 0.1);
        if (System.Math.Abs(observedAngular) > 0.05 || flow > 1.0e-6)
        {
            topDriveConnected_ = true;
        }
        bool wasInSlips = inSlips_;
        bool inSlips = UpdateObservedSlips(sample.HookLoad, timeStep);
        bool slipsChanged = inSlips != wasInSlips;
        StringLengthChange stringLengthChange = UpdateInferredStringLength(
            sample, before.BitRock?.BitDepth ?? runtime.Specification.Initialization.BitDepth, inSlips);
        if (wasInSlips && !inSlips && System.Math.Abs(observedAngular) <= 0.05 && flow <= 1.0e-6)
        {
            topDriveConnected_ = false;
        }
        double measuredBitDepth = sample.BitDepth ?? before.BitRock?.BitDepth ?? runtime.Specification.Initialization.BitDepth;
        double predictedBitDepth = before.BitRock?.BitDepth ?? measuredBitDepth;
        bool stringLengthChanged = stringLengthChange != StringLengthChange.None;
        double measuredHoleDepth = PlaybackHoleDepth(sample, measuredBitDepth);
        bool drillingTelemetryResumed = BlockTelemetryResumed(sample, previous) && HasMeasuredDrillingContact(sample);
        HydraulicDynamicsMode desiredHydraulics = HydraulicDynamicsMode.Transient;
        bool blockConfigurationChange = previous?.BlockElevation is double oldBlock &&
            sample.BlockElevation is double block && System.Math.Abs(block - oldBlock) > 10.0;
        bool connectionRebase = stringLengthChanged ||
            (slipsChanged && sample.BitDepth.HasValue) ||
            (drillingTelemetryResumed && System.Math.Abs(predictedBitDepth - measuredBitDepth) > 0.5) ||
            System.Math.Abs(predictedBitDepth - measuredBitDepth) > 2.5 ||
            System.Math.Abs((before.BitRock?.BottomHoleDepth ?? measuredHoleDepth) - measuredHoleDepth) > 5.0 ||
            runtime.Specification.Hydraulics.DynamicsMode != desiredHydraulics ||
            blockConfigurationChange;
        if (connectionRebase)
        {
            // A connection/rebase changes the bit depth and sometimes the active string length.
            // Preserve the amount of wet string measured upward from the bit, not the liquid
            // interface's absolute MD. Keeping the old MD would silently fill every newly added
            // interval below that interface while RIH, even when the pump has never run.
            double wetInternalLength = System.Math.Clamp(
                runtime.HydraulicGeometry.ActiveLength - before.Hydraulics.InternalLiquidLevelDepth,
                0.0,
                runtime.Specification.Initialization.ActiveStringLength);
            double nextBitDepth = System.Math.Clamp(
                sample.BitDepth ?? measuredBitDepth, AnonymizedPlaybackCase.MinimumModeledBitDepth, 2190.0);
            double nextTopElevation = System.Math.Clamp(
                (inferredActiveStringLength_ ?? nextBitDepth) - nextBitDepth,
                AnonymizedPlaybackCase.MinimumModeledTopOfStringElevation,
                AnonymizedPlaybackCase.MaximumModeledTopOfStringElevation);
            internalLiquidLevelDepth_ = System.Math.Clamp(
                nextBitDepth - wetInternalLength,
                -System.Math.Max(0.0, nextTopElevation - 1.0e-6),
                nextBitDepth);
            annularLiquidLevelDepth_ = before.Hydraulics.AnnularLiquidLevelDepth;
            runtime_ = runtime = CreateRuntime(sample);
            before = runtime.Simulation.GetSnapshot();
            if (stringLengthChange == StringLengthChange.StandAdded && InternalColumnNeedsFill(runtime))
            {
                internalFillAwaitingPressureConfirmation_ = true;
                fillPressureConfirmationDwell_ = 0.0;
            }
            hasStationaryHookReference_ = false;
            surfaceHookLoadWindow_.Clear();
        }
        TryInitializeBitCalibration(sample, runtime, inSlips);
        double observedAxial = sample.TopAxialVelocity ?? ReconstructAxialVelocity(sample, previous);
        if (sample.TopAxialVelocity.HasValue && IsRecoveringBlockTelemetry(sample) &&
            LocalBlockAxialVelocity(sample, previous) is double blockVelocity)
        {
            observedAxial = SelectRecoveryAxialVelocity(observedAxial, blockVelocity);
        }
        observedAxial = System.Math.Clamp(observedAxial, -0.5, 0.5);
        // BLOCKPOS is quantized and heave-compensated. Treat sub-2 mm/s differences as sensor
        // noise so the quasi-steady static-friction active set cannot accumulate fictitious
        // elastic displacement over thousands of samples.
        if (System.Math.Abs(observedAxial) < 2.0e-3)
        {
            observedAxial = 0.0;
        }
        double availablePipeAboveRte = System.Math.Max(0.0,
            runtime.Specification.Initialization.ActiveStringLength -
            (before.BitRock?.BitDepth ?? runtime.Specification.Initialization.BitDepth) -
            AnonymizedPlaybackCase.MinimumModeledTopOfStringElevation);
        double axial = inSlips ? 0.0 : System.Math.Min(observedAxial, availablePipeAboveRte / timeStep);
        double angular = inSlips ? 0.0 : observedAngular;
        InternalFillConfirmationMode fillConfirmation = UpdateInternalFillConfirmation(
            sample, runtime, flow, timeStep);
        InletMudPropertyMeasurement mud = new(
            101325.0, sample.InletTemperature, sample.InletDensity,
            sample.RheologyConsistency, sample.RheologyFlowIndex);
        CoupledStepInputs inputs = new(
                axial, angular, flow, runtime.Case.OutletPressure,
                AnnulusAutoFill: flow <= 1.0e-6,
                PassiveInletSupplyPressure: runtime.Case.OutletPressure,
                InletFluidTemperature: sample.InletTemperature,
                InletMudProperties: desiredHydraulics == HydraulicDynamicsMode.Transient ? mud : null,
                InternalFillConfirmation: fillConfirmation,
                SlipsBoundary: inSlips ? SlipsBoundaryMode.DigitalTwinInSlips : SlipsBoundaryMode.DigitalTwinOffSlips);
        int coarseSubsteps = desiredHydraulics == HydraulicDynamicsMode.Transient
            ? System.Math.Max(1, (int)System.Math.Ceiling(timeStep / 0.5))
            : 1;
        CoupledStepResult? step = null;
        double coarseStep = timeStep / coarseSubsteps;
        for (int substep = 0; substep < coarseSubsteps; substep++)
        {
            step = runtime.Simulation.Advance(coarseStep, inputs);
            if (!step.Validation.IsValid && step.Validation.Issues.Any(issue =>
                issue.Code == "HYDRAULIC_TRANSIENT_SUBSTEPS"))
            {
                int fineSubsteps = System.Math.Max(2, (int)System.Math.Ceiling(coarseStep / 0.1));
                for (int fine = 0; fine < fineSubsteps; fine++)
                {
                    step = runtime.Simulation.Advance(coarseStep / fineSubsteps, inputs);
                    EnsureValid(step.Validation, $"playback step at {sample.Time:R} s");
                }
                continue;
            }
            EnsureValid(step.Validation, $"playback step at {sample.Time:R} s");
        }
        CoupledSnapshot estimate = step!.Snapshot;
        internalLiquidLevelDepth_ = estimate.Hydraulics.InternalLiquidLevelDepth;
        annularLiquidLevelDepth_ = estimate.Hydraulics.AnnularLiquidLevelDepth;
        UpdateHookLoadTare(sample, runtime, inSlips, observedAxial, observedAngular, flow);
        if (sample.HookLoad is double grossHookForConnection &&
            grossHookForConnection - ActiveHookLoadTare <= 75_000.0 &&
            System.Math.Abs(observedAngular) <= 0.25)
        {
            standConnectionArmed_ = true;
        }
        loadPathRegime_ = topDriveConnected_ ? 1 : 0;
        double? measuredTopStringForce = MeasuredTopStringForce(sample, inSlips);
        latestWobEstimate_ = UpdateSurfaceWeightOnBit(
            sample, estimate, axial, angular, flow, inSlips, measuredTopStringForce);
        bool hydraulicResidualAcceptable = HydraulicResidualIsAcceptable(sample, estimate);
        UpdateTares(sample, estimate, inSlips, measuredTopStringForce);
        TryCalibrateSurfaceHookLoadTransfer(
            sample, estimate, axial, angular, flow, inSlips, measuredTopStringForce);
        TryCalibrateCommonHydraulicScale(sample, estimate, axial, angular, flow, inSlips);
        TryCalibrateStringMass(sample, estimate, axial, angular, flow, inSlips,
            measuredTopStringForce, hydraulicResidualAcceptable);
        PushCalibrationFrame(sample, estimate, axial, angular, flow, inSlips,
            measuredTopStringForce, latestWobEstimate_, hydraulicResidualAcceptable);
        if ((int)sample.Time % ResultIntervalSeconds == 0)
        {
            PlaybackResult result = CreateResult(sample, estimate, inSlips, measuredTopStringForce);
            lock (gate_)
            {
                results_.Add(result);
            }
            AppendResult(result);
        }
    }

    private StringLengthChange UpdateInferredStringLength(PlaybackSample sample, double predictedBitDepth, bool inSlips)
    {
        if (!inSlips && sample.TopAxialVelocity is double axial && System.Math.Abs(axial) >= 5.0e-3)
        {
            lastAxialDirection_ = axial > 0.0 ? 1 : -1;
        }
        if (inferredActiveStringLength_ is double inferredLength && sample.BitDepth is double bitDepth)
        {
            // The digital twin can be slightly ahead of the sampled bit-depth channel between
            // connection rebases. Reserve pipe for whichever depth is deeper; otherwise the
            // hydraulic mesh can reach its fixed active-string limit before the next source-depth
            // sample requests a geometry correction.
            double minimumRequiredLength = System.Math.Max(bitDepth, predictedBitDepth) +
                AnonymizedPlaybackCase.MinimumModeledTopOfStringElevation;
            if (inferredLength < minimumRequiredLength)
            {
                int stands = (int)System.Math.Ceiling(
                    (minimumRequiredLength - inferredLength) / AnonymizedPlaybackCase.NominalStandLength);
                inferredActiveStringLength_ = inferredLength + stands * AnonymizedPlaybackCase.NominalStandLength;
                lastConnectionBitDepth_ = bitDepth;
                standConnectionArmed_ = false;
                return StringLengthChange.GeometryCorrection;
            }
            if (lastAxialDirection_ < 0 &&
                inferredLength - bitDepth > AnonymizedPlaybackCase.MaximumModeledTopOfStringElevation)
            {
                int stands = (int)System.Math.Floor(
                    (inferredLength - bitDepth - AnonymizedPlaybackCase.MaximumModeledTopOfStringElevation) /
                    AnonymizedPlaybackCase.NominalStandLength) + 1;
                inferredActiveStringLength_ = System.Math.Max(
                    AnonymizedPlaybackCase.NominalStandLength,
                    inferredLength - stands * AnonymizedPlaybackCase.NominalStandLength);
                lastConnectionBitDepth_ = bitDepth;
                standConnectionArmed_ = false;
                return StringLengthChange.StandRemoved;
            }
        }
        if (inSlips || !standConnectionArmed_)
        {
            return StringLengthChange.None;
        }
        if (sample.HookLoad is not double grossHook ||
            grossHook - ActiveHookLoadTare <= 100_000.0)
        {
            return StringLengthChange.None;
        }
        double currentLength = inferredActiveStringLength_ ??
            (sample.BitDepth ?? 0.0) + System.Math.Max(0.0,
                (sample.BlockElevation ?? 28.0) - AnonymizedPlaybackCase.EstimatedBailsAndElevatorLength);
        double connectionBitDepth = sample.BitDepth ?? lastConnectionBitDepth_ ?? 0.0;
        int connectionDirection = !lastConnectionBitDepth_.HasValue ||
            connectionBitDepth >= lastConnectionBitDepth_.Value - 2.0
            ? 1
            : -1;
        double candidateLength = System.Math.Max(
            AnonymizedPlaybackCase.NominalStandLength,
            currentLength + connectionDirection * AnonymizedPlaybackCase.NominalStandLength);
        if (connectionDirection > 0 &&
            candidateLength - connectionBitDepth > AnonymizedPlaybackCase.MaximumModeledTopOfStringElevation)
        {
            standConnectionArmed_ = false;
            return StringLengthChange.None;
        }
        inferredActiveStringLength_ = candidateLength;
        lastConnectionBitDepth_ = connectionBitDepth;
        standConnectionArmed_ = false;
        return connectionDirection > 0
            ? StringLengthChange.StandAdded
            : StringLengthChange.StandRemoved;
    }

    /// <summary>
    /// A hook load this close to the tare is the block alone, so the string is in slips whether or not the
    /// entry dwell has flagged it yet (the first playback sample is the tare itself, so its force is zero).
    /// </summary>
    internal static bool IsSlipsTransferForce(double supportedStringForce, double tare) =>
        System.Math.Abs(supportedStringForce) <= SlipsTransferResidual(tare);

    private static double SlipsTransferResidual(double tare) => System.Math.Max(50_000.0, 0.12 * tare);

    private bool UpdateObservedSlips(double? hookLoad, double timeStep)
    {
        if (hookLoad is not double grossHookLoad)
        {
            slipsEntryDwell_ = 0.0;
            slipsReleaseDwell_ = 0.0;
            return inSlips_;
        }
        double supportedStringForce = grossHookLoad - ActiveHookLoadTare;
        double maximumTransferResidual = SlipsTransferResidual(ActiveHookLoadTare);
        if (inSlips_)
        {
            bool releaseCandidate = supportedStringForce > 2.0 * maximumTransferResidual;
            slipsReleaseDwell_ = releaseCandidate ? slipsReleaseDwell_ + timeStep : 0.0;
            if (slipsReleaseDwell_ >= 2.0)
            {
                inSlips_ = false;
                slipsEntryDwell_ = 0.0;
                slipsReleaseDwell_ = 0.0;
            }
            return inSlips_;
        }
        bool entryCandidate = System.Math.Abs(supportedStringForce) <= maximumTransferResidual;
        slipsEntryDwell_ = entryCandidate ? slipsEntryDwell_ + timeStep : 0.0;
        if (slipsEntryDwell_ >= 3.0)
        {
            inSlips_ = true;
            slipsEntryDwell_ = 0.0;
            slipsReleaseDwell_ = 0.0;
        }
        return inSlips_;
    }

    private double? MeasuredTopStringForce(PlaybackSample sample, bool inSlips)
    {
        if (sample.HookLoad is not double grossHookLoad)
        {
            return null;
        }
        return inSlips ? 0.0 : grossHookLoad - ActiveHookLoadTare;
    }

    private double ActiveHookLoadTare => topDriveConnected_ ? topDriveHookLoadTare_ : elevatorHookLoadTare_;

    private void UpdateHookLoadTare(
        PlaybackSample sample,
        EightInchRuntime runtime,
        bool inSlips,
        double axial,
        double angular,
        double flow)
    {
        if (!inSlips || sample.HookLoad is not double grossHook ||
            System.Math.Abs(axial) > 3.0e-3 || System.Math.Abs(angular) > 0.25 ||
            flow > 1.0e-6)
        {
            return;
        }
        double staticSurfacePressure = runtime.Case.OutletPressure + (surfaceLineFilled_
            ? sample.InletDensity * runtime.Specification.Hydraulics.Gravity *
                AnonymizedPlaybackCase.SurfaceLineHydrostaticHeight
            : 0.0);
        if (sample.SurfacePressure is double pressure && pressure > staticSurfacePressure + 2.0e5)
        {
            return;
        }
        double activeTare = ActiveHookLoadTare;
        if (System.Math.Abs(grossHook - activeTare) > 150_000.0)
        {
            return;
        }
        double boundedUpdate = System.Math.Clamp(grossHook - activeTare, -1_000.0, 1_000.0);
        if (topDriveConnected_)
        {
            topDriveHookLoadTare_ += 0.02 * boundedUpdate;
        }
        else
        {
            elevatorHookLoadTare_ += 0.02 * boundedUpdate;
        }
    }

    private void UpdateTares(PlaybackSample sample, CoupledSnapshot estimate, bool inSlips,
        double? measuredTopStringForce)
    {
        bool offBottom = latestWobEstimate_.IsConfidentlyOffBottom;
        if (offBottom && System.Math.Abs(sample.TopAngularVelocity ?? 0.0) > 0.5 && sample.TopTorque is double torque)
        {
            rotatingOffBottomTorqueTare_ = hasTorqueTare_
                ? 0.995 * rotatingOffBottomTorqueTare_ + 0.005 * System.Math.Abs(torque)
                : System.Math.Abs(torque);
            hasTorqueTare_ = true;
        }
        if (offBottom && !inSlips && sample.TopAxialVelocity is double axialVelocity &&
            System.Math.Abs(axialVelocity) < 1.0e-3 &&
            measuredTopStringForce is double measuredHook)
        {
            double modeledHook = EstimatedSurfaceHookLoad(estimate);
            stationaryMeasuredHook_ = hasStationaryHookReference_
                ? 0.95 * stationaryMeasuredHook_ + 0.05 * measuredHook
                : measuredHook;
            stationaryModeledHook_ = hasStationaryHookReference_
                ? 0.95 * stationaryModeledHook_ + 0.05 * modeledHook
                : modeledHook;
            stationaryHookBitDepth_ = sample.BitDepth ?? estimate.BitRock?.BitDepth ?? 0.0;
            hasStationaryHookReference_ = true;
        }
    }

    private double EstimatedSurfaceHookLoad(CoupledSnapshot estimate)
    {
        EightInchRuntime runtime = runtime_ ??
            throw new InvalidOperationException("Playback runtime is not initialized.");
        SimulationCalibration calibration = activeCalibration_ ??
            throw new InvalidOperationException("No active calibration is available.");
        double structuralTopForce = System.Math.Abs(estimate.Mechanics.TopForce);
        double topDriveGaugePressure = estimate.Hydraulics.InletPressure - runtime.Case.OutletPressure;
        double surfaceHydraulicReaction =
            calibration.Mechanics.SurfaceHookLoadPressureArea * topDriveGaugePressure;
        return System.Math.Max(0.0, structuralTopForce - surfaceHydraulicReaction);
    }

    private double EstimatedSurfaceHookLoadAtMeasuredPressure(
        PlaybackSample sample,
        CoupledSnapshot estimate)
    {
        EightInchRuntime runtime = runtime_ ??
            throw new InvalidOperationException("Playback runtime is not initialized.");
        SimulationCalibration calibration = activeCalibration_ ??
            throw new InvalidOperationException("No active calibration is available.");
        if (sample.SurfacePressure is not double measuredSurfacePressure)
        {
            return EstimatedSurfaceHookLoad(estimate);
        }
        double sensorHead = surfaceLineFilled_
            ? sample.InletDensity * runtime.Specification.Hydraulics.Gravity *
                AnonymizedPlaybackCase.SurfaceLineHydrostaticHeight
            : 0.0;
        double topDriveGaugePressure = System.Math.Max(0.0,
            measuredSurfacePressure - sensorHead - runtime.Case.OutletPressure);
        double structuralTopForce = System.Math.Abs(estimate.Mechanics.TopForce);
        return System.Math.Max(0.0, structuralTopForce -
            calibration.Mechanics.SurfaceHookLoadPressureArea * topDriveGaugePressure);
    }

    private WobEstimate UpdateSurfaceWeightOnBit(
        PlaybackSample sample,
        CoupledSnapshot estimate,
        double axial,
        double angular,
        double flow,
        bool inSlips,
        double? measuredTopStringForce)
    {
        double bitDepth = sample.BitDepth ?? estimate.BitRock?.BitDepth ?? 0.0;
        double holeDepth = sample.HoleDepth ?? estimate.BitRock?.BottomHoleDepth ?? bitDepth;
        double clearance = holeDepth - bitDepth;
        double raw = sample.WeightOnBit ?? 0.0;
        double correctedRaw = System.Math.Max(0.0, raw - surfaceWeightOnBitBias_);
        bool positiveRop = (sample.RateOfPenetration ?? 0.0) >= 0.10 / 3600.0;
        bool measuredClearanceOffBottom = AnonymizedPlaybackCase.HasMeasuredBitClearance(sample.BitDepth, sample.HoleDepth);
        bool modelOnBottom = estimate.BitRock?.IsOnBottom == true;
        bool measuredDrilling = positiveRop && correctedRaw >= 5_000.0 &&
            sample.BitDepth is double observedBitDepth && sample.HoleDepth is double observedHoleDepth &&
            System.Math.Abs(observedHoleDepth - observedBitDepth) <= AnonymizedPlaybackCase.BitContactClearanceTolerance;
        bool confidentlyOnBottom = !inSlips && !measuredClearanceOffBottom && (modelOnBottom || measuredDrilling) &&
            clearance <= AnonymizedPlaybackCase.BitContactClearanceTolerance && (positiveRop || correctedRaw >= 5_000.0);
        bool confidentlyOffBottom = !inSlips && (measuredClearanceOffBottom ||
            (!positiveRop && (!modelOnBottom ||
                clearance > AnonymizedPlaybackCase.BitContactClearanceTolerance) && raw < 30_000.0));

        // Geometric clearance can rule out contact even when raw SWOB is spiking. Such
        // samples are still unsuitable for learning the surface bias or hook-load reference.
        bool usableOffBottomReference = confidentlyOffBottom && !positiveRop && raw < 30_000.0;
        if (usableOffBottomReference && sample.WeightOnBit.HasValue)
        {
            double innovation = System.Math.Clamp(raw - surfaceWeightOnBitBias_, -20_000.0, 20_000.0);
            surfaceWeightOnBitBias_ += 0.01 * innovation;
            double residual = raw - surfaceWeightOnBitBias_;
            surfaceWeightOnBitBiasVariance_ = 0.99 * surfaceWeightOnBitBiasVariance_ +
                0.01 * residual * residual;
            correctedRaw = System.Math.Max(0.0, raw - surfaceWeightOnBitBias_);
        }

        double modeledHook = EstimatedSurfaceHookLoadAtMeasuredPressure(sample, estimate);
        double hookResidual = measuredTopStringForce.GetValueOrDefault() - modeledHook;
        if (usableOffBottomReference && measuredTopStringForce.HasValue &&
            System.Math.Abs(axial) <= 0.10 && System.Math.Abs(angular) <= 20.0 &&
            System.Math.Abs(hookResidual) <= 1_000_000.0)
        {
            wobReferences_.Enqueue(new WobReferenceObservation(
                sample.Time, bitDepth, axial, angular, flow,
                hookResidual));
            while (wobReferences_.Count > 512 ||
                sample.Time - wobReferences_.Peek().Time > 7_200.0)
            {
                wobReferences_.Dequeue();
            }
        }

        double rawSigma = System.Math.Sqrt(System.Math.Max(0.0, surfaceWeightOnBitBiasVariance_) +
            25_000.0 * 25_000.0);
        if (confidentlyOffBottom || inSlips)
        {
            return new WobEstimate(false, confidentlyOffBottom, raw, 0.0, 0.0, 0.0,
                System.Math.Min(rawSigma, 20_000.0), surfaceWeightOnBitBias_);
        }
        if (!confidentlyOnBottom)
        {
            return new WobEstimate(false, false, raw, correctedRaw, null, null,
                rawSigma, surfaceWeightOnBitBias_);
        }
        if (!modelOnBottom)
        {
            // Observed drilling supports surface WOB even while the simulated bit is off bottom.
            return new WobEstimate(true, false, raw, correctedRaw, null, correctedRaw,
                rawSigma, surfaceWeightOnBitBias_);
        }

        double? reconstructed = null;
        double reconstructedSigma = 40_000.0;
        if (measuredTopStringForce.HasValue && wobReferences_.Count > 0)
        {
            WobReferenceObservation[] matches = wobReferences_
                .OrderBy(reference => WobReferenceScore(reference, bitDepth, axial, angular, flow))
                .Take(12)
                .ToArray();
            double[] corrections = matches.Select(reference => reference.HookResidual).ToArray();
            double correction = Median(corrections);
            double mad = Median(corrections.Select(value => System.Math.Abs(value - correction)).ToArray());
            reconstructedSigma = System.Math.Max(10_000.0, 1.4826 * mad +
                250.0 * System.Math.Abs(bitDepth - matches[0].BitDepth));
            double freeStringHook = modeledHook + (estimate.BitRock?.WeightOnBit ?? 0.0) + correction;
            reconstructed = System.Math.Max(0.0, freeStringHook - measuredTopStringForce.Value);
        }

        if (reconstructed > 500_000.0)
        {
            reconstructed = null;
        }
        double? fused;
        double fusedSigma;
        if (reconstructed.HasValue && sample.WeightOnBit.HasValue)
        {
            double surfaceWeight = 1.0 / (reconstructedSigma * reconstructedSigma);
            double rawWeight = 1.0 / (rawSigma * rawSigma);
            fused = (surfaceWeight * reconstructed.Value + rawWeight * correctedRaw) /
                (surfaceWeight + rawWeight);
            fusedSigma = System.Math.Sqrt(1.0 / (surfaceWeight + rawWeight));
        }
        else if (reconstructed.HasValue)
        {
            fused = reconstructed;
            fusedSigma = reconstructedSigma;
        }
        else
        {
            fused = sample.WeightOnBit.HasValue ? correctedRaw : null;
            fusedSigma = rawSigma;
        }
        return new WobEstimate(confidentlyOnBottom, false, raw, correctedRaw,
            reconstructed, fused, fusedSigma, surfaceWeightOnBitBias_);
    }

    private bool HydraulicResidualIsAcceptable(PlaybackSample sample, CoupledSnapshot estimate)
    {
        if ((sample.InletFlow ?? 0.0) < 1.0e-4 || sample.SurfacePressure is not double measuredPressure)
        {
            return true;
        }
        EightInchRuntime runtime = runtime_ ??
            throw new InvalidOperationException("Playback runtime is not initialized.");
        double sensorHead = surfaceLineFilled_
            ? sample.InletDensity * runtime.Specification.Hydraulics.Gravity *
                AnonymizedPlaybackCase.SurfaceLineHydrostaticHeight
            : 0.0;
        double predictedPressure = estimate.Hydraulics.InletPressure + sensorHead;
        double measuredDynamic = System.Math.Max(0.0, measuredPressure - runtime.Case.OutletPressure - sensorHead);
        return System.Math.Abs(predictedPressure - measuredPressure) <=
            System.Math.Max(1.5e6, 0.20 * measuredDynamic);
    }

    private static double WobReferenceScore(
        WobReferenceObservation reference,
        double bitDepth,
        double axial,
        double angular,
        double flow)
    {
        double directionPenalty = System.Math.Abs(axial) >= 5.0e-3 &&
            System.Math.Abs(reference.AxialVelocity) >= 5.0e-3 &&
            System.Math.Sign(axial) != System.Math.Sign(reference.AxialVelocity)
                ? 4.0
                : 0.0;
        return System.Math.Abs(reference.BitDepth - bitDepth) / 50.0 +
            System.Math.Abs(reference.Flow - flow) / 0.01 +
            System.Math.Abs(reference.AngularVelocity - angular) / 5.0 +
            System.Math.Abs(reference.AxialVelocity - axial) / 0.02 + directionPenalty;
    }

    private static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
        {
            return 0.0;
        }
        double[] sorted = values.OrderBy(value => value).ToArray();
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 0
            ? 0.5 * (sorted[middle - 1] + sorted[middle])
            : sorted[middle];
    }

    private static double SurfaceHookLoadPressureAreaLimit(EightInchRuntime runtime)
    {
        // The travelling surface assembly is connected through the DP/top-drive flow path, not
        // permanently through the narrowest currently active BHA bore during early RIH.
        double surfaceConnectionInsideDiameter = runtime.Case.StringSections
            .Max(section => section.InsideDiameter);
        return System.Math.PI * surfaceConnectionInsideDiameter *
            surfaceConnectionInsideDiameter / 4.0;
    }

    private void PushCalibrationFrame(PlaybackSample sample, CoupledSnapshot estimate,
        double axial, double angular, double flow, bool inSlips, double? measuredTopStringForce,
        WobEstimate wob, bool hydraulicResidualAcceptable)
    {
        StreamingCalibrationEngine engine = calibrationEngine_ ?? throw new InvalidOperationException("Calibration engine is not initialized.");
        SimulationCalibration calibration = activeCalibration_ ?? engine.ActiveCalibration;
        MechanicalSnapshot mechanical = estimate.Mechanics;
        double mu = System.Math.Max(calibration.Mechanics.KineticFrictionCoefficient, 1.0e-6);
        double estimatedHook = inSlips ? 0.0 : EstimatedSurfaceHookLoad(estimate);
        double estimatedTorque = System.Math.Abs(mechanical.TopTorque);
        double currentBitDepth = sample.BitDepth ?? estimate.BitRock?.BitDepth ?? 0.0;
        double? measuredHookDifference = null;
        double? hookSensitivity = null;
        if (hydraulicResidualAcceptable && !inSlips && measuredTopStringForce.HasValue && hasStationaryHookReference_ &&
            System.Math.Abs(axial) >= 5.0e-3 &&
            System.Math.Abs(currentBitDepth - stationaryHookBitDepth_) <= 25.0)
        {
            double measuredDifference = measuredTopStringForce.Value - stationaryMeasuredHook_;
            double modeledDifference = estimatedHook - stationaryModeledHook_;
            if (System.Math.Abs(measuredDifference) > 100.0 &&
                System.Math.Abs(modeledDifference) > 100.0 &&
                System.Math.Sign(measuredDifference) == System.Math.Sign(modeledDifference))
            {
                measuredHookDifference = measuredDifference;
                hookSensitivity = modeledDifference / mu;
            }
        }
        // Use rotary evidence independently of SPP. An observed off-bottom interval must
        // also be modeled off bottom so the sensitivity contains no modeled cutting torque.
        double? torqueSensitivity = !inSlips && wob.IsConfidentlyOffBottom &&
            estimate.BitRock?.IsOnBottom == false && System.Math.Abs(angular) > 0.5 &&
            sample.TopTorque is double observedTorque && double.IsFinite(observedTorque) && estimatedTorque > 100.0
            ? estimatedTorque / mu
            : null;
        MechanicalCalibrationBasis? mechanicalBasis = hookSensitivity.HasValue || torqueSensitivity.HasValue
            ? new MechanicalCalibrationBasis(
                TopTorqueIntercept: torqueSensitivity.HasValue ? 0.0 : null,
                TopTorqueSensitivityPerUnitFriction: torqueSensitivity,
                HookLoadIntercept: hookSensitivity.HasValue ? 0.0 : null,
                HookLoadSensitivityPerUnitFriction: hookSensitivity)
            : null;
        bool onBottom = estimate.BitRock?.IsOnBottom == true &&
            wob.IsConfidentlyOnBottom && wob.FusedWeightOnBit > 1_000.0;
        double? bitTorque = onBottom && sample.TopTorque.HasValue && hasTorqueTare_
            ? System.Math.Max(0.0, System.Math.Abs(sample.TopTorque.Value) - rotatingOffBottomTorqueTare_)
            : null;
        CalibrationSignalFrame frame = new(
            DateTimeOffset.UnixEpoch.AddSeconds(sample.Time + 1.0),
            axial, angular, flow, onBottom, inSlips,
            sample.BitDepth ?? estimate.BitRock?.BitDepth ?? 0.0,
            sample.HoleDepth ?? estimate.BitRock?.BottomHoleDepth ?? 0.0,
            MeasuredHookLoad: hookSensitivity.HasValue ? measuredHookDifference : null,
            MeasuredTopTorque: !inSlips && sample.TopTorque.HasValue ? System.Math.Abs(sample.TopTorque.Value) : null,
            MeasuredSurfacePressure: sample.SurfacePressure,
            MeasuredInternalPressureAboveBit: null,
            MeasuredAnnularPressureAboveBit: null,
            MeasuredAnnularOutletPressure: 101325.0,
            MeasuredWeightOnBit: onBottom ? wob.FusedWeightOnBit : null,
            MeasuredTorqueOnBit: bitTorque,
            MeasuredRateOfPenetration: onBottom ? sample.RateOfPenetration : null,
            MeasuredBitAngularVelocity: onBottom ? System.Math.Abs(sample.TopAngularVelocity ?? 0.0) : null,
            // Separate internal, bit, and annular efficiencies are not identifiable from
            // standpipe pressure alone, so the hydraulic priors are intentionally retained.
            HydraulicBasis: null,
            MechanicalBasis: mechanicalBasis,
            Uncertainty: new CalibrationMeasurementUncertainty(
                SurfacePressure: 2.0e5,
                InternalBitPressure: 5.0e6,
                AnnularBitPressure: 5.0e6,
                TopTorque: 1500.0,
                HookLoad: 2.0e4,
                WeightOnBit: System.Math.Max(1.5e4, wob.StandardUncertainty),
                TorqueOnBit: 2000.0,
                RateOfPenetration: 0.75 / 3600.0,
                BitAngularVelocity: 0.25),
            // The SPP residual gates the axial hook-load input. Off-bottom rotary evidence and
            // on-bottom bit evidence are evaluated separately.
            MeasurementsValid: measuredTopStringForce.HasValue ||
                (!inSlips && sample.TopTorque.HasValue) || sample.SurfacePressure.HasValue);
        ValidationResult validation = engine.Push(frame);
        EnsureValid(validation, $"calibration frame at {sample.Time:R} s");
    }

    private void TryCalibrateStringMass(PlaybackSample sample, CoupledSnapshot estimate,
        double axial, double angular, double flow, bool inSlips, double? measuredTopStringForce,
        bool hydraulicResidualAcceptable)
    {
        EightInchRuntime runtime = runtime_ ?? throw new InvalidOperationException("Playback runtime is not initialized.");
        DrillStringSection? activeSection = runtime.Specification.DrillStringSections.FirstOrDefault();
        string? key = string.IsNullOrWhiteSpace(activeSection?.CalibrationKey) ? null : activeSection.CalibrationKey;
        if (key != null && observedActiveMassSection_ != null && key != observedActiveMassSection_)
        {
            FreezeStringMassSection(observedActiveMassSection_, sample.Time);
        }
        observedActiveMassSection_ = key;

        bool suitable = hydraulicResidualAcceptable && !inSlips && measuredTopStringForce.HasValue && key != null &&
            estimate.BitRock?.IsOnBottom != true && (sample.WeightOnBit ?? 0.0) < 1000.0 &&
            System.Math.Abs(axial) <= 1.0e-3 && System.Math.Abs(angular) <= 0.05 && flow <= 1.0e-6 &&
            // Not a sample the slips dwell has yet to flag: it would enter the mass regression as a string that weighs nothing.
            // Limit: a true string force below max(50 kN, 12 % of the tare) is skipped as well.
            !IsSlipsTransferForce(measuredTopStringForce.Value, ActiveHookLoadTare);
        if (!suitable)
        {
            return;
        }
        string sectionKey = key!;

        SimulationCalibration calibration = activeCalibration_ ??
            throw new InvalidOperationException("No active calibration is available.");
        double mu = System.Math.Max(calibration.Mechanics.KineticFrictionCoefficient, 1.0e-6);
        double contactAtCurrentMu = estimate.Mechanics.ContactAxialForce.Sum(System.Math.Abs);
        double fullPhysicalRangeEffect = contactAtCurrentMu / mu * (0.50 - 0.10);
        double estimatedHook = EstimatedSurfaceHookLoad(estimate);
        double sensitivityLimit = System.Math.Max(20_000.0, 0.05 * System.Math.Abs(measuredTopStringForce!.Value));
        if (fullPhysicalRangeEffect > sensitivityLimit)
        {
            return;
        }

        double nominalMass = runtime.Specification.DrillStringSections
            .Where(section => section.CalibrationKey == key)
            .Sum(section => (section.EndLength - section.StartLength) * section.DistributedMass);
        double nominalForce = nominalMass * runtime.Specification.Hydraulics.Gravity;
        if (nominalForce < 2_000.0)
        {
            return;
        }

        List<DrillStringMassCalibrationParameter> parameters = calibration.Mechanics
            .EffectiveStringMassParameters.ToList();
        int index = parameters.FindIndex(item => item.SectionKey == sectionKey);
        DrillStringMassCalibrationParameter prior = index >= 0
            ? parameters[index]
            : new DrillStringMassCalibrationParameter(sectionKey, 1.0, false, 0, 0.25);
        if (prior.IsFrozen)
        {
            return;
        }

        // Remove the currently applied contribution before regression. The fitted intercept is
        // independent for every continuous load path, so block/top-drive/elevator tare changes
        // cannot be mistaken for section mass. Only changes in suspended nominal weight identify
        // the common slope.
        double tareFreeResponse = measuredTopStringForce.Value -
            (estimatedHook - prior.MassPerLengthMultiplier * nominalForce);
        if (!massRegressions_.TryGetValue(sectionKey, out StringMassRegression? regression))
        {
            regression = new StringMassRegression();
            massRegressions_.Add(sectionKey, regression);
        }
        bool massObservationAdded = regression.Add(loadPathRegime_, nominalForce, tareFreeResponse);
        bool massFitAvailable = regression.TryFit(out StringMassRegressionFit fit);
        int minimumAcceptedObservations = calibration.Mechanics.EffectiveStringMassParameters.Count == 0
            ? 2
            : 6;
        if (!massObservationAdded || !massFitAvailable ||
            fit.AcceptedObservationCount < minimumAcceptedObservations ||
            fit.StandardUncertainty > 0.25 ||
            fit.AcceptedObservationCount < prior.AcceptedWindowCount + 2 ||
            sample.Time - lastMassCalibrationTime_ < 30.0)
        {
            return;
        }

        const double minimumFactor = 0.50;
        const double maximumFactor = 2.00;
        double updatedFactor = System.Math.Clamp(
            fit.Slope,
            System.Math.Max(minimumFactor, 0.75 * prior.MassPerLengthMultiplier),
            System.Math.Min(maximumFactor, 1.30 * prior.MassPerLengthMultiplier));
        double updatedSigma = fit.StandardUncertainty;
        DrillStringMassCalibrationParameter updated = prior with
        {
            MassPerLengthMultiplier = updatedFactor,
            AcceptedWindowCount = fit.AcceptedObservationCount,
            StandardUncertainty = updatedSigma
        };
        if (index >= 0)
        {
            parameters[index] = updated;
        }
        else
        {
            parameters.Add(updated);
        }

        string uncertaintyName = StringMassUncertaintyName(sectionKey);
        CalibrationParameterUncertainty[] uncertainty = calibration.Uncertainty.Parameters
            .Where(item => item.Parameter != uncertaintyName)
            .Append(new CalibrationParameterUncertainty(uncertaintyName, updatedSigma))
            .ToArray();
        SimulationCalibration candidate = calibration with
        {
            Identity = new CalibrationIdentity(massCalibrationId_, ++massCalibrationRevision_,
                DateTimeOffset.UnixEpoch.AddSeconds(sample.Time + 1.0),
                $"Sensitivity-gated mass calibration for {sectionKey}"),
            Mechanics = calibration.Mechanics with { StringMassParameters = parameters },
            Uncertainty = calibration.Uncertainty with { Parameters = uncertainty },
            Provenance = new CalibrationProvenance(
                "Fixed-intercept load-path regression of hook load against changing suspended section weight",
                AcceptedSampleCount: fit.AcceptedObservationCount,
                NormalizedRootMeanSquareResidual: fit.NormalizedRootMeanSquareResidual)
        };
        ValidationResult validation = calibrationManager_?.RegisterProposed(candidate,
            $"Friction-range hook effect {fullPhysicalRangeEffect:F0} N; excitation {fit.MaximumWithinPathSpan:F0} N") ?? new ValidationResult();
        if (validation.IsValid)
        {
            validation.Merge(calibrationManager_!.SetStatus(candidate.Identity, CalibrationLifecycleStatus.Accepted));
        }
        if (validation.IsValid)
        {
            validation.Merge(ApplyCalibration(candidate));
        }
        if (validation.IsValid)
        {
            validation.Merge(calibrationManager_!.SetStatus(candidate.Identity, CalibrationLifecycleStatus.Active));
        }
        EnsureValid(validation, $"string-mass calibration at {sample.Time:R} s");
        lastMassCalibrationTime_ = sample.Time;
        message_ = $"Auto-calibrated {sectionKey} mass factor to {updatedFactor:F3} ± {updatedSigma:F3}.";
    }

    private void TryCalibrateSurfaceHookLoadTransfer(
        PlaybackSample sample,
        CoupledSnapshot estimate,
        double axialVelocity,
        double angularVelocity,
        double flow,
        bool inSlips,
        double? measuredTopStringForce)
    {
        EightInchRuntime runtime = runtime_ ??
            throw new InvalidOperationException("Playback runtime is not initialized.");
        SimulationCalibration calibration = activeCalibration_ ??
            throw new InvalidOperationException("No active calibration is available.");
        bool pressureConfirmed = estimate.Hydraulics.InternalFillConfirmation ==
            InternalFillConfirmationMode.PressureConfirmed;
        bool balancedCirculation = estimate.Hydraulics.FloatValveOpen == true &&
            FlowIsBalanced(estimate.Hydraulics.InternalFaceFlow[^1], flow) &&
            FlowIsBalanced(System.Math.Abs(estimate.Hydraulics.AnnularFaceFlow[0]), flow);
        bool clearlyOffBottom = latestWobEstimate_.IsConfidentlyOffBottom;
        double surfaceHead = sample.InletDensity * runtime.Specification.Hydraulics.Gravity *
            AnonymizedPlaybackCase.SurfaceLineHydrostaticHeight;
        if (inSlips || !topDriveConnected_ || !clearlyOffBottom ||
            System.Math.Abs(axialVelocity) > 3.0e-3 || flow < 5.0e-3 ||
            !pressureConfirmed || !balancedCirculation || !HydraulicResidualIsAcceptable(sample, estimate) ||
            measuredTopStringForce is not double measuredForce || measuredForce <= 1.0e5 ||
            sample.SurfacePressure is not double measuredSurfacePressure)
        {
            surfaceHookLoadWindow_.Clear();
            return;
        }
        double measuredTopDriveGaugePressure = measuredSurfacePressure -
            runtime.Case.OutletPressure - surfaceHead;
        if (!double.IsFinite(measuredTopDriveGaugePressure) || measuredTopDriveGaugePressure < 5.0e6)
        {
            surfaceHookLoadWindow_.Clear();
            return;
        }

        surfaceHookLoadWindow_.Enqueue(new SurfaceHookLoadObservation(
            sample.Time,
            measuredTopDriveGaugePressure,
            System.Math.Abs(estimate.Mechanics.TopForce),
            measuredForce,
            sample.BitDepth ?? estimate.BitRock?.BitDepth ?? 0.0,
            angularVelocity));
        while (surfaceHookLoadWindow_.Count > 0 &&
            sample.Time - surfaceHookLoadWindow_.Peek().Time > 180.0)
        {
            surfaceHookLoadWindow_.Dequeue();
        }
        if (surfaceHookLoadWindow_.Count < 20 ||
            sample.Time - surfaceHookLoadWindow_.Peek().Time < 30.0 ||
            surfaceHookLoadWindow_.Max(item => item.GaugePressure) -
                surfaceHookLoadWindow_.Min(item => item.GaugePressure) < 5.0e5 ||
            surfaceHookLoadWindow_.Max(item => item.BitDepth) -
                surfaceHookLoadWindow_.Min(item => item.BitDepth) > 1.0 ||
            surfaceHookLoadWindow_.Max(item => item.AngularVelocity) -
                surfaceHookLoadWindow_.Min(item => item.AngularVelocity) > 0.25 ||
            sample.Time - lastSurfaceHookLoadCalibrationTime_ < 60.0)
        {
            return;
        }

        SurfaceHookLoadObservation[] observations = surfaceHookLoadWindow_.ToArray();
        if (!TryFitSurfaceReactionArea(observations,
                out double fittedArea, out double areaUncertainty))
        {
            return;
        }
        double topFlowArea = SurfaceHookLoadPressureAreaLimit(runtime);
        fittedArea = System.Math.Clamp(fittedArea, 0.0, 2.0 * topFlowArea);
        if (System.Math.Abs(fittedArea - calibration.Mechanics.SurfaceHookLoadPressureArea) < 1.0e-5)
        {
            surfaceHookLoadWindow_.Clear();
            return;
        }

        CalibrationParameterUncertainty[] retained = calibration.Uncertainty.Parameters
            .Where(item => item.Parameter != "Mechanics.SurfaceHookLoadPressureArea")
            .ToArray();
        CalibrationParameterUncertainty[] uncertainty = retained.Append(
            new CalibrationParameterUncertainty(
                "Mechanics.SurfaceHookLoadPressureArea", areaUncertainty)).ToArray();
        long revision = System.Math.Max(calibration.Identity.Revision + 1, ++massCalibrationRevision_);
        massCalibrationRevision_ = revision;
        SimulationCalibration candidate = calibration with
        {
            Identity = new CalibrationIdentity(
                massCalibrationId_, revision, DateTimeOffset.UnixEpoch.AddSeconds(sample.Time + 1.0),
                "Surface hook-load pressure reaction calibrated from off-bottom pressure excitation"),
            Mechanics = calibration.Mechanics with { SurfaceHookLoadPressureArea = fittedArea },
            Uncertainty = calibration.Uncertainty with { Parameters = uncertainty },
            Provenance = new CalibrationProvenance(
                "Surface measurement transfer only; downhole structural pressure forces unchanged",
                AcceptedSampleCount: observations.Length,
                NormalizedRootMeanSquareResidual: areaUncertainty / System.Math.Max(topFlowArea, 1.0e-9))
        };
        ValidationResult validation = calibrationManager_?.RegisterProposed(candidate,
            $"Effective surface pressure area {fittedArea:E3} m2 from {observations.Length} stable off-bottom samples") ?? new ValidationResult();
        if (validation.IsValid)
        {
            validation.Merge(calibrationManager_!.SetStatus(candidate.Identity, CalibrationLifecycleStatus.Accepted));
        }
        if (validation.IsValid)
        {
            validation.Merge(ApplyCalibration(candidate));
        }
        if (validation.IsValid)
        {
            validation.Merge(calibrationManager_!.SetStatus(candidate.Identity, CalibrationLifecycleStatus.Active));
        }
        EnsureValid(validation, $"surface hook-load transfer calibration at {sample.Time:R} s");
        lastSurfaceHookLoadCalibrationTime_ = sample.Time;
        surfaceHookLoadWindow_.Clear();
        message_ = $"Auto-calibrated effective surface hook-load pressure area to {fittedArea:E3} ± {areaUncertainty:E3} m².";
    }

    private static bool TryFitSurfaceReactionArea(
        IReadOnlyList<SurfaceHookLoadObservation> observations,
        out double area,
        out double areaStandardUncertainty)
    {
        double meanPressure = observations.Average(item => item.GaugePressure);
        double meanResidual = observations.Average(item => item.StructuralForce - item.MeasuredForce);
        double covariance = 0.0;
        double pressureSquares = 0.0;
        foreach (SurfaceHookLoadObservation observation in observations)
        {
            double centeredPressure = observation.GaugePressure - meanPressure;
            double centeredResidual = observation.StructuralForce - observation.MeasuredForce - meanResidual;
            covariance += centeredPressure * centeredResidual;
            pressureSquares += centeredPressure * centeredPressure;
        }
        if (pressureSquares <= 0.0)
        {
            area = double.NaN;
            areaStandardUncertainty = double.NaN;
            return false;
        }
        area = covariance / pressureSquares;
        double fittedArea = area;
        double squareResidual = observations.Sum(observation =>
        {
            double predictedResidual = meanResidual +
                fittedArea * (observation.GaugePressure - meanPressure);
            double residual = observation.StructuralForce - observation.MeasuredForce - predictedResidual;
            return residual * residual;
        });
        areaStandardUncertainty = System.Math.Sqrt(
            squareResidual / System.Math.Max(1, observations.Count - 2) / pressureSquares);
        return double.IsFinite(area) && double.IsFinite(areaStandardUncertainty);
    }

    private void TryCalibrateCommonHydraulicScale(
        PlaybackSample sample,
        CoupledSnapshot estimate,
        double axialVelocity,
        double angularVelocity,
        double flow,
        bool inSlips)
    {
        EightInchRuntime runtime = runtime_ ?? throw new InvalidOperationException("Playback runtime is not initialized.");
        SimulationCalibration calibration = activeCalibration_ ??
            throw new InvalidOperationException("No active calibration is available.");
        double surfaceHead = sample.InletDensity * runtime.Specification.Hydraulics.Gravity *
            AnonymizedPlaybackCase.SurfaceLineHydrostaticHeight;
        double staticSurfacePressure = runtime.Case.OutletPressure + surfaceHead;
        double predictedSurfacePressure = estimate.Hydraulics.InletPressure + surfaceHead;
        bool pressureConfirmed = estimate.Hydraulics.InternalFillConfirmation ==
            InternalFillConfirmationMode.PressureConfirmed;
        bool balancedCirculation = estimate.Hydraulics.FloatValveOpen == true &&
            FlowIsBalanced(estimate.Hydraulics.InternalFaceFlow[^1], flow) &&
            FlowIsBalanced(System.Math.Abs(estimate.Hydraulics.AnnularFaceFlow[0]), flow);
        bool clearOffBottomPlateau = latestWobEstimate_.IsConfidentlyOffBottom &&
            System.Math.Abs(axialVelocity) <= 2.0e-2;
        if (inSlips || !clearOffBottomPlateau || !double.IsFinite(flow) ||
            flow < 5.0e-3 || !pressureConfirmed || !balancedCirculation ||
            sample.SurfacePressure is not double measuredSurfacePressure ||
            measuredSurfacePressure <= staticSurfacePressure + 1.0e5 ||
            predictedSurfacePressure <= staticSurfacePressure + 1.0e5)
        {
            hydraulicScaleWindow_.Clear();
            return;
        }

        double measuredDynamicPressure = measuredSurfacePressure - staticSurfacePressure;
        double predictedDynamicPressure = predictedSurfacePressure - staticSurfacePressure;
        double ratio = measuredDynamicPressure / predictedDynamicPressure;
        if (!double.IsFinite(ratio) || ratio is < 0.2 or > 5.0)
        {
            hydraulicScaleWindow_.Clear();
            return;
        }
        HydraulicCalibrationParameters current = calibration.Hydraulics;
        double commonDistributedMultiplier = 0.5 *
            (current.InternalPressureLossMultiplier + current.AnnularPressureLossMultiplier);
        double bitFlow = estimate.Hydraulics.InternalFaceFlow[^1];
        double bitDensity = 0.5 * (estimate.Hydraulics.InternalCellDensity[^1] +
            estimate.Hydraulics.AnnularCellDensity[^1]);
        if (!double.IsFinite(bitFlow) || bitFlow <= 0.0 || !double.IsFinite(bitDensity) || bitDensity <= 0.0)
        {
            hydraulicScaleWindow_.Clear();
            return;
        }
        LocalizedPressureDrops localized = BitRestriction.PressureDrops(
            current.BitPressureLossCoefficient, current.BhaPressureLossCoefficient, bitDensity, bitFlow);
        HydraulicCalibrationPoint point = HydraulicCalibrationPoint.FromPressures(
            measuredDynamicPressure, predictedDynamicPressure, commonDistributedMultiplier, localized);
        double bitDepth = sample.BitDepth ?? estimate.BitRock?.BitDepth ?? runtime.Specification.Initialization.BitDepth;
        if (!double.IsFinite(bitDepth) || bitDepth <= 0.0 ||
            !double.IsFinite(point.MeasuredPressureExcludingBit) ||
            !double.IsFinite(point.UnitDistributedPressure) || point.UnitDistributedPressure <= 0.0 ||
            !double.IsFinite(point.LocalizedBasis) || point.LocalizedBasis <= 0.0)
        {
            hydraulicScaleWindow_.Clear();
            return;
        }
        hydraulicScaleWindow_.Enqueue(new HydraulicScaleObservation(
            sample.Time, bitDepth, flow, angularVelocity, measuredDynamicPressure, point));
        while (hydraulicScaleWindow_.Count > 0 &&
            sample.Time - hydraulicScaleWindow_.Peek().Time > 12.0)
        {
            hydraulicScaleWindow_.Dequeue();
        }
        if (hydraulicScaleWindow_.Count < 8 ||
            sample.Time - hydraulicScaleWindow_.Peek().Time < 7.0 ||
            hydraulicScaleWindow_.Max(item => item.Flow) - hydraulicScaleWindow_.Min(item => item.Flow) > 8.0e-4 ||
            hydraulicScaleWindow_.Max(item => item.AngularVelocity) -
                hydraulicScaleWindow_.Min(item => item.AngularVelocity) > 0.25 ||
            hydraulicScaleWindow_.Max(item => item.MeasuredDynamicPressure) -
                hydraulicScaleWindow_.Min(item => item.MeasuredDynamicPressure) >
                System.Math.Max(5.0e5, 0.10 * hydraulicScaleWindow_.Average(item => item.MeasuredDynamicPressure)) ||
            sample.Time - lastHydraulicScaleCalibrationTime_ < 60.0)
        {
            return;
        }

        var latestPoint = new HydraulicCalibrationPoint(
            hydraulicScaleWindow_.Average(item => item.Point.MeasuredPressureExcludingBit),
            hydraulicScaleWindow_.Average(item => item.Point.UnitDistributedPressure),
            hydraulicScaleWindow_.Average(item => item.Point.LocalizedBasis));
        AddHydraulicReference(hydraulicReferences_, hydraulicScaleWindow_.Average(item => item.BitDepth),
            hydraulicScaleWindow_.Average(item => item.Flow), latestPoint);
        hydraulicScaleWindow_.Clear();
        lastHydraulicScaleCalibrationTime_ = sample.Time;
        bool estimateBha = runtime.Case.BhaPlaybackPolicy == BhaPlaybackPolicy.EstimateFromSpp;
        double? fixedBha = estimateBha ? null : runtime.Case.BhaPressureLossCoefficient;
        HydraulicCalibrationPoint[] referencePoints = hydraulicReferences_.Values.Select(reference => reference.Mean).ToArray();
        // Solve inside the allowed step so the two adjusted coefficients still describe one pressure fit.
        double maximumBhaStep = System.Math.Max(5.0e4, 0.25 *
            System.Math.Max(current.BitPressureLossCoefficient, current.BhaPressureLossCoefficient));
        var bounds = new HydraulicFitBounds(
            System.Math.Max(0.50, 0.80 * commonDistributedMultiplier),
            System.Math.Min(2.00, 1.25 * commonDistributedMultiplier),
            System.Math.Max(0.0, current.BhaPressureLossCoefficient - maximumBhaStep),
            System.Math.Min(System.Math.Max(5.0e6, current.BhaPressureLossCoefficient),
                current.BhaPressureLossCoefficient + maximumBhaStep));
        if ((fixedBha.HasValue && hydraulicReferences_.Values.Sum(reference => reference.PlateauCount) < 4) ||
            !TryFitHydraulicComponents(referencePoints, fixedBha, out HydraulicComponentFit fit, bounds))
        {
            message_ = $"Retained {referencePoints.Length} hydraulic depth/flow bands. Awaiting " +
                (estimateBha ? "independent pressure-loss evidence." : "more stable hydraulic reference data.");
            return;
        }

        if (!ImprovesHydraulicPressureFit(referencePoints, latestPoint, commonDistributedMultiplier,
                current.BhaPressureLossCoefficient, fit))
        {
            message_ = "Retained the active hydraulic coefficients after comparing their SPP fit with the bounded candidate.";
            return;
        }

        double targetCommonMultiplier = fit.DistributedMultiplier;
        double distributedRatio = targetCommonMultiplier / commonDistributedMultiplier;
        double targetBhaCoefficient = fit.BhaPressureLossCoefficient;
        HydraulicCalibrationParameters updated = current with
        {
            InternalPressureLossMultiplier = current.InternalPressureLossMultiplier * distributedRatio,
            AnnularPressureLossMultiplier = current.AnnularPressureLossMultiplier * distributedRatio,
            BhaPressureLossCoefficient = targetBhaCoefficient
        };
        CalibrationParameterUncertainty[] retained = calibration.Uncertainty.Parameters
            .Where(item => item.Parameter is not "Hydraulics.InternalPressureLossMultiplier" and
                not "Hydraulics.AnnularPressureLossMultiplier" and
                not "Hydraulics.BhaPressureLossCoefficient")
            .ToArray();
        CalibrationParameterUncertainty[] uncertainty = retained.Concat(new[]
        {
            new CalibrationParameterUncertainty(
                "Hydraulics.InternalPressureLossMultiplier", fit.DistributedMultiplierStandardUncertainty),
            new CalibrationParameterUncertainty(
                "Hydraulics.AnnularPressureLossMultiplier", fit.DistributedMultiplierStandardUncertainty),
            new CalibrationParameterUncertainty(
                "Hydraulics.BhaPressureLossCoefficient", fit.BhaCoefficientStandardUncertainty)
        }).ToArray();
        long revision = System.Math.Max(calibration.Identity.Revision + 1, ++massCalibrationRevision_);
        massCalibrationRevision_ = revision;
        SimulationCalibration candidate = calibration with
        {
            Identity = new CalibrationIdentity(
                massCalibrationId_, revision, DateTimeOffset.UnixEpoch.AddSeconds(sample.Time + 1.0),
                estimateBha ? "Distributed and additional BHA losses calibrated from circulation plateaus"
                    : "Distributed loss calibrated with fixed bit and BHA restrictions"),
            Hydraulics = updated,
            Uncertainty = calibration.Uncertainty with { Parameters = uncertainty },
            Provenance = new CalibrationProvenance(
                estimateBha ? "Surface-pressure fit of distributed and additional BHA losses after subtracting the fixed nozzle loss"
                    : "Surface-pressure fit of distributed loss after subtracting fixed nozzle and BHA tool losses",
                AcceptedSampleCount: referencePoints.Length,
                NormalizedRootMeanSquareResidual: fit.NormalizedRootMeanSquareResidual)
        };
        ValidationResult validation = calibrationManager_?.RegisterProposed(candidate,
            $"Distributed multiplier {fit.DistributedMultiplier:F3}; {(estimateBha ? "fitted" : "fixed")} BHA coefficient {fit.BhaPressureLossCoefficient:E3} 1/m4 from {referencePoints.Length} depth/flow bands") ?? new ValidationResult();
        if (validation.IsValid)
        {
            validation.Merge(calibrationManager_!.SetStatus(candidate.Identity, CalibrationLifecycleStatus.Accepted));
        }
        if (validation.IsValid)
        {
            validation.Merge(ApplyCalibration(candidate));
        }
        if (validation.IsValid)
        {
            validation.Merge(calibrationManager_!.SetStatus(candidate.Identity, CalibrationLifecycleStatus.Active));
        }
        EnsureValid(validation, $"hydraulic component calibration at {sample.Time:R} s");
        message_ = $"Auto-calibrated distributed hydraulic multiplier to {targetCommonMultiplier:F3}; " +
            $"{(estimateBha ? "estimated" : "fixed")} BHA coefficient {targetBhaCoefficient:E3} 1/m⁴.";
    }

    private void FreezeStringMassSection(string sectionKey, double time)
    {
        SimulationCalibration? calibration = activeCalibration_;
        if (calibration == null)
        {
            return;
        }
        List<DrillStringMassCalibrationParameter> parameters = calibration.Mechanics
            .EffectiveStringMassParameters.ToList();
        int index = parameters.FindIndex(item => item.SectionKey == sectionKey);
        if (index < 0 || parameters[index].IsFrozen || parameters[index].AcceptedWindowCount == 0)
        {
            return;
        }
        parameters[index] = parameters[index] with { IsFrozen = true };
        SimulationCalibration candidate = calibration with
        {
            Identity = new CalibrationIdentity(massCalibrationId_, ++massCalibrationRevision_,
                DateTimeOffset.UnixEpoch.AddSeconds(time + 1.0), $"Freeze completed mass section {sectionKey}"),
            Mechanics = calibration.Mechanics with { StringMassParameters = parameters },
            Provenance = new CalibrationProvenance(
                "Section factor frozen after a new upper material section entered")
        };
        ValidationResult validation = calibrationManager_?.RegisterProposed(candidate) ?? new ValidationResult();
        if (validation.IsValid)
        {
            validation.Merge(calibrationManager_!.SetStatus(candidate.Identity, CalibrationLifecycleStatus.Accepted));
        }
        if (validation.IsValid)
        {
            validation.Merge(ApplyCalibration(candidate));
        }
        if (validation.IsValid)
        {
            validation.Merge(calibrationManager_!.SetStatus(candidate.Identity, CalibrationLifecycleStatus.Active));
        }
        EnsureValid(validation, $"freeze string-mass section at {time:R} s");
    }

    private PlaybackResult CreateResult(PlaybackSample sample, CoupledSnapshot estimate, bool inSlips,
        double? measuredTopStringForce)
    {
        EightInchRuntime runtime = runtime_ ??
            throw new InvalidOperationException("Playback runtime is not initialized.");
        SimulationCalibration calibration = activeCalibration_ ??
            calibrationEngine_?.ActiveCalibration ??
            throw new InvalidOperationException("No active calibration is available.");
        IReadOnlyDictionary<string, double> uncertainty = calibration.Uncertainty.Parameters
            .ToDictionary(item => item.Parameter, item => item.StandardUncertainty, StringComparer.Ordinal);
        MseBitRockCalibrationParameters mse = calibration.BitRock as MseBitRockCalibrationParameters ??
            new MseBitRockCalibrationParameters(double.NaN, double.NaN);
        string? activeMassSection = runtime.Specification.DrillStringSections.FirstOrDefault()?.CalibrationKey;
        DrillStringMassCalibrationParameter? activeMass = calibration.Mechanics.EffectiveStringMassParameters
            .FirstOrDefault(item => item.SectionKey == activeMassSection);
        string[] massKeys = runtime.Specification.DrillStringSections
            .Select(section => section.CalibrationKey)
            .Concat(calibration.Mechanics.EffectiveStringMassParameters.Select(parameter => parameter.SectionKey))
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        StringMassPlaybackParameter[] stringMassParameters = massKeys.Select(key =>
        {
            DrillStringMassCalibrationParameter? parameter = calibration.Mechanics.EffectiveStringMassParameters
                .FirstOrDefault(item => item.SectionKey == key);
            double activeNominalMass = runtime.Specification.DrillStringSections
                .Where(section => section.CalibrationKey == key)
                .Sum(section => (section.EndLength - section.StartLength) * section.DistributedMass);
            return new StringMassPlaybackParameter(
                key,
                parameter?.MassPerLengthMultiplier ?? 1.0,
                parameter?.StandardUncertainty ?? 0.25,
                parameter?.IsFrozen ?? false,
                activeNominalMass);
        }).ToArray();
        return new PlaybackResult(
            sample.Time, measuredTopStringForce, inSlips ? 0.0 : EstimatedSurfaceHookLoad(estimate),
            sample.TopTorque.HasValue ? System.Math.Abs(sample.TopTorque.Value) : null,
            System.Math.Abs(estimate.Mechanics.TopTorque), sample.SurfacePressure,
            estimate.Hydraulics.InletPressure + (surfaceLineFilled_
                ? sample.InletDensity * runtime.Specification.Hydraulics.Gravity *
                    AnonymizedPlaybackCase.SurfaceLineHydrostaticHeight
                : 0.0),
            sample.WeightOnBit,
            latestWobEstimate_.FusedWeightOnBit,
            latestWobEstimate_.ReconstructedWeightOnBit,
            latestWobEstimate_.StandardUncertainty,
            latestWobEstimate_.SurfaceBias,
            estimate.BitRock?.WeightOnBit ?? 0.0,
            latestWobEstimate_.IsConfidentlyOnBottom ? sample.RateOfPenetration : 0.0,
            estimate.BitRock?.RateOfPenetration ?? 0.0,
            sample.TopAngularVelocity, estimate.BitRock?.BitAngularVelocity ?? 0.0,
            calibration.Mechanics.KineticFrictionCoefficient,
            Sigma(uncertainty, "Mechanics.KineticFrictionCoefficient"),
            calibration.Mechanics.SurfaceHookLoadPressureArea,
            Sigma(uncertainty, "Mechanics.SurfaceHookLoadPressureArea"),
            calibration.Hydraulics.InternalPressureLossMultiplier,
            Sigma(uncertainty, "Hydraulics.InternalPressureLossMultiplier"),
            calibration.Hydraulics.AnnularPressureLossMultiplier,
            Sigma(uncertainty, "Hydraulics.AnnularPressureLossMultiplier"),
            calibration.Hydraulics.BitPressureLossCoefficient,
            Sigma(uncertainty, "Hydraulics.BitPressureLossCoefficient"),
            calibration.Hydraulics.BhaPressureLossCoefficient,
            Sigma(uncertainty, "Hydraulics.BhaPressureLossCoefficient"),
            mse.KineticFrictionCoefficient,
            Sigma(uncertainty, "BitRock.Mse.KineticFrictionCoefficient"),
            mse.MseToCcsFactor,
            Sigma(uncertainty, "BitRock.Mse.MseToCcsFactor"),
            sample.BlockElevation,
            sample.BitDepth,
            sample.HoleDepth,
            activeMassSection,
            activeMass?.MassPerLengthMultiplier ?? 1.0,
            activeMass?.StandardUncertainty ?? 0.25,
            stringMassParameters,
            estimate.Hydraulics.InternalLiquidLevelDepth,
            estimate.Hydraulics.InternalLiquidVolume,
            estimate.Hydraulics.FloatValveOpen,
            estimate.Hydraulics.FloatValveFlowRate,
            estimate.Hydraulics.UnresolvedInternalFillVolume,
            InSlips: inSlips,
            MeasuredDownholeEcd: sample.DownholeEcd,
            MeasuredDownholeEcdAge: sample.DownholeEcdAge,
            DownholeEcdSensorMeasuredDepth: sample.DownholeEcdSensorMeasuredDepth,
            DownholeEcdSensorTrueVerticalDepth: sample.DownholeEcdSensorTrueVerticalDepth,
            MeasuredDownholePressureAbsolute: sample.DownholePressureAbsolute);
    }

    private ValidationResult ApplyCalibration(SimulationCalibration calibration)
    {
        lock (gate_)
        {
            if (runtime_ is { } runtime &&
                (calibration.Hydraulics.BitPressureLossCoefficient != runtime.Case.BitPressureLossCoefficient ||
                 (BhaPolicy == BhaPlaybackPolicy.Fixed &&
                  calibration.Hydraulics.BhaPressureLossCoefficient != ConfiguredBhaPressureLossCoefficient)))
            {
                ValidationResult rejected = new();
                rejected.AddError("PLAYBACK_FIXED_HYDRAULIC_RESTRICTION",
                    "Playback calibration cannot change the configured nozzle or a fixed BHA tool coefficient.");
                return rejected;
            }
            ValidationResult result = runtime_?.Simulation.ApplyCalibration(calibration) ?? new ValidationResult();
            if (result.IsValid)
            {
                activeCalibration_ = calibration;
            }
            return result;
        }
    }

    private void CalibrationCompleted(StreamingCalibrationResult result)
    {
        lock (gate_)
        {
            pendingCalibrationResults_.Enqueue(result);
        }
    }

    private void ApplyPendingCalibrationResults()
    {
        while (true)
        {
            StreamingCalibrationResult result;
            lock (gate_)
            {
                if (pendingCalibrationResults_.Count == 0)
                {
                    return;
                }
                result = pendingCalibrationResults_.Dequeue();
            }
            HandleCalibrationCompleted(result);
        }
    }

    private void HandleCalibrationCompleted(StreamingCalibrationResult result)
    {
        if (result.IsSuccess && result.Candidate != null && calibrationManager_ != null)
        {
            if (result.Window.Kind == CalibrationWindowKind.OffBottomMechanicalSliding &&
                !MechanicalCandidateIsReliable(result.Candidate, out string reason))
            {
                message_ = $"Retained mechanical calibration: {reason}";
                return;
            }
            if (result.Window.Kind == CalibrationWindowKind.OnBottomSteadyDrilling)
            {
                if (!BitCandidateIsReliable(result.Candidate, out string bitReason))
                {
                    message_ = $"Retained bit-rock calibration: {bitReason}";
                    return;
                }
                ApplyBoundedBitCandidate(result);
                return;
            }
            ValidationResult application = ApplyCalibration(result.Candidate);
            if (application.IsValid)
            {
                application.Merge(calibrationManager_.SetStatus(
                    result.Candidate.Identity, CalibrationLifecycleStatus.Active));
            }
            if (application.IsValid)
            {
                activeCalibration_ = result.Candidate;
                message_ = $"Auto-calibrated {result.Window.Kind} at {result.Window.End.ToUnixTimeSeconds()} s; revision {activeCalibration_.Identity.Revision}.";
            }
            else
            {
                message_ = string.Join(" ", application.Issues.Select(issue => $"{issue.Code}: {issue.Message}"));
            }
        }
        else if (!result.Validation.IsValid)
        {
            message_ = string.Join(" ", result.Validation.Issues.Select(issue => $"{issue.Code}: {issue.Message}"));
        }
    }

    private bool MechanicalCandidateIsReliable(SimulationCalibration candidate, out string reason)
    {
        double coefficient = candidate.Mechanics.KineticFrictionCoefficient;
        double active = activeCalibration_?.Mechanics.KineticFrictionCoefficient ?? coefficient;
        double uncertainty = candidate.Uncertainty.Parameters
            .FirstOrDefault(parameter => parameter.Parameter == "Mechanics.KineticFrictionCoefficient")?
            .StandardUncertainty ?? double.PositiveInfinity;
        if (coefficient < 0.10 || coefficient > 0.50)
        {
            reason = $"candidate friction {coefficient:F3} is outside the physical [0.10, 0.50] interval.";
            return false;
        }
        if (!double.IsFinite(uncertainty) || uncertainty > 0.10)
        {
            reason = $"candidate friction uncertainty {uncertainty:F3} is too large.";
            return false;
        }
        double maximumChange = System.Math.Max(0.05, 0.50 * System.Math.Max(active, 0.10));
        if (System.Math.Abs(coefficient - active) > maximumChange)
        {
            reason = $"candidate friction change from {active:F3} to {coefficient:F3} exceeds the sequential-update limit.";
            return false;
        }
        reason = string.Empty;
        return true;
    }

    private bool BitCandidateIsReliable(SimulationCalibration candidate, out string reason)
    {
        if (candidate.BitRock is not MseBitRockCalibrationParameters candidateMse ||
            activeCalibration_?.BitRock is not MseBitRockCalibrationParameters activeMse)
        {
            reason = string.Empty;
            return true;
        }
        double frictionUncertainty = candidate.Uncertainty.Parameters
            .FirstOrDefault(parameter => parameter.Parameter == "BitRock.Mse.KineticFrictionCoefficient")?
            .StandardUncertainty ?? double.PositiveInfinity;
        double ccsUncertainty = candidate.Uncertainty.Parameters
            .FirstOrDefault(parameter => parameter.Parameter == "BitRock.Mse.MseToCcsFactor")?
            .StandardUncertainty ?? double.PositiveInfinity;
        if (!double.IsFinite(candidateMse.KineticFrictionCoefficient) ||
            candidateMse.KineticFrictionCoefficient < 0.02 || candidateMse.KineticFrictionCoefficient > 1.50 ||
            !double.IsFinite(candidateMse.MseToCcsFactor) ||
            candidateMse.MseToCcsFactor < 0.05 || candidateMse.MseToCcsFactor > 3.00)
        {
            reason = "candidate is outside the physical MSE bit-rock parameter interval.";
            return false;
        }
        if (!double.IsFinite(frictionUncertainty) || !double.IsFinite(ccsUncertainty) ||
            frictionUncertainty > 0.75 * System.Math.Max(candidateMse.KineticFrictionCoefficient, 0.05) ||
            ccsUncertainty > 0.75 * System.Math.Max(candidateMse.MseToCcsFactor, 0.10))
        {
            reason = "candidate uncertainty is too large for an automatic bit-rock update.";
            return false;
        }
        reason = string.Empty;
        return true;
    }

    private void ApplyBoundedBitCandidate(StreamingCalibrationResult result)
    {
        SimulationCalibration proposed = result.Candidate ??
            throw new InvalidOperationException("A successful bit calibration must provide a candidate.");
        SimulationCalibration active = activeCalibration_ ??
            throw new InvalidOperationException("No active calibration is available.");
        if (proposed.BitRock is not MseBitRockCalibrationParameters proposedMse ||
            active.BitRock is not MseBitRockCalibrationParameters activeMse ||
            calibrationManager_ == null)
        {
            message_ = "Retained bit-rock calibration because the active and proposed model kinds differ.";
            return;
        }

        double maximumFrictionStep = System.Math.Max(0.05,
            0.30 * System.Math.Max(activeMse.KineticFrictionCoefficient, 0.05));
        double maximumCcsStep = System.Math.Max(0.15,
            0.30 * System.Math.Max(activeMse.MseToCcsFactor, 0.10));
        double boundedFriction = System.Math.Clamp(
            proposedMse.KineticFrictionCoefficient,
            System.Math.Max(0.02, activeMse.KineticFrictionCoefficient - maximumFrictionStep),
            System.Math.Min(1.50, activeMse.KineticFrictionCoefficient + maximumFrictionStep));
        double boundedCcs = System.Math.Clamp(
            proposedMse.MseToCcsFactor,
            System.Math.Max(0.05, activeMse.MseToCcsFactor - maximumCcsStep),
            System.Math.Min(3.00, activeMse.MseToCcsFactor + maximumCcsStep));
        long revision = System.Math.Max(active.Identity.Revision + 1, ++massCalibrationRevision_);
        massCalibrationRevision_ = revision;
        SimulationCalibration bounded = proposed with
        {
            Identity = new CalibrationIdentity(
                massCalibrationId_, revision, result.Window.End,
                "Bounded sequential MSE bit-rock calibration"),
            Mechanics = active.Mechanics,
            Hydraulics = active.Hydraulics,
            BitRock = new MseBitRockCalibrationParameters(boundedFriction, boundedCcs),
            FullWellGel = active.FullWellGel,
            Provenance = proposed.Provenance with
            {
                Method = $"{proposed.Provenance.Method}; bounded sequential update"
            }
        };

        ValidationResult application = calibrationManager_.RegisterProposed(
            bounded, $"Bounded from MSE candidate ({proposedMse.KineticFrictionCoefficient:F3}, {proposedMse.MseToCcsFactor:F3}).");
        if (application.IsValid)
        {
            application.Merge(calibrationManager_.SetStatus(
                bounded.Identity, CalibrationLifecycleStatus.Accepted));
        }
        if (application.IsValid)
        {
            application.Merge(ApplyCalibration(bounded));
        }
        if (application.IsValid)
        {
            application.Merge(calibrationManager_.SetStatus(
                bounded.Identity, CalibrationLifecycleStatus.Active));
        }
        if (application.IsValid)
        {
            activeCalibration_ = bounded;
            bitCalibrationInitialized_ = true;
            message_ = $"Auto-calibrated bit rock at {result.Window.End.ToUnixTimeSeconds()} s; " +
                $"MSE friction {boundedFriction:F3}, MSE-to-CCS {boundedCcs:F3}.";
        }
        else
        {
            message_ = string.Join(" ", application.Issues.Select(issue => $"{issue.Code}: {issue.Message}"));
        }
    }

    private async Task SaveStateAsync(CancellationToken cancellationToken)
    {
        PersistedPlaybackState state;
        lock (gate_)
        {
            SimulationCalibration calibration = activeCalibration_ ??
                calibrationEngine_?.ActiveCalibration ??
                throw new InvalidOperationException("Cannot save playback without a calibration.");
            CoupledSnapshot? snapshot = runtime_?.Simulation.GetSnapshot();
            state = new PersistedPlaybackState(
                nextIndex_, Flatten(calibration), inSlips_, surfaceLineFilled_,
                snapshot?.Hydraulics.InternalLiquidLevelDepth ?? internalLiquidLevelDepth_,
                snapshot?.Hydraulics.AnnularLiquidLevelDepth ?? annularLiquidLevelDepth_,
                inferredActiveStringLength_, standConnectionArmed_, lastAxialDirection_,
                lastConnectionBitDepth_, elevatorHookLoadTare_, topDriveHookLoadTare_, topDriveConnected_,
                internalFillAwaitingPressureConfirmation_, fillPressureConfirmationDwell_,
                surfaceWeightOnBitBias_, surfaceWeightOnBitBiasVariance_,
                slipsEntryDwell_, slipsReleaseDwell_,
                wobReferences_.TakeLast(64).Select(reference => new PersistedWobReference(
                    reference.Time, reference.BitDepth, reference.AxialVelocity,
                    reference.AngularVelocity, reference.Flow, reference.HookResidual)).ToArray(),
                ActiveWallClockSeconds(), activeWallClockIsPartial_,
                hydraulicReferences_.Values.ToArray(),
                double.IsFinite(lastHydraulicScaleCalibrationTime_) ? lastHydraulicScaleCalibrationTime_ : null,
                bitCalibrationInitialized_);
        }
        await WriteStateAsync(state, cancellationToken).ConfigureAwait(false);
    }

    private async Task<PersistedPlaybackState?> ReadSavedStateAsync()
    {
        if (!File.Exists(statePath_))
        {
            return null;
        }
        await using FileStream stream = File.OpenRead(statePath_);
        return await JsonSerializer.DeserializeAsync<PersistedPlaybackState>(stream, json_).ConfigureAwait(false);
    }

    private async Task SaveFailedRunTimeAsync()
    {
        try
        {
            // Preserve the valid checkpoint if the failed step partially changed the live model.
            PersistedPlaybackState? checkpoint = await ReadSavedStateAsync().ConfigureAwait(false);
            if (checkpoint == null)
            {
                return;
            }
            lock (gate_)
            {
                checkpoint = checkpoint with
                {
                    ActiveWallClockSeconds = ActiveWallClockSeconds(),
                    ActiveWallClockIsPartial = activeWallClockIsPartial_
                };
            }
            await WriteStateAsync(checkpoint, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            lock (gate_)
            {
                message_ += $" Active runtime could not be saved: {exception.Message}";
            }
        }
    }

    private async Task WriteStateAsync(PersistedPlaybackState state, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(resultDirectory_);
        string temporary = statePath_ + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await using (FileStream stream = File.Create(temporary))
            {
                await JsonSerializer.SerializeAsync(stream, state, json_, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    File.Move(temporary, statePath_, true);
                    break;
                }
                catch (Exception exception) when (
                    attempt < 5 && exception is IOException or UnauthorizedAccessException)
                {
                    await Task.Delay(25 * (1 << attempt), cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            if (File.Exists(temporary))
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
        lock (gate_)
        {
            lastSavedAt_ = DateTimeOffset.Now;
        }
    }

    private void AppendResult(PlaybackResult result)
    {
        Directory.CreateDirectory(resultDirectory_);
        File.AppendAllText(resultPath_, JsonSerializer.Serialize(result, json_) + Environment.NewLine);
    }

    private void LoadPersistedResults()
    {
        if (!File.Exists(resultPath_))
        {
            return;
        }
        Dictionary<double, PlaybackSample> samplesByTime = playback_.Samples
            .ToDictionary(sample => sample.Time);
        foreach (string line in File.ReadLines(resultPath_))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }
            PlaybackResult? result = JsonSerializer.Deserialize<PlaybackResult>(line, json_);
            if (result != null)
            {
                // Depth and block channels were added after the first persisted-result format.
                // Recover them from the immutable source playback so saved runs need not restart.
                if (samplesByTime.TryGetValue(result.Time, out PlaybackSample? sample))
                {
                    result = result with
                    {
                        BlockPosition = result.BlockPosition ?? sample.BlockElevation,
                        BitDepth = result.BitDepth ?? sample.BitDepth,
                        BottomHoleDepth = result.BottomHoleDepth ?? sample.HoleDepth
                    };
                }
                results_.Add(result);
            }
        }
    }

    private static PersistedCalibration Flatten(SimulationCalibration calibration)
    {
        MseBitRockCalibrationParameters mse = calibration.BitRock as MseBitRockCalibrationParameters ??
            throw new InvalidOperationException("The anonymized playback case uses the MSE bit model.");
        return new PersistedCalibration(
            calibration.Mechanics.KineticFrictionCoefficient,
            calibration.Mechanics.StaticFrictionCoefficient,
            calibration.Mechanics.SurfaceHookLoadPressureArea,
            calibration.Hydraulics.InternalPressureLossMultiplier,
            calibration.Hydraulics.AnnularPressureLossMultiplier,
            calibration.Hydraulics.BitPressureLossCoefficient,
            calibration.Hydraulics.BhaPressureLossCoefficient,
            mse.KineticFrictionCoefficient,
            mse.MseToCcsFactor,
            calibration.Uncertainty.Parameters.ToDictionary(
                item => item.Parameter, item => item.StandardUncertainty, StringComparer.Ordinal),
            calibration.Identity.Revision,
            calibration.Mechanics.EffectiveStringMassParameters);
    }

    private static SimulationCalibration RestoreCalibration(
        SimulationSpecification reference, BhaPlaybackPolicy bhaPolicy, PersistedCalibration persisted)
    {
        SimulationCalibration basis = SimulationCalibration.FromSpecification(reference);
        double restoredMechanicalFriction = persisted.MechanicalFriction is >= 0.10 and <= 0.50
            ? persisted.MechanicalFriction
            : basis.Mechanics.KineticFrictionCoefficient;
        return basis with
        {
            Identity = new CalibrationIdentity(Guid.NewGuid(), persisted.Revision,
                DateTimeOffset.UnixEpoch, "Restored anonymized playback calibration"),
            Mechanics = basis.Mechanics with
            {
                KineticFrictionCoefficient = restoredMechanicalFriction,
                StaticFrictionCoefficient = System.Math.Max(
                    persisted.StaticMechanicalFriction, restoredMechanicalFriction),
                SurfaceHookLoadPressureArea = persisted.SurfaceHookLoadPressureArea,
                StringMassParameters = persisted.StringMassParameters ?? Array.Empty<DrillStringMassCalibrationParameter>()
            },
            Hydraulics = new HydraulicCalibrationParameters(
                persisted.InternalHydraulicMultiplier,
                persisted.AnnularHydraulicMultiplier,
                reference.Hydraulics.BitPressureLossCoefficient,
                bhaPolicy == BhaPlaybackPolicy.Fixed
                    ? reference.Hydraulics.BhaPressureLossCoefficient
                    : persisted.BhaPressureLossCoefficient),
            BitRock = new MseBitRockCalibrationParameters(
                persisted.MseFriction, persisted.MseToCcs),
            Uncertainty = new CalibrationUncertainty(
                persisted.Uncertainties
                    .Where(item => item.Key != "Mechanics.KineticFrictionCoefficient" ||
                        persisted.MechanicalFriction == restoredMechanicalFriction)
                    .Select(item =>
                    new CalibrationParameterUncertainty(item.Key, item.Value)).ToArray(),
                Array.Empty<CalibrationParameterCovariance>()),
            Provenance = new CalibrationProvenance("Restored application checkpoint")
        };
    }

    private static double Sigma(IReadOnlyDictionary<string, double> uncertainty, string name) =>
        uncertainty.TryGetValue(name, out double value) ? value : double.NaN;

    private static void EnsureValid(ValidationResult validation, string operation)
    {
        if (validation.IsValid)
        {
            return;
        }
        throw new InvalidOperationException($"{operation}: " + string.Join(" ",
            validation.Issues.Select(issue => $"{issue.Code}: {issue.Message}")));
    }

    private void ResetEstimatorPriors()
    {
        bitCalibrationInitialized_ = false;
        rotatingOffBottomTorqueTare_ = 0.0;
        hasTorqueTare_ = false;
        stationaryMeasuredHook_ = 0.0;
        stationaryModeledHook_ = 0.0;
        stationaryHookBitDepth_ = 0.0;
        hasStationaryHookReference_ = false;
        massRegressions_.Clear();
        observedActiveMassSection_ = null;
        loadPathRegime_ = 0;
        topDriveConnected_ = false;
        lastMassCalibrationTime_ = double.NegativeInfinity;
        hydraulicScaleWindow_.Clear();
        hydraulicReferences_.Clear();
        lastHydraulicScaleCalibrationTime_ = double.NegativeInfinity;
        surfaceHookLoadWindow_.Clear();
        lastSurfaceHookLoadCalibrationTime_ = double.NegativeInfinity;
        wobReferences_.Clear();
        pendingCalibrationResults_.Clear();
        surfaceWeightOnBitBias_ = 0.0;
        surfaceWeightOnBitBiasVariance_ = 20_000.0 * 20_000.0;
        slipsEntryDwell_ = 0.0;
        slipsReleaseDwell_ = 0.0;
        latestWobEstimate_ = WobEstimate.OffBottom;
        massCalibrationRevision_ = 0;
        inSlips_ = false;
        internalFillAwaitingPressureConfirmation_ = false;
        fillPressureConfirmationDwell_ = 0.0;
        wallClockSpeed_ = 0.0;
    }

    private InternalFillConfirmationMode UpdateInternalFillConfirmation(
        PlaybackSample sample,
        EightInchRuntime runtime,
        double flow,
        double timeStep)
    {
        if (!internalFillAwaitingPressureConfirmation_)
        {
            return InternalFillConfirmationMode.PressureConfirmed;
        }

        double staticSurfacePressure = runtime.Case.OutletPressure +
            sample.InletDensity * runtime.Specification.Hydraulics.Gravity *
            AnonymizedPlaybackCase.SurfaceLineHydrostaticHeight;
        if (flow < MinimumFillFlow || sample.SurfacePressure is not double measuredPressure)
        {
            fillPressureConfirmationDwell_ = 0.0;
            return InternalFillConfirmationMode.AwaitingPressureConfirmation;
        }

        double pressureRise = measuredPressure - staticSurfacePressure;
        if (pressureRise >= FillConfirmationPressureRise)
        {
            fillPressureConfirmationDwell_ += timeStep;
        }
        else if (pressureRise < FillConfirmationPressureRise - FillConfirmationPressureHysteresis)
        {
            fillPressureConfirmationDwell_ = 0.0;
        }

        if (fillPressureConfirmationDwell_ >= FillConfirmationDwellSeconds)
        {
            internalFillAwaitingPressureConfirmation_ = false;
            message_ = "Measured standpipe pressure confirmed that pipe filling is complete.";
            return InternalFillConfirmationMode.PressureConfirmed;
        }
        return InternalFillConfirmationMode.AwaitingPressureConfirmation;
    }

    private static bool InternalColumnNeedsFill(EightInchRuntime runtime)
    {
        HydraulicTransientSnapshot hydraulics = runtime.Simulation.GetSnapshot().Hydraulics;
        double topDepth = -runtime.Specification.Initialization.PipeLengthAboveRotaryTable;
        return hydraulics.InternalLiquidLevelDepth > topDepth +
            System.Math.Max(runtime.Specification.Grid.LengthTolerance, 0.25);
    }

    private static bool FlowIsBalanced(double actual, double requested)
        => System.Math.Abs(actual - requested) <= 0.25 * System.Math.Max(requested, 1.0e-6);

    private enum StringLengthChange
    {
        None,
        GeometryCorrection,
        StandAdded,
        StandRemoved
    }

    private static string StringMassUncertaintyName(string key) =>
        $"Mechanics.StringMass[{key}].MassPerLengthMultiplier";

    private sealed class StringMassRegression
    {
        private readonly List<StringMassObservation> observations_ = new();
        private readonly Dictionary<int, double> lastForceByRegime_ = new();

        public bool Add(int regime, double nominalForce, double response)
        {
            if (lastForceByRegime_.TryGetValue(regime, out double previousForce) &&
                System.Math.Abs(nominalForce - previousForce) < 1_500.0)
            {
                int previousIndex = observations_.FindLastIndex(observation => observation.Regime == regime);
                if (previousIndex >= 0)
                {
                    observations_[previousIndex] = new StringMassObservation(
                        regime, nominalForce, response);
                }
                return false;
            }
            lastForceByRegime_[regime] = nominalForce;
            observations_.Add(new StringMassObservation(regime, nominalForce, response));
            if (observations_.Count > 1000)
            {
                observations_.RemoveAt(0);
            }
            return true;
        }

        public bool TryFit(out StringMassRegressionFit fit)
        {
            StringMassObservation[][] groups = observations_
                .GroupBy(observation => observation.Regime)
                .Select(group => group.ToArray())
                .Where(group => group.Length >= 2)
                .ToArray();
            int count = groups.Sum(group => group.Length);
            double maximumSpan = groups.Length == 0 ? 0.0 : groups.Max(group =>
                group.Max(observation => observation.NominalForce) -
                group.Min(observation => observation.NominalForce));
            if (count < 2 || maximumSpan < 10_000.0)
            {
                fit = default;
                return false;
            }

            double sxx = 0.0;
            double sxy = 0.0;
            foreach (StringMassObservation[] group in groups)
            {
                double meanX = group.Average(observation => observation.NominalForce);
                double meanY = group.Average(observation => observation.Response);
                foreach (StringMassObservation observation in group)
                {
                    double dx = observation.NominalForce - meanX;
                    sxx += dx * dx;
                    sxy += dx * (observation.Response - meanY);
                }
            }
            if (sxx < 5.0e7)
            {
                fit = default;
                return false;
            }

            double slope = sxy / sxx;
            double residualSquares = 0.0;
            foreach (StringMassObservation[] group in groups)
            {
                double intercept = group.Average(observation =>
                    observation.Response - slope * observation.NominalForce);
                residualSquares += group.Sum(observation =>
                    System.Math.Pow(observation.Response -
                        (intercept + slope * observation.NominalForce), 2.0));
            }
            int degreesOfFreedom = System.Math.Max(1, count - groups.Length - 1);
            double residualSigma = System.Math.Sqrt(residualSquares / degreesOfFreedom);
            double standardUncertainty = System.Math.Max(
                0.02, System.Math.Max(residualSigma, 5_000.0) / System.Math.Sqrt(sxx));
            fit = new StringMassRegressionFit(
                slope, standardUncertainty, count, maximumSpan,
                residualSigma / 20_000.0);
            return double.IsFinite(slope) && double.IsFinite(standardUncertainty);
        }
    }

    private readonly record struct StringMassObservation(
        int Regime,
        double NominalForce,
        double Response);

    private readonly record struct StringMassRegressionFit(
        double Slope,
        double StandardUncertainty,
        int AcceptedObservationCount,
        double MaximumWithinPathSpan,
        double NormalizedRootMeanSquareResidual);

    internal static void AddHydraulicReference(
        Dictionary<(int DepthBand, int FlowBand), PersistedHydraulicReference> references,
        double bitDepth,
        double flow,
        HydraulicCalibrationPoint point)
    {
        // Each 50 m by 2 L/s band gets one vote regardless of time spent there.
        int depthBand = (int)System.Math.Floor(bitDepth / 50.0);
        int flowBand = (int)System.Math.Floor(flow / 0.002);
        var key = (depthBand, flowBand);
        if (!references.TryGetValue(key, out PersistedHydraulicReference? previous))
        {
            references[key] = new PersistedHydraulicReference(depthBand, flowBand, 1, point);
            return;
        }
        int count = previous.PlateauCount + 1;
        references[key] = previous with
        {
            PlateauCount = count,
            Mean = new HydraulicCalibrationPoint(
                Mean(previous.Mean.MeasuredPressureExcludingBit, point.MeasuredPressureExcludingBit),
                Mean(previous.Mean.UnitDistributedPressure, point.UnitDistributedPressure),
                Mean(previous.Mean.LocalizedBasis, point.LocalizedBasis))
        };

        double Mean(double existing, double observed) => existing + (observed - existing) / count;
    }

    internal static bool ImprovesHydraulicPressureFit(
        IReadOnlyList<HydraulicCalibrationPoint> points,
        HydraulicCalibrationPoint latestPoint,
        double activeMultiplier,
        double activeBha,
        HydraulicComponentFit candidate)
    {
        double currentRms = System.Math.Sqrt(points.Average(point => point.SquaredError(activeMultiplier, activeBha)));
        double candidateRms = System.Math.Sqrt(points.Average(point =>
            point.SquaredError(candidate.DistributedMultiplier, candidate.BhaPressureLossCoefficient)));
        return currentRms - candidateRms >= 5.0e3 &&
            latestPoint.SquaredError(candidate.DistributedMultiplier, candidate.BhaPressureLossCoefficient) <=
            System.Math.Max(5.0e5 * 5.0e5, latestPoint.SquaredError(activeMultiplier, activeBha));
    }

    internal static bool TryFitHydraulicComponents(
        IReadOnlyList<HydraulicCalibrationPoint> points,
        double? fixedBhaCoefficient,
        out HydraulicComponentFit fit,
        HydraulicFitBounds? bounds = null)
    {
        fit = default;
        if (points.Count < (fixedBhaCoefficient.HasValue ? 1 : 4))
        {
            return false;
        }
        double sxx = 0.0;
        double sxz = 0.0;
        double szz = 0.0;
        double sxy = 0.0;
        double szy = 0.0;
        foreach (HydraulicCalibrationPoint point in points)
        {
            double x = point.UnitDistributedPressure;
            double z = point.LocalizedBasis;
            double y = point.MeasuredPressureExcludingBit;
            sxx += x * x;
            sxz += x * z;
            szz += z * z;
            sxy += x * y;
            szy += z * y;
        }
        double determinant = sxx * szz - sxz * sxz;
        double normalizedDeterminant = determinant /
            System.Math.Max(sxx * szz, double.Epsilon);
        if (sxx <= 0.0 || !double.IsFinite(sxx) ||
            (!fixedBhaCoefficient.HasValue &&
             (!double.IsFinite(normalizedDeterminant) || normalizedDeterminant < 1.0e-3)))
        {
            return false;
        }
        double bhaCoefficient = fixedBhaCoefficient ?? (szy * sxx - sxy * sxz) / determinant;
        bool fitBoth = !fixedBhaCoefficient.HasValue;
        double distributedMultiplier = fitBoth
            ? (sxy * szz - szy * sxz) / determinant
            : (sxy - bhaCoefficient * sxz) / sxx;
        if (!double.IsFinite(distributedMultiplier) || !double.IsFinite(bhaCoefficient))
        {
            return false;
        }

        HydraulicFitBounds limits = bounds ?? new HydraulicFitBounds(0.0, double.PositiveInfinity, 0.0, double.PositiveInfinity);
        if (!fitBoth)
        {
            distributedMultiplier = System.Math.Clamp(distributedMultiplier, limits.MinimumDistributed, limits.MaximumDistributed);
        }
        else if (distributedMultiplier < limits.MinimumDistributed || distributedMultiplier > limits.MaximumDistributed ||
            bhaCoefficient < limits.MinimumBha || bhaCoefficient > limits.MaximumBha)
        {
            // The constrained optimum lies on an edge. Refit the free coefficient on each edge.
            double bestError = double.PositiveInfinity;
            FitAtDistributedBound(limits.MinimumDistributed);
            FitAtDistributedBound(limits.MaximumDistributed);
            FitAtBhaBound(limits.MinimumBha);
            FitAtBhaBound(limits.MaximumBha);

            void FitAtDistributedBound(double multiplier)
            {
                if (double.IsFinite(multiplier))
                {
                    Consider(multiplier, System.Math.Clamp((szy - multiplier * sxz) / szz,
                        limits.MinimumBha, limits.MaximumBha));
                }
            }

            void FitAtBhaBound(double coefficient)
            {
                if (double.IsFinite(coefficient))
                {
                    Consider(System.Math.Clamp((sxy - coefficient * sxz) / sxx,
                        limits.MinimumDistributed, limits.MaximumDistributed), coefficient);
                }
            }

            void Consider(double multiplier, double coefficient)
            {
                double error = points.Sum(point => point.SquaredError(multiplier, coefficient));
                if (error < bestError)
                {
                    bestError = error;
                    distributedMultiplier = multiplier;
                    bhaCoefficient = coefficient;
                }
            }
        }
        if (distributedMultiplier <= 0.0)
        {
            return false;
        }
        double squareResidual = points.Sum(point => point.SquaredError(distributedMultiplier, bhaCoefficient));
        double residualVariance = squareResidual / System.Math.Max(1, points.Count - (fitBoth ? 2 : 1));
        double distributedUncertainty = System.Math.Sqrt(System.Math.Max(0.0,
            fitBoth ? residualVariance * szz / determinant : residualVariance / sxx));
        double bhaUncertainty = fixedBhaCoefficient.HasValue ? 0.0 :
            System.Math.Sqrt(System.Math.Max(0.0, residualVariance * sxx / determinant));
        double pressureScale = System.Math.Max(1.0,
            points.Average(point => point.MeasuredPressureExcludingBit));
        fit = new HydraulicComponentFit(
            distributedMultiplier,
            bhaCoefficient,
            distributedUncertainty,
            bhaUncertainty,
            System.Math.Sqrt(squareResidual / points.Count) / pressureScale);
        return true;
    }

    private readonly record struct HydraulicScaleObservation(
        double Time,
        double BitDepth,
        double Flow,
        double AngularVelocity,
        double MeasuredDynamicPressure,
        HydraulicCalibrationPoint Point);

    internal readonly record struct HydraulicCalibrationPoint(
        double MeasuredPressureExcludingBit,
        double UnitDistributedPressure,
        double LocalizedBasis)
    {
        public double SquaredError(double distributedMultiplier, double bhaCoefficient)
        {
            double residual = distributedMultiplier * UnitDistributedPressure +
                bhaCoefficient * LocalizedBasis - MeasuredPressureExcludingBit;
            return residual * residual;
        }

        public static HydraulicCalibrationPoint FromPressures(
            double measuredDynamicPressure, double predictedDynamicPressure, double distributedMultiplier,
            LocalizedPressureDrops localized) =>
            new(measuredDynamicPressure - localized.BitNozzle,
                (predictedDynamicPressure - localized.Total) / distributedMultiplier,
                localized.FlowBasis);
    }

    internal readonly record struct HydraulicFitBounds(
        double MinimumDistributed, double MaximumDistributed, double MinimumBha, double MaximumBha);

    internal readonly record struct HydraulicComponentFit(
        double DistributedMultiplier,
        double BhaPressureLossCoefficient,
        double DistributedMultiplierStandardUncertainty,
        double BhaCoefficientStandardUncertainty,
        double NormalizedRootMeanSquareResidual);

    private readonly record struct SurfaceHookLoadObservation(
        double Time,
        double GaugePressure,
        double StructuralForce,
        double MeasuredForce,
        double BitDepth,
        double AngularVelocity);

    private readonly record struct WobReferenceObservation(
        double Time,
        double BitDepth,
        double AxialVelocity,
        double AngularVelocity,
        double Flow,
        double HookResidual);

    private readonly record struct WobEstimate(
        bool IsConfidentlyOnBottom,
        bool IsConfidentlyOffBottom,
        double? RawWeightOnBit,
        double BiasCorrectedRawWeightOnBit,
        double? ReconstructedWeightOnBit,
        double? FusedWeightOnBit,
        double StandardUncertainty,
        double SurfaceBias)
    {
        public static WobEstimate OffBottom => new(
            false, true, null, 0.0, 0.0, 0.0, 20_000.0, 0.0);
    }



    private async Task StopAsync(bool save)
    {
        CancellationTokenSource? cancellation;
        Task? run;
        lock (gate_)
        {
            cancellation = runCancellation_;
            run = runTask_;
        }
        cancellation?.Cancel();
        if (run != null && run.Id != Task.CurrentId)
        {
            try
            {
                await run.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
        lock (gate_)
        {
            runCancellation_ = null;
            runTask_ = null;
        }
        cancellation?.Dispose();
        if (save && healthy_ && activeCalibration_ != null)
        {
            await SaveStateAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    private void NotifyChanged() => Changed?.Invoke();

    private async Task WithPlaybackControlAsync(Func<Task> action)
    {
        await playbackControl_.WaitAsync().ConfigureAwait(false);
        try
        {
            await action().ConfigureAwait(false);
        }
        finally
        {
            playbackControl_.Release();
        }
    }

    public ValueTask DisposeAsync() => new(WithPlaybackControlAsync(DisposeCoreAsync));

    private async Task DisposeCoreAsync()
    {
        await StopAsync(save: true).ConfigureAwait(false);
        await DisposeCalibrationEngineAsync().ConfigureAwait(false);
    }

    private async Task DisposeCalibrationEngineAsync()
    {
        if (calibrationEngine_ != null)
        {
            calibrationEngine_.CalibrationCompleted -= CalibrationCompleted;
            await calibrationEngine_.DisposeAsync().ConfigureAwait(false);
            calibrationEngine_ = null;
        }
    }
}

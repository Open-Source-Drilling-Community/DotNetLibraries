using Microsoft.AspNetCore.DataProtection;
using System.Diagnostics;
using OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel;
using OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest.Components;
using OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest.Playback;
using OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest.Simulation;
using OSDC.UnitConversion.Conversion.DrillingEngineering;

string casePath = Path.Combine(AppContext.BaseDirectory, "CaseData", "EightInchDrillingCase.xml");
string playbackCasePath = Path.Combine(AppContext.BaseDirectory, "CaseData", "AnonymizedPlaybackCase.xml");
string playbackDataPath = Path.Combine(AppContext.BaseDirectory, "CaseData", "AnonymizedPlayback.csv");

if (args.Contains("--incident-smoke", StringComparer.OrdinalIgnoreCase))
{
    int option = Array.FindIndex(args, value =>
        value.Equals("--incident-smoke", StringComparison.OrdinalIgnoreCase));
    IncidentScenarioKind kind = option + 1 < args.Length &&
        Enum.TryParse(args[option + 1], ignoreCase: true, out IncidentScenarioKind requested)
            ? requested
            : IncidentScenarioKind.UpwardLedge;
    IncidentSimulationRunner runner = new(playbackCasePath);
    IncidentRunSnapshot result = await runner.RunAsync(kind, null, CancellationToken.None);
    IncidentSample? final = result.Samples.LastOrDefault();
    double maximumSeverity = result.Samples.Select(sample => sample.IncidentSeverity)
        .DefaultIfEmpty(0.0).Max();
    double maximumBitFlow = result.Samples.Select(sample => Math.Abs(sample.ActualBitFlowRate))
        .DefaultIfEmpty(0.0).Max();
    Console.WriteLine($"INCIDENT_SMOKE: kind={kind}, complete={result.IsComplete}, " +
        $"samples={result.Samples.Count}, time={final?.Time:F1}s, maxSeverity={maximumSeverity:R}, " +
        $"maxBitFlow={maximumBitFlow:R}m3/s, status={result.Status}");
    foreach (IGrouping<string, IncidentSample> phase in result.Samples.GroupBy(sample => sample.Phase))
    {
        IncidentSample first = phase.First();
        IncidentSample last = phase.Last();
        Console.WriteLine($"INCIDENT_PHASE: name={phase.Key}, start={first.Time:F1}s, end={last.Time:F1}s, " +
            $"sppStart={first.StandpipePressure / 1.0e5:F2}bar, " +
            $"sppEnd={last.StandpipePressure / 1.0e5:F2}bar, " +
            $"sppMax={phase.Max(sample => sample.StandpipePressure) / 1.0e5:F2}bar, " +
            $"obstructionLossStart={first.ObstructionPressureLoss / 1.0e5:F2}bar, " +
            $"obstructionLossEnd={last.ObstructionPressureLoss / 1.0e5:F2}bar, " +
            $"packedVolumeStart={first.TotalPackedVolume:R}, packedVolumeEnd={last.TotalPackedVolume:R}, " +
            $"bitFlowMean={phase.Average(sample => sample.ActualBitFlowRate) * 60_000.0:F1}L/min, " +
            $"bitFlowMin={phase.Min(sample => sample.ActualBitFlowRate) * 60_000.0:F1}L/min, " +
            $"bitFlowMax={phase.Max(sample => sample.ActualBitFlowRate) * 60_000.0:F1}L/min, " +
            $"severityStart={first.IncidentSeverity:R}, severityEnd={last.IncidentSeverity:R}, " +
            $"severityMax={phase.Max(sample => sample.IncidentSeverity):R}");
    }
    bool incidentBehaviorValid = true;
    if (kind == IncidentScenarioKind.AnnularPackOff)
    {
        IncidentSample[] formation = result.Samples
            .Where(sample => sample.Phase == "Generate cuttings at low flow").ToArray();
        IncidentSample[] lowFlowPull = result.Samples
            .Where(sample => sample.Phase == "Low-flow 10 m pull").ToArray();
        IncidentSample[] lowFlowRunDown = result.Samples
            .Where(sample => sample.Phase == "Low-flow 10 m run down").ToArray();
        IncidentSample[] pull = result.Samples
            .Where(sample => sample.Phase == "High-flow 10 m pull").ToArray();
        IncidentSample[] runDown = result.Samples
            .Where(sample => sample.Phase == "High-flow 10 m run down").ToArray();
        const double mitigationFlowRate = 2_500.0 / 60_000.0;
        bool recoveredBitFlowStable = runDown.Length > 1 &&
            runDown.Min(sample => sample.ActualBitFlowRate) >= 0.95 * mitigationFlowRate &&
            runDown.Max(sample => sample.ActualBitFlowRate) <= 1.05 * mitigationFlowRate;
        IncidentSample[] baseline = result.Samples
            .Where(sample => sample.Phase == "Stabilize low-flow circulation" && sample.Time >= 40.0)
            .ToArray();
        double lowFlowBaselineSpp = baseline.Length > 0
            ? baseline.Average(sample => sample.StandpipePressure)
            : 0.0;
        double lowFlowPackedSpp = lowFlowRunDown.Length > 0
            ? lowFlowRunDown.Max(sample => sample.StandpipePressure)
            : 0.0;
        double restrictionBeforeMitigation = lowFlowRunDown.Length > 0
            ? lowFlowRunDown.Max(sample => sample.ObstructionPressureLoss)
            : 0.0;
        double restrictionAfterMitigation = runDown.Length > 0
            ? runDown[^1].ObstructionPressureLoss
            : double.PositiveInfinity;
        double mitigationSppDrop = pull.Length > 0 && runDown.Length > 0
            ? pull.Max(sample => sample.StandpipePressure) - runDown[^1].StandpipePressure
            : 0.0;
        incidentBehaviorValid = baseline.Length > 1 && formation.Length > 1 && lowFlowPull.Length > 1 &&
            lowFlowRunDown.Length > 1 && pull.Length > 1 &&
            lowFlowPackedSpp - lowFlowBaselineSpp > 5.0e5 &&
            restrictionBeforeMitigation > 5.0e5 &&
            restrictionAfterMitigation < 0.5 * restrictionBeforeMitigation &&
            mitigationSppDrop > 10.0e5 &&
            runDown[^1].IncidentSeverity < 0.1 * lowFlowRunDown[^1].IncidentSeverity &&
            recoveredBitFlowStable;
        Console.WriteLine($"PACK_OFF_SIGNATURE: valid={incidentBehaviorValid}, " +
            $"lowFlowSppRise={(lowFlowPackedSpp - lowFlowBaselineSpp) / 1.0e5:F2}bar, " +
            $"restrictionBeforeMitigation={restrictionBeforeMitigation / 1.0e5:F2}bar, " +
            $"restrictionAfterMitigation={restrictionAfterMitigation / 1.0e5:F2}bar, " +
            $"mitigationSppDrop={mitigationSppDrop / 1.0e5:F2}bar, " +
            $"recoveredBitFlowStable={recoveredBitFlowStable}, " +
            $"recoveredBitFlowRange=" +
            $"{(runDown.Length > 0 ? runDown.Min(sample => sample.ActualBitFlowRate) * 60_000.0 : 0.0):F1}-" +
            $"{(runDown.Length > 0 ? runDown.Max(sample => sample.ActualBitFlowRate) * 60_000.0 : 0.0):F1}L/min");
    }
    else if (kind == IncidentScenarioKind.CuttingsBedObstruction)
    {
        IncidentSample[] baseline = result.Samples
            .Where(sample => sample.Phase == "Stabilize circulation above the bed" && sample.Time >= 20.0)
            .ToArray();
        IncidentSample[] bulldoze = result.Samples
            .Where(sample => sample.Phase == "Bulldoze bed during 10 m pull").ToArray();
        IncidentSample[] compact = result.Samples
            .Where(sample => sample.Phase == "Compact bed during 10 m run down").ToArray();
        IncidentSample[] recovery = result.Samples
            .Where(sample => sample.Phase == "High-flow rotating 10 m run down").ToArray();
        double baselineSpp = baseline.Length > 0
            ? baseline.Average(sample => sample.StandpipePressure)
            : 0.0;
        double packedSpp = bulldoze.Concat(compact)
            .Select(sample => sample.StandpipePressure).DefaultIfEmpty(0.0).Max();
        double obstructionBeforeMitigation = bulldoze.Concat(compact)
            .Select(sample => sample.ObstructionPressureLoss).DefaultIfEmpty(0.0).Max();
        double obstructionAfterMitigation = recovery.Length > 0
            ? recovery[^1].ObstructionPressureLoss
            : double.PositiveInfinity;
        double severityBeforeMitigation = compact.Length > 0
            ? compact[^1].IncidentSeverity
            : 0.0;
        double severityAfterMitigation = recovery.Length > 0
            ? recovery[^1].IncidentSeverity
            : double.PositiveInfinity;
        const double mitigationFlowRate = 2_500.0 / 60_000.0;
        bool recoveredBitFlowStable = recovery.Length > 1 &&
            recovery.Min(sample => sample.ActualBitFlowRate) >= 0.95 * mitigationFlowRate &&
            recovery.Max(sample => sample.ActualBitFlowRate) <= 1.05 * mitigationFlowRate;
        incidentBehaviorValid = baseline.Length > 1 && bulldoze.Length > 1 && compact.Length > 1 &&
            recovery.Length > 1 &&
            packedSpp - baselineSpp > 8.0e5 &&
            obstructionBeforeMitigation > 5.0e5 &&
            obstructionAfterMitigation < 0.1 * obstructionBeforeMitigation &&
            severityBeforeMitigation > 0.0 &&
            severityAfterMitigation < 0.1 * severityBeforeMitigation &&
            recoveredBitFlowStable;
        Console.WriteLine($"BED_OBSTRUCTION_SIGNATURE: valid={incidentBehaviorValid}, " +
            $"sppRise={(packedSpp - baselineSpp) / 1.0e5:F2}bar, " +
            $"obstructionBeforeMitigation={obstructionBeforeMitigation / 1.0e5:F2}bar, " +
            $"obstructionAfterMitigation={obstructionAfterMitigation / 1.0e5:F2}bar, " +
            $"severityReduction=" +
            $"{(severityBeforeMitigation > 0.0 ? 100.0 * (1.0 - severityAfterMitigation / severityBeforeMitigation) : 0.0):F1}%, " +
            $"recoveredBitFlowStable={recoveredBitFlowStable}");
    }
    if (!result.IsComplete || result.Samples.Count < 2 || maximumSeverity <= 0.0 ||
        !incidentBehaviorValid)
    {
        Environment.ExitCode = 1;
    }
    return;
}

if (args.Contains("--pressure-continuity-smoke", StringComparer.OrdinalIgnoreCase))
{
    int casePathOption = Array.FindIndex(args, value =>
        value.Equals("--case-path", StringComparison.OrdinalIgnoreCase));
    string diagnosticCasePath = casePathOption >= 0 && casePathOption + 1 < args.Length
        ? Path.GetFullPath(args[casePathOption + 1])
        : playbackCasePath;
    const double outletPressure = 101_325.0;
    const double flowRate = 0.058;
    const double timeStep = 0.05;
    EightInchRuntime runtime = EightInchCaseFactory.Create(
        diagnosticCasePath,
        includeTransientHeatTransfer: false,
        cuttingsTransportMode: CuttingsTransportMode.NoCuttings,
        maximumRateOfPenetration: 0.0,
        initialTopOfStringElevation: 40.0,
        maximumTopOfStringElevation: 45.0,
        initialInternalLiquidLevelDepth: -40.0,
        initialBitDepth: 1_800.0,
        initialBottomHoleDepth: 1_812.0);
    double minimumSpp = double.PositiveInfinity;
    double maximumSpp = 0.0;
    double minimumLevel = double.PositiveInfinity;
    double maximumLevel = double.NegativeInfinity;
    double minimumDeepEcd = double.PositiveInfinity;
    double maximumDeepEcd = double.NegativeInfinity;
    double maximumHookLoadStep = 0.0;
    double maximumHookLoadStepTime = 0.0;
    double previousHookLoad = runtime.Simulation.GetSnapshot().Mechanics.TopForce;
    double previousAxialVelocity = double.NaN;
    int atmosphericSamples = 0;
    bool pressurized = false;
    for (double time = 0.0; time < 30.0 - 1.0e-12; time += timeStep)
    {
        double axialVelocity = time < 2.0
            ? -0.1 * time / 2.0
            : time < 14.0
                ? -0.1
                : time < 16.0
                    ? -0.1 + 0.2 * (time - 14.0) / 2.0
                    : 0.1;
        CoupledStepResult result = runtime.Simulation.Advance(
            timeStep,
            new CoupledStepInputs(
                axialVelocity,
                14.5,
                flowRate,
                outletPressure,
                AnnulusAutoFill: true,
                PassiveInletSupplyPressure: outletPressure));
        if (!result.IsSuccess)
        {
            throw new InvalidOperationException(string.Join(Environment.NewLine,
                result.Validation.Issues.Select(issue => $"{issue.Code}: {issue.Message}")));
        }
        HydraulicTransientSnapshot hydraulics = result.Snapshot.Hydraulics;
        double hookLoad = result.Snapshot.Mechanics.TopForce;
        double timeWithinHalfStroke = time < 15.0 ? time : time - 15.0;
        if (axialVelocity == previousAxialVelocity && timeWithinHalfStroke >= 1.0)
        {
            double hookLoadStep = Math.Abs(hookLoad - previousHookLoad);
            if (hookLoadStep > maximumHookLoadStep)
            {
                maximumHookLoadStep = hookLoadStep;
                maximumHookLoadStepTime = time + timeStep;
            }
        }
        previousHookLoad = hookLoad;
        previousAxialVelocity = axialVelocity;
        double spp = hydraulics.InletPressure - outletPressure;
        maximumSpp = Math.Max(maximumSpp, spp);
        pressurized |= spp > 1.0e6;
        if (pressurized)
        {
            minimumSpp = Math.Min(minimumSpp, spp);
            minimumLevel = Math.Min(minimumLevel, hydraulics.InternalLiquidLevelDepth);
            maximumLevel = Math.Max(maximumLevel, hydraulics.InternalLiquidLevelDepth);
            if (spp < 1.0)
            {
                atmosphericSamples++;
            }
            for (int index = 0; index < hydraulics.CellMeasuredDepth.Count; index++)
            {
                double measuredDepth = hydraulics.CellMeasuredDepth[index];
                if (measuredDepth < 1_600.0)
                {
                    continue;
                }
                double verticalDepth = InterpolateVerticalDepth(
                    runtime.Case.DownholeEcdMeasurement.VerticalDepthProfile, measuredDepth);
                if (verticalDepth <= 1.0)
                {
                    continue;
                }
                double equivalentDensity =
                    (hydraulics.AnnularCellPressure[index] -
                     runtime.Case.DownholeEcdMeasurement.SurfaceAbsolutePressure) /
                    (runtime.Case.DownholeEcdMeasurement.Gravity * verticalDepth);
                minimumDeepEcd = Math.Min(minimumDeepEcd, equivalentDensity);
                maximumDeepEcd = Math.Max(maximumDeepEcd, equivalentDensity);
            }
        }
    }
    Console.WriteLine($"PRESSURE_CONTINUITY: spp={minimumSpp / 1.0e5:F3}->" +
        $"{maximumSpp / 1.0e5:F3}bar, internalLevel={minimumLevel:F6}->" +
        $"{maximumLevel:F6}mMD, deepECD={minimumDeepEcd:F1}->{maximumDeepEcd:F1}kg/m3, " +
        $"maxHookStep={maximumHookLoadStep / 1.0e3:F2}kN@{maximumHookLoadStepTime:F2}s, " +
        $"atmosphericSamples={atmosphericSamples}.");
    if (!pressurized || minimumSpp <= 0.25 * maximumSpp || atmosphericSamples > 0 ||
        minimumDeepEcd <= 0.0 || maximumDeepEcd >= 2_500.0 ||
        maximumHookLoadStep >= 100_000.0)
    {
        Environment.ExitCode = 1;
    }
    return;
}

static double InterpolateVerticalDepth(
    IReadOnlyList<ExtractedVerticalDepthPoint> profile,
    double measuredDepth)
{
    if (measuredDepth <= profile[0].MeasuredDepth)
    {
        return profile[0].TrueVerticalDepthReference;
    }
    for (int index = 1; index < profile.Count; index++)
    {
        ExtractedVerticalDepthPoint upper = profile[index];
        if (measuredDepth > upper.MeasuredDepth)
        {
            continue;
        }
        ExtractedVerticalDepthPoint lower = profile[index - 1];
        double fraction = (measuredDepth - lower.MeasuredDepth) /
            (upper.MeasuredDepth - lower.MeasuredDepth);
        return lower.TrueVerticalDepthReference + fraction *
            (upper.TrueVerticalDepthReference - lower.TrueVerticalDepthReference);
    }
    return profile[^1].TrueVerticalDepthReference;
}

if (args.Contains("--replay-full", StringComparer.OrdinalIgnoreCase))
{
    // Unpaced headless run of the whole packaged stream; reports where and why it ends.
    Stopwatch replayWall = Stopwatch.StartNew();
    await using CalibratedPlaybackService replay = new(playbackCasePath, playbackDataPath);
    await replay.StartFromScratchAsync();
    PlaybackStatus replayStatus;
    do
    {
        await Task.Delay(500);
        replayStatus = replay.GetStatus();
    }
    while (replayStatus.IsHealthy && !replayStatus.IsComplete);
    Console.WriteLine($"replay healthy={replayStatus.IsHealthy} complete={replayStatus.IsComplete} " +
        $"samples={replayStatus.CurrentIndex}/{replayStatus.SampleCount} simulated_s={replayStatus.CurrentTime:F0} " +
        $"wall_s={replayWall.Elapsed.TotalSeconds:F1} msg={replayStatus.Message}");
    // Exit code 0 only for a healthy, complete run, so a script or CI job can rely on it.
    Environment.ExitCode = replayStatus.IsHealthy && replayStatus.IsComplete ? 0 : 1;
    return;
}

if (args.Contains("--playback-smoke", StringComparer.OrdinalIgnoreCase))
{
    int target = 180;
    int targetOption = Array.FindIndex(args, value =>
        value.Equals("--smoke-samples", StringComparison.OrdinalIgnoreCase));
    if (targetOption >= 0 && (targetOption + 1 >= args.Length ||
        !int.TryParse(args[targetOption + 1], out target) || target < 2))
    {
        throw new ArgumentException("--smoke-samples requires an integer of at least two.");
    }
    bool resumeSaved = args.Contains("--resume-saved", StringComparer.OrdinalIgnoreCase);
    await RunPlaybackSmokeAsync(playbackCasePath, playbackDataPath, target, resumeSaved);
    return;
}

if (args.Contains("--tare-guard-smoke", StringComparer.OrdinalIgnoreCase))
{
    await RunTareGuardSmokeAsync(playbackCasePath, playbackDataPath);
    return;
}

if (args.Contains("--shadow-calibration-smoke", StringComparer.OrdinalIgnoreCase))
{
    await RunShadowCalibrationSmoke(casePath);
    return;
}

if (args.Contains("--calibration-smoke", StringComparer.OrdinalIgnoreCase))
{
    RunCalibrationSmoke();
    RunLocalizedHydraulicCalibrationSmoke(casePath, playbackCasePath);
    RunDrillingStartupSmoke();
    return;
}

if (args.Contains("--benchmark-sequence", StringComparer.OrdinalIgnoreCase))
{
    double drillingTarget = 1.0;
    int drillingTargetIndex = Array.FindIndex(args, argument =>
        argument.Equals("--drill-metres", StringComparison.OrdinalIgnoreCase));
    if (drillingTargetIndex >= 0 &&
        (drillingTargetIndex + 1 >= args.Length ||
         !double.TryParse(args[drillingTargetIndex + 1], System.Globalization.NumberStyles.Float,
             System.Globalization.CultureInfo.InvariantCulture, out drillingTarget) ||
         drillingTarget <= 0.0))
    {
        throw new ArgumentException("--drill-metres requires a positive invariant-culture distance in m.");
    }
    BitRockModelKind benchmarkModel = args.Contains("--detournay", StringComparer.OrdinalIgnoreCase)
        ? BitRockModelKind.DetournayStribeck
        : BitRockModelKind.Mse;
    bool includeToolJoints = !args.Contains("--no-tool-joints", StringComparer.OrdinalIgnoreCase);
    AnnularPressureLossModel annularLossModel = args.Contains("--thesis-annular-loss", StringComparer.OrdinalIgnoreCase)
        ? AnnularPressureLossModel.ThesisEccentricRotationClinging
        : AnnularPressureLossModel.ResultantConcentric;
    MechanicalFrictionModel mechanicalFrictionModel = args.Contains("--stribeck-mechanics", StringComparer.OrdinalIgnoreCase)
        ? MechanicalFrictionModel.StaticKineticStribeck
        : MechanicalFrictionModel.RegularizedKineticCoulomb;
    RheologyModelKind rheologyModelKind = args.Contains("--herschel-bulkley", StringComparer.OrdinalIgnoreCase)
        ? RheologyModelKind.HerschelBulkley
        : RheologyModelKind.PowerLaw;
    bool includeSubBitGelPressure = args.Contains("--sub-bit-gel-pressure", StringComparer.OrdinalIgnoreCase);
    bool includeTransientHeatTransfer = SelectTransientHeatTransfer(args);
    MechanicalDynamicsMode mechanicalDynamicsMode = SelectMechanicalDynamicsMode(args);
    HydraulicDynamicsMode hydraulicDynamicsMode = SelectHydraulicDynamicsMode(args);
    CuttingsTransportMode cuttingsTransportMode = SelectCuttingsTransportMode(args);
    System.Diagnostics.Stopwatch initializationWatch = System.Diagnostics.Stopwatch.StartNew();
    EightInchSimulationSession benchmark = new(
        casePath, benchmarkModel, includeToolJoints, annularLossModel, mechanicalFrictionModel, rheologyModelKind,
        includeSubBitGelPressure, includeTransientHeatTransfer, mechanicalDynamicsMode, hydraulicDynamicsMode,
        cuttingsTransportMode);
    MetricUnitService metric = new();
    initializationWatch.Stop();

    double flowRate = metric.ToSi(DrillingPhysicalQuantity.QuantityEnum.VolumetricFlowrateDrilling, 1500.0);
    double angularVelocity = metric.ToSi(DrillingPhysicalQuantity.QuantityEnum.AngularVelocityDrilling, 120.0);
    benchmark.SetControls(0.0, 0.0, 0.0);
    SimulationView warmup = benchmark.GetView();
    while (warmup.IsHealthy && warmup.Phase == "Warm-up")
    {
        benchmark.AdvanceBatch(0.20);
        warmup = benchmark.GetView();
    }
    if (!warmup.IsHealthy)
    {
        throw new InvalidOperationException($"Benchmark warm-up failed at solver time {warmup.SolverTime:F3} s: {warmup.StatusMessage}");
    }
    (string Name, double Duration, double AxialVelocity, double AngularVelocity, double FlowRate)[] phases =
    [
        ("At rest", 10.0, 0.0, 0.0, 0.0),
        ("Flow on", 30.0, 0.0, 0.0, flowRate),
        ("Rotation on", 30.0, 0.0, angularVelocity, flowRate)
    ];

    Console.WriteLine($"Headless sequence ({benchmarkModel}, rheology: {rheologyModelKind}, mechanical friction: {mechanicalFrictionModel}, mechanics: {mechanicalDynamicsMode}, hydraulics: {hydraulicDynamicsMode}, cuttings: {cuttingsTransportMode}, annular loss: {annularLossModel}, tool joints: {(includeToolJoints ? "on" : "off")}, sub-bit gel pressure: {(includeSubBitGelPressure ? "on" : "off")}, transient heat: {(includeTransientHeatTransfer ? "on" : "off")}): q=1500 {metric.Unit(DrillingPhysicalQuantity.QuantityEnum.VolumetricFlowrateDrilling)} " +
        $"({flowRate:R} m3/s), rotation=120 {metric.Unit(DrillingPhysicalQuantity.QuantityEnum.AngularVelocityDrilling)} " +
        $"({angularVelocity:R} rad/s). Initialization: {initializationWatch.Elapsed.TotalSeconds:F3} s; " +
        $"untimed warm-up: {warmup.SolverTime:F3} simulated s.");
    double totalSimulatedTime = 0.0;
    double totalWallTime = 0.0;
    foreach ((string name, double duration, double axial, double angular, double flow) in phases)
    {
        benchmark.SetControls(axial, angular, flow);
        SimulationView before = benchmark.GetView();
        CoupledPerformanceSnapshot workBefore = benchmark.GetPerformanceSnapshot();
        System.Diagnostics.Stopwatch phaseWatch = System.Diagnostics.Stopwatch.StartNew();
        benchmark.AdvanceBatch(duration);
        phaseWatch.Stop();
        SimulationView after = benchmark.GetView();
        CoupledPerformanceSnapshot workAfter = benchmark.GetPerformanceSnapshot();
        if (!after.IsHealthy)
        {
            throw new InvalidOperationException(
                $"Benchmark phase '{name}' failed at solver time {after.SolverTime:F3} s: {after.StatusMessage}");
        }
        double simulated = after.SolverTime - before.SolverTime;
        double wall = phaseWatch.Elapsed.TotalSeconds;
        totalSimulatedTime += simulated;
        totalWallTime += wall;
        Console.WriteLine($"{name}: simulated {simulated:F3} s in {wall:F3} s wall = {simulated / wall:F2}x real time; " +
            $"phase={after.Phase}, bit depth={after.BitDepth:F6} m, BHD={after.BottomHoleDepth:F6} m.");
        PrintWorkProfile(workBefore, workAfter);
    }

    if (mechanicalDynamicsMode != MechanicalDynamicsMode.Disabled &&
        hydraulicDynamicsMode != HydraulicDynamicsMode.Disabled)
    {
        benchmark.SetControls(0.05, angularVelocity, flowRate);
        SimulationView drillingBefore = benchmark.GetView();
        CoupledPerformanceSnapshot drillingWorkBefore = benchmark.GetPerformanceSnapshot();
        double initialBottomHoleDepth = drillingBefore.BottomHoleDepth;
        System.Diagnostics.Stopwatch drillingWatch = System.Diagnostics.Stopwatch.StartNew();
        SimulationView drillingAfter = drillingBefore;
        while (drillingAfter.BottomHoleDepth - initialBottomHoleDepth < drillingTarget)
        {
            double drilled = drillingAfter.BottomHoleDepth - initialBottomHoleDepth;
            double batch = drilled < drillingTarget - 0.05 ? 1.0 : 0.1;
            SimulationView previousDrilling = drillingAfter;
            benchmark.AdvanceBatch(batch);
            drillingAfter = benchmark.GetView();
            if (!drillingAfter.IsHealthy)
            {
                throw new InvalidOperationException(
                    $"Benchmark drilling failed at solver time {drillingAfter.SolverTime:F3} s after " +
                    $"{drillingAfter.BottomHoleDepth - initialBottomHoleDepth:F6} m drilled; " +
                    $"last accepted surface annular pressure={previousDrilling.AnnularPressure[0]:R} Pa, " +
                    $"suspended={previousDrilling.SuspendedCuttings[0]:R}, bed={previousDrilling.DepositedBedArea[0]:R} m2: " +
                    drillingAfter.StatusMessage);
            }
            if (drillingAfter.SolverTime - drillingBefore.SolverTime > 600.0 * drillingTarget)
            {
                throw new InvalidOperationException(
                    $"Benchmark did not drill {drillingTarget:R} m within {600.0 * drillingTarget:R} simulated seconds of downward movement.");
            }
        }
        drillingWatch.Stop();
        CoupledPerformanceSnapshot drillingWorkAfter = benchmark.GetPerformanceSnapshot();
        double drillingSimulated = drillingAfter.SolverTime - drillingBefore.SolverTime;
        double drillingWall = drillingWatch.Elapsed.TotalSeconds;
        double drilledLength = drillingAfter.BottomHoleDepth - initialBottomHoleDepth;
        double generatedRockVolume = System.Math.PI * drillingAfter.Case.BitDiameter * drillingAfter.Case.BitDiameter / 4.0 * drilledLength;
        totalSimulatedTime += drillingSimulated;
        totalWallTime += drillingWall;
        Console.WriteLine($"Downward movement to {drillingTarget:F3} m drilled: simulated {drillingSimulated:F3} s in {drillingWall:F3} s wall = " +
            $"{drillingSimulated / drillingWall:F2}x real time; drilled={drilledLength:F6} m, " +
            $"generated rock={generatedRockVolume:F6} m3, bit depth={drillingAfter.BitDepth:F6} m, " +
            $"BHD={drillingAfter.BottomHoleDepth:F6} m.");
        BoundarySample finalBoundary = drillingAfter.BoundaryHistory[^1];
        if (drillingAfter.BoundaryHistory
            .Where(sample => sample.WeightOnBit > 0.0)
            .Any(sample => System.Math.Abs(sample.BitAxialVelocity - sample.RateOfPenetration) > 1.0e-10))
        {
            throw new InvalidOperationException(
                "An on-bottom mechanical bit velocity did not equal the positive-downward rate of penetration.");
        }
        Console.WriteLine($"  final bit state: WOB={finalBoundary.WeightOnBit:F1} N, " +
            $"TOB={finalBoundary.TorqueOnBit:F1} N.m, bit omega={finalBoundary.BitAngularVelocity:F6} rad/s, " +
            $"ROP={finalBoundary.RateOfPenetration:F8} m/s.");
        PrintWorkProfile(drillingWorkBefore, drillingWorkAfter);
    }
    else
    {
        Console.WriteLine("The 1 m drilling phase is omitted because mechanics or hydraulics is disabled.");
    }
    Console.WriteLine($"Total: simulated {totalSimulatedTime:F3} s in {totalWallTime:F3} s wall = " +
        $"{totalSimulatedTime / totalWallTime:F2}x real time (display disabled; initialization excluded).");
    return;
}

static void PrintWorkProfile(CoupledPerformanceSnapshot before, CoupledPerformanceSnapshot after)
{
    Console.WriteLine($"  solver profile: steps={after.SuccessfulSteps - before.SuccessfulSteps}, " +
        $"mechanical substeps={after.MechanicalSubsteps - before.MechanicalSubsteps}, " +
        $"bit iterations={after.BitIterations - before.BitIterations}, " +
        $"hydraulic substeps={after.HydraulicSubsteps - before.HydraulicSubsteps}, " +
        $"cuttings substeps={after.CuttingsSubsteps - before.CuttingsSubsteps}; " +
        $"mechanics={after.MechanicalSeconds - before.MechanicalSeconds:F3} s, " +
        $"geometry={after.GeometrySeconds - before.GeometrySeconds:F3} s, " +
        $"cuttings={after.CuttingsSeconds - before.CuttingsSeconds:F3} s, " +
        $"hydraulics={after.HydraulicsSeconds - before.HydraulicsSeconds:F3} s, " +
        $"snapshots={after.SnapshotSeconds - before.SnapshotSeconds:F3} s, " +
        $"total instrumented={after.TotalSeconds - before.TotalSeconds:F3} s.");
}

static async Task RunTareGuardSmokeAsync(string playbackCasePath, string playbackDataPath)
{
    // The first playback sample is the tare itself, so its string force is zero while the string hangs in
    // slips. Without the guard in the mass calibration that sample enters the regression as a string that
    // weighs nothing, and the BHA mass factor jumps to its 1.30 limit at 6,440 s. The first 7,001 rows
    // (0-7,000 s) cover that point, so the factor must stay at 1.0 through all of them.
    const int rowCount = 7001;
    string shortPath = Path.Combine(Path.GetTempPath(), $"playback-first-{rowCount}-{Guid.NewGuid():N}.csv");
    try
    {
        File.WriteAllLines(shortPath, File.ReadLines(playbackDataPath).Take(rowCount + 1));
        await using CalibratedPlaybackService playback = new(playbackCasePath, shortPath);
        await playback.StartFromScratchAsync();
        Stopwatch timeout = Stopwatch.StartNew();
        PlaybackStatus status;
        do
        {
            await Task.Delay(200);
            status = playback.GetStatus();
        }
        while (status.IsHealthy && !status.IsComplete && timeout.Elapsed < TimeSpan.FromMinutes(20));
        if (!status.IsHealthy || !status.IsComplete)
        {
            throw new InvalidOperationException($"Tare-guard smoke did not complete: {status.Message}");
        }
        PlaybackResult[] results = playback.GetStatus(null, null, int.MaxValue).Results.ToArray();
        double maximumFactor = results
            .SelectMany(result => (result.StringMassParameters ?? Array.Empty<StringMassPlaybackParameter>())
                .Select(parameter => parameter.MassPerLengthMultiplier))
            .DefaultIfEmpty(1.0)
            .Max();
        if (results.Length == 0 || results[^1].Time < 6_500.0 || System.Math.Abs(maximumFactor - 1.0) > 1.0e-9)
        {
            throw new InvalidOperationException(
                $"Tare-guard smoke failed: largest string mass factor {maximumFactor:F3} over {results.Length} results.");
        }
        Console.WriteLine($"Tare-guard smoke passed: string mass factor stays {maximumFactor:F3} to {results[^1].Time:F0} s.");
    }
    finally
    {
        File.Delete(shortPath);
    }
}

static async Task RunPlaybackSmokeAsync(string playbackCasePath, string playbackDataPath, int targetSamples, bool resumeSaved)
{
    int savedIndex;
    bool reachedEnd;
    double savedActiveSeconds;
    bool savedTimeIsPartial;
    await using (CalibratedPlaybackService playback = new(playbackCasePath, playbackDataPath))
    {
        if (resumeSaved)
        {
            await playback.ResumeSavedAsync();
        }
        else
        {
            await playback.StartFromScratchAsync();
        }
        Stopwatch timeout = Stopwatch.StartNew();
        TimeSpan limit = targetSamples > 50_000
            ? TimeSpan.FromMinutes(30)
            : TimeSpan.FromMinutes(10);
        PlaybackStatus status;
        do
        {
            await Task.Delay(100);
            status = playback.GetStatus();
        }
        while (status.IsHealthy && status.CurrentIndex < targetSamples && !status.IsComplete && timeout.Elapsed < limit);
        if (!status.IsHealthy || status.CurrentIndex < targetSamples || status.Results.Count == 0)
        {
            throw new InvalidOperationException(
                $"Playback smoke failed at sample {status.CurrentIndex}: {status.Message}");
        }
        await playback.PauseAsync();
        PlaybackStatus pausedStatus = playback.GetStatus();
        PlaybackResult swob = pausedStatus.Results[^1] with
        {
            RawMeasuredWeightOnBit = 850_000.0, BitDepth = 100.0, BottomHoleDepth = 102.0,
            InSlips = false, MeasuredHookLoad = 800_000.0, EstimatedHookLoad = 800_000.0
        };
        PlaybackResult onBottom = swob with { BottomHoleDepth = 100.0 };
        if (swob.DisplayedSurfaceWeightOnBit(false) != null ||
            swob.DisplayedSurfaceWeightOnBit(true) != swob.RawMeasuredWeightOnBit ||
            (onBottom with { InSlips = true }).DisplayedSurfaceWeightOnBit(false) != null ||
            (onBottom with { InSlips = null, MeasuredHookLoad = 0.0, EstimatedHookLoad = 0.0 })
                .DisplayedSurfaceWeightOnBit(false) != null ||
            onBottom.DisplayedSurfaceWeightOnBit(false) != swob.RawMeasuredWeightOnBit)
        {
            throw new InvalidOperationException("The SWOB display filter must hide only slips and measured off-bottom samples.");
        }
        savedActiveSeconds = pausedStatus.ActiveWallClockSeconds ?? 0.0;
        savedTimeIsPartial = pausedStatus.ActiveWallClockIsPartial;
        await Task.Delay(150);
        if (savedActiveSeconds <= 0.0 || playback.GetStatus().ActiveWallClockSeconds != savedActiveSeconds ||
            (!resumeSaved && savedTimeIsPartial))
        {
            throw new InvalidOperationException("Playback runtime must stop accumulating while paused.");
        }
        if (!resumeSaved && targetSamples >= 14_000)
        {
            PlaybackStatus fillStatus = playback.GetStatus(13_240.0, 13_760.0, int.MaxValue);
            PlaybackResult? beforeFill = fillStatus.Results.MinBy(result => System.Math.Abs(result.Time - 13_250.0));
            PlaybackResult? nearFull = fillStatus.Results.MinBy(result => System.Math.Abs(result.Time - 13_750.0));
            if (beforeFill?.InternalLiquidVolume is not double dryVolume || dryVolume > 0.1 ||
                nearFull?.InternalLiquidVolume is not double filledVolume || filledVolume < 2.5 ||
                nearFull.EstimatedHookLoad <= beforeFill.EstimatedHookLoad + 10_000.0)
            {
                throw new InvalidOperationException(
                    "Playback fill regression: a dry RIH string must retain its inventory across rebases, " +
                    "and contained mud must progressively increase estimated hook load during the first fill.");
            }
        }
        if (targetSamples >= 40_200)
        {
            PlaybackStatus wobStatus = playback.GetStatus(35_350.0, 40_190.0, int.MaxValue);
            PlaybackResult? firstSpike = wobStatus.Results.FirstOrDefault(result => result.Time == 35_350.0);
            PlaybackResult? secondSpike = wobStatus.Results.FirstOrDefault(result => result.Time == 39_770.0);
            if (firstSpike != null || secondSpike != null)
            {
                bool SuppressesOffBottomSpike(PlaybackResult? result) =>
                    result?.RawMeasuredWeightOnBit is > 700_000.0 && result.MeasuredWeightOnBit == 0.0;
                bool hasDrillingEstimate = wobStatus.Results.Any(result =>
                    result.Time >= 40_000.0 && result.MeasuredRateOfPenetration is > 0.0 &&
                    result.MeasuredWeightOnBit is > 0.0);
                if ((firstSpike != null && !SuppressesOffBottomSpike(firstSpike)) ||
                    (secondSpike != null && !SuppressesOffBottomSpike(secondSpike)) || !hasDrillingEstimate)
                {
                    throw new InvalidOperationException(
                        "Playback WOB regression: off-bottom raw spikes must give zero fused WOB, " +
                        "and established drilling must still produce fused estimates.");
                }
            }
        }
        if (targetSamples >= 48_120)
        {
            PlaybackStatus transfer = playback.GetStatus(47_960.0, 48_110.0, int.MaxValue);
            PlaybackResult[] blockLift = transfer.Results.Where(result =>
                result.Time >= 47_960.0 && result.Time <= 48_050.0).ToArray();
            if (blockLift.Length > 0 &&
                (blockLift.Any(result => result.EstimatedHookLoad != 0.0) ||
                 !transfer.Results.Any(result => result.Time >= 48_100.0 && result.EstimatedHookLoad > 100_000.0)))
            {
                throw new InvalidOperationException(
                    "Playback slips regression: an unloaded block lift must leave the string in slips, " +
                    "and sustained hook-load pickup must release it.");
            }
        }
        savedIndex = pausedStatus.CurrentIndex;
        reachedEnd = pausedStatus.IsComplete || savedIndex >= pausedStatus.SampleCount;
        if (!playback.HasSavedState)
        {
            throw new InvalidOperationException("Playback pause did not write a restart checkpoint.");
        }
    }
    if (reachedEnd)
    {
        Console.WriteLine($"Playback smoke passed through sample {savedIndex}.");
        return;
    }
    await using (CalibratedPlaybackService resumed = new(playbackCasePath, playbackDataPath))
    {
        PlaybackStatus restored = resumed.GetStatus();
        if (restored.ActiveWallClockSeconds != savedActiveSeconds || restored.ActiveWallClockIsPartial != savedTimeIsPartial)
        {
            throw new InvalidOperationException("Reopening a playback must read the saved active runtime and its coverage.");
        }
        await resumed.ResumeSavedAsync();
        Stopwatch timeout = Stopwatch.StartNew();
        PlaybackStatus status;
        do
        {
            await Task.Delay(100);
            status = resumed.GetStatus();
        }
        while (status.IsHealthy && status.CurrentIndex <= savedIndex && timeout.Elapsed < TimeSpan.FromSeconds(30));
        await resumed.PauseAsync();
        double? resumedActiveSeconds = resumed.GetStatus().ActiveWallClockSeconds;
        if (resumedActiveSeconds is not double totalActive || totalActive <= savedActiveSeconds)
        {
            throw new InvalidOperationException("Playback runtime must accumulate across resume.");
        }
        if (!status.IsHealthy || status.CurrentIndex <= savedIndex)
        {
            throw new InvalidOperationException(
                $"Playback restart smoke failed at sample {status.CurrentIndex}: {status.Message}");
        }
        Console.WriteLine(
            $"Playback smoke passed: saved at sample {savedIndex}, resumed at {status.CurrentIndex}, " +
            $"speed {status.WallClockSpeed:F1}x real time. Active runtime {savedActiveSeconds:F3} s before resume, {totalActive:F3} s after.");
    }
}

static void RunLocalizedHydraulicCalibrationSmoke(string casePath, string playbackCasePath)
{
    const double bitCoefficient = 641_000.0;
    const double configuredBhaCoefficient = 1_100_000.0;
    const double expectedScale = 1.15;
    const double activeScale = 0.85;
    double[] flows = [0.015, 0.020, 0.035, 0.063];
    double[] unitDistributedLosses = [2.0e6, 3.2e6, 4.1e6, 6.2e6];
    var simulatorCase = ExtractedEightInchCase.Load(casePath);
    var playbackCase = ExtractedEightInchCase.Load(playbackCasePath);
    if (simulatorCase.BhaPlaybackPolicy != BhaPlaybackPolicy.Fixed ||
        simulatorCase.BhaPressureLossCoefficient != 0.0 ||
        playbackCase.BhaPlaybackPolicy != BhaPlaybackPolicy.EstimateFromSpp ||
        playbackCase.BhaPressureLossCoefficient.HasValue)
    {
        throw new InvalidOperationException("Simulator and playback BHA case inputs were not preserved.");
    }

    var simulatorInput = System.Xml.Linq.XDocument.Load(casePath);
    simulatorInput.Root!.Element("BhaRestriction")!.SetAttributeValue(
        "pressureLossCoefficient", configuredBhaCoefficient);
    string simulatorPath = Path.Combine(Path.GetTempPath(), $"simulator-bha-{Guid.NewGuid():N}.xml");
    try
    {
        simulatorInput.Save(simulatorPath);
        EightInchRuntime simulator = EightInchCaseFactory.Create(simulatorPath);
        HydraulicOptions hydraulics = simulator.Specification.Hydraulics;
        LocalizedPressureDrops drops = BitRestriction.PressureDrops(hydraulics.BitPressureLossCoefficient,
            hydraulics.BhaPressureLossCoefficient, 1_350.0, flows[^1]);
        const double simulatorFlow = 0.010;
        HydraulicSteadyResult steady = HydraulicSteadyStateSolver.Solve(simulator.Specification,
            simulator.HydraulicGeometry, new HydraulicSteadyInputs(simulatorFlow, simulator.Case.OutletPressure));
        HydraulicSteadySnapshot snapshot = steady.Snapshot ??
            throw new InvalidOperationException("The simulator did not solve with a configured BHA restriction.");
        double bitDensity = simulator.Specification.Pvt.Density(
            0.5 * (snapshot.InternalPressureAboveBit + snapshot.AnnularPressureAboveBit),
            0.5 * (simulator.Specification.Temperatures.Internal.Evaluate(simulator.HydraulicGeometry.Cells[^1].CenterMeasuredDepth) +
                   simulator.Specification.Temperatures.Annular.Evaluate(simulator.HydraulicGeometry.Cells[^1].CenterMeasuredDepth)));
        double expectedDrop = BitRestriction.PressureDrop(
            simulatorCase.BitPressureLossCoefficient + configuredBhaCoefficient, bitDensity, simulatorFlow);
        if (hydraulics.BhaPressureLossCoefficient != configuredBhaCoefficient ||
            drops.BhaTools != configuredBhaCoefficient * drops.FlowBasis ||
            System.Math.Abs(snapshot.BitPressureDrop - expectedDrop) > 10.0)
        {
            throw new InvalidOperationException("The configured BHA tool restriction was not applied separately from the bit.");
        }
    }
    finally
    {
        File.Delete(simulatorPath);
    }

    foreach (double expectedBha in new[] { 0.0, 2.4e6 })
    {
        CalibratedPlaybackService.HydraulicCalibrationPoint[] points = flows.Zip(
            unitDistributedLosses, (flow, unitLoss) =>
            {
                LocalizedPressureDrops active = BitRestriction.PressureDrops(
                    bitCoefficient, configuredBhaCoefficient, 1_350.0, flow);
                return CalibratedPlaybackService.HydraulicCalibrationPoint.FromPressures(
                    expectedScale * unitLoss + active.BitNozzle + expectedBha * active.FlowBasis,
                    activeScale * unitLoss + active.Total,
                    activeScale, active);
            }).ToArray();
        foreach (double? fixedBha in new double?[] { null, expectedBha })
        {
            if (!CalibratedPlaybackService.TryFitHydraulicComponents(points, fixedBha, out var fit) ||
                System.Math.Abs(fit.BhaPressureLossCoefficient - expectedBha) > 1.0e-5 ||
                System.Math.Abs(fit.DistributedMultiplier - expectedScale) > 1.0e-10)
            {
                throw new InvalidOperationException("The surface SPP fit did not separate fixed bit and additional BHA loss.");
            }
        }
    }
    RunHydraulicReferenceHistorySmoke();
    Console.WriteLine("Localized hydraulics smoke passed (case coefficients, retained depth/flow references, and bounded SPP fit).");
}

static void RunHydraulicReferenceHistorySmoke()
{
    var references = new Dictionary<(int, int), PersistedHydraulicReference>();
    const double trueMultiplier = 0.30;
    const double trueBha = 2.2e6;
    for (int i = 0; i < 4; i++)
    {
        double distributed = 1.0e6 + i * 1.0e6;
        double localized = 1.0 + i * 0.1;
        var point = new CalibratedPlaybackService.HydraulicCalibrationPoint(
            trueMultiplier * distributed + trueBha * localized, distributed, localized);
        CalibratedPlaybackService.AddHydraulicReference(references, 1100.0 + i * 100.0, 0.04, point);
    }
    PersistedHydraulicReference cleaning = references[(28, 20)];
    for (int i = 0; i < 1_000; i++)
    {
        CalibratedPlaybackService.AddHydraulicReference(references, 1400.0, 0.04, cleaning.Mean);
    }
    string saved = System.Text.Json.JsonSerializer.Serialize(references.Values);
    var restored = System.Text.Json.JsonSerializer.Deserialize<PersistedHydraulicReference[]>(saved)!;
    if (!restored.SequenceEqual(references.Values) || restored.Length != 4 ||
        restored.Single(reference => reference.DepthBand == 28).PlateauCount != 1001)
    {
        throw new InvalidOperationException("Hydraulic reference aggregation or checkpoint serialization failed.");
    }
    var points = restored.Select(reference => reference.Mean).ToArray();
    var bounds = new CalibratedPlaybackService.HydraulicFitBounds(0.50, 1.25, 0.0, 5.0e6);
    double expectedBoundedBha = trueBha + (trueMultiplier - bounds.MinimumDistributed) *
        points.Sum(point => point.UnitDistributedPressure * point.LocalizedBasis) /
        points.Sum(point => point.LocalizedBasis * point.LocalizedBasis);
    if (!CalibratedPlaybackService.TryFitHydraulicComponents(points, null, out var fit, bounds) ||
        fit.DistributedMultiplier != bounds.MinimumDistributed ||
        System.Math.Abs(fit.BhaPressureLossCoefficient - expectedBoundedBha) > 1.0e-5 ||
        !CalibratedPlaybackService.ImprovesHydraulicPressureFit(points, cleaning.Mean, 1.0, trueBha, fit))
    {
        throw new InvalidOperationException("The bounded hydraulic fit did not refit BHA at the distributed bound.");
    }
    var recentPlateau = new CalibratedPlaybackService.HydraulicCalibrationPoint(5.0e6, 4.0e6, 1.0);
    if (CalibratedPlaybackService.ImprovesHydraulicPressureFit(points, recentPlateau, 1.0, 1.0e6, fit) ||
        CalibratedPlaybackService.TryFitHydraulicComponents(
            Enumerable.Repeat(cleaning.Mean, 4).ToArray(), null, out _, bounds))
    {
        throw new InvalidOperationException("The fit accepted an SPP regression or indistinguishable pressure-loss terms.");
    }
    if (!CalibratedPlaybackService.TryFitHydraulicComponents([cleaning.Mean], trueBha, out var fixedFit) ||
        fixedFit.BhaPressureLossCoefficient != trueBha ||
        System.Math.Abs(fixedFit.DistributedMultiplier - trueMultiplier) > 1.0e-10)
    {
        throw new InvalidOperationException("A known BHA restriction must allow a distributed fit at one operating point.");
    }
}

static void RunDrillingStartupSmoke()
{
    const double nominalStrength = 50.0e6;
    const double wob = 35_000.0;
    const double omega = 8.4;
    const double rop = 0.014;
    BitRockSpecification bit = new(
        0.31115, 0.35, 0.09402, 1.16e-9, 0.05556, 1000.0, 0.1, 1.0e-4,
        new FormationStrengthProfile([new FormationStrengthPoint(0.0, nominalStrength),
            new FormationStrengthPoint(100.0, nominalStrength)]));
    double factor = CalibratedPlaybackService.FitStartupMseFactor(
        bit, nominalStrength, bit.ReferenceSlidingFrictionCoefficient, wob, omega, rop);
    var interaction = new BitRockInteraction(bit with { MseToCcsFactor = factor }, 90.0);
    BitRockStepResult step = interaction.Advance(1.0, 90.0, 0.0, omega, wob);
    RequireCalibration(step.IsSuccess, "first-contact bit model", step.Validation);
    if (System.Math.Abs(step.Snapshot.RateOfPenetration - rop) > 1.0e-9 ||
        CalibratedPlaybackService.SelectRecoveryAxialVelocity(0.2288, -0.011) != -0.011 ||
        CalibratedPlaybackService.SelectRecoveryAxialVelocity(0.23, 0.22) != 0.23 ||
        CalibratedPlaybackService.SelectRecoveryAxialVelocity(0.014, 0.011) != 0.014)
    {
        throw new InvalidOperationException("First-contact MSE fitting or telemetry recovery velocity selection failed.");
    }
    Console.WriteLine("Drilling startup smoke passed (measured first-contact ROP and recovery velocity).");
}

static void RunCalibrationSmoke()
{
    BitRockSpecification mseSpecification = new(
        0.216, 0.35, 0.09402, 1.16e-9, 0.02, 1000.0, 0.1, 1.0e-4,
        new FormationStrengthProfile(new[]
        {
            new FormationStrengthPoint(0.0, 50.0e6),
            new FormationStrengthPoint(1000.0, 50.0e6)
        }));
    const double expectedMseFriction = 0.12;
    const double expectedMseFactor = 1.3;
    const double referenceStrength = 50.0e6;
    const double mseAngularVelocity = 10.0;
    List<MseSteadyCalibrationSample> mseSamples = new();
    foreach (double weightOnBit in new[] { 8.0e4, 1.0e5, 1.2e5 })
    {
        double strength = expectedMseFactor * referenceStrength;
        double sliding = expectedMseFriction * System.Math.Exp(
            -mseSpecification.StrengthDecayCoefficient * strength);
        double torque = sliding * mseSpecification.BitDiameter * weightOnBit;
        double denominator = strength * mseSpecification.BitArea /
            mseSpecification.BitEfficiency - weightOnBit;
        double rop = sliding * mseSpecification.BitDiameter * weightOnBit *
            mseAngularVelocity / denominator;
        mseSamples.Add(new MseSteadyCalibrationSample(
            weightOnBit, torque, rop, mseAngularVelocity, referenceStrength, 1.0, 1.0e-8));
    }
    MseSteadyCalibrationResult mse = BitModelCalibration.CalibrateMseSteady(
        mseSpecification, mseSamples);
    RequireCalibration(mse.IsSuccess &&
        System.Math.Abs(mse.KineticFrictionCoefficient - expectedMseFriction) < 1.0e-10 &&
        System.Math.Abs(mse.MseToCcsFactor - expectedMseFactor) < 1.0e-10,
        "MSE", mse.Validation);

    DetournayBitRockSpecification detournaySpecification = new(
        BitDiameter: 0.2,
        InnerRadiusRatio: 0.0,
        IntrinsicSpecificEnergy: 100.0e6,
        CuttingWeightCoefficient: 0.6,
        ContactLengthRate: 2.0,
        CharacteristicContactLength: 0.002,
        ContactStrength: 50.0e6,
        BitConstant: 1.2,
        StaticFrictionCoefficient: 0.5,
        KineticFrictionCoefficient: 0.3,
        StribeckAngularVelocity: 2.0,
        StribeckExponent: 2.0,
        ViscousFrictionCoefficient: 0.002,
        AngularRegularizationSpeed: 0.01,
        MaximumDepthOfCutPerRevolution: 0.01,
        MaximumRateOfPenetration: 0.1,
        AngularSpeedAveragingWindow: 0.1,
        ContactTolerance: 1.0e-6);
    List<DetournaySteadyCalibrationSample> detournaySamples = new();
    foreach ((double depth, double angularVelocity) in new[]
    {
        (0.002, 1.0), (0.003, 2.0), (0.004, 5.0), (0.005, 10.0)
    })
    {
        double contactWeight = detournaySpecification.CharacteristicContactLength *
            detournaySpecification.ContactStrength;
        double scaledWeight = detournaySpecification.CuttingWeightCoefficient *
            detournaySpecification.IntrinsicSpecificEnergy * depth + contactWeight;
        double stribeckFraction = System.Math.Exp(-System.Math.Pow(
            angularVelocity / detournaySpecification.StribeckAngularVelocity,
            detournaySpecification.StribeckExponent));
        double friction = detournaySpecification.KineticFrictionCoefficient +
            (detournaySpecification.StaticFrictionCoefficient -
             detournaySpecification.KineticFrictionCoefficient) * stribeckFraction +
            detournaySpecification.ViscousFrictionCoefficient * angularVelocity;
        double scaledTorque = detournaySpecification.IntrinsicSpecificEnergy * depth +
            friction * detournaySpecification.BitConstant * contactWeight;
        detournaySamples.Add(new DetournaySteadyCalibrationSample(
            scaledWeight * detournaySpecification.BitRadius,
            0.5 * scaledTorque * detournaySpecification.BitRadius *
                detournaySpecification.BitRadius,
            depth * angularVelocity / (2.0 * System.Math.PI),
            angularVelocity, 1.0, 1.0));
    }
    DetournaySteadyCalibrationResult detournay = BitModelCalibration.CalibrateDetournayPhaseTwo(
        detournaySpecification, detournaySamples);
    RequireCalibration(detournay.IsSuccess &&
        System.Math.Abs(detournay.IntrinsicSpecificEnergy -
            detournaySpecification.IntrinsicSpecificEnergy) < 1.0e-4 &&
        System.Math.Abs(detournay.CuttingWeightCoefficient -
            detournaySpecification.CuttingWeightCoefficient) < 1.0e-10 &&
        System.Math.Abs(detournay.CharacteristicContactLength -
            detournaySpecification.CharacteristicContactLength) < 1.0e-10 &&
        System.Math.Abs(detournay.KineticFrictionCoefficient -
            detournaySpecification.KineticFrictionCoefficient) < 1.0e-10,
        "Detournay", detournay.Validation);
    Console.WriteLine("Calibration smoke passed: MSE and speed-corrected Detournay phase-II parameters recovered.");
}

static void RequireCalibration(bool condition, string name, ValidationResult validation)
{
    if (condition)
    {
        return;
    }
    string issues = string.Join(" ", validation.Issues.Select(issue =>
        $"{issue.Code}: {issue.Message}"));
    throw new InvalidOperationException($"{name} calibration smoke failed. {issues}");
}

static async Task RunShadowCalibrationSmoke(string casePath)
{
    EightInchRuntime liveRuntime = EightInchCaseFactory.Create(
        casePath,
        includeTransientHeatTransfer: false,
        cuttingsTransportMode: CuttingsTransportMode.NoCuttings);
    EightInchRuntime truthRuntime = EightInchCaseFactory.Create(
        casePath,
        includeTransientHeatTransfer: false,
        cuttingsTransportMode: CuttingsTransportMode.NoCuttings);
    SimulationCalibration active = liveRuntime.Simulation.ActiveCalibration;
    SimulationCalibration candidate = active with
    {
        Identity = new CalibrationIdentity(
            Guid.NewGuid(), 1, DateTimeOffset.UtcNow, "shadow smoke candidate"),
        Mechanics = active.Mechanics with
        {
            KineticFrictionCoefficient = 1.5 * active.Mechanics.KineticFrictionCoefficient,
            StaticFrictionCoefficient = System.Math.Max(
                active.Mechanics.StaticFrictionCoefficient,
                1.5 * active.Mechanics.KineticFrictionCoefficient)
        }
    };
    ValidationResult truthCalibration = truthRuntime.Simulation.ApplyCalibration(candidate);
    RequireCalibration(
        truthCalibration.IsValid,
        "truth simulator candidate application",
        truthCalibration);
    TaskCompletionSource<ShadowCalibrationResult> completion = new(
        TaskCreationOptions.RunContinuationsAsynchronously);
    await using ShadowCalibrationValidator validator = new(
        liveRuntime.Simulation,
        _ => EightInchCaseFactory.Create(
            casePath,
            includeTransientHeatTransfer: false,
            cuttingsTransportMode: CuttingsTransportMode.NoCuttings).Simulation,
        new ShadowCalibrationOptions(
            MinimumValidationDuration: 1.5,
            MinimumValidationSamples: 16,
            MinimumComparableObservations: 32,
            RequiredRelativeImprovement: 0.01,
            MaximumCandidateNormalizedRootMeanSquareResidual: 1.0));
    validator.ValidationCompleted += result => completion.TrySetResult(result);
    CoupledStepInputs inputs = new(0.02, 2.0, 0.0, 101325.0);
    DateTimeOffset start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    CoupledSnapshot initialTruth = truthRuntime.Simulation.GetSnapshot();
    ValidationResult initialObservation = validator.Observe(new CalibrationSignalFrame(
        start,
        inputs.TopAxialVelocity,
        inputs.TopAngularVelocity,
        inputs.InletVolumetricFlowRate,
        false,
        false,
        initialTruth.BitRock?.BitDepth ?? initialTruth.Hydraulics.ActiveLength,
        initialTruth.BitRock?.BottomHoleDepth ?? initialTruth.Hydraulics.ActiveLength,
        ReplayInputs: inputs));
    RequireCalibration(initialObservation.IsValid, "initial shadow observation", initialObservation);
    ValidationResult started = validator.BeginValidation(candidate);
    RequireCalibration(started.IsValid, "shadow validation start", started);
    for (int index = 1; index <= 20; index++)
    {
        CoupledStepResult truth = truthRuntime.Simulation.Advance(0.1, inputs);
        RequireCalibration(truth.IsSuccess, "shadow truth replay", truth.Validation);
        HydraulicTransientSnapshot hydraulic = truth.Snapshot.Hydraulics;
        MechanicalSnapshot mechanics = truth.Snapshot.Mechanics;
        ValidationResult observed = validator.Observe(new CalibrationSignalFrame(
            start.AddSeconds(0.1 * index),
            inputs.TopAxialVelocity,
            inputs.TopAngularVelocity,
            inputs.InletVolumetricFlowRate,
            false,
            false,
            truth.Snapshot.BitRock?.BitDepth ?? hydraulic.ActiveLength,
            truth.Snapshot.BitRock?.BottomHoleDepth ?? hydraulic.ActiveLength,
            MeasuredHookLoad: mechanics.TopForce,
            MeasuredTopTorque: mechanics.TopTorque,
            MeasuredAnnularOutletPressure: inputs.AnnularOutletPressure,
            Uncertainty: new CalibrationMeasurementUncertainty(
                TopTorque: 1.0e-3,
                HookLoad: 1.0e-3),
            ReplayInputs: inputs));
        RequireCalibration(observed.IsValid, "shadow observation", observed);
    }
    ShadowCalibrationResult result = await completion.Task.WaitAsync(TimeSpan.FromSeconds(30.0));
    RequireCalibration(result.Accepted, "shadow holdout", result.Validation);
    if (liveRuntime.Simulation.ActiveCalibration.Identity != active.Identity)
    {
        throw new InvalidOperationException(
            "Shadow validation mutated the production simulator before explicit activation.");
    }
    Console.WriteLine(
        $"Shadow calibration smoke passed: active RMS={result.ActiveNormalizedRootMeanSquareResidual:E6}, " +
        $"candidate RMS={result.CandidateNormalizedRootMeanSquareResidual:E6}, " +
        $"observations={result.ComparableObservations}; live calibration remained unchanged.");
}

static CuttingsTransportMode SelectCuttingsTransportMode(string[] arguments)
{
    (string Flag, CuttingsTransportMode Mode)[] choices =
    [
        ("--steady-cuttings-no-slip", CuttingsTransportMode.SteadyNoSlip),
        ("--steady-cuttings-slip", CuttingsTransportMode.SteadySlip),
        ("--no-cuttings", CuttingsTransportMode.NoCuttings)
    ];
    (string Flag, CuttingsTransportMode Mode)[] selected = choices
        .Where(choice => arguments.Contains(choice.Flag, StringComparer.OrdinalIgnoreCase))
        .ToArray();
    if (selected.Length > 1)
    {
        throw new ArgumentException("Select only one cuttings mode: --steady-cuttings-no-slip, --steady-cuttings-slip, or --no-cuttings.");
    }
    return selected.Length == 0 ? CuttingsTransportMode.Transient : selected[0].Mode;
}

static MechanicalDynamicsMode SelectMechanicalDynamicsMode(string[] arguments)
{
    bool steady = arguments.Contains("--steady-mechanics", StringComparer.OrdinalIgnoreCase);
    bool disabled = arguments.Contains("--no-mechanics", StringComparer.OrdinalIgnoreCase);
    if (steady && disabled)
    {
        throw new ArgumentException("Select either --steady-mechanics or --no-mechanics, not both.");
    }
    return disabled ? MechanicalDynamicsMode.Disabled :
        steady ? MechanicalDynamicsMode.SteadyState : MechanicalDynamicsMode.Transient;
}

static HydraulicDynamicsMode SelectHydraulicDynamicsMode(string[] arguments)
{
    bool steady = arguments.Contains("--steady-hydraulics", StringComparer.OrdinalIgnoreCase);
    bool disabled = arguments.Contains("--no-hydraulics", StringComparer.OrdinalIgnoreCase);
    if (steady && disabled)
    {
        throw new ArgumentException("Select either --steady-hydraulics or --no-hydraulics, not both.");
    }
    return disabled ? HydraulicDynamicsMode.Disabled :
        steady ? HydraulicDynamicsMode.SteadyState : HydraulicDynamicsMode.Transient;
}

static bool SelectTransientHeatTransfer(string[] arguments)
{
    bool transient = arguments.Contains("--transient-heat", StringComparer.OrdinalIgnoreCase);
    bool fixedProfiles = arguments.Contains("--fixed-temperature", StringComparer.OrdinalIgnoreCase);
    if (transient && fixedProfiles)
    {
        throw new ArgumentException("Select either --transient-heat or --fixed-temperature, not both.");
    }
    return !fixedProfiles;
}

if (args.Contains("--smoke", StringComparer.OrdinalIgnoreCase))
{
    MetricUnitService metric = new();
    EightInchSimulationSession smoke = new(
        casePath,
        bitRockModelKind: args.Contains("--detournay", StringComparer.OrdinalIgnoreCase)
            ? BitRockModelKind.DetournayStribeck
            : BitRockModelKind.Mse,
        includeToolJoints: !args.Contains("--no-tool-joints", StringComparer.OrdinalIgnoreCase),
        annularPressureLossModel: args.Contains("--thesis-annular-loss", StringComparer.OrdinalIgnoreCase)
            ? AnnularPressureLossModel.ThesisEccentricRotationClinging
            : AnnularPressureLossModel.ResultantConcentric,
        mechanicalFrictionModel: args.Contains("--stribeck-mechanics", StringComparer.OrdinalIgnoreCase)
            ? MechanicalFrictionModel.StaticKineticStribeck
            : MechanicalFrictionModel.RegularizedKineticCoulomb,
        rheologyModelKind: args.Contains("--herschel-bulkley", StringComparer.OrdinalIgnoreCase)
            ? RheologyModelKind.HerschelBulkley
            : RheologyModelKind.PowerLaw,
        includeSubBitGelPressure: args.Contains("--sub-bit-gel-pressure", StringComparer.OrdinalIgnoreCase),
        includeTransientHeatTransfer: SelectTransientHeatTransfer(args),
        mechanicalDynamicsMode: SelectMechanicalDynamicsMode(args),
        hydraulicDynamicsMode: SelectHydraulicDynamicsMode(args),
        cuttingsTransportMode: SelectCuttingsTransportMode(args));
    SimulationView view = smoke.GetView();
    while (view.IsHealthy && view.Phase == "Warm-up" && view.SolverTime <= 30.1)
    {
        smoke.AdvanceBatch(0.20);
        view = smoke.GetView();
    }
    if (!view.IsHealthy || view.Phase != "Production")
    {
        throw new InvalidOperationException($"Warm-up did not reach production at solver time {view.SolverTime:F3} s: {view.StatusMessage}");
    }

    SimulationView rampStart = view;
    const double rampedAxialTarget = 0.001;
    const double rampedAngularTarget = 0.1;
    const double rampedFlowTarget = 0.0001;
    smoke.SetControls(
        axialVelocity: rampedAxialTarget,
        angularVelocity: rampedAngularTarget,
        inletFlowRate: rampedFlowTarget,
        rampDurations: new BoundaryRampDurations(AxialVelocity: 2.0, AngularVelocity: 4.0, InletFlowRate: 5.0));
    System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();
    smoke.AdvanceBatch(0.50);
    stopwatch.Stop();
    view = smoke.GetView();
    bool temperatureProfilesValid =
        view.InternalTemperature.Count == view.HydraulicDepth.Count &&
        view.AnnularTemperature.Count == view.HydraulicDepth.Count &&
        (view.ExecutionPlan.HeatTransfer != HeatTransferExecutionMode.Transient ||
         view.PipeTemperature.Count == view.HydraulicDepth.Count);
    bool temperatureHistoryValid = view.BoundaryHistory.Count > 0 &&
        view.BoundaryHistory.All(sample =>
            double.IsFinite(sample.InletTemperature) &&
            double.IsFinite(sample.OutletTemperature) &&
            double.IsFinite(sample.InternalBitTemperature) &&
            double.IsFinite(sample.AnnularBitTemperature));
    bool liquidLevelsValid =
        double.IsFinite(view.InternalLiquidLevelDepth) &&
        view.InternalLiquidLevelDepth >= -view.TopOfStringElevation - 0.1 &&
        double.IsFinite(view.AnnularLiquidLevelDepth) && view.AnnularLiquidLevelDepth >= 0.0 &&
        double.IsFinite(view.InternalLiquidVolume) && view.InternalLiquidVolume >= 0.0 &&
        double.IsFinite(view.AnnularLiquidVolume) && view.AnnularLiquidVolume >= 0.0 &&
        double.IsFinite(view.CumulativeAnnularAutoFillVolume) &&
        view.CumulativeAnnularAutoFillVolume >= 0.0;
    bool pumpedInternalLevelValid = view.AppliedInletFlowRate <= 1.0e-12 ||
        System.Math.Abs(view.InternalLiquidLevelDepth + view.TopOfStringElevation) <= 0.1;
    BoundarySample latestBoundary = view.BoundaryHistory[^1];
    bool bitSignalsValid = view.BoundaryHistory.All(sample => sample.RateOfPenetration == 0.0) &&
        System.Math.Abs(latestBoundary.BitAxialVelocity - view.AxialVelocity[^1]) <= 1.0e-12;
    bool floatDiagnosticValid = view.FloatValveOpen is not null &&
        (view.FloatValveOpen == true
            ? System.Math.Abs(view.FloatValvePressureDifference) <= 1.0e-9
            : view.FloatValvePressureDifference >= -1.0e-9);
    double defaultMaximumRop = metric.ToSi(
        DrillingPhysicalQuantity.QuantityEnum.RateOfPenetrationDrilling, 200.0);
    bool maximumRopDefaultValid =
        System.Math.Abs(view.MaximumRateOfPenetration - defaultMaximumRop) <= 1.0e-12;
    bool topElevationDefaultsValid =
        System.Math.Abs(view.InitialTopOfStringElevation - 28.0) <= 1.0e-12 &&
        System.Math.Abs(view.MinimumTopOfStringElevation - 0.3) <= 1.0e-12 &&
        System.Math.Abs(view.MaximumTopOfStringElevation - 32.0) <= 1.0e-12;
    bool rampsValid =
        System.Math.Abs(view.AppliedTopAxialVelocity -
            (rampStart.AppliedTopAxialVelocity + (rampedAxialTarget - rampStart.AppliedTopAxialVelocity) * 0.50 / 2.0)) <= 1.0e-12 &&
        System.Math.Abs(view.AppliedTopAngularVelocity -
            (rampStart.AppliedTopAngularVelocity + (rampedAngularTarget - rampStart.AppliedTopAngularVelocity) * 0.50 / 4.0)) <= 1.0e-12 &&
        System.Math.Abs(view.AppliedInletFlowRate -
            (rampStart.AppliedInletFlowRate + (rampedFlowTarget - rampStart.AppliedInletFlowRate) * 0.50 / 5.0)) <= 1.0e-12;
    if (!view.IsHealthy || view.MechanicalDepth.Count == 0 || view.HydraulicDepth.Count == 0 ||
        !temperatureProfilesValid || !temperatureHistoryValid || !liquidLevelsValid ||
        !pumpedInternalLevelValid || !bitSignalsValid ||
        !floatDiagnosticValid || !maximumRopDefaultValid || !topElevationDefaultsValid || !rampsValid)
    {
        throw new InvalidOperationException(
            $"{view.StatusMessage} Profiles, histories, or boundary-command ramps are incomplete. " +
            $"Applied axial={view.AppliedTopAxialVelocity:R}, angular={view.AppliedTopAngularVelocity:R}, " +
            $"flow={view.AppliedInletFlowRate:R}, float delta-p={view.FloatValvePressureDifference:R} Pa.");
    }
    EightInchSimulationSession pumpShutdownSmoke = new(
        casePath,
        cuttingsTransportMode: CuttingsTransportMode.NoCuttings);
    SimulationView pumpShutdownView = pumpShutdownSmoke.GetView();
    while (pumpShutdownView.IsHealthy && pumpShutdownView.Phase == "Warm-up")
    {
        pumpShutdownSmoke.AdvanceBatch(0.20);
        pumpShutdownView = pumpShutdownSmoke.GetView();
    }
    double shutdownFlow = metric.ToSi(
        DrillingPhysicalQuantity.QuantityEnum.VolumetricFlowrateDrilling, 2500.0);
    pumpShutdownSmoke.SetControls(
        0.0, 0.0, shutdownFlow,
        new BoundaryRampDurations(0.0, 0.0, 10.0));
    pumpShutdownSmoke.AdvanceBatch(15.0);
    pumpShutdownSmoke.SetControls(
        0.0, 0.0, 0.0,
        new BoundaryRampDurations(0.0, 0.0, 0.5));
    pumpShutdownSmoke.AdvanceBatch(15.0);
    pumpShutdownView = pumpShutdownSmoke.GetView();
    if (!pumpShutdownView.IsHealthy ||
        System.Math.Abs(pumpShutdownView.AppliedInletFlowRate) > 1.0e-12 ||
        pumpShutdownView.BoundaryHistory.Any(sample => sample.InletPressure < 90_000.0 - 1.0e-6))
    {
        throw new InvalidOperationException(
            $"The 2500 L/min pump-shutdown regression failed at {pumpShutdownView.SolverTime:R} s: " +
            pumpShutdownView.StatusMessage);
    }
    EightInchSimulationSession liquidLevelSmoke = new(
        casePath,
        includeTransientHeatTransfer: false,
        cuttingsTransportMode: CuttingsTransportMode.NoCuttings,
        initialInternalLiquidLevelDepth: 20.0,
        initialAnnularLiquidLevelDepth: 10.0,
        annulusAutoFill: false);
    SimulationView partialLevels = liquidLevelSmoke.GetView();
    liquidLevelSmoke.SetAnnulusAutoFill(true);
    liquidLevelSmoke.AdvanceBatch(0.02);
    SimulationView filledAnnulus = liquidLevelSmoke.GetView();
    if (System.Math.Abs(partialLevels.InternalLiquidLevelDepth - 20.0) > 1.0e-9 ||
        System.Math.Abs(partialLevels.AnnularLiquidLevelDepth - 10.0) > 1.0e-9 ||
        System.Math.Abs(filledAnnulus.AnnularLiquidLevelDepth) > 1.0e-9 ||
        filledAnnulus.CumulativeAnnularAutoFillVolume <= 0.0)
    {
        throw new InvalidOperationException(
            $"Liquid-level initialization or annulus auto-fill failed: internal={partialLevels.InternalLiquidLevelDepth:R}, " +
            $"annular={partialLevels.AnnularLiquidLevelDepth:R}->{filledAnnulus.AnnularLiquidLevelDepth:R}, " +
            $"make-up={filledAnnulus.CumulativeAnnularAutoFillVolume:R} m3.");
    }
    const double editedMaximumRop = 0.02;
    ValidationResult reconfiguration = smoke.ReconfigureExecution(
        view.ExecutionPlan.Mechanics,
        view.ExecutionPlan.Hydraulics,
        view.ExecutionPlan.Cuttings,
        view.ExecutionPlan.HeatTransfer == HeatTransferExecutionMode.Transient,
        editedMaximumRop,
        view.InitialTopOfStringElevation,
        view.MinimumTopOfStringElevation,
        view.MaximumTopOfStringElevation,
        view.StandLength,
        view.UntwistSpeedLimit,
        view.TopTorqueThreshold,
        view.RotationalSpeedThreshold,
        view.SlipTransferAxialSpeed,
        view.SlipLoadThreshold,
        view.SlipStabilityDwell);
    SimulationView reconfiguredView = smoke.GetView();
    if (!reconfiguration.IsValid ||
        System.Math.Abs(reconfiguredView.MaximumRateOfPenetration - editedMaximumRop) > 1.0e-12 ||
        reconfiguredView.Phase != "Warm-up")
    {
        throw new InvalidOperationException("The editable maximum ROP was not retained across the required reset.");
    }
    EightInchSimulationSession standSmoke = new(
        casePath,
        initialTopOfStringElevation: 1.0,
        minimumTopOfStringElevation: 0.0,
        maximumTopOfStringElevation: 30.0,
        standLength: 27.0,
        mechanicalDynamicsMode: MechanicalDynamicsMode.SteadyState);
    SimulationView beforeStand = standSmoke.GetView();
    ValidationResult addStandBeforeSlips = standSmoke.AddStand();
    double mechanicalLengthBeforeStand = beforeStand.MechanicalDepth[^1];
    ValidationResult putInSlips = standSmoke.PutInSlips();
    SimulationView slipsSet = standSmoke.GetView();
    for (int index = 0; index < 600 && slipsSet.IsHealthy && slipsSet.SlipState != SlipState.Set; index++)
    {
        standSmoke.AdvanceBatch(0.10);
        slipsSet = standSmoke.GetView();
    }
    double connectionElevation = slipsSet.TopOfStringElevation;
    double bitDepthBeforeStand = slipsSet.BitDepth;
    double bottomHoleDepthBeforeStand = slipsSet.BottomHoleDepth;
    ValidationResult addStand = standSmoke.AddStand();
    SimulationView withStand = standSmoke.GetView();
    ValidationResult removeStand = standSmoke.RemoveStand();
    SimulationView withoutStand = standSmoke.GetView();
    ValidationResult releaseSlips = standSmoke.ReleaseSlips();
    SimulationView slipsReleased = standSmoke.GetView();
    for (int index = 0; index < 600 && slipsReleased.IsHealthy && slipsReleased.SlipState != SlipState.Off; index++)
    {
        standSmoke.AdvanceBatch(0.10);
        slipsReleased = standSmoke.GetView();
    }
    ValidationResult addStandAfterSlipsReleased = standSmoke.AddStand();
    if (addStandBeforeSlips.IsValid ||
        !addStandBeforeSlips.Issues.Any(issue => issue.Code == "STAND_SLIPS_REQUIRED") ||
        !putInSlips.IsValid || slipsSet.SlipState != SlipState.Set ||
        !addStand.IsValid || !removeStand.IsValid || !releaseSlips.IsValid ||
        slipsReleased.SlipState != SlipState.Off ||
        addStandAfterSlipsReleased.IsValid ||
        !addStandAfterSlipsReleased.Issues.Any(issue => issue.Code == "STAND_SLIPS_REQUIRED") ||
        System.Math.Abs(withStand.TopOfStringElevation - connectionElevation - 27.0) > 1.0e-12 ||
        withStand.ConnectedStandCount != 1 ||
        System.Math.Abs(withStand.MechanicalDepth[^1] - mechanicalLengthBeforeStand - 27.0) > 1.0e-9 ||
        System.Math.Abs(withStand.BitDepth - bitDepthBeforeStand) > 1.0e-12 ||
        System.Math.Abs(withStand.BottomHoleDepth - bottomHoleDepthBeforeStand) > 1.0e-12 ||
        System.Math.Abs(withoutStand.TopOfStringElevation - connectionElevation) > 1.0e-12 ||
        withoutStand.ConnectedStandCount != 0 ||
        System.Math.Abs(withoutStand.MechanicalDepth[^1] - mechanicalLengthBeforeStand) > 1.0e-9)
    {
        throw new InvalidOperationException(
            $"The stationary stand add/remove operation did not preserve the well state. " +
            $"put={putInSlips.IsValid}/{slipsSet.SlipState}, add={addStand.IsValid}, remove={removeStand.IsValid}, " +
            $"release={releaseSlips.IsValid}/{slipsReleased.SlipState}, hook={slipsSet.BoundaryHistory.LastOrDefault()?.TopForce:R}, " +
            $"slip={slipsSet.SlipForce:R}, with elevation={withStand.TopOfStringElevation:R}, " +
            $"with count={withStand.ConnectedStandCount}, length={mechanicalLengthBeforeStand:R}->{withStand.MechanicalDepth[^1]:R}->" +
            $"{withoutStand.MechanicalDepth[^1]:R}, bit={bitDepthBeforeStand:R}->{withStand.BitDepth:R}, " +
            $"BHD={bottomHoleDepthBeforeStand:R}->{withStand.BottomHoleDepth:R}, final elevation={withoutStand.TopOfStringElevation:R}, " +
            $"final count={withoutStand.ConnectedStandCount}; add issues={string.Join(" | ", addStand.Issues.Select(issue => issue.Message))}; " +
            $"remove issues={string.Join(" | ", removeStand.Issues.Select(issue => issue.Message))}.");
    }
    EightInchSimulationSession topDriveSlipSmoke = new(
        casePath,
        mechanicalDynamicsMode: MechanicalDynamicsMode.SteadyState,
        initialTopOfStringElevation: 1.0,
        minimumTopOfStringElevation: 0.0,
        maximumTopOfStringElevation: 30.0);
    topDriveSlipSmoke.SetControls(0.0, 0.0, 0.001);
    topDriveSlipSmoke.SetControls(0.0, 0.0, 0.0);
    ValidationResult topDrivePutInSlips = topDriveSlipSmoke.PutInSlips();
    SimulationView topDriveSlipsSet = topDriveSlipSmoke.GetView();
    for (int index = 0; index < 100 && topDriveSlipsSet.IsHealthy &&
        topDriveSlipsSet.SlipState != SlipState.Set; index++)
    {
        topDriveSlipSmoke.AdvanceBatch(0.10);
        topDriveSlipsSet = topDriveSlipSmoke.GetView();
    }
    if (!topDrivePutInSlips.IsValid || !topDriveSlipsSet.SlipTransferUsesTopDrive ||
        topDriveSlipsSet.SlipState != SlipState.Set)
    {
        throw new InvalidOperationException(
            "A prior pumping command did not select and complete signed top-drive slip transfer.");
    }
    EightInchSimulationSession minimumLimitSmoke = new(
        casePath,
        initialTopOfStringElevation: 0.3,
        minimumTopOfStringElevation: 0.3,
        maximumTopOfStringElevation: 32.0);
    minimumLimitSmoke.SetControls(0.05, 0.0, 0.0);
    minimumLimitSmoke.AdvanceBatch(0.10);
    SimulationView minimumLimited = minimumLimitSmoke.GetView();
    EightInchSimulationSession maximumLimitSmoke = new(
        casePath,
        initialTopOfStringElevation: 32.0,
        minimumTopOfStringElevation: 0.3,
        maximumTopOfStringElevation: 32.0);
    maximumLimitSmoke.SetControls(-0.05, 0.0, 0.0);
    maximumLimitSmoke.AdvanceBatch(0.10);
    SimulationView maximumLimited = maximumLimitSmoke.GetView();
    if (System.Math.Abs(minimumLimited.TopOfStringElevation - 0.3) > 1.0e-12 ||
        minimumLimited.TopOfStringLimit != "Minimum" ||
        System.Math.Abs(maximumLimited.TopOfStringElevation - 32.0) > 1.0e-12 ||
        maximumLimited.TopOfStringLimit != "Maximum")
    {
        throw new InvalidOperationException("The top-of-string travel limits did not stop motion at 0.3 m and 32 m.");
    }
    EightInchSimulationSession liftSmoke = new(
        casePath,
        initialTopOfStringElevation: 0.3,
        minimumTopOfStringElevation: 0.3,
        maximumTopOfStringElevation: 32.0);
    SimulationView liftView = liftSmoke.GetView();
    while (liftView.IsHealthy && liftView.Phase == "Warm-up")
    {
        liftSmoke.AdvanceBatch(0.20);
        liftView = liftSmoke.GetView();
    }
    double elevationBeforeLift = liftView.TopOfStringElevation;
    liftSmoke.SetControls(-0.01, 0.0, 0.0);
    liftSmoke.AdvanceBatch(1.0);
    liftView = liftSmoke.GetView();
    if (!liftView.IsHealthy ||
        System.Math.Abs(liftView.TopOfStringElevation - elevationBeforeLift - 0.01) > 1.0e-9 ||
        liftView.BoundaryHistory.Count == 0 ||
        System.Math.Abs(liftView.BoundaryHistory[^1].TopOfStringElevation - liftView.TopOfStringElevation) > 1.0e-12)
    {
        throw new InvalidOperationException(
            $"Lift-off from the minimum travel limit was not reflected consistently: " +
            $"card={liftView.TopOfStringElevation:R}, history={liftView.BoundaryHistory.LastOrDefault()?.TopOfStringElevation:R}.");
    }
    liftSmoke.SetControls(0.0, 2.0, 0.0);
    liftSmoke.AdvanceBatch(5.0);
    liftSmoke.SetControls(0.0, 0.0, 0.0);
    ValidationResult untwist = liftSmoke.StartZeroTorque();
    SimulationView untwistView = liftSmoke.GetView();
    double untwistStartTime = untwistView.ProductionTime;
    double maximumUntwistSpeed = 0.0;
    for (int index = 0; index < 1200 && untwistView.IsHealthy && untwistView.ZeroTorqueActive; index++)
    {
        liftSmoke.AdvanceBatch(0.05);
        untwistView = liftSmoke.GetView();
        maximumUntwistSpeed = System.Math.Max(
            maximumUntwistSpeed, System.Math.Abs(untwistView.AppliedTopAngularVelocity));
    }
    double untwistDuration = untwistView.ProductionTime - untwistStartTime;
    if (!untwist.IsValid || !untwistView.IsHealthy || untwistView.ZeroTorqueActive ||
        !untwistView.TorqueIsZero || maximumUntwistSpeed > untwistView.UntwistSpeedLimit + 1.0e-12 ||
        untwistDuration > 10.0)
    {
        throw new InvalidOperationException(
            $"Automatic untwisting did not settle: valid={untwist.IsValid}, active={untwistView.ZeroTorqueActive}, " +
            $"zero={untwistView.TorqueIsZero}, duration={untwistDuration:R} s, " +
            $"max speed={maximumUntwistSpeed:R}, status={untwistView.StatusMessage}");
    }
    if (!untwistView.CanPutInSlips || !string.IsNullOrEmpty(untwistView.PutInSlipsBlockReason))
    {
        throw new InvalidOperationException(
            $"Putting the string in slips remained blocked after zero torque completed: {untwistView.PutInSlipsBlockReason}");
    }
    ValidationResult putInSlipsAfterUntwist = liftSmoke.PutInSlips();
    if (!putInSlipsAfterUntwist.IsValid)
    {
        throw new InvalidOperationException(
            "Putting the string in slips failed after zero torque completed: " +
            string.Join(" ", putInSlipsAfterUntwist.Issues.Select(issue => $"{issue.Code}: {issue.Message}")));
    }
    double speed = 0.50 / stopwatch.Elapsed.TotalSeconds;
    Console.WriteLine($"Smoke simulation passed after warm-up at solver time {view.SolverTime:F3} s with {view.HydraulicDepth.Count} hydraulic cells; zero torque completed in {untwistDuration:F2} s and measured production execution {speed:F2}x real time.");
    return;
}

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
// Keep local ASP.NET test keys in disposable build output, not the user profile.
builder.Services.AddDataProtection().PersistKeysToFileSystem(
    new DirectoryInfo(Path.Combine(AppContext.BaseDirectory, ".data-protection-keys")));
// Construct the individual harnesses only when their route is opened. This lets the
// incident laboratory run independently of the legacy 8.5-inch manual-viewer fixture.
builder.Services.AddSingleton(_ => new EightInchSimulationSession(
    casePath,
    rheologyModelKind: args.Contains("--herschel-bulkley", StringComparer.OrdinalIgnoreCase)
        ? RheologyModelKind.HerschelBulkley
        : RheologyModelKind.PowerLaw,
    includeSubBitGelPressure: args.Contains("--sub-bit-gel-pressure", StringComparer.OrdinalIgnoreCase),
    includeTransientHeatTransfer: SelectTransientHeatTransfer(args),
    mechanicalDynamicsMode: SelectMechanicalDynamicsMode(args),
    hydraulicDynamicsMode: SelectHydraulicDynamicsMode(args),
    cuttingsTransportMode: SelectCuttingsTransportMode(args)));
builder.Services.AddSingleton<MetricUnitService>();
builder.Services.AddSingleton(new CalibratedPlaybackService(playbackCasePath, playbackDataPath));
builder.Services.AddSingleton(new IncidentSimulationRunner(playbackCasePath));

WebApplication app = builder.Build();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}
app.UseStaticFiles();
app.UseAntiforgery();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();

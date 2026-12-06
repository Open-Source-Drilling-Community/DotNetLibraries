using System.Collections.ObjectModel;

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest.Simulation;

public enum IncidentScenarioKind
{
    UpwardLedge,
    DownwardLedge,
    AnnularPackOff,
    CuttingsBedObstruction,
    BoreholeWashout,
    BoreholeCollapse
}

public sealed record IncidentScenarioDefinition(
    IncidentScenarioKind Kind,
    string Name,
    string Mechanism,
    string CommandSummary,
    double Duration);

public sealed record IncidentSample(
    double Time,
    string Phase,
    double CommandedAxialVelocity,
    double CommandedAngularVelocity,
    double CommandedFlowRate,
    double ActualBitFlowRate,
    double BitDepth,
    double HookLoad,
    double SurfaceTorque,
    double StandpipePressure,
    double MaximumSuspendedFraction,
    double MaximumBedAreaFraction,
    double IncidentSeverity,
    double IncidentForce,
    double IncidentTorque,
    double ObstructionPressureLoss,
    double TotalPackedVolume);

public sealed record IncidentRunSnapshot(
    IncidentScenarioDefinition Scenario,
    bool IsRunning,
    bool IsComplete,
    string Status,
    double Progress,
    IReadOnlyList<IncidentSample> Samples,
    IReadOnlyList<string> Warnings)
{
    public static IncidentRunSnapshot Ready(IncidentScenarioDefinition scenario) =>
        new(scenario, false, false, "Ready to run the causal command sequence.", 0.0,
            Array.Empty<IncidentSample>(), Array.Empty<string>());
}

public sealed class IncidentSimulationRunner
{
    private const double OutletPressure = 101_325.0;
    private const double Step = 0.05;
    private const double InitialBitDepth = 1_800.0;
    private readonly string casePath_;

    public IncidentSimulationRunner(string casePath)
    {
        casePath_ = casePath;
    }

    public static IReadOnlyList<IncidentScenarioDefinition> Scenarios { get; } =
        new ReadOnlyCollection<IncidentScenarioDefinition>(new[]
        {
            new IncidentScenarioDefinition(
                IncidentScenarioKind.UpwardLedge,
                "Upward ledge / overpull",
                "The bit crosses a fixed ledge while pulling upward. It hangs without rotation, then rotation erodes the ledge.",
                "Circulate at 1500 L/min; pull at 0.03 m/s without rotation; then rotate at 120 rpm while continuing upward.",
                65.0),
            new IncidentScenarioDefinition(
                IncidentScenarioKind.DownwardLedge,
                "Downward ledge / underpull",
                "The bit meets a ledge while running downward. The contact carries set-down weight until rotation cuts it away.",
                "Circulate at 1500 L/min; lower at 0.03 m/s without rotation; then rotate at 120 rpm while continuing downward.",
                65.0),
            new IncidentScenarioDefinition(
                IncidentScenarioKind.AnnularPackOff,
                "Low-angle annular pack-off",
                "Low-flow circulation is stabilized before suspended cuttings form a porous restriction. A complete low-flow reciprocation exposes its SPP signature before high-flow, high-RPM reciprocation clears it.",
                "Form the pack at 500 L/min, reciprocate 10 m up and down at 0.1 m/s and 60 rpm, then ramp to 2500 L/min and continue 10 m reciprocation at 150 rpm.",
                550.0),
            new IncidentScenarioDefinition(
                IncidentScenarioKind.CuttingsBedObstruction,
                "High-angle cuttings-bed obstruction",
                "Low-rotation BHA motion bulldozes an existing bed into a compacted porous obstruction. Its SPP and drag signatures are established before high-flow, high-RPM reciprocation breaks it up.",
                "At 1500 L/min, reciprocate 10 m up and down at 0.1 m/s without rotation; then ramp to 2500 L/min and repeat at 150 rpm to clear the obstruction.",
                440.0),
            new IncidentScenarioDefinition(
                IncidentScenarioKind.BoreholeWashout,
                "Borehole washout",
                "Sustained bit-jet dynamic pressure exceeds the erosion threshold while the bit moves slowly, enlarging a short interval.",
                "Pump 3500 L/min at 120 rpm and move downward slowly at 0.001 m/s.",
                90.0),
            new IncidentScenarioDefinition(
                IncidentScenarioKind.BoreholeCollapse,
                "Pressure-driven borehole collapse",
                "Annular pressure remains below the collapse envelope long enough to create progressive breakouts and coarse fragments.",
                "Stop circulation while working the string, then restore only 800 L/min to observe fragment transport and mechanical interaction.",
                100.0)
        });

    public async Task<IncidentRunSnapshot> RunAsync(
        IncidentScenarioKind kind,
        IProgress<IncidentRunSnapshot>? progress,
        CancellationToken cancellationToken)
    {
        IncidentScenarioDefinition scenario = Scenarios.Single(item => item.Kind == kind);
        return await Task.Run(() => RunCore(scenario, progress, cancellationToken), cancellationToken);
    }

    private IncidentRunSnapshot RunCore(
        IncidentScenarioDefinition scenario,
        IProgress<IncidentRunSnapshot>? progress,
        CancellationToken cancellationToken)
    {
        ScenarioSetup setup = Setup(scenario.Kind);
        EightInchRuntime runtime = EightInchCaseFactory.Create(
            casePath_,
            includeTransientHeatTransfer: false,
            mechanicalDynamicsMode: MechanicalDynamicsMode.Transient,
            hydraulicDynamicsMode: HydraulicDynamicsMode.Transient,
            cuttingsTransportMode: CuttingsTransportMode.Transient,
            maximumRateOfPenetration: 60.0 / 3_600.0,
            initialTopOfStringElevation: 48.0,
            maximumTopOfStringElevation: 48.0,
            initialInternalLiquidLevelDepth: -48.0,
            initialBitDepth: setup.BitDepth,
            initialBottomHoleDepth: setup.BottomHoleDepth,
            ledgeIncident: setup.Ledge,
            annularPackOff: setup.PackOff,
            bedObstruction: setup.BedObstruction,
            boreholeWashout: setup.Washout,
            boreholeCollapse: setup.Collapse,
            initialSuspendedCuttingsFraction: setup.InitialSuspendedFraction,
            initialDepositedBedAreaFraction: setup.InitialBedFraction,
            initialInletFlowRate: setup.InitialFlowRate);

        List<IncidentSample> samples = new();
        List<string> warnings = new();
        IncidentRunSnapshot latest = new(
            scenario, true, false, "Initializing transient state at about 1800 m MD.", 0.0,
            samples.AsReadOnly(), warnings.AsReadOnly());
        progress?.Report(latest);

        double nextSample = 0.0;
        for (double time = 0.0; time < scenario.Duration - 1.0e-12; time += Step)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Command command = CommandAt(scenario.Kind, time);
            CoupledStepResult result = runtime.Simulation.Advance(
                Step,
                new CoupledStepInputs(
                    command.AxialVelocity,
                    command.AngularVelocity,
                    command.FlowRate,
                    OutletPressure,
                    AnnulusAutoFill: true,
                    PassiveInletSupplyPressure: OutletPressure));
            if (!result.IsSuccess)
            {
                string error = string.Join(" ", result.Validation.Issues.Select(issue =>
                    $"{issue.Code}: {issue.Message}"));
                return latest with
                {
                    IsRunning = false,
                    Status = $"Solver stopped at {time + Step:F2} s. {error}",
                    Warnings = warnings.AsReadOnly()
                };
            }
            foreach (ValidationIssue issue in result.Validation.Issues.Where(issue =>
                         issue.Severity == ValidationSeverity.Warning))
            {
                string warning = $"{issue.Code}: {issue.Message}";
                if (!warnings.Contains(warning)) warnings.Add(warning);
            }
            if (time + Step + 1.0e-9 < nextSample) continue;

            nextSample += 0.5;
            IncidentSample sample = CreateSample(result.Snapshot, command, setup);
            samples.Add(sample);
            latest = new IncidentRunSnapshot(
                scenario,
                true,
                false,
                $"{command.Phase} · simulating {sample.Time:F1} of {scenario.Duration:F0} s",
                Math.Clamp(sample.Time / scenario.Duration, 0.0, 1.0),
                samples.ToArray(),
                warnings.ToArray());
            if (samples.Count == 1 || samples.Count % 4 == 0) progress?.Report(latest);
        }

        IncidentRunSnapshot completed = latest with
        {
            IsRunning = false,
            IsComplete = true,
            Status = "Command sequence complete. Select another incident to rebuild a clean, independent case.",
            Progress = 1.0,
            Samples = samples.ToArray(),
            Warnings = warnings.ToArray()
        };
        progress?.Report(completed);
        return completed;
    }

    private static IncidentSample CreateSample(
        CoupledSnapshot snapshot,
        Command command,
        ScenarioSetup setup)
    {
        CuttingsTransportSnapshot? cuttings = snapshot.Cuttings;
        double maximumSuspended = cuttings?.SuspendedVolumeFraction.DefaultIfEmpty(0.0).Max() ?? 0.0;
        double maximumBedFraction = 0.0;
        if (cuttings != null)
        {
            maximumBedFraction = cuttings.DepositedBedArea.Zip(
                snapshot.Hydraulics.OpenAnnularArea,
                (bed, area) => bed / Math.Max(area + bed, 1.0e-12)).DefaultIfEmpty(0.0).Max();
        }

        (double severity, double force, double torque) = IncidentDiagnostics(snapshot, setup);
        IReadOnlyList<double>? obstructionPressureGradient = setup.PackOff != null
            ? cuttings?.PackPressureGradient
            : setup.BedObstruction != null
                ? cuttings?.BedObstructionPressureGradient
                : null;
        double obstructionPressureLoss = IntegratedPressureLoss(
            cuttings?.CellMeasuredDepth,
            obstructionPressureGradient);
        return new IncidentSample(
            snapshot.Time,
            command.Phase,
            command.AxialVelocity,
            command.AngularVelocity,
            command.FlowRate,
            snapshot.Hydraulics.InternalFaceFlow.LastOrDefault(),
            snapshot.BitRock?.BitDepth ?? setup.BitDepth,
            snapshot.Mechanics.TopForce,
            snapshot.Mechanics.TopTorque,
            snapshot.Hydraulics.InletPressure - OutletPressure,
            maximumSuspended,
            maximumBedFraction,
            severity,
            force,
            torque,
            obstructionPressureLoss,
            cuttings?.TotalPackedVolume ?? 0.0);
    }

    private static double IntegratedPressureLoss(
        IReadOnlyList<double>? measuredDepth,
        IReadOnlyList<double>? pressureGradient)
    {
        if (measuredDepth == null || pressureGradient == null ||
            measuredDepth.Count != pressureGradient.Count || measuredDepth.Count < 2)
        {
            return 0.0;
        }

        double pressureLoss = 0.0;
        for (int index = 0; index < measuredDepth.Count; index++)
        {
            double cellLength = index switch
            {
                0 => measuredDepth[1] - measuredDepth[0],
                _ when index == measuredDepth.Count - 1 => measuredDepth[^1] - measuredDepth[^2],
                _ => 0.5 * (measuredDepth[index + 1] - measuredDepth[index - 1])
            };
            pressureLoss += System.Math.Max(0.0, pressureGradient[index]) *
                System.Math.Max(0.0, cellLength);
        }
        return pressureLoss;
    }

    private static (double Severity, double Force, double Torque) IncidentDiagnostics(
        CoupledSnapshot snapshot,
        ScenarioSetup setup)
    {
        if (snapshot.LedgeIncident is { } ledge)
        {
            return (ledge.ErodedFraction, ledge.AxialContactForce, ledge.CuttingTorque);
        }
        if (setup.PackOff != null && snapshot.Cuttings?.PackedAreaFraction is { } packed)
        {
            return (packed.DefaultIfEmpty(0.0).Max(), 0.0, 0.0);
        }
        if (setup.BedObstruction != null && snapshot.Cuttings?.BedObstructionAreaFraction is { } obstruction)
        {
            return (obstruction.DefaultIfEmpty(0.0).Max(),
                snapshot.Cuttings.BedObstructionAxialForce,
                snapshot.Cuttings.BedObstructionTorque);
        }
        if (snapshot.BoreholeWashout is { } washout)
        {
            double maximumIncrease = washout.CurrentDiameter.Zip(
                washout.OriginalDiameter, (current, original) => current - original)
                .DefaultIfEmpty(0.0).Max();
            return (maximumIncrease, 0.0, 0.0);
        }
        if (snapshot.BoreholeCollapse is { } collapse)
        {
            return (collapse.Damage.DefaultIfEmpty(0.0).Max(), collapse.AxialForce, collapse.Torque);
        }
        return (0.0, 0.0, 0.0);
    }

    private static ScenarioSetup Setup(IncidentScenarioKind kind)
    {
        const double holeDepth = 1_801.0;
        return kind switch
        {
            IncidentScenarioKind.UpwardLedge => new ScenarioSetup(
                1_800.55, holeDepth,
                Ledge: new LedgeIncidentOptions(1_800.25, LedgeDirection.Upward,
                    ErosionResistance: 1.2e5, UpwardCuttingEfficiency: 0.20)),
            IncidentScenarioKind.DownwardLedge => new ScenarioSetup(
                1_800.05, holeDepth,
                Ledge: new LedgeIncidentOptions(1_800.30, LedgeDirection.Downward,
                    ErosionResistance: 1.2e5)),
            IncidentScenarioKind.AnnularPackOff => new ScenarioSetup(
                InitialBitDepth - 0.01, InitialBitDepth,
                PackOff: new AnnularPackOffSpecification(
                    OnsetSuspendedVolumeFraction: 0.055,
                    JammedSuspendedVolumeFraction: 0.12,
                    ReleaseSuspendedVolumeFraction: 0.03,
                    PackingTime: 15.0,
                    ClearingTime: 8.0,
                    ReferencePermeability: 1.0e-9,
                    PermeabilityExponent: 2.0,
                    ForchheimerCoefficient: 0.05,
                    BaseMobilizationPressureGradient: 3.0e4,
                    PackedStrengthGrowth: 2.0,
                    HydraulicClearingMultiplier: 10.0,
                    ReciprocationClearingMultiplier: 0.0,
                    MinimumReciprocationSpeed: 0.05,
                    ReferenceReciprocationSpeed: 0.1),
                InitialSuspendedFraction: 0.050,
                InitialFlowRate: LitresPerMinute(500.0)),
            IncidentScenarioKind.CuttingsBedObstruction => new ScenarioSetup(
                1_799.5, holeDepth,
                BedObstruction: new HighInclinationBedObstructionSpecification(
                    ActivationBedAreaFraction: 0.20,
                    BridgingBedAreaFraction: 0.50,
                    ReleaseBedAreaFraction: 0.12,
                    MaximumObstructionAreaFraction: 0.70,
                    BulldozerEfficiency: 1.0,
                    CompactionTime: 2.0,
                    ClearingTime: 8.0,
                    EffectiveBhaInteractionLength: 60.0,
                    RotationalBreakupEnergyDensity: 5.0e3,
                    ReferencePermeability: 1.0e-8,
                    PermeabilityExponent: 4.0,
                    ForchheimerCoefficient: 0.40,
                    BaseMobilizationPressureGradient: 8.0e4,
                    CompactedStrengthGrowth: 4.0),
                InitialBedFraction: 0.18,
                InitialFlowRate: LitresPerMinute(1_500.0)),
            IncidentScenarioKind.BoreholeWashout => new ScenarioSetup(
                1_800.0, holeDepth,
                Washout: new BoreholeWashoutOptions(
                    EffectiveNozzleArea: 2.5e-4,
                    CriticalJetDynamicPressure: 3.0e6,
                    IncubationExposure: 0.5,
                    Erodibility: 2.0e-8,
                    MaximumDiameterIncrease: 0.08,
                    UpwardInfluenceLength: 60.0,
                    DownwardInfluenceLength: 20.0,
                    MaximumDiameterIncreasePerStep: 1.0e-5)),
            IncidentScenarioKind.BoreholeCollapse => new ScenarioSetup(
                1_800.0, holeDepth,
                Collapse: new BoreholeCollapseOptions(
                    new[]
                    {
                        new CollapsePressurePoint(0.0, OutletPressure),
                        new CollapsePressurePoint(holeDepth,
                            OutletPressure + 1.12 * 1_360.0 * 9.80665 * holeDepth)
                    },
                    IncubationExposure: 1.0,
                    DamageRate: 0.35,
                    BreakoutDamageIncrement: 0.08,
                    DepositionTime: 2.0)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    private static Command CommandAt(IncidentScenarioKind kind, double time) => kind switch
    {
        IncidentScenarioKind.UpwardLedge => time < 8.0
            ? new Command("Circulation established", 0.0, 0.0, LitresPerMinute(1_500.0))
            : time < 30.0
                ? new Command("Hang upward without rotation", -0.03, 0.0, LitresPerMinute(1_500.0))
                : time < 55.0
                    ? new Command("Rotate and erode the ledge", -0.03, Rpm(120.0), LitresPerMinute(1_500.0))
                    : new Command("Observe released string", 0.0, Rpm(120.0), LitresPerMinute(1_500.0)),
        IncidentScenarioKind.DownwardLedge => time < 8.0
            ? new Command("Circulation established", 0.0, 0.0, LitresPerMinute(1_500.0))
            : time < 30.0
                ? new Command("Set down without rotation", 0.03, 0.0, LitresPerMinute(1_500.0))
                : time < 55.0
                    ? new Command("Rotate and erode the ledge", 0.03, Rpm(120.0), LitresPerMinute(1_500.0))
                    : new Command("Observe released string", 0.0, Rpm(120.0), LitresPerMinute(1_500.0)),
        IncidentScenarioKind.AnnularPackOff => time < 60.0
            ? new Command("Stabilize low-flow circulation", 0.0, Rpm(120.0), LitresPerMinute(500.0))
            : time < 140.0
                ? new Command("Generate cuttings at low flow", 0.01, Rpm(120.0), LitresPerMinute(500.0))
                : time < 240.0
                    ? new Command("Low-flow 10 m pull", -0.10, Rpm(60.0), LitresPerMinute(500.0))
                    : time < 340.0
                        ? new Command("Low-flow 10 m run down", 0.10, Rpm(60.0), LitresPerMinute(500.0))
                        : time < 440.0
                            ? new Command("High-flow 10 m pull", -0.10, Rpm(150.0), PackOffMitigationFlow(time))
                            : time < 540.0
                                ? new Command("High-flow 10 m run down", 0.10, Rpm(150.0), LitresPerMinute(2_500.0))
                                : new Command("Observe pack-off recovery", 0.0, Rpm(150.0), LitresPerMinute(2_500.0)),
        IncidentScenarioKind.CuttingsBedObstruction => time < 30.0
            ? new Command("Stabilize circulation above the bed", 0.0, 0.0, LitresPerMinute(1_500.0))
            : time < 130.0
                ? new Command("Bulldoze bed during 10 m pull", -0.10, 0.0, LitresPerMinute(1_500.0))
                : time < 230.0
                    ? new Command("Compact bed during 10 m run down", 0.10, 0.0, LitresPerMinute(1_500.0))
                    : time < 330.0
                        ? new Command("High-flow rotating 10 m pull", -0.10, Rpm(150.0), BedMitigationFlow(time))
                        : time < 430.0
                            ? new Command("High-flow rotating 10 m run down", 0.10, Rpm(150.0), LitresPerMinute(2_500.0))
                            : new Command("Observe bed-obstruction recovery", 0.0, Rpm(150.0), LitresPerMinute(2_500.0)),
        IncidentScenarioKind.BoreholeWashout => new Command(
            "Sustained high-flow jet exposure", 0.001, Rpm(120.0), LitresPerMinute(3_500.0)),
        IncidentScenarioKind.BoreholeCollapse => time < 55.0
            ? new Command(
                "Underbalanced exposure while working pipe",
                ((int)(time / 10.0) % 2 == 0 ? 1.0 : -1.0) * 0.025,
                time < 25.0 ? 0.0 : Rpm(60.0),
                0.0)
            : new Command(
                "Low-flow fragment transport",
                ((int)(time / 10.0) % 2 == 0 ? 1.0 : -1.0) * 0.025,
                Rpm(60.0),
                LitresPerMinute(800.0)),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static double LitresPerMinute(double value) => value / 60_000.0;
    private static double Rpm(double value) => value * 2.0 * Math.PI / 60.0;
    private static double PackOffMitigationFlow(double time) => LitresPerMinute(
        500.0 + 2_000.0 * Math.Clamp((time - 340.0) / 30.0, 0.0, 1.0));
    private static double BedMitigationFlow(double time) => LitresPerMinute(
        1_500.0 + 1_000.0 * Math.Clamp((time - 230.0) / 30.0, 0.0, 1.0));

    private sealed record ScenarioSetup(
        double BitDepth,
        double BottomHoleDepth,
        LedgeIncidentOptions? Ledge = null,
        AnnularPackOffSpecification? PackOff = null,
        HighInclinationBedObstructionSpecification? BedObstruction = null,
        BoreholeWashoutOptions? Washout = null,
        BoreholeCollapseOptions? Collapse = null,
        double InitialSuspendedFraction = 0.0,
        double InitialBedFraction = 0.0,
        double InitialFlowRate = 0.0);

    private sealed record Command(
        string Phase,
        double AxialVelocity,
        double AngularVelocity,
        double FlowRate);
}

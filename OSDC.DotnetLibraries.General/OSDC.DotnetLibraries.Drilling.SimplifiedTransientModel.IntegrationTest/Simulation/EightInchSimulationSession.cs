using OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel;

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest.Simulation;

public enum SlipState
{
    Off,
    Engaging,
    Set,
    Releasing
}

public sealed record BoundarySample(
    double Time,
    double TopOfStringElevation,
    double InletPressure,
    double AnnularOutletPressure,
    double InternalBitPressure,
    double AnnularBitPressure,
    double TopForce,
    double BottomForce,
    double TopTorque,
    double BottomTorque,
    double SlipForce,
    double InletFlow,
    double OutletFlow,
    double TopAxialVelocity,
    double BitAxialVelocity,
    double TopAngularVelocity,
    double BitAngularVelocity,
    double WeightOnBit,
    double TorqueOnBit,
    double RateOfPenetration,
    double PressureBelowBit,
    double BottomHolePressure,
    double InletTemperature,
    double OutletTemperature,
    double InternalBitTemperature,
    double AnnularBitTemperature,
    double InternalLiquidLevelDepth,
    double AnnularLiquidLevelDepth,
    double CumulativeAnnularAutoFillVolume);

public sealed record BoundaryRampDurations(
    double AxialVelocity,
    double AngularVelocity,
    double InletFlowRate)
{
    public static BoundaryRampDurations Instantaneous { get; } = new(0.0, 0.0, 0.0);

    public bool IsValid =>
        double.IsFinite(AxialVelocity) && AxialVelocity >= 0.0 &&
        double.IsFinite(AngularVelocity) && AngularVelocity >= 0.0 &&
        double.IsFinite(InletFlowRate) && InletFlowRate >= 0.0;
}

public sealed record SimulationView(
    bool IsHealthy,
    string StatusMessage,
    string Phase,
    double SolverTime,
    double ProductionTime,
    double TopAxialVelocity,
    double TopAngularVelocity,
    double InletFlowRate,
    double AppliedTopAxialVelocity,
    double AppliedTopAngularVelocity,
    double AppliedInletFlowRate,
    double BitDepth,
    double BottomHoleDepth,
    double MaximumRateOfPenetration,
    double InitialTopOfStringElevation,
    double TopOfStringElevation,
    double MinimumTopOfStringElevation,
    double MaximumTopOfStringElevation,
    double StandLength,
    int ConnectedStandCount,
    string TopOfStringLimit,
    bool CanAddStand,
    bool CanRemoveStand,
    SlipState SlipState,
    bool SlipTransferUsesTopDrive,
    double SlipForce,
    bool ZeroTorqueActive,
    bool TorqueIsZero,
    double UntwistSpeedLimit,
    double TopTorqueThreshold,
    double RotationalSpeedThreshold,
    double SlipTransferAxialSpeed,
    double SlipLoadThreshold,
    double SlipStabilityDwell,
    bool CanPutInSlips,
    string PutInSlipsBlockReason,
    double CurrentTopTorque,
    double MaximumResidualAngularVelocity,
    bool CanReleaseSlips,
    bool? FloatValveOpen,
    double FloatValvePressureDifference,
    bool AnnulusAutoFill,
    double InternalLiquidLevelDepth,
    double AnnularLiquidLevelDepth,
    double InternalLiquidVolume,
    double AnnularLiquidVolume,
    double CumulativeAnnularAutoFillVolume,
    IReadOnlyList<double> MechanicalDepth,
    IReadOnlyList<double> AxialVelocity,
    IReadOnlyList<double> AngularVelocity,
    IReadOnlyList<double> HydraulicDepth,
    IReadOnlyList<double> InternalPressure,
    IReadOnlyList<double> AnnularPressure,
    IReadOnlyList<double> InternalTemperature,
    IReadOnlyList<double> PipeTemperature,
    IReadOnlyList<double> AnnularTemperature,
    IReadOnlyList<double> SubBitDepth,
    IReadOnlyList<double> SubBitPressure,
    IReadOnlyList<double> SubBitGelStrength,
    IReadOnlyList<double> SuspendedCuttings,
    IReadOnlyList<double> DepositedBedArea,
    IReadOnlyList<BoundarySample> BoundaryHistory,
    ExtractedEightInchCase Case,
    SimulationExecutionPlan ExecutionPlan);

public sealed class EightInchSimulationSession
{
    private const double SolverStep = 0.02;
    private static WarmUpSpecification IntegrationWarmUpDefault { get; } = new(
        RampDuration: 0.20,
        HydraulicDwellWindow: 0.50,
        TorqueDwellWindow: 0.50,
        StoppedDwellWindow: 0.20,
        HookLoadDwellWindow: 0.50,
        FinalDwellWindow: 0.50,
        MaximumDuration: 30.0,
        PickUpAxialVelocity: -0.05,
        SlackOffAxialVelocity: 0.05,
        MinimumPickUpDisplacement: 0.02,
        ReturnPositionTolerance: 1.0e-3,
        RelativeTrendTolerance: 1.0e-1,
        RelativePeakToPeakTolerance: 1.0);
    private readonly object sync_ = new();
    private readonly string casePath_;
    private readonly BitRockModelKind bitRockModelKind_;
    private readonly bool includeToolJoints_;
    private readonly AnnularPressureLossModel annularPressureLossModel_;
    private readonly MechanicalFrictionModel mechanicalFrictionModel_;
    private readonly RheologyModelKind rheologyModelKind_;
    private readonly bool includeSubBitGelPressure_;
    private bool includeTransientHeatTransfer_;
    private MechanicalDynamicsMode mechanicalDynamicsMode_;
    private HydraulicDynamicsMode hydraulicDynamicsMode_;
    private CuttingsTransportMode cuttingsTransportMode_;
    private double maximumRateOfPenetration_;
    private double initialTopOfStringElevation_;
    private double topOfStringElevation_;
    private double minimumTopOfStringElevation_;
    private double maximumTopOfStringElevation_;
    private double standLength_;
    private int connectedStandCount_;
    private string topOfStringLimit_ = "None";
    private SlipState slipState_;
    private double? slipConstraintMaterialCoordinate_;
    private double? slipConstraintDisplacement_;
    private bool zeroTorqueActive_;
    private double zeroTorqueDwell_;
    private double automaticUntwistAngularVelocity_;
    private double slipTransferDwell_;
    private bool topDriveConnectedSinceConnection_;
    private bool slipTransferUsesTopDrive_;
    private double untwistSpeedLimit_;
    private double topTorqueThreshold_;
    private double rotationalSpeedThreshold_;
    private double slipTransferAxialSpeed_;
    private double slipLoadThreshold_;
    private double slipStabilityDwell_;
    private readonly double initialInternalLiquidLevelDepth_;
    private readonly double initialAnnularLiquidLevelDepth_;
    private bool annulusAutoFill_;
    private MudPropertyCorrection inletMudPropertyCorrection_ = MudPropertyCorrection.Reference;
    private double? inletFluidTemperature_;
    private readonly WarmUpSpecification warmUpSpecification_;
    private EightInchRuntime runtime_;
    private WarmUpStateMachine warmUp_;
    private readonly List<BoundarySample> history_ = new();
    private string phase_ = "Warm-up";
    private string status_ = "At rest; warm-up transport is frozen.";
    private bool healthy_ = true;
    private double productionTime_;
    private double warmUpElapsedTime_;
    private double topAxialVelocity_;
    private double topAngularVelocity_;
    private double inletFlowRate_;
    private BoundaryRampDurations rampDurations_ = BoundaryRampDurations.Instantaneous;
    private CommandRamp axialRamp_ = CommandRamp.Stationary(0.0);
    private CommandRamp angularRamp_ = CommandRamp.Stationary(0.0);
    private CommandRamp flowRamp_ = CommandRamp.Stationary(0.0);

    public EightInchSimulationSession(
        string casePath,
        BitRockModelKind bitRockModelKind = BitRockModelKind.Mse,
        bool includeToolJoints = true,
        AnnularPressureLossModel annularPressureLossModel = AnnularPressureLossModel.ResultantConcentric,
        MechanicalFrictionModel mechanicalFrictionModel = MechanicalFrictionModel.RegularizedKineticCoulomb,
        RheologyModelKind rheologyModelKind = RheologyModelKind.PowerLaw,
        bool includeSubBitGelPressure = false,
        bool includeTransientHeatTransfer = true,
        MechanicalDynamicsMode mechanicalDynamicsMode = MechanicalDynamicsMode.Transient,
        HydraulicDynamicsMode hydraulicDynamicsMode = HydraulicDynamicsMode.Transient,
        CuttingsTransportMode cuttingsTransportMode = CuttingsTransportMode.Transient,
        WarmUpSpecification? warmUpSpecification = null,
        double? initialTopOfStringElevation = null,
        double minimumTopOfStringElevation = 0.3,
        double maximumTopOfStringElevation = EightInchCaseFactory.DefaultMaximumTopOfStringElevation,
        double standLength = 27.0,
        double untwistSpeedLimit = System.Math.PI / 3.0,
        double topTorqueThreshold = 1000.0,
        double rotationalSpeedThreshold = System.Math.PI / 60.0,
        double slipTransferAxialSpeed = 0.005,
        double slipLoadThreshold = 5000.0,
        double slipStabilityDwell = 0.5,
        double initialInternalLiquidLevelDepth = 0.0,
        double initialAnnularLiquidLevelDepth = 0.0,
        bool annulusAutoFill = true)
    {
        casePath_ = casePath;
        bitRockModelKind_ = bitRockModelKind;
        includeToolJoints_ = includeToolJoints;
        annularPressureLossModel_ = annularPressureLossModel;
        mechanicalFrictionModel_ = mechanicalFrictionModel;
        rheologyModelKind_ = rheologyModelKind;
        includeSubBitGelPressure_ = includeSubBitGelPressure;
        includeTransientHeatTransfer_ = includeTransientHeatTransfer;
        mechanicalDynamicsMode_ = mechanicalDynamicsMode;
        hydraulicDynamicsMode_ = hydraulicDynamicsMode;
        cuttingsTransportMode_ = cuttingsTransportMode;
        maximumRateOfPenetration_ = EightInchCaseFactory.DefaultMaximumRateOfPenetration;
        double effectiveInitialTopOfStringElevation = initialTopOfStringElevation ??
            ExtractedEightInchCase.Load(casePath_).InitialTopOfStringElevation;
        ValidateTopOfStringConfiguration(
            effectiveInitialTopOfStringElevation, minimumTopOfStringElevation,
            maximumTopOfStringElevation, standLength, throwOnError: true);
        initialTopOfStringElevation_ = effectiveInitialTopOfStringElevation;
        topOfStringElevation_ = effectiveInitialTopOfStringElevation;
        minimumTopOfStringElevation_ = minimumTopOfStringElevation;
        maximumTopOfStringElevation_ = maximumTopOfStringElevation;
        standLength_ = standLength;
        ValidateSlipConfiguration(
            untwistSpeedLimit, topTorqueThreshold, rotationalSpeedThreshold,
            slipTransferAxialSpeed, slipLoadThreshold, slipStabilityDwell, throwOnError: true);
        untwistSpeedLimit_ = untwistSpeedLimit;
        topTorqueThreshold_ = topTorqueThreshold;
        rotationalSpeedThreshold_ = rotationalSpeedThreshold;
        slipTransferAxialSpeed_ = slipTransferAxialSpeed;
        slipLoadThreshold_ = slipLoadThreshold;
        slipStabilityDwell_ = slipStabilityDwell;
        initialInternalLiquidLevelDepth_ = initialInternalLiquidLevelDepth;
        initialAnnularLiquidLevelDepth_ = initialAnnularLiquidLevelDepth;
        annulusAutoFill_ = annulusAutoFill;
        warmUpSpecification_ = warmUpSpecification ?? IntegrationWarmUpDefault;
        runtime_ = EightInchCaseFactory.Create(
            casePath_, bitRockModelKind_, includeToolJoints_, annularPressureLossModel_, mechanicalFrictionModel_, rheologyModelKind_, includeSubBitGelPressure_, includeTransientHeatTransfer_, mechanicalDynamicsMode_, hydraulicDynamicsMode_, cuttingsTransportMode_, maximumRateOfPenetration_, initialTopOfStringElevation_, maximumTopOfStringElevation_, initialInternalLiquidLevelDepth_, initialAnnularLiquidLevelDepth_, annulusAutoFill_);
        topAxialVelocity_ = runtime_.Case.DefaultAxialVelocity;
        topAngularVelocity_ = runtime_.Case.DefaultAngularVelocity;
        inletFlowRate_ = runtime_.Case.DefaultFlowRate;
        ResetCommandRamps();
        warmUp_ = CreateWarmUpStateMachine();
        UpdateTopOfStringLimitState();
    }

    public void Reset()
    {
        lock (sync_)
        {
            runtime_ = EightInchCaseFactory.Create(
                casePath_, bitRockModelKind_, includeToolJoints_, annularPressureLossModel_, mechanicalFrictionModel_, rheologyModelKind_, includeSubBitGelPressure_, includeTransientHeatTransfer_, mechanicalDynamicsMode_, hydraulicDynamicsMode_, cuttingsTransportMode_, maximumRateOfPenetration_, initialTopOfStringElevation_, maximumTopOfStringElevation_, initialInternalLiquidLevelDepth_, initialAnnularLiquidLevelDepth_, annulusAutoFill_);
            topAxialVelocity_ = runtime_.Case.DefaultAxialVelocity;
            topAngularVelocity_ = runtime_.Case.DefaultAngularVelocity;
            inletFlowRate_ = runtime_.Case.DefaultFlowRate;
            ResetCommandRamps();
            warmUp_ = CreateWarmUpStateMachine();
            history_.Clear();
            phase_ = "Warm-up";
            status_ = "At rest; warm-up transport is frozen.";
            healthy_ = true;
            productionTime_ = 0.0;
            warmUpElapsedTime_ = 0.0;
            topOfStringElevation_ = initialTopOfStringElevation_;
            connectedStandCount_ = 0;
            UpdateTopOfStringLimitState();
            slipState_ = SlipState.Off;
            slipConstraintMaterialCoordinate_ = null;
            slipConstraintDisplacement_ = null;
            zeroTorqueActive_ = false;
            zeroTorqueDwell_ = 0.0;
            automaticUntwistAngularVelocity_ = 0.0;
            slipTransferDwell_ = 0.0;
            topDriveConnectedSinceConnection_ = false;
            slipTransferUsesTopDrive_ = false;
        }
    }

    public ValidationResult ReconfigureExecution(
        MechanicalDynamicsMode mechanics,
        HydraulicDynamicsMode hydraulics,
        CuttingsTransportMode cuttings,
        bool includeTransientHeatTransfer,
        double maximumRateOfPenetration,
        double initialTopOfStringElevation,
        double minimumTopOfStringElevation,
        double maximumTopOfStringElevation,
        double standLength,
        double untwistSpeedLimit,
        double topTorqueThreshold,
        double rotationalSpeedThreshold,
        double slipTransferAxialSpeed,
        double slipLoadThreshold,
        double slipStabilityDwell)
    {
        SimulationExecutionPlan requested = new(
            mechanics,
            hydraulics,
            cuttings,
            includeTransientHeatTransfer
                ? HeatTransferExecutionMode.Transient
                : HeatTransferExecutionMode.FixedProfiles,
            bitRockModelKind_ == BitRockModelKind.Mse
                ? BitRockExecutionMode.Mse
                : BitRockExecutionMode.DetournayStribeck,
            includeSubBitGelPressure_,
            true);
        ValidationResult validation = requested.ValidateCompatibility();
        if (!double.IsFinite(maximumRateOfPenetration) || maximumRateOfPenetration < 0.0)
        {
            validation.AddError("VIEWER_MAXIMUM_ROP",
                "Maximum ROP must be finite and nonnegative in m/s.");
        }
        ValidateTopOfStringConfiguration(
            initialTopOfStringElevation, minimumTopOfStringElevation,
            maximumTopOfStringElevation, standLength, validation);
        ValidateSlipConfiguration(
            untwistSpeedLimit, topTorqueThreshold, rotationalSpeedThreshold,
            slipTransferAxialSpeed, slipLoadThreshold, slipStabilityDwell, validation);
        if (!validation.IsValid)
        {
            return validation;
        }
        lock (sync_)
        {
            mechanicalDynamicsMode_ = mechanics;
            hydraulicDynamicsMode_ = hydraulics;
            cuttingsTransportMode_ = cuttings;
            includeTransientHeatTransfer_ = includeTransientHeatTransfer;
            maximumRateOfPenetration_ = maximumRateOfPenetration;
            initialTopOfStringElevation_ = initialTopOfStringElevation;
            minimumTopOfStringElevation_ = minimumTopOfStringElevation;
            maximumTopOfStringElevation_ = maximumTopOfStringElevation;
            standLength_ = standLength;
            untwistSpeedLimit_ = untwistSpeedLimit;
            topTorqueThreshold_ = topTorqueThreshold;
            rotationalSpeedThreshold_ = rotationalSpeedThreshold;
            slipTransferAxialSpeed_ = slipTransferAxialSpeed;
            slipLoadThreshold_ = slipLoadThreshold;
            slipStabilityDwell_ = slipStabilityDwell;
            Reset();
        }
        return validation;
    }

    public void SetControls(
        double axialVelocity,
        double angularVelocity,
        double inletFlowRate,
        BoundaryRampDurations? rampDurations = null)
    {
        if (!double.IsFinite(axialVelocity) || !double.IsFinite(angularVelocity) ||
            !double.IsFinite(inletFlowRate) || inletFlowRate < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(inletFlowRate), "Boundary controls must be finite and inlet flow nonnegative.");
        }
        BoundaryRampDurations requestedRamps = rampDurations ?? BoundaryRampDurations.Instantaneous;
        if (!requestedRamps.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(rampDurations), "Boundary ramp durations must be finite and nonnegative in s.");
        }
        lock (sync_)
        {
            if (slipState_ != SlipState.Off &&
                (!IsZero(axialVelocity) || !IsZero(angularVelocity)))
            {
                throw new InvalidOperationException(
                    "Manual axial movement and rotation are disabled while the slips are engaged or transferring load.");
            }
            if (zeroTorqueActive_ && !IsZero(angularVelocity))
            {
                throw new InvalidOperationException("A nonzero rotation command cannot be applied during automatic untwisting.");
            }
            if (!IsZero(angularVelocity) || !IsZero(inletFlowRate))
            {
                topDriveConnectedSinceConnection_ = true;
            }
            bool changed = axialVelocity != topAxialVelocity_ ||
                angularVelocity != topAngularVelocity_ ||
                inletFlowRate != inletFlowRate_ ||
                requestedRamps != rampDurations_;
            if (!changed)
            {
                return;
            }
            topAxialVelocity_ = axialVelocity;
            topAngularVelocity_ = angularVelocity;
            inletFlowRate_ = inletFlowRate;
            rampDurations_ = requestedRamps;
            axialRamp_ = CommandRamp.ToTarget(axialRamp_.Current, topAxialVelocity_, rampDurations_.AxialVelocity);
            angularRamp_ = CommandRamp.ToTarget(angularRamp_.Current, topAngularVelocity_, rampDurations_.AngularVelocity);
            flowRamp_ = CommandRamp.ToTarget(flowRamp_.Current, inletFlowRate_, rampDurations_.InletFlowRate);
            if (phase_ == "Warm-up")
            {
                warmUp_ = CreateWarmUpStateMachine();
                warmUpElapsedTime_ = 0.0;
            }
        }
    }

    public void SetAnnulusAutoFill(bool enabled)
    {
        lock (sync_)
        {
            annulusAutoFill_ = enabled;
        }
    }

    public void SetInletMudProperties(InletMudPropertyMeasurement measurement)
    {
        ArgumentNullException.ThrowIfNull(measurement);
        lock (sync_)
        {
            MudPropertyVariationOptions variation = runtime_.Specification.MudPropertyVariation ??
                throw new InvalidOperationException("The case has no inlet mud-property variation reference.");
            inletMudPropertyCorrection_ = MudPropertyCorrection.FromMeasurement(
                runtime_.Specification.Pvt,
                runtime_.Specification.Rheology,
                variation.HighGravitySolidPvt,
                measurement,
                variation.MaximumAbsolutePvtBlend);
            inletFluidTemperature_ = measurement.Temperature;
        }
    }

    public ValidationResult StartZeroTorque()
    {
        ValidationResult validation = new();
        lock (sync_)
        {
            if (slipState_ != SlipState.Off)
            {
                validation.AddError("ZERO_TORQUE_SLIPS_ACTIVE",
                    "Zero torque must be completed before the slips are closed; rotation is prohibited while slips are active.");
                return validation;
            }
            if (!IsZero(topAngularVelocity_) ||
                System.Math.Abs(angularRamp_.Current) > rotationalSpeedThreshold_)
            {
                validation.AddError("ZERO_TORQUE_TOP_ROTATION",
                    "Command top rotation to zero and wait until the applied top speed is within the configured rotation threshold before untwisting.");
                return validation;
            }
            automaticUntwistAngularVelocity_ = System.Math.Clamp(
                angularRamp_.Current, -untwistSpeedLimit_, untwistSpeedLimit_);
            topAngularVelocity_ = 0.0;
            angularRamp_ = CommandRamp.Stationary(automaticUntwistAngularVelocity_);
            topDriveConnectedSinceConnection_ = true;
            zeroTorqueActive_ = true;
            zeroTorqueDwell_ = 0.0;
            status_ = "Automatic untwisting started; top rotation is counter-commanded toward zero torque.";
            return validation;
        }
    }

    public ValidationResult PutInSlips()
    {
        ValidationResult validation = new();
        lock (sync_)
        {
            CoupledSnapshot snapshot = runtime_.Simulation.GetSnapshot();
            ValidatePutInSlips(snapshot.Mechanics, validation);
            if (!validation.IsValid)
            {
                return validation;
            }

            validation.Merge(runtime_.Simulation.EnsureMechanicalNode(topOfStringElevation_));
            if (!validation.IsValid)
            {
                return validation;
            }
            runtime_ = runtime_ with { MechanicalMesh = runtime_.Simulation.MechanicalMesh };
            MechanicalSnapshot prepared = runtime_.Simulation.GetSnapshot().Mechanics;
            int node = Enumerable.Range(0, runtime_.MechanicalMesh.NodeCount).First(index =>
                System.Math.Abs(runtime_.MechanicalMesh.NodeCoordinates[index] - topOfStringElevation_) <=
                runtime_.Specification.Grid.LengthTolerance);
            slipConstraintMaterialCoordinate_ = runtime_.MechanicalMesh.NodeCoordinates[node];
            slipConstraintDisplacement_ = prepared.AxialDisplacement[node];
            slipTransferUsesTopDrive_ = topDriveConnectedSinceConnection_;
            slipState_ = SlipState.Engaging;
            slipTransferDwell_ = 0.0;
            status_ = slipTransferUsesTopDrive_
                ? "Slips closed at RTE; signed top-drive load feedback is transferring string weight to the slips."
                : "Slips closed at RTE; lowering the elevator until its tensile hook load is removed.";
            return validation;
        }
    }

    public ValidationResult ReleaseSlips()
    {
        ValidationResult validation = new();
        lock (sync_)
        {
            CoupledSnapshot snapshot = runtime_.Simulation.GetSnapshot();
            if (slipState_ != SlipState.Set)
            {
                validation.AddError("SLIPS_NOT_SET", "The slips must be fully set before they can be released.");
            }
            if (!IsZero(topAxialVelocity_) || !IsZero(axialRamp_.Current) ||
                !IsZero(topAngularVelocity_) || !IsZero(angularRamp_.Current) || zeroTorqueActive_)
            {
                validation.AddError("SLIPS_RELEASE_BOUNDARY_MOTION",
                    "Releasing slips requires zero axial and rotational boundary commands and no active untwist command.");
            }
            if (!TorqueIsZero(snapshot.Mechanics))
            {
                validation.AddError("SLIPS_RELEASE_TORQUE",
                    "Top torque or residual string rotation exceeds the configured zero-torque threshold.");
            }
            if (!validation.IsValid)
            {
                return validation;
            }
            slipState_ = SlipState.Releasing;
            slipTransferDwell_ = 0.0;
            status_ = "Picking up the string to transfer load from the slips to the hook.";
            return validation;
        }
    }

    public ValidationResult AddStand() => ChangeStand(1);

    public ValidationResult RemoveStand() => ChangeStand(-1);

    private ValidationResult ChangeStand(int direction)
    {
        ValidationResult validation = new();
        lock (sync_)
        {
            if (direction is not (1 or -1))
            {
                validation.AddError("STAND_DIRECTION", "Stand direction must be add or remove.");
                return validation;
            }
            if (slipState_ != SlipState.Set)
            {
                validation.AddError("STAND_SLIPS_REQUIRED",
                    "A stand can be added or removed only after the string weight has been fully transferred to the slips.");
                return validation;
            }
            if (!CanChangeStand())
            {
                validation.AddError("STAND_BOUNDARY_NOT_ZERO",
                    "A stand can be changed only with Q, axial speed, and rotational speed commands and applied ramps all zero.");
                return validation;
            }
            if (direction < 0 && connectedStandCount_ == 0)
            {
                validation.AddError("STAND_NOT_ADDED",
                    "Only a stand added during the current simulation may be removed.");
                return validation;
            }
            double updatedElevation = topOfStringElevation_ + direction * standLength_;
            if (updatedElevation < minimumTopOfStringElevation_ - 1.0e-9 ||
                updatedElevation > maximumTopOfStringElevation_ + 1.0e-9)
            {
                validation.AddError("STAND_ELEVATION_LIMIT",
                    "The stand change would place the top of string outside its configured elevation limits.");
                return validation;
            }

            int updatedCount = connectedStandCount_ + direction;
            double referenceElevation = initialTopOfStringElevation_ + updatedCount * standLength_;
            EightInchRuntime replacement = EightInchCaseFactory.Create(
                casePath_, bitRockModelKind_, includeToolJoints_, annularPressureLossModel_,
                mechanicalFrictionModel_, rheologyModelKind_, includeSubBitGelPressure_,
                includeTransientHeatTransfer_, mechanicalDynamicsMode_, hydraulicDynamicsMode_,
                cuttingsTransportMode_, maximumRateOfPenetration_, referenceElevation,
                System.Math.Max(maximumTopOfStringElevation_, referenceElevation),
                initialInternalLiquidLevelDepth_, initialAnnularLiquidLevelDepth_, annulusAutoFill_);
            validation.Merge(runtime_.Simulation.ReconfigureMechanicalString(
                replacement.Specification, replacement.MechanicalMesh, direction * standLength_));
            if (!validation.IsValid)
            {
                return validation;
            }

            double updatedConstraintCoordinate = slipConstraintMaterialCoordinate_!.Value + direction * standLength_;
            validation.Merge(runtime_.Simulation.EnsureMechanicalNode(updatedConstraintCoordinate));
            if (!validation.IsValid)
            {
                return validation;
            }
            runtime_ = runtime_ with
            {
                Specification = replacement.Specification,
                MechanicalMesh = runtime_.Simulation.MechanicalMesh
            };
            slipConstraintMaterialCoordinate_ = updatedConstraintCoordinate;
            connectedStandCount_ = updatedCount;
            topDriveConnectedSinceConnection_ = false;
            slipTransferUsesTopDrive_ = false;
            topOfStringElevation_ = updatedElevation;
            UpdateTopOfStringLimitState();
            status_ = direction > 0
                ? $"Added one {standLength_:F2} m stand; mechanical state remapped without resetting production."
                : $"Removed one {standLength_:F2} m stand; mechanical state remapped without resetting production.";
            if (phase_ == "Production")
            {
                AppendBoundarySample(runtime_.Simulation.GetSnapshot());
            }
            return validation;
        }
    }

    public void AdvanceBatch(double duration)
    {
        lock (sync_)
        {
            if (!healthy_ || duration <= 0.0)
            {
                return;
            }
            int steps = Math.Max(1, (int)Math.Ceiling(duration / SolverStep));
            double step = duration / steps;
            for (int index = 0; index < steps; index++)
            {
                bool zeroTorqueWasActive = zeroTorqueActive_;
                CommandRamp nextAxialRamp = axialRamp_.Advance(step);
                CommandRamp nextAngularRamp = angularRamp_.Advance(step);
                CommandRamp nextFlowRamp = flowRamp_.Advance(step);
                WarmUpCommand command = phase_ == "Warm-up"
                    ? warmUp_.GetStatus().Command
                    : new WarmUpCommand(nextAxialRamp.Current, nextAngularRamp.Current, nextFlowRamp.Current);
                command = ApplyAutomaticCommands(command, runtime_.Simulation.GetSnapshot().Mechanics, step);
                double limitedAxialVelocity = LimitTopAxialVelocity(command.TopAxialVelocity, step);
                bool axialWasLimited = limitedAxialVelocity != command.TopAxialVelocity;
                command = command with { TopAxialVelocity = limitedAxialVelocity };
                CoupledStepResult result = runtime_.Simulation.Advance(
                    step,
                    new CoupledStepInputs(
                        command.TopAxialVelocity,
                        command.TopAngularVelocity,
                        command.InletFlowRate,
                        runtime_.Case.OutletPressure,
                        FreezeCuttingsTransport: phase_ == "Warm-up",
                        AxialConstraintMaterialCoordinate: slipState_ == SlipState.Off
                            ? null
                            : slipConstraintMaterialCoordinate_,
                        AxialConstraintDisplacement: slipState_ == SlipState.Off
                            ? null
                            : slipConstraintDisplacement_,
                        AnnulusAutoFill: annulusAutoFill_,
                        PassiveInletSupplyPressure: runtime_.Case.OutletPressure,
                        InletMudPropertyCorrection: inletMudPropertyCorrection_,
                        InletFluidTemperature: inletFluidTemperature_,
                        SlipsBoundary: SlipsBoundaryMode.SimulatorCommanded));
                if (!result.IsSuccess)
                {
                    healthy_ = false;
                    status_ = string.Join(" ", result.Validation.Issues.Select(issue => $"{issue.Code}: {issue.Message}"));
                    return;
                }
                ValidationIssue? couplingWarning = result.Validation.Issues.LastOrDefault(issue =>
                    issue.Code == "BIT_COUPLING_APPROXIMATE");
                topOfStringElevation_ = System.Math.Clamp(
                    topOfStringElevation_ - command.TopAxialVelocity * step,
                    minimumTopOfStringElevation_, maximumTopOfStringElevation_);
                UpdateTopOfStringLimitState();
                UpdateAutomaticStates(result.Snapshot.Mechanics, step);

                if (phase_ == "Warm-up")
                {
                    UpdateWarmup(result.Snapshot, step);
                    axialRamp_ = CommandRamp.ToTarget(command.TopAxialVelocity, topAxialVelocity_, rampDurations_.AxialVelocity);
                    angularRamp_ = CommandRamp.ToTarget(command.TopAngularVelocity, topAngularVelocity_, rampDurations_.AngularVelocity);
                    flowRamp_ = CommandRamp.ToTarget(command.InletFlowRate, inletFlowRate_, rampDurations_.InletFlowRate);
                }
                else
                {
                    axialRamp_ = axialWasLimited || slipState_ != SlipState.Off
                        ? CommandRamp.Stationary(0.0)
                        : nextAxialRamp;
                    angularRamp_ = zeroTorqueActive_
                        ? CommandRamp.Stationary(command.TopAngularVelocity)
                        : zeroTorqueWasActive
                            ? CommandRamp.Stationary(0.0)
                            : nextAngularRamp;
                    flowRamp_ = nextFlowRamp;
                    productionTime_ += step;
                    AppendBoundarySample(result.Snapshot);
                    if (couplingWarning != null)
                    {
                        status_ = $"{couplingWarning.Code}: {couplingWarning.Message} Simulation continued.";
                    }
                }
            }
        }
    }

    private WarmUpCommand ApplyAutomaticCommands(
        WarmUpCommand command,
        MechanicalSnapshot mechanics,
        double timeStep)
    {
        double axial = command.TopAxialVelocity;
        double angular = command.TopAngularVelocity;
        if (zeroTorqueActive_)
        {
            double controlTime = System.Math.Max(0.5, slipStabilityDwell_);
            double desired = System.Math.Abs(mechanics.TopTorque) <= topTorqueThreshold_
                ? 0.0
                : System.Math.Clamp(
                    -mechanics.TopTorque / (EffectiveTorsionalStiffness() * controlTime),
                    -untwistSpeedLimit_, untwistSpeedLimit_);
            double maximumChange = 0.5 * untwistSpeedLimit_ * timeStep;
            automaticUntwistAngularVelocity_ = MoveTowards(
                automaticUntwistAngularVelocity_, desired, maximumChange);
            angular = automaticUntwistAngularVelocity_;
        }

        if (slipState_ is SlipState.Engaging or SlipState.Releasing)
        {
            bool loadTransferred = slipState_ == SlipState.Engaging
                ? HookLoadIsReleased(mechanics)
                : System.Math.Abs(mechanics.AxialConstraintForce) <= slipLoadThreshold_;
            if (loadTransferred)
            {
                axial = 0.0;
            }
            else
            {
                double effectiveStiffness = EffectiveAxialStiffnessAboveSlips();
                double requested = slipState_ == SlipState.Engaging
                    ? -mechanics.TopForce / (effectiveStiffness * timeStep)
                    : mechanics.AxialConstraintForce / (effectiveStiffness * timeStep);
                axial = System.Math.Clamp(
                    requested, -slipTransferAxialSpeed_, slipTransferAxialSpeed_);
            }
            angular = 0.0;
        }
        else if (slipState_ == SlipState.Set)
        {
            axial = 0.0;
            angular = 0.0;
        }
        return command with { TopAxialVelocity = axial, TopAngularVelocity = angular };
    }

    private double EffectiveAxialStiffnessAboveSlips()
    {
        double coordinate = slipConstraintMaterialCoordinate_ ??
            throw new InvalidOperationException("A slip constraint coordinate is required during load transfer.");
        double compliance = runtime_.MechanicalMesh.Elements
            .Where(element => element.EndMaterialCoordinate <= coordinate + runtime_.Specification.Grid.LengthTolerance)
            .Sum(element => 1.0 / element.AxialStiffness);
        if (!double.IsFinite(compliance) || compliance <= 0.0)
        {
            throw new InvalidOperationException("The drill-string segment above the slips has no finite axial compliance.");
        }
        return 1.0 / compliance;
    }

    private double EffectiveTorsionalStiffness()
    {
        double compliance = runtime_.MechanicalMesh.Elements.Sum(element => 1.0 / element.TorsionalStiffness);
        if (!double.IsFinite(compliance) || compliance <= 0.0)
        {
            throw new InvalidOperationException("The drill string has no finite torsional compliance.");
        }
        return 1.0 / compliance;
    }

    private static double MoveTowards(double current, double target, double maximumChange)
    {
        double difference = target - current;
        return System.Math.Abs(difference) <= maximumChange
            ? target
            : current + System.Math.CopySign(maximumChange, difference);
    }

    private void UpdateAutomaticStates(MechanicalSnapshot mechanics, double timeStep)
    {
        if (zeroTorqueActive_)
        {
            if (TorqueIsZero(mechanics))
            {
                zeroTorqueDwell_ += timeStep;
                if (zeroTorqueDwell_ >= slipStabilityDwell_)
                {
                    zeroTorqueActive_ = false;
                    zeroTorqueDwell_ = 0.0;
                    automaticUntwistAngularVelocity_ = 0.0;
                    angularRamp_ = CommandRamp.Stationary(0.0);
                    status_ = "Zero-torque command complete; top torque and surface rotation are within threshold.";
                }
            }
            else
            {
                zeroTorqueDwell_ = 0.0;
            }
        }

        if (slipState_ == SlipState.Engaging)
        {
            slipTransferDwell_ = HookLoadIsReleased(mechanics)
                ? slipTransferDwell_ + timeStep
                : 0.0;
            if (slipTransferDwell_ >= slipStabilityDwell_)
            {
                slipState_ = SlipState.Set;
                slipTransferDwell_ = 0.0;
                axialRamp_ = CommandRamp.Stationary(0.0);
                status_ = "String weight transferred to the slips.";
            }
        }
        else if (slipState_ == SlipState.Releasing)
        {
            slipTransferDwell_ = System.Math.Abs(mechanics.AxialConstraintForce) <= slipLoadThreshold_
                ? slipTransferDwell_ + timeStep
                : 0.0;
            if (slipTransferDwell_ >= slipStabilityDwell_)
            {
                slipState_ = SlipState.Off;
                slipConstraintMaterialCoordinate_ = null;
                slipConstraintDisplacement_ = null;
                slipTransferDwell_ = 0.0;
                axialRamp_ = CommandRamp.Stationary(0.0);
                status_ = "String weight transferred to the hook; slips released.";
            }
        }
    }

    private bool TorqueIsZero(MechanicalSnapshot mechanics) =>
        System.Math.Abs(mechanics.TopTorque) <= topTorqueThreshold_ &&
        System.Math.Abs(mechanics.AngularVelocity[0]) <= rotationalSpeedThreshold_;

    private static double MaximumResidualAngularVelocity(MechanicalSnapshot mechanics) =>
        mechanics.AngularVelocity.Count == 0
            ? 0.0
            : mechanics.AngularVelocity.Max(System.Math.Abs);

    private void ValidatePutInSlips(MechanicalSnapshot mechanics, ValidationResult validation)
    {
        if (slipState_ != SlipState.Off)
        {
            validation.AddError("SLIPS_ALREADY_ACTIVE", "The slips are already engaged or transferring load.");
        }
        if (!IsZero(topAxialVelocity_))
        {
            validation.AddError("SLIPS_AXIAL_COMMAND",
                $"The axial-speed command must be zero; it is {topAxialVelocity_:G6} m/s.");
        }
        if (!IsZero(axialRamp_.Current))
        {
            validation.AddError("SLIPS_AXIAL_RAMP",
                $"The applied axial speed is still ramping to zero; it is {axialRamp_.Current:G6} m/s.");
        }
        if (!IsZero(topAngularVelocity_))
        {
            validation.AddError("SLIPS_ROTATION_COMMAND",
                $"The rotation command must be zero; it is {topAngularVelocity_:G6} rad/s.");
        }
        if (!IsZero(angularRamp_.Current))
        {
            validation.AddError("SLIPS_ROTATION_RAMP",
                $"The applied top rotation is not zero; it is {angularRamp_.Current:G6} rad/s.");
        }
        if (zeroTorqueActive_)
        {
            validation.AddError("SLIPS_UNTWIST_ACTIVE",
                "Automatic untwisting is still active or completing its stable dwell window.");
        }
        if (System.Math.Abs(mechanics.TopTorque) > topTorqueThreshold_)
        {
            validation.AddError("SLIPS_TOP_TORQUE",
                $"The top torque magnitude is {System.Math.Abs(mechanics.TopTorque):G6} N.m; the limit is {topTorqueThreshold_:G6} N.m.");
        }
    }

    private string PutInSlipsBlockReason(MechanicalSnapshot mechanics)
    {
        ValidationResult validation = new();
        ValidatePutInSlips(mechanics, validation);
        return validation.IsValid
            ? string.Empty
            : string.Join(" ", validation.Issues.Select(issue => $"{issue.Code}: {issue.Message}"));
    }

    private bool HookLoadIsReleased(MechanicalSnapshot mechanics) =>
        slipTransferUsesTopDrive_
            ? System.Math.Abs(mechanics.TopForce) <= slipLoadThreshold_
            : mechanics.TopForce >= -slipLoadThreshold_;

    private bool CanChangeStand()
    {
        bool phaseAllowsChange = healthy_ && (phase_ == "Production" || slipState_ == SlipState.Set);
        return phaseAllowsChange && slipState_ == SlipState.Set &&
            IsZero(topAxialVelocity_) && IsZero(topAngularVelocity_) && IsZero(inletFlowRate_) &&
            IsZero(axialRamp_.Current) && IsZero(angularRamp_.Current) && IsZero(flowRamp_.Current);
    }

    private double LimitTopAxialVelocity(double requestedVelocity, double timeStep)
    {
        if (requestedVelocity > 0.0)
        {
            return System.Math.Min(requestedVelocity,
                System.Math.Max(0.0, topOfStringElevation_ - minimumTopOfStringElevation_) / timeStep);
        }
        if (requestedVelocity < 0.0)
        {
            return System.Math.Max(requestedVelocity,
                -System.Math.Max(0.0, maximumTopOfStringElevation_ - topOfStringElevation_) / timeStep);
        }
        return 0.0;
    }

    private void UpdateTopOfStringLimitState()
    {
        topOfStringLimit_ = topOfStringElevation_ <= minimumTopOfStringElevation_ + 1.0e-9
            ? "Minimum"
            : topOfStringElevation_ >= maximumTopOfStringElevation_ - 1.0e-9
                ? "Maximum"
                : "None";
    }

    private static bool IsZero(double value) => System.Math.Abs(value) <= 1.0e-12;

    public SimulationView GetView()
    {
        lock (sync_)
        {
            CoupledSnapshot snapshot = runtime_.Simulation.GetSnapshot();
            CuttingsTransportSnapshot? cuttings = snapshot.Cuttings;
            string putInSlipsBlockReason = PutInSlipsBlockReason(snapshot.Mechanics);
            double maximumResidualAngularVelocity = MaximumResidualAngularVelocity(snapshot.Mechanics);
            return new SimulationView(
                healthy_, status_, phase_, snapshot.Time, productionTime_,
                topAxialVelocity_, topAngularVelocity_, inletFlowRate_,
                axialRamp_.Current, angularRamp_.Current, flowRamp_.Current,
                snapshot.BitRock?.BitDepth ?? runtime_.Case.BitDepth,
                snapshot.BitRock?.BottomHoleDepth ?? runtime_.Case.BottomHoleDepth,
                maximumRateOfPenetration_,
                initialTopOfStringElevation_,
                topOfStringElevation_,
                minimumTopOfStringElevation_,
                maximumTopOfStringElevation_,
                standLength_,
                connectedStandCount_,
                topOfStringLimit_,
                CanChangeStand() && topOfStringElevation_ + standLength_ <= maximumTopOfStringElevation_ + 1.0e-9,
                CanChangeStand() && connectedStandCount_ > 0 &&
                    topOfStringElevation_ - standLength_ >= minimumTopOfStringElevation_ - 1.0e-9,
                slipState_,
                slipTransferUsesTopDrive_,
                snapshot.Mechanics.AxialConstraintForce,
                zeroTorqueActive_,
                TorqueIsZero(snapshot.Mechanics),
                untwistSpeedLimit_,
                topTorqueThreshold_,
                rotationalSpeedThreshold_,
                slipTransferAxialSpeed_,
                slipLoadThreshold_,
                slipStabilityDwell_,
                string.IsNullOrEmpty(putInSlipsBlockReason),
                putInSlipsBlockReason,
                snapshot.Mechanics.TopTorque,
                maximumResidualAngularVelocity,
                slipState_ == SlipState.Set && !zeroTorqueActive_ &&
                    IsZero(topAxialVelocity_) && IsZero(axialRamp_.Current) &&
                    IsZero(topAngularVelocity_) && IsZero(angularRamp_.Current) &&
                    TorqueIsZero(snapshot.Mechanics),
                snapshot.Hydraulics.FloatValveOpen,
                snapshot.Hydraulics.FloatValvePressureBelow - snapshot.Hydraulics.FloatValvePressureAbove,
                snapshot.Hydraulics.AnnulusAutoFillEnabled,
                snapshot.Hydraulics.InternalLiquidLevelDepth,
                snapshot.Hydraulics.AnnularLiquidLevelDepth,
                snapshot.Hydraulics.InternalLiquidVolume,
                snapshot.Hydraulics.AnnularLiquidVolume,
                snapshot.Hydraulics.CumulativeAnnularAutoFillVolume,
                runtime_.MechanicalMesh.NodeCoordinates.ToArray(),
                snapshot.Mechanics.AxialVelocity.ToArray(),
                snapshot.Mechanics.AngularVelocity.ToArray(),
                snapshot.Hydraulics.CellMeasuredDepth.ToArray(),
                snapshot.Hydraulics.InternalCellPressure.ToArray(),
                snapshot.Hydraulics.AnnularCellPressure.ToArray(),
                snapshot.Hydraulics.InternalCellTemperature?.ToArray() ?? Array.Empty<double>(),
                snapshot.Hydraulics.PipeCellTemperature?.ToArray() ?? Array.Empty<double>(),
                snapshot.Hydraulics.AnnularCellTemperature?.ToArray() ?? Array.Empty<double>(),
                snapshot.Hydraulics.SubBitCellMeasuredDepth?.ToArray() ?? Array.Empty<double>(),
                snapshot.Hydraulics.SubBitCellPressure?.ToArray() ?? Array.Empty<double>(),
                snapshot.Hydraulics.SubBitGelStrength?.ToArray() ?? Array.Empty<double>(),
                cuttings?.SuspendedVolumeFraction.ToArray() ?? new double[snapshot.Hydraulics.CellMeasuredDepth.Count],
                cuttings?.DepositedBedArea.ToArray() ?? new double[snapshot.Hydraulics.CellMeasuredDepth.Count],
                history_.ToArray(),
                runtime_.Case,
                runtime_.Specification.ExecutionPlan);
        }
    }

    private void ResetCommandRamps()
    {
        rampDurations_ = BoundaryRampDurations.Instantaneous;
        axialRamp_ = CommandRamp.Stationary(topAxialVelocity_);
        angularRamp_ = CommandRamp.Stationary(topAngularVelocity_);
        flowRamp_ = CommandRamp.Stationary(inletFlowRate_);
    }

    public CoupledPerformanceSnapshot GetPerformanceSnapshot()
    {
        lock (sync_)
        {
            return runtime_.Simulation.GetPerformanceSnapshot();
        }
    }

    public bool IsHealthy
    {
        get
        {
            lock (sync_)
            {
                return healthy_;
            }
        }
    }

    public void ReportExecutionFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        lock (sync_)
        {
            healthy_ = false;
            phase_ = "Execution failed";
            status_ = $"VIEWER_EXECUTION_EXCEPTION: {exception.GetType().Name}: {exception.Message}";
        }
    }

    private void UpdateWarmup(CoupledSnapshot snapshot, double step)
    {
        HydraulicTransientSnapshot hydraulics = snapshot.Hydraulics;
        WarmUpStatus warmUpStatus = warmUp_.Observe(
            step,
            new WarmUpObservation(
                snapshot.Mechanics.TopForce,
                snapshot.Mechanics.TopTorque,
                hydraulics.InletPressure,
                hydraulics.InternalPressureAboveBit,
                hydraulics.AnnularPressureAboveBit,
                hydraulics.InternalFaceFlow[0],
                -hydraulics.AnnularFaceFlow[0]));
        warmUpElapsedTime_ = warmUpStatus.ElapsedTime;
        if (!warmUpStatus.Validation.IsValid)
        {
            healthy_ = false;
            phase_ = "Warm-up failed";
            status_ = string.Join(" ", warmUpStatus.Validation.Issues.Select(issue => $"{issue.Code}: {issue.Message}"));
            return;
        }
        if (warmUpStatus.IsComplete)
        {
            snapshot = runtime_.Simulation.RebaseTime();
            phase_ = "Production";
            productionTime_ = 0.0;
            history_.Clear();
            status_ = $"Warm-up sequence completed in {warmUpElapsedTime_:F2} s; all solver clocks and conservation accounts reset to zero for production.";
            AppendBoundarySample(snapshot);
        }
        else
        {
            status_ = $"Warm-up phase {warmUpStatus.Phase}; elapsed {warmUpStatus.ElapsedTime:F2} s; cuttings transport frozen.";
        }
    }

    private WarmUpStateMachine CreateWarmUpStateMachine()
    {
        WarmUpSpecification effective = warmUpSpecification_ with
        {
            EnableMechanicalConditioning = warmUpSpecification_.EnableMechanicalConditioning &&
                mechanicalDynamicsMode_ == MechanicalDynamicsMode.Transient,
            EnableHydraulicConditioning = warmUpSpecification_.EnableHydraulicConditioning &&
                hydraulicDynamicsMode_ != HydraulicDynamicsMode.Disabled
        };
        return new WarmUpStateMachine(
            effective,
            new WarmUpTargets(inletFlowRate_, topAngularVelocity_, topAxialVelocity_));
    }

    private void AppendBoundarySample(CoupledSnapshot snapshot)
    {
        BitRockSnapshot? bit = snapshot.BitRock;
        MechanicalSnapshot mechanics = snapshot.Mechanics;
        HydraulicTransientSnapshot hydraulics = snapshot.Hydraulics;
        IReadOnlyList<double> internalTemperature = hydraulics.InternalCellTemperature ??
            throw new InvalidOperationException("The hydraulic snapshot has no internal-temperature profile.");
        IReadOnlyList<double> annularTemperature = hydraulics.AnnularCellTemperature ??
            throw new InvalidOperationException("The hydraulic snapshot has no annular-temperature profile.");
        double inletTemperature = runtime_.Specification.HeatTransfer?.InletFluidTemperature ??
            runtime_.Specification.Temperatures.Internal.Evaluate(0.0);
        history_.Add(new BoundarySample(
            productionTime_,
            topOfStringElevation_,
            hydraulics.InletPressure,
            runtime_.Case.OutletPressure,
            hydraulics.InternalPressureAboveBit,
            hydraulics.AnnularPressureAboveBit,
            mechanics.TopForce,
            mechanics.BottomForce,
            mechanics.TopTorque,
            mechanics.ElementTorque.Count == 0 ? 0.0 : mechanics.ElementTorque[^1],
            mechanics.AxialConstraintForce,
            hydraulics.InternalFaceFlow[0],
            -hydraulics.AnnularFaceFlow[0],
            mechanics.AxialVelocity[0],
            mechanics.AxialVelocity[^1],
            mechanics.AngularVelocity[0],
            bit?.BitAngularVelocity ?? mechanics.AngularVelocity[^1],
            bit?.WeightOnBit ?? 0.0,
            bit?.TorqueOnBit ?? 0.0,
            bit is { IsOnBottom: true } ? System.Math.Max(0.0, bit.RateOfPenetration) : 0.0,
            hydraulics.PressureBelowBit,
            hydraulics.BottomHolePressure,
            inletTemperature,
            annularTemperature[0],
            internalTemperature[^1],
            annularTemperature[^1],
            hydraulics.InternalLiquidLevelDepth,
            hydraulics.AnnularLiquidLevelDepth,
            hydraulics.CumulativeAnnularAutoFillVolume));
        if (history_.Count > 1200)
        {
            history_.RemoveRange(0, 200);
        }
    }

    private static void ValidateTopOfStringConfiguration(
        double initialElevation,
        double minimumElevation,
        double maximumElevation,
        double standLength,
        ValidationResult validation)
    {
        if (!double.IsFinite(initialElevation) || !double.IsFinite(minimumElevation) ||
            !double.IsFinite(maximumElevation) || minimumElevation > initialElevation ||
            initialElevation > maximumElevation)
        {
            validation.AddError("TOP_STRING_ELEVATION_RANGE",
                "Initial, minimum, and maximum top-of-string elevations must be finite and ordered in m above RTE.");
        }
        if (!double.IsFinite(standLength) || standLength <= 0.0)
        {
            validation.AddError("STAND_LENGTH", "Stand length must be finite and positive in m.");
        }
    }

    private static void ValidateTopOfStringConfiguration(
        double initialElevation,
        double minimumElevation,
        double maximumElevation,
        double standLength,
        bool throwOnError)
    {
        ValidationResult validation = new();
        ValidateTopOfStringConfiguration(
            initialElevation, minimumElevation, maximumElevation, standLength, validation);
        if (throwOnError && !validation.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(initialElevation),
                string.Join(" ", validation.Issues.Select(issue => issue.Message)));
        }
    }

    private static void ValidateSlipConfiguration(
        double untwistSpeedLimit,
        double topTorqueThreshold,
        double rotationalSpeedThreshold,
        double slipTransferAxialSpeed,
        double slipLoadThreshold,
        double slipStabilityDwell,
        ValidationResult validation)
    {
        if (!double.IsFinite(untwistSpeedLimit) || untwistSpeedLimit <= 0.0)
        {
            validation.AddError("UNTWIST_SPEED_LIMIT",
                "Untwist speed limit must be finite and positive in rad/s.");
        }
        if (!double.IsFinite(topTorqueThreshold) || topTorqueThreshold < 0.0)
        {
            validation.AddError("ZERO_TORQUE_THRESHOLD",
                "Top-torque threshold must be finite and nonnegative in N*m.");
        }
        if (!double.IsFinite(rotationalSpeedThreshold) || rotationalSpeedThreshold < 0.0)
        {
            validation.AddError("ZERO_ROTATION_THRESHOLD",
                "Rotational-speed threshold must be finite and nonnegative in rad/s.");
        }
        if (!double.IsFinite(slipTransferAxialSpeed) || slipTransferAxialSpeed <= 0.0)
        {
            validation.AddError("SLIP_TRANSFER_SPEED",
                "Slip-transfer axial speed must be finite and positive in m/s.");
        }
        if (!double.IsFinite(slipLoadThreshold) || slipLoadThreshold < 0.0)
        {
            validation.AddError("SLIP_LOAD_THRESHOLD",
                "Slip-transfer load threshold must be finite and nonnegative in N.");
        }
        if (!double.IsFinite(slipStabilityDwell) || slipStabilityDwell <= 0.0)
        {
            validation.AddError("SLIP_STABILITY_DWELL",
                "Slip and zero-torque stability dwell must be finite and positive in s.");
        }
    }

    private static void ValidateSlipConfiguration(
        double untwistSpeedLimit,
        double topTorqueThreshold,
        double rotationalSpeedThreshold,
        double slipTransferAxialSpeed,
        double slipLoadThreshold,
        double slipStabilityDwell,
        bool throwOnError)
    {
        ValidationResult validation = new();
        ValidateSlipConfiguration(
            untwistSpeedLimit, topTorqueThreshold, rotationalSpeedThreshold,
            slipTransferAxialSpeed, slipLoadThreshold, slipStabilityDwell, validation);
        if (throwOnError && !validation.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(untwistSpeedLimit),
                string.Join(" ", validation.Issues.Select(issue => issue.Message)));
        }
    }

    private sealed record CommandRamp(double Start, double Target, double Duration, double Elapsed)
    {
        public double Current => Duration <= 0.0
            ? Target
            : Start + (Target - Start) * System.Math.Min(1.0, Elapsed / Duration);

        public static CommandRamp Stationary(double value) => new(value, value, 0.0, 0.0);

        public static CommandRamp ToTarget(double current, double target, double duration) =>
            duration <= 0.0 || current == target
                ? Stationary(target)
                : new CommandRamp(current, target, duration, 0.0);

        public CommandRamp Advance(double timeStep) =>
            Duration <= 0.0
                ? this
                : this with { Elapsed = System.Math.Min(Duration, Elapsed + timeStep) };
    }
}

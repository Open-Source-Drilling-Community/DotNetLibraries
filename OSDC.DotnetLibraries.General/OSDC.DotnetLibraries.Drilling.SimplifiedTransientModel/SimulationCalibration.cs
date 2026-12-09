namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel;

public enum CalibrationLifecycleStatus
{
    Proposed,
    Accepted,
    Active,
    Rejected,
    Superseded
}

public sealed record CalibrationIdentity(
    Guid CalibrationId,
    long Revision,
    DateTimeOffset CreatedAt,
    string Label = "")
{
    public static CalibrationIdentity Reference { get; } =
        new(Guid.Empty, 0, DateTimeOffset.UnixEpoch, "Reference");

    public ValidationResult Validate()
    {
        ValidationResult result = new();
        if (Revision < 0)
        {
            result.AddError("CALIBRATION_REVISION", "Calibration revision must be nonnegative.");
        }
        return result;
    }
}

public sealed record CalibrationScope(
    string? WellId = null,
    string? BitId = null,
    string? FormationId = null,
    double? MinimumMeasuredDepth = null,
    double? MaximumMeasuredDepth = null)
{
    public ValidationResult Validate()
    {
        ValidationResult result = new();
        if (MinimumMeasuredDepth is double minimum &&
            (!ValidationNumbers.IsFinite(minimum) || minimum < 0.0))
        {
            result.AddError("CALIBRATION_SCOPE_MINIMUM_DEPTH", "Calibration minimum measured depth must be finite and nonnegative in m.");
        }
        if (MaximumMeasuredDepth is double maximum &&
            (!ValidationNumbers.IsFinite(maximum) || maximum < 0.0 ||
             (MinimumMeasuredDepth is double lowerBound && maximum < lowerBound)))
        {
            result.AddError("CALIBRATION_SCOPE_MAXIMUM_DEPTH", "Calibration maximum measured depth must be finite, nonnegative, and not below its minimum in m.");
        }
        return result;
    }

    public bool Covers(double measuredDepth) =>
        (!MinimumMeasuredDepth.HasValue || measuredDepth >= MinimumMeasuredDepth.Value) &&
        (!MaximumMeasuredDepth.HasValue || measuredDepth <= MaximumMeasuredDepth.Value);
}

public sealed record CalibrationParameterUncertainty(string Parameter, double StandardUncertainty);
public sealed record CalibrationParameterCovariance(string FirstParameter, string SecondParameter, double Covariance);

public sealed record CalibrationUncertainty(
    IReadOnlyList<CalibrationParameterUncertainty> Parameters,
    IReadOnlyList<CalibrationParameterCovariance> Covariances)
{
    public static CalibrationUncertainty Empty { get; } = new(
        Array.Empty<CalibrationParameterUncertainty>(),
        Array.Empty<CalibrationParameterCovariance>());

    public ValidationResult Validate()
    {
        ValidationResult result = new();
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (CalibrationParameterUncertainty parameter in Parameters)
        {
            if (string.IsNullOrWhiteSpace(parameter.Parameter) || !names.Add(parameter.Parameter) ||
                !ValidationNumbers.IsFinite(parameter.StandardUncertainty) || parameter.StandardUncertainty < 0.0)
            {
                result.AddError("CALIBRATION_UNCERTAINTY", "Calibration uncertainties require unique names and finite nonnegative standard uncertainties.");
                break;
            }
        }
        foreach (CalibrationParameterCovariance covariance in Covariances)
        {
            if (string.IsNullOrWhiteSpace(covariance.FirstParameter) ||
                string.IsNullOrWhiteSpace(covariance.SecondParameter) ||
                !ValidationNumbers.IsFinite(covariance.Covariance))
            {
                result.AddError("CALIBRATION_COVARIANCE", "Calibration covariance entries require parameter names and finite values.");
                break;
            }
        }
        return result;
    }
}

public sealed record CalibrationProvenance(
    string Method = "Engineering reference",
    IReadOnlyList<string>? WindowIds = null,
    int AcceptedSampleCount = 0,
    double NormalizedRootMeanSquareResidual = double.NaN)
{
    public IReadOnlyList<string> EffectiveWindowIds => WindowIds ?? Array.Empty<string>();

    public ValidationResult Validate()
    {
        ValidationResult result = new();
        if (AcceptedSampleCount < 0 ||
            (!double.IsNaN(NormalizedRootMeanSquareResidual) &&
             (!ValidationNumbers.IsFinite(NormalizedRootMeanSquareResidual) || NormalizedRootMeanSquareResidual < 0.0)))
        {
            result.AddError("CALIBRATION_PROVENANCE", "Calibration sample count and residual metadata must be nonnegative.");
        }
        return result;
    }
}

public sealed record MechanicalCalibrationParameters(
    double KineticFrictionCoefficient,
    double StaticFrictionCoefficient,
    double StaticVelocityThreshold,
    double StribeckCriticalSlipSpeed,
    double AxialModalDampingRatio,
    double TorsionalModalDampingRatio,
    double HydraulicAxialForceMultiplier = 1.0,
    IReadOnlyList<DrillStringMassCalibrationParameter>? StringMassParameters = null,
    double SurfaceHookLoadPressureArea = 0.0)
{
    public IReadOnlyList<DrillStringMassCalibrationParameter> EffectiveStringMassParameters =>
        StringMassParameters ?? Array.Empty<DrillStringMassCalibrationParameter>();
}

public sealed record DrillStringMassCalibrationParameter(
    string SectionKey,
    double MassPerLengthMultiplier,
    bool IsFrozen,
    int AcceptedWindowCount,
    double StandardUncertainty);

public sealed record HydraulicCalibrationParameters(
    double InternalPressureLossMultiplier,
    double AnnularPressureLossMultiplier,
    double BitPressureLossCoefficient,
    double BhaPressureLossCoefficient = 0.0);

public abstract record BitRockCalibrationParameters(BitRockModelKind ModelKind);

public sealed record MseBitRockCalibrationParameters(
    double KineticFrictionCoefficient,
    double MseToCcsFactor)
    : BitRockCalibrationParameters(BitRockModelKind.Mse);

public sealed record DetournayBitRockCalibrationParameters(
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
    double ViscousFrictionCoefficient)
    : BitRockCalibrationParameters(BitRockModelKind.DetournayStribeck);

/// <summary>
/// One immutable, SI-only set of effective calibration values and its traceability metadata.
/// Dynamic simulator state is deliberately excluded.
/// </summary>
public sealed record SimulationCalibration(
    CalibrationIdentity Identity,
    CalibrationScope Scope,
    MechanicalCalibrationParameters Mechanics,
    HydraulicCalibrationParameters Hydraulics,
    BitRockCalibrationParameters? BitRock,
    FullWellGelOptions? FullWellGel,
    CalibrationUncertainty Uncertainty,
    CalibrationProvenance Provenance)
{
    public static SimulationCalibration FromSpecification(
        SimulationSpecification specification,
        CalibrationIdentity? identity = null)
    {
        ArgumentNullException.ThrowIfNull(specification);
        BitRockCalibrationParameters? bit = specification.BitRock is BitRockSpecification mse
            ? new MseBitRockCalibrationParameters(
                mse.ReferenceSlidingFrictionCoefficient, mse.MseToCcsFactor)
            : specification.DetournayBitRock is DetournayBitRockSpecification detournay
                ? new DetournayBitRockCalibrationParameters(
                    detournay.IntrinsicSpecificEnergy,
                    detournay.CuttingWeightCoefficient,
                    detournay.ContactLengthRate,
                    detournay.CharacteristicContactLength,
                    detournay.ContactStrength,
                    detournay.BitConstant,
                    detournay.StaticFrictionCoefficient,
                    detournay.KineticFrictionCoefficient,
                    detournay.StribeckAngularVelocity,
                    detournay.StribeckExponent,
                    detournay.ViscousFrictionCoefficient)
                : null;
        return new SimulationCalibration(
            identity ?? CalibrationIdentity.Reference,
            new CalibrationScope(),
            new MechanicalCalibrationParameters(
                specification.Mechanics.CoulombFrictionCoefficient,
                specification.Mechanics.StaticFrictionCoefficient,
                specification.Mechanics.StaticVelocityThreshold,
                specification.Mechanics.StribeckCriticalSlipSpeed,
                specification.Mechanics.AxialModalDampingRatio,
                specification.Mechanics.TorsionalModalDampingRatio,
                specification.Calibration?.Mechanics.HydraulicAxialForceMultiplier ?? 1.0,
                specification.Calibration?.Mechanics.EffectiveStringMassParameters,
                specification.Calibration?.Mechanics.SurfaceHookLoadPressureArea ?? 0.0),
            new HydraulicCalibrationParameters(
                specification.Hydraulics.InternalFrictionMultiplier,
                specification.Hydraulics.AnnularFrictionMultiplier,
                specification.Hydraulics.BitPressureLossCoefficient,
                specification.Hydraulics.BhaPressureLossCoefficient),
            bit,
            specification.Hydraulics.FullWellGel,
            CalibrationUncertainty.Empty,
            new CalibrationProvenance());
    }

    public ValidationResult Validate(SimulationSpecification reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ValidationResult result = Identity.Validate();
        result.Merge(Scope.Validate());
        result.Merge(Uncertainty?.Validate() ?? Error("CALIBRATION_UNCERTAINTY", "Calibration uncertainty metadata is required."));
        result.Merge(Provenance?.Validate() ?? Error("CALIBRATION_PROVENANCE", "Calibration provenance metadata is required."));
        if (Mechanics == null || Hydraulics == null)
        {
            result.AddError("CALIBRATION_REQUIRED_GROUP", "Mechanical and hydraulic calibration groups are required.");
            return result;
        }
        MechanicalOptions mechanical = reference.Mechanics with
        {
            CoulombFrictionCoefficient = Mechanics.KineticFrictionCoefficient,
            StaticFrictionCoefficient = Mechanics.StaticFrictionCoefficient,
            StaticVelocityThreshold = Mechanics.StaticVelocityThreshold,
            StribeckCriticalSlipSpeed = Mechanics.StribeckCriticalSlipSpeed,
            AxialModalDampingRatio = Mechanics.AxialModalDampingRatio,
            TorsionalModalDampingRatio = Mechanics.TorsionalModalDampingRatio
        };
        result.Merge(mechanical.Validate());
        if (!ValidationNumbers.IsFinite(Mechanics.HydraulicAxialForceMultiplier) ||
            Mechanics.HydraulicAxialForceMultiplier < 0.0)
        {
            result.AddError("CALIBRATION_HYDRAULIC_FORCE", "The hydraulic axial-force multiplier must be finite and nonnegative.");
        }
        if (!ValidationNumbers.IsFinite(Mechanics.SurfaceHookLoadPressureArea) ||
            Mechanics.SurfaceHookLoadPressureArea < 0.0)
        {
            result.AddError("CALIBRATION_SURFACE_PRESSURE_AREA",
                "The effective surface hook-load pressure area must be finite and nonnegative in m2.");
        }
        HashSet<string> massKeys = new(StringComparer.Ordinal);
        foreach (DrillStringMassCalibrationParameter parameter in Mechanics.EffectiveStringMassParameters)
        {
            if (string.IsNullOrWhiteSpace(parameter.SectionKey) || !massKeys.Add(parameter.SectionKey) ||
                !ValidationNumbers.IsFinite(parameter.MassPerLengthMultiplier) ||
                parameter.MassPerLengthMultiplier <= 0.0 || parameter.AcceptedWindowCount < 0 ||
                !ValidationNumbers.IsFinite(parameter.StandardUncertainty) || parameter.StandardUncertainty < 0.0)
            {
                result.AddError("CALIBRATION_STRING_MASS",
                    "String-mass calibration requires unique nonempty section keys, positive finite multipliers, nonnegative sample counts, and finite nonnegative uncertainty.");
                break;
            }
        }
        HydraulicOptions hydraulic = reference.Hydraulics with
        {
            InternalFrictionMultiplier = Hydraulics.InternalPressureLossMultiplier,
            AnnularFrictionMultiplier = Hydraulics.AnnularPressureLossMultiplier,
            BitPressureLossCoefficient = Hydraulics.BitPressureLossCoefficient,
            BhaPressureLossCoefficient = Hydraulics.BhaPressureLossCoefficient,
            FullWellGel = FullWellGel
        };
        result.Merge(hydraulic.Validate());
        if (reference.ConfiguredBitRockModelKind is BitRockModelKind requiredKind)
        {
            if (BitRock == null || BitRock.ModelKind != requiredKind)
            {
                result.AddError("CALIBRATION_BIT_MODEL", "Calibration bit-rock parameters must match the configured simulator bit-rock model.");
            }
            else if (BitRock is MseBitRockCalibrationParameters mse)
            {
                if (!ValidationNumbers.IsFinite(mse.KineticFrictionCoefficient) || mse.KineticFrictionCoefficient < 0.0 ||
                    !ValidationNumbers.IsFinite(mse.MseToCcsFactor) || mse.MseToCcsFactor <= 0.0)
                {
                    result.AddError("CALIBRATION_MSE", "MSE friction must be nonnegative and its MSE-to-CCS factor positive.");
                }
            }
            else if (BitRock is DetournayBitRockCalibrationParameters detournay)
            {
                DetournayBitRockSpecification effective = ApplyDetournay(reference.DetournayBitRock!, detournay);
                result.Merge(effective.Validate());
            }
        }
        else if (BitRock != null)
        {
            result.AddError("CALIBRATION_BIT_MODEL", "Bit-rock calibration parameters were supplied while bit-rock interaction is disabled.");
        }
        return result;
    }

    public SimulationSpecification ApplyTo(SimulationSpecification reference)
    {
        ValidationResult validation = Validate(reference);
        if (!validation.IsValid)
        {
            throw new ArgumentException(string.Join(" ", validation.Issues.Select(issue => issue.Message)), nameof(reference));
        }
        MechanicalOptions mechanics = reference.Mechanics with
        {
            CoulombFrictionCoefficient = Mechanics.KineticFrictionCoefficient,
            StaticFrictionCoefficient = Mechanics.StaticFrictionCoefficient,
            StaticVelocityThreshold = Mechanics.StaticVelocityThreshold,
            StribeckCriticalSlipSpeed = Mechanics.StribeckCriticalSlipSpeed,
            AxialModalDampingRatio = Mechanics.AxialModalDampingRatio,
            TorsionalModalDampingRatio = Mechanics.TorsionalModalDampingRatio
        };
        HydraulicOptions hydraulics = reference.Hydraulics with
        {
            InternalFrictionMultiplier = Hydraulics.InternalPressureLossMultiplier,
            AnnularFrictionMultiplier = Hydraulics.AnnularPressureLossMultiplier,
            BitPressureLossCoefficient = Hydraulics.BitPressureLossCoefficient,
            BhaPressureLossCoefficient = Hydraulics.BhaPressureLossCoefficient,
            FullWellGel = FullWellGel
        };
        BitRockSpecification? mse = reference.BitRock;
        if (mse != null && BitRock is MseBitRockCalibrationParameters mseCalibration)
        {
            mse = mse with
            {
                ReferenceSlidingFrictionCoefficient = mseCalibration.KineticFrictionCoefficient,
                MseToCcsFactor = mseCalibration.MseToCcsFactor
            };
        }
        DetournayBitRockSpecification? detournay = reference.DetournayBitRock;
        if (detournay != null && BitRock is DetournayBitRockCalibrationParameters detournayCalibration)
        {
            detournay = ApplyDetournay(detournay, detournayCalibration);
        }
        IReadOnlyList<DrillStringSection> calibratedString = ApplyStringMass(reference);
        return new SimulationSpecification(
            reference.Initialization, reference.Grid, calibratedString,
            reference.WellboreSections, reference.Trajectory, reference.Temperatures,
            reference.Pvt, reference.Rheology, reference.OperatingRange,
            mechanics, hydraulics, mse, reference.Cuttings, detournay,
            reference.FloatValve, reference.HeatTransfer, reference.MudPropertyVariation, this,
            reference.LedgeIncident,
            reference.BoreholeWashout,
            reference.BoreholeCollapse);
    }

    private IReadOnlyList<DrillStringSection> ApplyStringMass(SimulationSpecification reference)
    {
        IReadOnlyDictionary<string, double> previous = reference.Calibration?.Mechanics
            .EffectiveStringMassParameters
            .ToDictionary(parameter => parameter.SectionKey,
                parameter => parameter.MassPerLengthMultiplier, StringComparer.Ordinal)
            ?? new Dictionary<string, double>(StringComparer.Ordinal);
        IReadOnlyDictionary<string, double> requested = Mechanics.EffectiveStringMassParameters
            .ToDictionary(parameter => parameter.SectionKey,
                parameter => parameter.MassPerLengthMultiplier, StringComparer.Ordinal);
        return Array.AsReadOnly(reference.DrillStringSections.Select(section =>
        {
            if (string.IsNullOrWhiteSpace(section.CalibrationKey))
            {
                return section;
            }
            double previousFactor = previous.TryGetValue(section.CalibrationKey, out double oldFactor)
                ? oldFactor
                : 1.0;
            double requestedFactor = requested.TryGetValue(section.CalibrationKey, out double newFactor)
                ? newFactor
                : 1.0;
            double ratio = requestedFactor / previousFactor;
            return section with
            {
                DistributedMass = section.DistributedMass * ratio,
                DistributedMassMomentOfInertia = section.DistributedMassMomentOfInertia * ratio
            };
        }).ToArray());
    }

    private static DetournayBitRockSpecification ApplyDetournay(
        DetournayBitRockSpecification reference,
        DetournayBitRockCalibrationParameters calibration) => reference with
        {
            IntrinsicSpecificEnergy = calibration.IntrinsicSpecificEnergy,
            CuttingWeightCoefficient = calibration.CuttingWeightCoefficient,
            ContactLengthRate = calibration.ContactLengthRate,
            CharacteristicContactLength = calibration.CharacteristicContactLength,
            ContactStrength = calibration.ContactStrength,
            BitConstant = calibration.BitConstant,
            StaticFrictionCoefficient = calibration.StaticFrictionCoefficient,
            KineticFrictionCoefficient = calibration.KineticFrictionCoefficient,
            StribeckAngularVelocity = calibration.StribeckAngularVelocity,
            StribeckExponent = calibration.StribeckExponent,
            ViscousFrictionCoefficient = calibration.ViscousFrictionCoefficient
        };

    private static ValidationResult Error(string code, string message)
    {
        ValidationResult result = new();
        result.AddError(code, message);
        return result;
    }
}

public sealed record ManagedCalibration(
    SimulationCalibration Calibration,
    CalibrationLifecycleStatus Status,
    DateTimeOffset StatusChangedAt,
    string? Note = null);

/// <summary>Thread-safe lifecycle and active-version management for immutable calibrations.</summary>
public sealed class SimulationCalibrationManager
{
    private readonly object gate_ = new();
    private readonly SimulationSpecification reference_;
    private readonly List<ManagedCalibration> versions_ = new();

    public SimulationCalibrationManager(SimulationSpecification reference)
    {
        reference_ = reference ?? throw new ArgumentNullException(nameof(reference));
        SimulationCalibration initial = reference.Calibration ?? SimulationCalibration.FromSpecification(reference);
        ValidationResult validation = initial.Validate(reference);
        if (!validation.IsValid)
        {
            throw new ArgumentException(string.Join(" ", validation.Issues.Select(issue => issue.Message)), nameof(reference));
        }
        versions_.Add(new ManagedCalibration(initial, CalibrationLifecycleStatus.Active, DateTimeOffset.UtcNow));
    }

    public SimulationCalibration ActiveCalibration
    {
        get
        {
            lock (gate_)
            {
                return versions_.Last(version => version.Status == CalibrationLifecycleStatus.Active).Calibration;
            }
        }
    }

    public IReadOnlyList<ManagedCalibration> History
    {
        get
        {
            lock (gate_)
            {
                return Array.AsReadOnly(versions_.ToArray());
            }
        }
    }

    public ValidationResult RegisterProposed(SimulationCalibration calibration, string? note = null)
    {
        ArgumentNullException.ThrowIfNull(calibration);
        ValidationResult validation = calibration.Validate(reference_);
        lock (gate_)
        {
            if (versions_.Any(version => version.Calibration.Identity == calibration.Identity))
            {
                validation.AddError("CALIBRATION_DUPLICATE", "This calibration identity and revision are already registered.");
            }
            long latestRevision = versions_
                .Where(version => version.Calibration.Identity.CalibrationId == calibration.Identity.CalibrationId)
                .Select(version => version.Calibration.Identity.Revision)
                .DefaultIfEmpty(-1)
                .Max();
            if (calibration.Identity.Revision <= latestRevision)
            {
                validation.AddError("CALIBRATION_REVISION_ORDER", "A new calibration revision must be greater than every registered revision with the same ID.");
            }
            if (validation.IsValid)
            {
                versions_.Add(new ManagedCalibration(calibration, CalibrationLifecycleStatus.Proposed, DateTimeOffset.UtcNow, note));
            }
        }
        return validation;
    }

    public ValidationResult SetStatus(CalibrationIdentity identity, CalibrationLifecycleStatus status, string? note = null)
    {
        ValidationResult validation = new();
        lock (gate_)
        {
            int index = versions_.FindIndex(version => version.Calibration.Identity == identity);
            if (index < 0)
            {
                validation.AddError("CALIBRATION_NOT_FOUND", "The requested calibration version is not registered.");
                return validation;
            }
            CalibrationLifecycleStatus current = versions_[index].Status;
            bool allowed = (current, status) switch
            {
                (CalibrationLifecycleStatus.Proposed, CalibrationLifecycleStatus.Accepted) => true,
                (CalibrationLifecycleStatus.Proposed, CalibrationLifecycleStatus.Rejected) => true,
                (CalibrationLifecycleStatus.Accepted, CalibrationLifecycleStatus.Rejected) => true,
                (CalibrationLifecycleStatus.Accepted, CalibrationLifecycleStatus.Active) => true,
                (CalibrationLifecycleStatus.Active, CalibrationLifecycleStatus.Superseded) => true,
                _ => current == status
            };
            if (!allowed)
            {
                validation.AddError("CALIBRATION_STATUS_TRANSITION", $"Calibration cannot transition from {current} to {status}.");
                return validation;
            }
            if (status == CalibrationLifecycleStatus.Active)
            {
                int active = versions_.FindIndex(version => version.Status == CalibrationLifecycleStatus.Active);
                if (active >= 0)
                {
                    versions_[active] = versions_[active] with
                    {
                        Status = CalibrationLifecycleStatus.Superseded,
                        StatusChangedAt = DateTimeOffset.UtcNow
                    };
                }
            }
            versions_[index] = versions_[index] with
            {
                Status = status,
                StatusChangedAt = DateTimeOffset.UtcNow,
                Note = note ?? versions_[index].Note
            };
        }
        return validation;
    }

    public SimulationSpecification BuildActiveSpecification() => ActiveCalibration.ApplyTo(reference_);
}

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel;

/// <summary>
/// One inlet mud-property observation. Density is kg/m3, pressure Pa, temperature K,
/// consistency Pa.s^n, yield stress Pa, and the flow index is dimensionless.
/// </summary>
public sealed record InletMudPropertyMeasurement(
    double Pressure,
    double Temperature,
    double Density,
    double ConsistencyIndex,
    double FlowIndex,
    double YieldStress = 0.0);

/// <summary>
/// Compact correction to the mud-report reference. PvtBlend is an incremental replacement
/// of reference mud by HGS/barite; rheology corrections retain the reference p,T dependence.
/// These coordinates are linear for conservative transport and mixing.
/// </summary>
public readonly record struct MudPropertyCorrection(
    double PvtBlend,
    double LogConsistencyMultiplier,
    double FlowIndexLogitShift,
    double LogYieldStressMultiplier)
{
    public static MudPropertyCorrection Reference => new(0.0, 0.0, 0.0, 0.0);

    public bool IsReference =>
        PvtBlend == 0.0 &&
        LogConsistencyMultiplier == 0.0 &&
        FlowIndexLogitShift == 0.0 &&
        LogYieldStressMultiplier == 0.0;

    public static MudPropertyCorrection FromMeasurement(
        BulkMudPvtModel referencePvt,
        PowerLawRheologyModel referenceRheology,
        BulkMudPvtModel highGravitySolidPvt,
        InletMudPropertyMeasurement measurement,
        double maximumAbsolutePvtBlend = 0.10)
    {
        ArgumentNullException.ThrowIfNull(referencePvt);
        ArgumentNullException.ThrowIfNull(referenceRheology);
        ArgumentNullException.ThrowIfNull(highGravitySolidPvt);
        ArgumentNullException.ThrowIfNull(measurement);
        if (!ValidationNumbers.IsFinite(measurement.Pressure) || measurement.Pressure < 0.0 ||
            !ValidationNumbers.IsFinite(measurement.Temperature) || measurement.Temperature <= 0.0 ||
            !ValidationNumbers.IsFinite(measurement.Density) || measurement.Density <= 0.0 ||
            !ValidationNumbers.IsFinite(measurement.ConsistencyIndex) || measurement.ConsistencyIndex <= 0.0 ||
            !ValidationNumbers.IsFinite(measurement.FlowIndex) || measurement.FlowIndex <= 0.0 || measurement.FlowIndex > 1.0 ||
            !ValidationNumbers.IsFinite(measurement.YieldStress) || measurement.YieldStress < 0.0 ||
            !ValidationNumbers.IsFinite(maximumAbsolutePvtBlend) || maximumAbsolutePvtBlend <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(measurement), "The inlet mud observation must contain physically valid finite SI values.");
        }

        double referenceDensity = referencePvt.Density(measurement.Pressure, measurement.Temperature);
        double hgsDensity = highGravitySolidPvt.Density(measurement.Pressure, measurement.Temperature);
        double densityContrast = hgsDensity - referenceDensity;
        if (!ValidationNumbers.IsFinite(densityContrast) || System.Math.Abs(densityContrast) <= 1.0e-12)
        {
            throw new ArgumentException("The HGS/barite and reference mud must have different density at the measurement condition.", nameof(highGravitySolidPvt));
        }
        double blend = (measurement.Density - referenceDensity) / densityContrast;
        if (System.Math.Abs(blend) > maximumAbsolutePvtBlend)
        {
            throw new ArgumentOutOfRangeException(nameof(measurement),
                $"The inferred HGS/barite correction {blend:R} exceeds the configured small-variation limit {maximumAbsolutePvtBlend:R}.");
        }

        PowerLawProperties reference = referenceRheology.Evaluate(
            measurement.Pressure, measurement.Temperature, referenceRheology.MinimumShearRate);
        double logConsistency = System.Math.Log(measurement.ConsistencyIndex / reference.ConsistencyIndex);
        double flowShift = Logit(measurement.FlowIndex) - Logit(reference.FlowIndex);
        double logYield = measurement.YieldStress == 0.0 && reference.YieldStress == 0.0
            ? 0.0
            : reference.YieldStress > 0.0 && measurement.YieldStress > 0.0
                ? System.Math.Log(measurement.YieldStress / reference.YieldStress)
                : throw new ArgumentException("A zero reference yield stress cannot be corrected to a positive measured yield stress without selecting Herschel-Bulkley rheology.", nameof(measurement));
        return new MudPropertyCorrection(blend, logConsistency, flowShift, logYield);
    }

    public BulkMudPvtModel ApplyPvt(BulkMudPvtModel reference, BulkMudPvtModel highGravitySolid) =>
        reference.Blend(highGravitySolid, PvtBlend);

    public PowerLawProperties EvaluateRheology(
        PowerLawRheologyModel reference,
        double pressure,
        double temperature,
        double shearRate,
        double excessGelStrength = 0.0)
    {
        PowerLawProperties basis = reference.Evaluate(pressure, temperature, shearRate);
        double consistency = basis.ConsistencyIndex * System.Math.Exp(LogConsistencyMultiplier);
        double index = Logistic(Logit(basis.FlowIndex) + FlowIndexLogitShift);
        double yield = basis.YieldStress * System.Math.Exp(LogYieldStressMultiplier) +
            System.Math.Max(0.0, excessGelStrength);
        double absoluteRate = System.Math.Abs(shearRate);
        double regularizedRate = System.Math.Max(absoluteRate, reference.MinimumShearRate);
        double viscosity = yield / regularizedRate + consistency * System.Math.Pow(regularizedRate, index - 1.0);
        double stress = absoluteRate == 0.0
            ? 0.0
            : System.Math.Sign(shearRate) * (yield + consistency * System.Math.Pow(absoluteRate, index));
        return new PowerLawProperties(consistency, index, viscosity, stress, yield);
    }

    private static double Logit(double value)
    {
        const double epsilon = 1.0e-9;
        double bounded = System.Math.Clamp(value, epsilon, 1.0 - epsilon);
        return System.Math.Log(bounded / (1.0 - bounded));
    }

    private static double Logistic(double value) =>
        value >= 0.0
            ? 1.0 / (1.0 + System.Math.Exp(-value))
            : System.Math.Exp(value) / (1.0 + System.Math.Exp(value));
}

/// <summary>Reference HGS/barite PVT used to reconcile small inlet mud-property variations.</summary>
public sealed record MudPropertyVariationOptions(
    BulkMudPvtModel HighGravitySolidPvt,
    double MaximumAbsolutePvtBlend = 0.10)
{
    public ValidationResult Validate(PressureTemperatureRange range)
    {
        ValidationResult result = HighGravitySolidPvt?.Validate(range) ?? new ValidationResult();
        if (HighGravitySolidPvt == null)
        {
            result.AddError("MUD_VARIATION_HGS_PVT", "An HGS/barite PVT model is required for inlet-property variation.");
        }
        if (!ValidationNumbers.IsFinite(MaximumAbsolutePvtBlend) || MaximumAbsolutePvtBlend <= 0.0 || MaximumAbsolutePvtBlend >= 1.0)
        {
            result.AddError("MUD_VARIATION_BLEND_LIMIT", "The maximum absolute HGS/barite blend correction must be in (0, 1).");
        }
        return result;
    }
}

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    public enum ChienReynoldsRangePolicy
    {
        Reject,
        ClampDragCoefficient
    }

    public enum CuttingsDepositionCorrelation
    {
        Larsen,
        LarsenJalukarBassal
    }

    public enum CuttingsTransportMode
    {
        Transient,
        SteadyNoSlip,
        SteadySlip,
        NoCuttings
    }

    /// <summary>
    /// SI cuttings configuration. Density is kg/m3, diameter is m, relaxation times are s.
    /// </summary>
    public sealed record CuttingsTransportSpecification(
        double SolidDensity,
        double RepresentativeDiameter,
        double Sphericity,
        double BedPackingFraction,
        double DepositionRelaxationTime,
        double ErosionRelaxationTime,
        double MaximumBedAreaFraction,
        double GenerationFactor,
        ChienReynoldsRangePolicy ReynoldsRangePolicy = ChienReynoldsRangePolicy.ClampDragCoefficient,
        double MaximumCourantNumber = 0.8,
        int MaximumSubsteps = 100000,
        double RelativeSolidVolumeResidualTolerance = 1.0e-10,
        double CorrelationRefreshInterval = 0.0,
        CuttingsDepositionCorrelation DepositionCorrelation = CuttingsDepositionCorrelation.LarsenJalukarBassal,
        CuttingsTransportMode TransportMode = CuttingsTransportMode.Transient)
    {
        public static CuttingsTransportSpecification Default { get; } = new(
            2650.0, 0.005, 0.8, 0.60, 30.0, 30.0, 0.80, 1.0);

        public ValidationResult Validate()
        {
            ValidationResult result = new();
            if (!ValidationNumbers.IsFinite(SolidDensity) || SolidDensity <= 0.0 ||
                !ValidationNumbers.IsFinite(RepresentativeDiameter) || RepresentativeDiameter <= 0.0 ||
                !ValidationNumbers.IsFinite(Sphericity) || Sphericity < 0.2 || Sphericity > 1.0)
            {
                result.AddError("CUTTINGS_PARTICLE_PROPERTIES", "Cuttings density and diameter must be positive SI values and Chien sphericity must be in [0.2, 1].");
            }
            if (!ValidationNumbers.IsFinite(BedPackingFraction) || BedPackingFraction <= 0.0 || BedPackingFraction > 1.0 ||
                !ValidationNumbers.IsFinite(DepositionRelaxationTime) || DepositionRelaxationTime <= 0.0 ||
                !ValidationNumbers.IsFinite(ErosionRelaxationTime) || ErosionRelaxationTime <= 0.0 ||
                !ValidationNumbers.IsFinite(MaximumBedAreaFraction) || MaximumBedAreaFraction <= 0.0 || MaximumBedAreaFraction >= 1.0 ||
                !ValidationNumbers.IsFinite(GenerationFactor) || GenerationFactor < 0.0)
            {
                result.AddError("CUTTINGS_BED_PROPERTIES", "Packing, relaxation, maximum bed area, and generation factor must be physically admissible.");
            }
            if (!Enum.IsDefined(ReynoldsRangePolicy) || !Enum.IsDefined(DepositionCorrelation) || !Enum.IsDefined(TransportMode) ||
                !ValidationNumbers.IsFinite(MaximumCourantNumber) || MaximumCourantNumber <= 0.0 || MaximumCourantNumber > 1.0 ||
                MaximumSubsteps <= 0 ||
                !ValidationNumbers.IsFinite(RelativeSolidVolumeResidualTolerance) || RelativeSolidVolumeResidualTolerance <= 0.0 ||
                !ValidationNumbers.IsFinite(CorrelationRefreshInterval) || CorrelationRefreshInterval < 0.0)
            {
                result.AddError("CUTTINGS_NUMERICAL_OPTIONS", "Cuttings transport and correlation choices, Courant number, substep limit, residual tolerance, and correlation refresh interval are invalid.");
            }
            return result;
        }
    }

    public sealed record ChienSlipVelocityResult(
        double SlipVelocity,
        double RawParticleReynoldsNumber,
        double EffectiveParticleReynoldsNumber,
        double DragCoefficient,
        double EffectiveViscosity,
        double SettlingShearRate,
        ValidationResult Validation)
    {
        public bool IsSuccess => Validation.IsValid;
    }

    /// <summary>
    /// Chien terminal settling velocity for an irregular particle. All arguments and results are SI.
    /// </summary>
    public static class ChienSlipVelocity
    {
        public const double MinimumValidatedReynoldsNumber = 0.001;
        public const double MaximumValidatedReynoldsNumber = 10000.0;

        public static ChienSlipVelocityResult Calculate(
            double fluidDensity,
            double solidDensity,
            double particleDiameter,
            double sphericity,
            double consistencyIndex,
            double flowIndex,
            double minimumShearRate,
            double gravity = 9.80665,
            ChienReynoldsRangePolicy rangePolicy = ChienReynoldsRangePolicy.ClampDragCoefficient,
            double yieldStress = 0.0)
        {
            ValidationResult validation = new();
            if (!ValidationNumbers.IsFinite(fluidDensity) || fluidDensity <= 0.0 ||
                !ValidationNumbers.IsFinite(solidDensity) || solidDensity <= 0.0 ||
                !ValidationNumbers.IsFinite(particleDiameter) || particleDiameter <= 0.0 ||
                !ValidationNumbers.IsFinite(sphericity) || sphericity < 0.2 || sphericity > 1.0 ||
                !ValidationNumbers.IsFinite(consistencyIndex) || consistencyIndex <= 0.0 ||
                !ValidationNumbers.IsFinite(flowIndex) || flowIndex <= 0.0 || flowIndex > 1.0 ||
                !ValidationNumbers.IsFinite(yieldStress) || yieldStress < 0.0 ||
                !ValidationNumbers.IsFinite(minimumShearRate) || minimumShearRate <= 0.0 ||
                !ValidationNumbers.IsFinite(gravity) || gravity <= 0.0 || !Enum.IsDefined(rangePolicy))
            {
                validation.AddError("CHIEN_INPUT", "Chien inputs must be finite and physically admissible in SI units.");
                return Invalid(validation);
            }
            if (solidDensity <= fluidDensity)
            {
                validation.AddWarning("CHIEN_NONSETTLING_DENSITY", "Particle density does not exceed fluid density; downward settling velocity is zero.");
                double viscosity = yieldStress / minimumShearRate +
                    consistencyIndex * System.Math.Pow(minimumShearRate, flowIndex - 1.0);
                return new ChienSlipVelocityResult(0.0, 0.0, MinimumValidatedReynoldsNumber,
                    30.0 / MinimumValidatedReynoldsNumber + TurbulentDrag(sphericity),
                    viscosity, 0.0, validation);
            }

            double rawVelocity = Solve(false);
            ChienState raw = Evaluate(rawVelocity, false);
            bool outside = raw.ReynoldsNumber < MinimumValidatedReynoldsNumber ||
                raw.ReynoldsNumber > MaximumValidatedReynoldsNumber;
            if (outside && rangePolicy == ChienReynoldsRangePolicy.Reject)
            {
                validation.AddError("CHIEN_REYNOLDS_RANGE", $"Particle Reynolds number {raw.ReynoldsNumber:R} is outside Chien's validated [0.001, 10000] range.");
                return Result(rawVelocity, raw, validation);
            }
            if (outside)
            {
                validation.AddWarning("CHIEN_REYNOLDS_CLAMP", $"Particle Reynolds number {raw.ReynoldsNumber:R} is outside Chien's validated range; the drag correlation uses the nearest validated Reynolds number.");
                double clampedVelocity = Solve(true);
                return Result(clampedVelocity, Evaluate(clampedVelocity, true), validation);
            }
            return Result(rawVelocity, raw, validation);

            double Solve(bool clampReynolds)
            {
                double lower = 0.0;
                double upper = System.Math.Sqrt(
                    4.0 * gravity * particleDiameter * (solidDensity - fluidDensity) /
                    (3.0 * fluidDensity * TurbulentDrag(sphericity)));
                while (Residual(upper, clampReynolds) < 0.0 && upper < 1.0e6)
                {
                    upper *= 2.0;
                }
                for (int iteration = 0; iteration < 80; iteration++)
                {
                    double middle = 0.5 * (lower + upper);
                    if (Residual(middle, clampReynolds) < 0.0)
                    {
                        lower = middle;
                    }
                    else
                    {
                        upper = middle;
                    }
                }
                return 0.5 * (lower + upper);
            }

            double Residual(double velocity, bool clampReynolds)
            {
                ChienState state = Evaluate(velocity, clampReynolds);
                double dragPerParticleVolume = 0.75 * state.DragCoefficient * fluidDensity *
                    velocity * velocity / particleDiameter;
                return dragPerParticleVolume - (solidDensity - fluidDensity) * gravity;
            }

            ChienState Evaluate(double velocity, bool clampReynolds)
            {
                double shearRate = velocity / particleDiameter;
                double regularizedRate = System.Math.Max(shearRate, minimumShearRate);
                double viscosity = yieldStress / regularizedRate +
                    consistencyIndex * System.Math.Pow(regularizedRate, flowIndex - 1.0);
                double reynolds = fluidDensity * velocity * particleDiameter / viscosity;
                double effectiveReynolds = clampReynolds
                    ? System.Math.Clamp(reynolds, MinimumValidatedReynoldsNumber, MaximumValidatedReynoldsNumber)
                    : reynolds;
                double drag = effectiveReynolds > 0.0
                    ? 30.0 / effectiveReynolds + TurbulentDrag(sphericity)
                    : double.PositiveInfinity;
                return new ChienState(reynolds, effectiveReynolds, drag, viscosity, shearRate);
            }
        }

        private static double TurbulentDrag(double sphericity) => 67.289 * System.Math.Exp(-5.030 * sphericity);

        private static ChienSlipVelocityResult Result(double velocity, ChienState state, ValidationResult validation) => new(
            velocity, state.ReynoldsNumber, state.EffectiveReynoldsNumber, state.DragCoefficient,
            state.EffectiveViscosity, state.ShearRate, validation);

        private static ChienSlipVelocityResult Invalid(ValidationResult validation) => new(
            double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, validation);

        private sealed record ChienState(
            double ReynoldsNumber,
            double EffectiveReynoldsNumber,
            double DragCoefficient,
            double EffectiveViscosity,
            double ShearRate);
    }

    public sealed record LarsenTransportCapacityResult(
        double InclinationBlendWeight,
        double CriticalSuspendedConcentration,
        double CuttingsTransportVelocity,
        double EquivalentSlipVelocity,
        double CriticalFluidVelocity,
        double CriticalFlowRate,
        double EquilibriumBedArea,
        double ApparentViscosity,
        ValidationResult Validation,
        double JalukarCriticalVelocityMultiplier = 1.0,
        double BassalRemainingCuttingsMultiplier = 1.0)
    {
        public bool IsSuccess => Validation.IsValid;
    }

    /// <summary>
    /// Larsen high-angle critical-transport and subcritical equilibrium-bed correlations.
    /// Published customary-unit correlations are converted at this boundary; the public API is SI.
    /// </summary>
    public static class LarsenTransportCapacity
    {
        public const double MinimumFullModelInclination = 0.9599310885968813;
        public const double ZeroBedInclination = 0.6108652381980153;

        public static LarsenTransportCapacityResult Calculate(
            double rateOfPenetration,
            double operatingFlowRate,
            double holeDiameter,
            double pipeDiameter,
            double particleDiameter,
            double fluidDensity,
            double consistencyIndex,
            double flowIndex,
            double minimumShearRate,
            double inclination,
            double maximumBedAreaFraction,
            double yieldStress = 0.0,
            double pipeAngularVelocity = 0.0,
            bool includeJalukarBassal = false)
        {
            ValidationResult validation = new();
            if (!ValidationNumbers.IsFinite(rateOfPenetration) || rateOfPenetration < 0.0 ||
                !ValidationNumbers.IsFinite(operatingFlowRate) || operatingFlowRate < 0.0 ||
                !ValidationNumbers.IsFinite(holeDiameter) || holeDiameter <= 0.0 ||
                !ValidationNumbers.IsFinite(pipeDiameter) || pipeDiameter <= 0.0 || pipeDiameter >= holeDiameter ||
                !ValidationNumbers.IsFinite(particleDiameter) || particleDiameter <= 0.0 ||
                !ValidationNumbers.IsFinite(fluidDensity) || fluidDensity <= 0.0 ||
                !ValidationNumbers.IsFinite(consistencyIndex) || consistencyIndex <= 0.0 ||
                !ValidationNumbers.IsFinite(flowIndex) || flowIndex <= 0.0 || flowIndex > 1.0 ||
                !ValidationNumbers.IsFinite(yieldStress) || yieldStress < 0.0 ||
                !ValidationNumbers.IsFinite(minimumShearRate) || minimumShearRate <= 0.0 ||
                !ValidationNumbers.IsFinite(inclination) || inclination < 0.0 || inclination > System.Math.PI ||
                !ValidationNumbers.IsFinite(maximumBedAreaFraction) || maximumBedAreaFraction <= 0.0 || maximumBedAreaFraction >= 1.0 ||
                !ValidationNumbers.IsFinite(pipeAngularVelocity))
            {
                validation.AddError("LARSEN_INPUT", "Larsen inputs must be finite and physically admissible in SI units.");
                return Invalid(validation);
            }

            double blend = System.Math.Clamp(
                (inclination - ZeroBedInclination) /
                (MinimumFullModelInclination - ZeroBedInclination), 0.0, 1.0);
            double annularArea = System.Math.PI *
                (holeDiameter * holeDiameter - pipeDiameter * pipeDiameter) / 4.0;
            double holeArea = System.Math.PI * holeDiameter * holeDiameter / 4.0;
            double ropFeetPerHour = rateOfPenetration * 3600.0 / 0.3048;
            double rawConcentration = (0.01778 * ropFeetPerHour + 0.505) / 100.0;
            double concentration = System.Math.Clamp(rawConcentration, 1.0e-8, 0.95);
            double cuttingsVelocity = holeArea * rateOfPenetration / (annularArea * concentration);

            double angleDegrees = System.Math.Clamp(inclination * 180.0 / System.Math.PI, 55.0, 90.0);
            double angleCorrection = 0.0342 * angleDegrees -
                0.000233 * angleDegrees * angleDegrees - 0.213;
            double diameterInches = particleDiameter / 0.0254;
            double sizeCorrection = System.Math.Max(0.0, -1.04 * diameterInches + 1.286);
            double mudWeightPoundsPerGallon = fluidDensity / 119.826427316;
            double mudWeightCorrection = mudWeightPoundsPerGallon > 8.7
                ? System.Math.Max(0.0, 1.0 - 0.0333 * (mudWeightPoundsPerGallon - 8.7))
                : 1.0;

            double gap = holeDiameter - pipeDiameter;
            double criticalVelocity = System.Math.Max(cuttingsVelocity + 0.1, 0.1);
            double slipVelocity = 0.0;
            double apparentViscosity = 0.0;
            bool converged = false;
            for (int iteration = 0; iteration < 60; iteration++)
            {
                double shearRate = System.Math.Max(5.0 * criticalVelocity / gap, minimumShearRate);
                apparentViscosity = yieldStress / shearRate +
                    consistencyIndex * System.Math.Pow(shearRate, flowIndex - 1.0);
                double viscosityCentipoise = 1000.0 * apparentViscosity;
                // The published rounded branches differ by 0.00052 ft/s at 53 cP. Anchor the
                // upper branch to the lower value so an otherwise valid fixed point cannot
                // oscillate forever across that artificial discontinuity.
                const double lowBranchVelocityAtBreakpoint = 0.00516 * 53.0 + 3.006;
                double baseSlipFeetPerSecond = viscosityCentipoise <= 53.0
                    ? 0.00516 * viscosityCentipoise + 3.006
                    : 0.02554 * (viscosityCentipoise - 53.0) + lowBranchVelocityAtBreakpoint;
                slipVelocity = baseSlipFeetPerSecond * 0.3048 *
                    angleCorrection * sizeCorrection * mudWeightCorrection;
                double updated = cuttingsVelocity + System.Math.Max(0.0, slipVelocity);
                if (System.Math.Abs(updated - criticalVelocity) <= 1.0e-10 * System.Math.Max(updated, 1.0))
                {
                    criticalVelocity = updated;
                    converged = true;
                    break;
                }
                criticalVelocity = 0.5 * (criticalVelocity + updated);
            }

            double jalukarMultiplier = 1.0;
            double bassalMultiplier = 1.0;
            if (includeJalukarBassal)
            {
                double hydraulicDiameterInches = gap / 0.0254;
                double equivalentPlasticViscosityCentipoise = 1000.0 * apparentViscosity;
                double jalukarAngleDegrees = System.Math.Clamp(
                    inclination * 180.0 / System.Math.PI, 45.0, 90.0);
                double jalukarDiameter = 0.277 * hydraulicDiameterInches + 0.2696;
                double jalukarRheology = -0.00205841 * equivalentPlasticViscosityCentipoise + 1.01493;
                double jalukarInclination = 1.15667e-5 * jalukarAngleDegrees * jalukarAngleDegrees * jalukarAngleDegrees -
                    0.0026645 * jalukarAngleDegrees * jalukarAngleDegrees +
                    0.200266 * jalukarAngleDegrees - 3.91019;
                jalukarMultiplier = jalukarDiameter * jalukarRheology * jalukarInclination;
                if (!ValidationNumbers.IsFinite(jalukarMultiplier) || jalukarMultiplier <= 0.0)
                {
                    validation.AddError("JALUKAR_CORRECTION_RANGE", "The Jalukar hole-size correction is nonpositive for the requested geometry, rheology, or inclination.");
                    return Invalid(validation);
                }
                criticalVelocity *= jalukarMultiplier;

                double rpm = System.Math.Abs(pipeAngularVelocity) * 30.0 / System.Math.PI;
                double effectiveRpm = System.Math.Min(rpm, 175.0);
                double effectiveAngle = System.Math.Clamp(inclination * 180.0 / System.Math.PI, 40.0, 90.0);
                double largeCuttingsWeight = System.Math.Clamp(
                    (particleDiameter - 0.00131) / (0.00635 - 0.00131), 0.0, 1.0);
                double smallImprovement = BassalImprovement(effectiveAngle, effectiveRpm, largeCuttings: false);
                double largeImprovement = BassalImprovement(effectiveAngle, effectiveRpm, largeCuttings: true);
                double improvement = (1.0 - largeCuttingsWeight) * smallImprovement +
                    largeCuttingsWeight * largeImprovement;
                bassalMultiplier = 1.0 - System.Math.Clamp(improvement, 0.0, 99.0) / 100.0;

                if (hydraulicDiameterInches < 2.5 || hydraulicDiameterInches > 4.0 ||
                    equivalentPlasticViscosityCentipoise > 25.0)
                {
                    validation.AddWarning("JALUKAR_EXPERIMENTAL_ENVELOPE", "Hydraulic diameter or equivalent plastic viscosity is outside Jalukar's principal 5-inch/8-inch flow-loop envelope.");
                }
                if (rpm > 175.0 || inclination < 40.0 * System.Math.PI / 180.0 ||
                    inclination > System.Math.PI / 2.0 || particleDiameter < 0.00131 || particleDiameter > 0.00635)
                {
                    validation.AddWarning("BASSAL_EXPERIMENTAL_ENVELOPE", "Rotation speed, inclination, or particle diameter is outside Bassal's fitted envelope and was clamped for the rotation correction.");
                }
                validation.AddWarning("JALUKAR_GENERALIZED_RHEOLOGY_ADAPTATION", "Jalukar's Bingham-plastic PV correction uses the generalized-rheology apparent viscosity at 5*Vcrit/gap.");
            }

            double criticalFlow = criticalVelocity * annularArea;
            double fullBedArea = criticalFlow > 0.0
                ? annularArea * System.Math.Max(0.0, 1.0 - operatingFlowRate / criticalFlow)
                : 0.0;
            double equilibriumBedArea = blend * bassalMultiplier * System.Math.Min(
                fullBedArea, maximumBedAreaFraction * annularArea);

            if (!converged)
            {
                validation.AddError("LARSEN_CONVERGENCE", "The generalized-rheology Larsen critical-velocity iteration did not converge.");
            }
            if (rawConcentration != concentration)
            {
                validation.AddWarning("LARSEN_CONCENTRATION_CLAMP", "The Larsen CTFV concentration correlation was clamped to its physical range.");
            }

            if (inclination < MinimumFullModelInclination && blend > 0.0)
            {
                validation.AddWarning("LARSEN_INCLINATION_BLEND", "Larsen is extrapolated below its published 55 degree limit using the configured linear 35-to-55 degree blend.");
            }
            if (inclination > System.Math.PI / 2.0)
            {
                validation.AddWarning("LARSEN_INCLINATION_RANGE", "Larsen inclination is above its published 90 degree range; the angle correction is clamped to 90 degrees.");
            }
            if (diameterInches < 0.09 || diameterInches > 0.275 ||
                System.Math.Abs(holeDiameter / 0.0254 - 5.0) > 0.25)
            {
                validation.AddWarning("LARSEN_EXPERIMENTAL_ENVELOPE", "Hole or particle diameter is outside the principal Larsen flow-loop envelope.");
            }
            validation.AddWarning("LARSEN_CONCENTRIC_POWER_LAW_ADAPTATION", "Larsen's eccentric Bingham-plastic experiments are applied to concentric generalized-rheology hydraulics using effective viscosity at 5*Vcrit/gap.");
            return new LarsenTransportCapacityResult(
                blend, concentration, cuttingsVelocity, slipVelocity, criticalVelocity,
                criticalFlow, equilibriumBedArea, apparentViscosity, validation,
                jalukarMultiplier, bassalMultiplier);
        }

        private static double BassalImprovement(double inclinationDegrees, double rpm, bool largeCuttings)
        {
            double At(double angle)
            {
                (double a0, double a1, double a2, double a3) coefficients = (angle, largeCuttings) switch
                {
                    (40.0, true) => (0.4603, 0.55825, -0.002981, 9.8e-6),
                    (40.0, false) => (0.92727, 0.562949, -0.0042954, 1.55e-5),
                    (65.0, true) => (3.09637, 1.09035, -0.009433, 3.08e-5),
                    (65.0, false) => (0.555189, 1.662083, -0.0224712, 1.44e-4),
                    (90.0, true) => (1.2754545, 1.017521, -0.00893, 2.74e-5),
                    _ => (-0.76273, 0.447616, 2.783e-4, -5.4e-6)
                };
                double fitted = coefficients.a0 + coefficients.a1 * rpm +
                    coefficients.a2 * rpm * rpm + coefficients.a3 * rpm * rpm * rpm;
                // Remove the small regression intercept so zero rotation has exactly zero benefit.
                return fitted - coefficients.a0;
            }

            if (inclinationDegrees <= 65.0)
            {
                double weight = (inclinationDegrees - 40.0) / 25.0;
                return (1.0 - weight) * At(40.0) + weight * At(65.0);
            }
            double upperWeight = (inclinationDegrees - 65.0) / 25.0;
            return (1.0 - upperWeight) * At(65.0) + upperWeight * At(90.0);
        }

        private static LarsenTransportCapacityResult Invalid(ValidationResult validation) => new(
            double.NaN, double.NaN, double.NaN, double.NaN, double.NaN,
            double.NaN, double.NaN, double.NaN, validation);
    }

    public sealed record CuttingsTransportInitialState(
        IReadOnlyList<double>? SuspendedVolumeFraction = null,
        IReadOnlyList<double>? DepositedBedArea = null);

    public sealed record CuttingsTransportInputs(
        double DrilledRockVolumeRate,
        double? RateOfPenetration = null,
        IReadOnlyList<double>? PipeAngularVelocity = null);

    public sealed record CuttingsTransportSnapshot(
        double Time,
        IReadOnlyList<double> CellMeasuredDepth,
        IReadOnlyList<double> SuspendedVolumeFraction,
        IReadOnlyList<double> SuspendedSolidArea,
        IReadOnlyList<double> DepositedBedArea,
        IReadOnlyList<double> SlipVelocity,
        IReadOnlyList<double> AxialCuttingsVelocity,
        double TotalSuspendedVolume,
        double TotalDepositedVolume,
        double CumulativeGeneratedVolume,
        double CumulativeOutletVolume,
        double SolidVolumeResidual,
        IReadOnlyList<double>? LarsenBlendWeight = null,
        IReadOnlyList<double>? LarsenCriticalFluidVelocity = null,
        IReadOnlyList<double>? LarsenEquilibriumBedArea = null,
        IReadOnlyList<double>? JalukarCriticalVelocityMultiplier = null,
        IReadOnlyList<double>? BassalRemainingCuttingsMultiplier = null,
        long CorrelationRefreshCount = 0,
        CuttingsTransportMode TransportMode = CuttingsTransportMode.Transient);

    public sealed record CuttingsTransportStepResult(
        CuttingsTransportSnapshot Snapshot,
        ValidationResult Validation,
        int Substeps)
    {
        public bool IsSuccess => Validation.IsValid;
    }

    public sealed record CuttingsDomainRemapResult(
        CuttingsTransportSnapshot Snapshot,
        ValidationResult Validation)
    {
        public bool IsSuccess => Validation.IsValid;
    }

    /// <summary>
    /// Conservative first-order finite-volume cuttings transport with Chien slip and Larsen bed exchange.
    /// </summary>
    public sealed class CuttingsTransportSystem
    {
        private readonly SimulationSpecification specification_;
        private readonly CuttingsTransportSpecification options_;
        private HydraulicGeometry geometry_;
        private double[] suspendedArea_;
        private double[] bedArea_;
        private double[] slipVelocity_;
        private double[] cuttingsVelocity_;
        private double[] larsenBlend_;
        private double[] larsenCriticalVelocity_;
        private double[] larsenEquilibriumBedArea_;
        private double[] jalukarCriticalVelocityMultiplier_;
        private double[] bassalRemainingCuttingsMultiplier_;
        private double[] faceVelocityBuffer_;
        private double[] fluxBuffer_;
        private double[] updatedAreaBuffer_;
        private double time_;
        private double initialSolidVolume_;
        private double cumulativeGeneratedVolume_;
        private double cumulativeOutletVolume_;
        private double correlationAge_;
        private bool correlationsInitialized_;
        private long correlationRefreshCount_;

        public CuttingsTransportSystem(
            SimulationSpecification specification,
            HydraulicGeometry geometry,
            HydraulicTransientSnapshot hydraulics,
            CuttingsTransportInitialState? initialState = null)
        {
            specification_ = specification ?? throw new ArgumentNullException(nameof(specification));
            geometry_ = geometry ?? throw new ArgumentNullException(nameof(geometry));
            ArgumentNullException.ThrowIfNull(hydraulics);
            options_ = specification.Cuttings ?? throw new ArgumentException("A cuttings transport specification is required.", nameof(specification));
            int count = geometry.Cells.Count;
            if (hydraulics.OpenAnnularArea.Count != count)
            {
                throw new ArgumentException("The hydraulic snapshot does not match the transport geometry.", nameof(hydraulics));
            }
            double[] concentration = CopyInitial(initialState?.SuspendedVolumeFraction, count, "suspended concentration");
            bedArea_ = CopyInitial(initialState?.DepositedBedArea, count, "deposited bed area");
            suspendedArea_ = new double[count];
            for (int index = 0; index < count; index++)
            {
                if (concentration[index] < 0.0 || concentration[index] > 1.0 ||
                    bedArea_[index] > options_.MaximumBedAreaFraction * geometry.Cells[index].GeometricAnnularArea)
                {
                    throw new ArgumentOutOfRangeException(nameof(initialState), "Initial cuttings concentration or bed area is outside its physical range.");
                }
                double hydraulicBedArea = geometry.Cells[index].GeometricAnnularArea - hydraulics.OpenAnnularArea[index];
                if (System.Math.Abs(bedArea_[index] - hydraulicBedArea) >
                    1.0e-10 * System.Math.Max(geometry.Cells[index].GeometricAnnularArea, 1.0e-12))
                {
                    throw new ArgumentException("Initial transport bed area must match the bed-reduced hydraulic open area.", nameof(initialState));
                }
                suspendedArea_[index] = concentration[index] * hydraulics.OpenAnnularArea[index];
            }
            slipVelocity_ = new double[count];
            cuttingsVelocity_ = new double[count];
            larsenBlend_ = new double[count];
            larsenCriticalVelocity_ = new double[count];
            larsenEquilibriumBedArea_ = new double[count];
            jalukarCriticalVelocityMultiplier_ = Enumerable.Repeat(1.0, count).ToArray();
            bassalRemainingCuttingsMultiplier_ = Enumerable.Repeat(1.0, count).ToArray();
            faceVelocityBuffer_ = new double[count + 1];
            fluxBuffer_ = new double[count + 1];
            updatedAreaBuffer_ = new double[count];
            correlationsInitialized_ = false;
            initialSolidVolume_ = TotalSuspendedVolume() + TotalBedVolume();
        }

        public double Time => time_;

        public CuttingsTransportSnapshot GetSnapshot() => CreateSnapshot();

        /// <summary>
        /// Starts a new solid-volume accounting interval at time zero without changing distributed cuttings state.
        /// </summary>
        public void RebaseTime()
        {
            time_ = 0.0;
            initialSolidVolume_ = TotalSuspendedVolume() + TotalBedVolume();
            cumulativeGeneratedVolume_ = 0.0;
            cumulativeOutletVolume_ = 0.0;
        }

        public CuttingsTransportSnapshot GetSnapshot(HydraulicTransientSnapshot hydraulics)
        {
            ArgumentNullException.ThrowIfNull(hydraulics);
            return CreateSnapshot();
        }

        internal object CaptureState() => CaptureCheckpoint();

        internal void RestoreState(object state)
        {
            if (state is not TransportCheckpoint checkpoint)
            {
                throw new ArgumentException("State checkpoint belongs to a different transport solver.", nameof(state));
            }
            Restore(checkpoint);
        }

        public CuttingsDomainRemapResult RemapDomain(HydraulicGeometry newGeometry)
        {
            ArgumentNullException.ThrowIfNull(newGeometry);
            ValidationResult validation = new();
            if (newGeometry.Cells.Count == 0 || newGeometry.Cells.Any(cell => cell.Length <= 0.0 ||
                !ValidationNumbers.IsFinite(cell.Length)))
            {
                validation.AddError("CUTTINGS_DOMAIN_GEOMETRY", "The replacement cuttings domain must contain positive finite cells.");
                return new CuttingsDomainRemapResult(CreateSnapshot(), validation);
            }

            TransportCheckpoint checkpoint = CaptureCheckpoint();
            HydraulicGeometry oldGeometry = geometry_;
            double oldSuspendedVolume = TotalSuspendedVolume();
            double oldBedVolume = TotalBedVolume();
            int count = newGeometry.Cells.Count;
            double[] newSuspendedArea = new double[count];
            double[] newBedArea = new double[count];
            double[] oldBedSolidArea = bedArea_.Select(area =>
                area * options_.BedPackingFraction).ToArray();
            double newEnd = newGeometry.Cells[^1].EndMeasuredDepth;
            double oldEnd = oldGeometry.Cells[^1].EndMeasuredDepth;
            for (int index = 0; index < count; index++)
            {
                HydraulicCellGeometry cell = newGeometry.Cells[index];
                double suspendedVolume = IntegrateArea(
                    oldGeometry, suspendedArea_, cell.StartMeasuredDepth, cell.EndMeasuredDepth);
                double bedSolidVolume = IntegrateArea(
                    oldGeometry,
                    oldBedSolidArea,
                    cell.StartMeasuredDepth,
                    cell.EndMeasuredDepth);
                newSuspendedArea[index] = suspendedVolume / cell.Length;
                newBedArea[index] = bedSolidVolume / (options_.BedPackingFraction * cell.Length);
            }
            if (newEnd < oldEnd)
            {
                int last = count - 1;
                newSuspendedArea[last] += IntegrateArea(oldGeometry, suspendedArea_, newEnd, oldEnd) /
                    newGeometry.Cells[last].Length;
                newBedArea[last] += IntegrateArea(oldGeometry, oldBedSolidArea, newEnd, oldEnd) /
                    (options_.BedPackingFraction * newGeometry.Cells[last].Length);
            }

            geometry_ = newGeometry;
            suspendedArea_ = newSuspendedArea;
            bedArea_ = newBedArea;
            slipVelocity_ = new double[count];
            cuttingsVelocity_ = new double[count];
            larsenBlend_ = new double[count];
            larsenCriticalVelocity_ = new double[count];
            larsenEquilibriumBedArea_ = new double[count];
            jalukarCriticalVelocityMultiplier_ = Enumerable.Repeat(1.0, count).ToArray();
            bassalRemainingCuttingsMultiplier_ = Enumerable.Repeat(1.0, count).ToArray();
            faceVelocityBuffer_ = new double[count + 1];
            fluxBuffer_ = new double[count + 1];
            updatedAreaBuffer_ = new double[count];
            correlationAge_ = 0.0;
            correlationsInitialized_ = false;
            if (!StatesAreValid())
            {
                validation.AddError("CUTTINGS_DOMAIN_STATE", "Conservative remapping would exceed the available annular or configured bed area.");
                Restore(checkpoint);
                return new CuttingsDomainRemapResult(CreateSnapshot(), validation);
            }
            double suspendedDifference = TotalSuspendedVolume() - oldSuspendedVolume;
            double bedDifference = TotalBedVolume() - oldBedVolume;
            double tolerance = options_.RelativeSolidVolumeResidualTolerance *
                System.Math.Max(oldSuspendedVolume + oldBedVolume, 1.0e-12);
            if (System.Math.Abs(suspendedDifference) > tolerance || System.Math.Abs(bedDifference) > tolerance)
            {
                validation.AddError("CUTTINGS_DOMAIN_CONSERVATION", $"Transport remap changed suspended volume by {suspendedDifference:R} m3 and bed volume by {bedDifference:R} m3.");
                Restore(checkpoint);
            }
            return new CuttingsDomainRemapResult(CreateSnapshot(), validation);
        }

        public CuttingsTransportStepResult Advance(
            double timeStep,
            HydraulicTransientSnapshot hydraulics,
            CuttingsTransportInputs inputs)
        {
            ArgumentNullException.ThrowIfNull(hydraulics);
            ArgumentNullException.ThrowIfNull(inputs);
            ValidationResult validation = ValidateStep(timeStep, hydraulics, inputs);
            if (!validation.IsValid)
            {
                return new CuttingsTransportStepResult(CreateSnapshot(), validation, 0);
            }

            if (options_.TransportMode is CuttingsTransportMode.SteadyNoSlip or CuttingsTransportMode.SteadySlip)
            {
                return AdvanceSteady(timeStep, hydraulics, inputs, validation);
            }

            TransportCheckpoint checkpoint = CaptureCheckpoint();
            bool refreshCorrelations = !correlationsInitialized_ || options_.CorrelationRefreshInterval <= 0.0 ||
                correlationAge_ + timeStep >= options_.CorrelationRefreshInterval;
            if (refreshCorrelations &&
                (!UpdateVelocities(hydraulics, validation) || !UpdateLarsenTargets(hydraulics, inputs, validation)))
            {
                Restore(checkpoint);
                return new CuttingsTransportStepResult(CreateSnapshot(), validation, 0);
            }
            if (refreshCorrelations)
            {
                correlationsInitialized_ = true;
                correlationAge_ = 0.0;
                correlationRefreshCount_++;
            }
            UpdateReportedCuttingsVelocities(hydraulics);
            double stableStep = CalculateStableTimeStep(hydraulics);
            int substeps = double.IsPositiveInfinity(stableStep)
                ? 1
                : (int)System.Math.Ceiling(timeStep / stableStep);
            if (substeps > options_.MaximumSubsteps)
            {
                validation.AddError("CUTTINGS_SUBSTEPS", "The requested transport interval exceeds the configured cuttings substep limit.");
                Restore(checkpoint);
                return new CuttingsTransportStepResult(CreateSnapshot(), validation, 0);
            }
            double substep = timeStep / substeps;
            double sourceRate = options_.GenerationFactor * inputs.DrilledRockVolumeRate;
            for (int step = 0; step < substeps; step++)
            {
                CalculateFaceVelocity(hydraulics, faceVelocityBuffer_);
                AdvanceSubstep(substep, faceVelocityBuffer_, sourceRate);
                ApplyLarsenExchange(substep);
                if (!StatesAreValid())
                {
                    validation.AddError("CUTTINGS_CONCENTRATION_RANGE", "Suspended cuttings exceeded the available open annular volume.");
                    Restore(checkpoint);
                    return new CuttingsTransportStepResult(CreateSnapshot(), validation, step);
                }
            }

            double residual = SolidVolumeResidual();
            double scale = System.Math.Max(initialSolidVolume_ + cumulativeGeneratedVolume_, 1.0e-12);
            if (System.Math.Abs(residual) > options_.RelativeSolidVolumeResidualTolerance * scale)
            {
                validation.AddError("CUTTINGS_VOLUME_RESIDUAL", $"Cuttings solid-volume residual {residual:R} m3 exceeds tolerance.");
                Restore(checkpoint);
            }
            else
            {
                correlationAge_ += timeStep;
            }
            return new CuttingsTransportStepResult(CreateSnapshot(), validation, substeps);
        }

        private CuttingsTransportStepResult AdvanceSteady(
            double timeStep,
            HydraulicTransientSnapshot hydraulics,
            CuttingsTransportInputs inputs,
            ValidationResult validation)
        {
            TransportCheckpoint checkpoint = CaptureCheckpoint();
            bool useSlip = options_.TransportMode == CuttingsTransportMode.SteadySlip;
            bool refreshCorrelation = useSlip &&
                (!correlationsInitialized_ || options_.CorrelationRefreshInterval <= 0.0 ||
                 correlationAge_ + timeStep >= options_.CorrelationRefreshInterval);
            if (refreshCorrelation && !UpdateVelocities(hydraulics, validation))
            {
                Restore(checkpoint);
                return new CuttingsTransportStepResult(CreateSnapshot(), validation, 0);
            }
            if (refreshCorrelation)
            {
                correlationsInitialized_ = true;
                correlationAge_ = 0.0;
                correlationRefreshCount_++;
            }
            if (!useSlip)
            {
                Array.Clear(slipVelocity_);
                correlationsInitialized_ = true;
            }

            double sourceRate = options_.GenerationFactor * inputs.DrilledRockVolumeRate;
            for (int index = 0; index < geometry_.Cells.Count; index++)
            {
                double openArea = hydraulics.OpenAnnularArea[index];
                double fluidVelocity = 0.5 *
                    (hydraulics.AnnularFaceFlow[index] + hydraulics.AnnularFaceFlow[index + 1]) / openArea;
                double cuttingsVelocity = fluidVelocity + slipVelocity_[index] *
                    System.Math.Cos(geometry_.Cells[index].Inclination);
                cuttingsVelocity_[index] = cuttingsVelocity;
                double concentration = 0.0;
                if (sourceRate > 0.0)
                {
                    double upwardCapacity = -cuttingsVelocity * openArea;
                    if (!ValidationNumbers.IsFinite(upwardCapacity) || upwardCapacity <= 0.0)
                    {
                        validation.AddError(
                            "CUTTINGS_STEADY_NO_UPWARD_CAPACITY",
                            $"Cell {index} has no upward steady cuttings-transport capacity for the current bit production rate.");
                        Restore(checkpoint);
                        return new CuttingsTransportStepResult(CreateSnapshot(), validation, 0);
                    }
                    concentration = sourceRate / upwardCapacity;
                    if (!ValidationNumbers.IsFinite(concentration) || concentration >= 1.0)
                    {
                        validation.AddError(
                            "CUTTINGS_STEADY_CONCENTRATION",
                            $"Cell {index} requires a steady suspended-cuttings volume fraction of {concentration:R}, which is not below one.");
                        Restore(checkpoint);
                        return new CuttingsTransportStepResult(CreateSnapshot(), validation, 0);
                    }
                }
                suspendedArea_[index] = concentration * openArea;
                larsenBlend_[index] = 0.0;
                larsenCriticalVelocity_[index] = 0.0;
                larsenEquilibriumBedArea_[index] = bedArea_[index];
                jalukarCriticalVelocityMultiplier_[index] = 1.0;
                bassalRemainingCuttingsMultiplier_[index] = 1.0;
            }

            time_ += timeStep;
            double generated = sourceRate * timeStep;
            cumulativeGeneratedVolume_ += generated;
            cumulativeOutletVolume_ += generated;
            correlationAge_ += timeStep;
            return new CuttingsTransportStepResult(CreateSnapshot(), validation, 1);
        }

        /// <summary>
        /// Advances only the transport clock while preserving suspended and deposited states during warm-up.
        /// </summary>
        public CuttingsTransportStepResult AdvanceFrozen(double timeStep)
        {
            ValidationResult validation = new();
            if (!ValidationNumbers.IsFinite(timeStep) || timeStep <= 0.0)
            {
                validation.AddError("CUTTINGS_TIME_STEP", "Frozen cuttings time step must be finite and positive in s.");
                return new CuttingsTransportStepResult(CreateSnapshot(), validation, 0);
            }
            time_ += timeStep;
            return new CuttingsTransportStepResult(CreateSnapshot(), validation, 0);
        }

        private ValidationResult ValidateStep(double timeStep, HydraulicTransientSnapshot hydraulics, CuttingsTransportInputs inputs)
        {
            ValidationResult result = new();
            int count = geometry_.Cells.Count;
            if (!ValidationNumbers.IsFinite(timeStep) || timeStep <= 0.0)
            {
                result.AddError("CUTTINGS_TIME_STEP", "Cuttings time step must be finite and positive in s.");
            }
            if (!ValidationNumbers.IsFinite(inputs.DrilledRockVolumeRate) || inputs.DrilledRockVolumeRate < 0.0)
            {
                result.AddError("CUTTINGS_SOURCE", "Drilled-rock volume rate must be finite and nonnegative in m3/s.");
            }
            if (inputs.RateOfPenetration.HasValue &&
                (!ValidationNumbers.IsFinite(inputs.RateOfPenetration.Value) || inputs.RateOfPenetration.Value < 0.0))
            {
                result.AddError("CUTTINGS_ROP", "Optional rate of penetration must be finite and nonnegative in m/s.");
            }
            if (inputs.PipeAngularVelocity != null &&
                (inputs.PipeAngularVelocity.Count != count ||
                    inputs.PipeAngularVelocity.Any(value => !ValidationNumbers.IsFinite(value))))
            {
                result.AddError("CUTTINGS_PIPE_ROTATION", "Optional pipe angular velocity must match the transport grid and contain finite values in rad/s.");
            }
            if (hydraulics.AnnularCellPressure.Count != count || hydraulics.AnnularCellDensity.Count != count ||
                hydraulics.AnnularFaceFlow.Count != count + 1 || hydraulics.OpenAnnularArea.Count != count)
            {
                result.AddError("CUTTINGS_HYDRAULIC_SHAPE", "Hydraulic fields do not match the cuttings transport grid.");
            }
            return result;
        }

        private bool UpdateVelocities(HydraulicTransientSnapshot hydraulics, ValidationResult validation)
        {
            for (int index = 0; index < geometry_.Cells.Count; index++)
            {
                HydraulicCellGeometry cell = geometry_.Cells[index];
                PowerLawProperties rheology = specification_.Rheology.Evaluate(
                    hydraulics.AnnularCellPressure[index],
                    hydraulics.AnnularCellTemperature?[index] ?? cell.AnnularTemperature, 1.0);
                ChienSlipVelocityResult result = ChienSlipVelocity.Calculate(
                    hydraulics.AnnularCellDensity[index],
                    options_.SolidDensity,
                    options_.RepresentativeDiameter,
                    options_.Sphericity,
                    rheology.ConsistencyIndex,
                    rheology.FlowIndex,
                    specification_.Rheology.MinimumShearRate,
                    specification_.Hydraulics.Gravity,
                    options_.ReynoldsRangePolicy,
                    rheology.YieldStress);
                validation.Merge(result.Validation);
                if (!result.IsSuccess)
                {
                    return false;
                }
                slipVelocity_[index] = result.SlipVelocity;
            }
            return true;
        }

        private void UpdateReportedCuttingsVelocities(HydraulicTransientSnapshot hydraulics)
        {
            for (int index = 0; index < geometry_.Cells.Count; index++)
            {
                double fluidVelocity = 0.5 * (hydraulics.AnnularFaceFlow[index] + hydraulics.AnnularFaceFlow[index + 1]) /
                    OpenArea(index);
                cuttingsVelocity_[index] = fluidVelocity + slipVelocity_[index] *
                    System.Math.Cos(geometry_.Cells[index].Inclination);
            }
        }

        private bool UpdateLarsenTargets(
            HydraulicTransientSnapshot hydraulics,
            CuttingsTransportInputs inputs,
            ValidationResult validation)
        {
            double bitArea = specification_.ConfiguredBitArea ??
                System.Math.PI * geometry_.Cells[^1].WellboreInsideDiameter *
                geometry_.Cells[^1].WellboreInsideDiameter / 4.0;
            double rateOfPenetration = inputs.RateOfPenetration ??
                (bitArea > 0.0 ? inputs.DrilledRockVolumeRate / bitArea : 0.0);
            HashSet<string> reportedWarnings = new();
            for (int index = 0; index < geometry_.Cells.Count; index++)
            {
                HydraulicCellGeometry cell = geometry_.Cells[index];
                PowerLawProperties rheology = specification_.Rheology.Evaluate(
                    hydraulics.AnnularCellPressure[index],
                    hydraulics.AnnularCellTemperature?[index] ?? cell.AnnularTemperature, 1.0);
                double flowRate = 0.5 * (
                    System.Math.Abs(hydraulics.AnnularFaceFlow[index]) +
                    System.Math.Abs(hydraulics.AnnularFaceFlow[index + 1]));
                LarsenTransportCapacityResult result = LarsenTransportCapacity.Calculate(
                    rateOfPenetration,
                    flowRate,
                    cell.WellboreInsideDiameter,
                    cell.DrillStringOutsideDiameter,
                    options_.RepresentativeDiameter,
                    hydraulics.AnnularCellDensity[index],
                    rheology.ConsistencyIndex,
                    rheology.FlowIndex,
                    specification_.Rheology.MinimumShearRate,
                    cell.Inclination,
                    options_.MaximumBedAreaFraction,
                    rheology.YieldStress,
                    inputs.PipeAngularVelocity?[index] ?? 0.0,
                    options_.DepositionCorrelation == CuttingsDepositionCorrelation.LarsenJalukarBassal);
                foreach (ValidationIssue issue in result.Validation.Issues)
                {
                    if (issue.Severity == ValidationSeverity.Error)
                    {
                        validation.AddError(issue.Code, issue.Message);
                    }
                    else if (reportedWarnings.Add(issue.Code))
                    {
                        validation.AddWarning(issue.Code, issue.Message);
                    }
                }
                if (!result.IsSuccess)
                {
                    return false;
                }
                larsenBlend_[index] = result.InclinationBlendWeight;
                larsenCriticalVelocity_[index] = result.CriticalFluidVelocity;
                larsenEquilibriumBedArea_[index] = result.EquilibriumBedArea;
                jalukarCriticalVelocityMultiplier_[index] = result.JalukarCriticalVelocityMultiplier;
                bassalRemainingCuttingsMultiplier_[index] = result.BassalRemainingCuttingsMultiplier;
            }
            return true;
        }

        private void CalculateFaceVelocity(HydraulicTransientSnapshot hydraulics, double[] velocity)
        {
            int count = geometry_.Cells.Count;
            velocity[0] = hydraulics.AnnularFaceFlow[0] / OpenArea(0) +
                slipVelocity_[0] * System.Math.Cos(geometry_.Cells[0].Inclination);
            for (int face = 1; face < count; face++)
            {
                double area = 0.5 * (OpenArea(face - 1) + OpenArea(face));
                double projectedSlip = 0.5 * (
                    slipVelocity_[face - 1] * System.Math.Cos(geometry_.Cells[face - 1].Inclination) +
                    slipVelocity_[face] * System.Math.Cos(geometry_.Cells[face].Inclination));
                velocity[face] = hydraulics.AnnularFaceFlow[face] / area + projectedSlip;
            }
            velocity[^1] = 0.0;
        }

        private double CalculateStableTimeStep(HydraulicTransientSnapshot hydraulics)
        {
            double stable = double.PositiveInfinity;
            for (int index = 0; index < geometry_.Cells.Count; index++)
            {
                double minimumArea = (1.0 - options_.MaximumBedAreaFraction) *
                    geometry_.Cells[index].GeometricAnnularArea;
                double flow = System.Math.Max(
                    System.Math.Abs(hydraulics.AnnularFaceFlow[index]),
                    System.Math.Abs(hydraulics.AnnularFaceFlow[index + 1]));
                double speed = flow / minimumArea + slipVelocity_[index];
                if (speed > 0.0)
                {
                    stable = System.Math.Min(stable, options_.MaximumCourantNumber * geometry_.Cells[index].Length / speed);
                }
            }
            return stable;
        }

        private void AdvanceSubstep(double timeStep, double[] faceVelocity, double sourceRate)
        {
            int count = geometry_.Cells.Count;
            double[] flux = fluxBuffer_;
            flux[0] = faceVelocity[0] < 0.0 ? faceVelocity[0] * suspendedArea_[0] : 0.0;
            for (int face = 1; face < count; face++)
            {
                int upwind = faceVelocity[face] >= 0.0 ? face - 1 : face;
                flux[face] = faceVelocity[face] * suspendedArea_[upwind];
            }
            flux[^1] = 0.0;

            double[] updated = updatedAreaBuffer_;
            for (int index = 0; index < count; index++)
            {
                updated[index] = suspendedArea_[index] - timeStep *
                    (flux[index + 1] - flux[index]) / geometry_.Cells[index].Length;
            }
            updated[^1] += timeStep * sourceRate / geometry_.Cells[^1].Length;
            updatedAreaBuffer_ = suspendedArea_;
            suspendedArea_ = updated;
            cumulativeGeneratedVolume_ += timeStep * sourceRate;
            cumulativeOutletVolume_ += timeStep * System.Math.Max(0.0, -flux[0]);
            time_ += timeStep;
        }

        private void ApplyLarsenExchange(double timeStep)
        {
            for (int index = 0; index < suspendedArea_.Length; index++)
            {
                double blend = larsenBlend_[index];
                if (blend <= 0.0)
                {
                    continue;
                }
                double bedSolidArea = bedArea_[index] * options_.BedPackingFraction;
                double totalSolidArea = suspendedArea_[index] + bedSolidArea;
                double targetBedSolidArea = larsenEquilibriumBedArea_[index] * options_.BedPackingFraction;
                double suspendedCapacity = System.Math.Max(0.0, totalSolidArea - targetBedSolidArea);
                double exchange = 0.0;
                if (suspendedArea_[index] > suspendedCapacity)
                {
                    double requested = blend * timeStep *
                        (suspendedArea_[index] - suspendedCapacity) / options_.DepositionRelaxationTime;
                    double maximumBedSolidArea = options_.MaximumBedAreaFraction *
                        geometry_.Cells[index].GeometricAnnularArea * options_.BedPackingFraction;
                    exchange = System.Math.Min(requested,
                        System.Math.Min(suspendedArea_[index],
                            System.Math.Max(0.0, maximumBedSolidArea - bedSolidArea)));
                }
                else if (suspendedArea_[index] < suspendedCapacity)
                {
                    double requested = blend * timeStep *
                        (suspendedCapacity - suspendedArea_[index]) / options_.ErosionRelaxationTime;
                    exchange = -System.Math.Min(requested, bedSolidArea);
                }
                suspendedArea_[index] -= exchange;
                bedArea_[index] = (bedSolidArea + exchange) / options_.BedPackingFraction;
            }
        }

        private bool StatesAreValid()
        {
            for (int index = 0; index < suspendedArea_.Length; index++)
            {
                double openArea = OpenArea(index);
                if (!ValidationNumbers.IsFinite(suspendedArea_[index]) || suspendedArea_[index] < -1.0e-14 ||
                    suspendedArea_[index] > openArea * (1.0 + 1.0e-12) ||
                    !ValidationNumbers.IsFinite(bedArea_[index]) || bedArea_[index] < -1.0e-14 ||
                    bedArea_[index] > options_.MaximumBedAreaFraction *
                        geometry_.Cells[index].GeometricAnnularArea * (1.0 + 1.0e-12))
                {
                    return false;
                }
                suspendedArea_[index] = System.Math.Max(0.0, suspendedArea_[index]);
                bedArea_[index] = System.Math.Max(0.0, bedArea_[index]);
            }
            return true;
        }

        private CuttingsTransportSnapshot CreateSnapshot()
        {
            double[] concentration = new double[suspendedArea_.Length];
            for (int index = 0; index < concentration.Length; index++)
            {
                concentration[index] = suspendedArea_[index] / OpenArea(index);
            }
            return new CuttingsTransportSnapshot(
                time_,
                Array.AsReadOnly(geometry_.Cells.Select(cell => cell.CenterMeasuredDepth).ToArray()),
                Array.AsReadOnly(concentration),
                Array.AsReadOnly((double[])suspendedArea_.Clone()),
                Array.AsReadOnly((double[])bedArea_.Clone()),
                Array.AsReadOnly((double[])slipVelocity_.Clone()),
                Array.AsReadOnly((double[])cuttingsVelocity_.Clone()),
                TotalSuspendedVolume(),
                TotalBedVolume(),
                cumulativeGeneratedVolume_,
                cumulativeOutletVolume_,
                options_.TransportMode == CuttingsTransportMode.Transient ? SolidVolumeResidual() : 0.0,
                Array.AsReadOnly((double[])larsenBlend_.Clone()),
                Array.AsReadOnly((double[])larsenCriticalVelocity_.Clone()),
                Array.AsReadOnly((double[])larsenEquilibriumBedArea_.Clone()),
                Array.AsReadOnly((double[])jalukarCriticalVelocityMultiplier_.Clone()),
                Array.AsReadOnly((double[])bassalRemainingCuttingsMultiplier_.Clone()),
                correlationRefreshCount_,
                options_.TransportMode);
        }

        private double TotalSuspendedVolume()
        {
            double total = 0.0;
            for (int index = 0; index < suspendedArea_.Length; index++)
            {
                total += suspendedArea_[index] * geometry_.Cells[index].Length;
            }
            return total;
        }

        private double TotalBedVolume()
        {
            double total = 0.0;
            for (int index = 0; index < bedArea_.Length; index++)
            {
                total += bedArea_[index] * options_.BedPackingFraction * geometry_.Cells[index].Length;
            }
            return total;
        }

        private double SolidVolumeResidual() => TotalSuspendedVolume() + TotalBedVolume() -
            initialSolidVolume_ - cumulativeGeneratedVolume_ + cumulativeOutletVolume_;

        private double OpenArea(int index) => geometry_.Cells[index].GeometricAnnularArea - bedArea_[index];

        private static double IntegrateArea(
            HydraulicGeometry geometry,
            double[] area,
            double start,
            double end)
        {
            if (end <= start)
            {
                return 0.0;
            }
            double result = 0.0;
            for (int index = 0; index < geometry.Cells.Count; index++)
            {
                HydraulicCellGeometry cell = geometry.Cells[index];
                double overlap = System.Math.Min(end, cell.EndMeasuredDepth) -
                    System.Math.Max(start, cell.StartMeasuredDepth);
                if (overlap > 0.0)
                {
                    result += area[index] * overlap;
                }
            }
            return result;
        }

        private TransportCheckpoint CaptureCheckpoint() => new(
            geometry_,
            (double[])suspendedArea_.Clone(),
            (double[])bedArea_.Clone(),
            (double[])slipVelocity_.Clone(),
            (double[])cuttingsVelocity_.Clone(),
            (double[])larsenBlend_.Clone(),
            (double[])larsenCriticalVelocity_.Clone(),
            (double[])larsenEquilibriumBedArea_.Clone(),
            (double[])jalukarCriticalVelocityMultiplier_.Clone(),
            (double[])bassalRemainingCuttingsMultiplier_.Clone(),
            time_, initialSolidVolume_, cumulativeGeneratedVolume_, cumulativeOutletVolume_, correlationAge_,
            correlationsInitialized_, correlationRefreshCount_);

        private void Restore(TransportCheckpoint checkpoint)
        {
            geometry_ = checkpoint.Geometry;
            suspendedArea_ = checkpoint.SuspendedArea;
            bedArea_ = checkpoint.BedArea;
            slipVelocity_ = checkpoint.SlipVelocity;
            cuttingsVelocity_ = checkpoint.CuttingsVelocity;
            larsenBlend_ = checkpoint.LarsenBlend;
            larsenCriticalVelocity_ = checkpoint.LarsenCriticalVelocity;
            larsenEquilibriumBedArea_ = checkpoint.LarsenEquilibriumBedArea;
            jalukarCriticalVelocityMultiplier_ = checkpoint.JalukarCriticalVelocityMultiplier;
            bassalRemainingCuttingsMultiplier_ = checkpoint.BassalRemainingCuttingsMultiplier;
            time_ = checkpoint.Time;
            initialSolidVolume_ = checkpoint.InitialSolidVolume;
            cumulativeGeneratedVolume_ = checkpoint.GeneratedVolume;
            cumulativeOutletVolume_ = checkpoint.OutletVolume;
            correlationAge_ = checkpoint.CorrelationAge;
            correlationsInitialized_ = checkpoint.CorrelationsInitialized;
            correlationRefreshCount_ = checkpoint.CorrelationRefreshCount;
            faceVelocityBuffer_ = new double[suspendedArea_.Length + 1];
            fluxBuffer_ = new double[suspendedArea_.Length + 1];
            updatedAreaBuffer_ = new double[suspendedArea_.Length];
        }

        private static double[] CopyInitial(IReadOnlyList<double>? values, int count, string name)
        {
            if (values == null)
            {
                return new double[count];
            }
            if (values.Count != count || values.Any(value => !ValidationNumbers.IsFinite(value) || value < 0.0))
            {
                throw new ArgumentException($"Initial {name} must contain {count} finite nonnegative values.", nameof(values));
            }
            return values.ToArray();
        }

        private sealed record TransportCheckpoint(
            HydraulicGeometry Geometry,
            double[] SuspendedArea,
            double[] BedArea,
            double[] SlipVelocity,
            double[] CuttingsVelocity,
            double[] LarsenBlend,
            double[] LarsenCriticalVelocity,
            double[] LarsenEquilibriumBedArea,
            double[] JalukarCriticalVelocityMultiplier,
            double[] BassalRemainingCuttingsMultiplier,
            double Time,
            double InitialSolidVolume,
            double GeneratedVolume,
            double OutletVolume,
            double CorrelationAge,
            bool CorrelationsInitialized,
            long CorrelationRefreshCount);
    }
}

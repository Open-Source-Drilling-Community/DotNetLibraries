namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    public sealed record CalibrationSpecification(
        double MinimumMechanicalFrictionCoefficient = 0.10,
        double MaximumMechanicalFrictionCoefficient = 0.50,
        double MaximumNormalizedRootMeanSquareResidual = 3.0)
    {
        public static CalibrationSpecification Default { get; } = new();

        public ValidationResult Validate()
        {
            ValidationResult result = new();
            if (!ValidationNumbers.IsFinite(MinimumMechanicalFrictionCoefficient) ||
                !ValidationNumbers.IsFinite(MaximumMechanicalFrictionCoefficient) ||
                MinimumMechanicalFrictionCoefficient < 0.0 ||
                MaximumMechanicalFrictionCoefficient <= MinimumMechanicalFrictionCoefficient ||
                !ValidationNumbers.IsFinite(MaximumNormalizedRootMeanSquareResidual) ||
                MaximumNormalizedRootMeanSquareResidual <= 0.0)
            {
                result.AddError("CALIBRATION_OPTIONS", "Calibration bounds and normalized residual acceptance must be finite and positive.");
            }
            return result;
        }
    }

    /// <summary>
    /// One steady hydraulic plateau. Pressures are absolute Pa, pressure changes and model bases are Pa,
    /// density is kg/m3, flow is m3/s, and uncertainty scales are Pa.
    /// Hydrostatic changes use the same top-to-bottom orientation as their corresponding observed difference.
    /// </summary>
    public sealed record HydraulicCalibrationSample(
        double VolumetricFlowRate,
        double SurfaceInternalPressure,
        double InternalPressureAboveBit,
        double AnnularPressureAboveBit,
        double AnnularOutletPressure,
        double InternalHydrostaticPressureChange,
        double AnnularHydrostaticPressureChange,
        double InternalUnitFrictionPressureLoss,
        double AnnularUnitFrictionPressureLoss,
        double BitRestrictionDensity,
        double InternalPressureUncertainty,
        double BitPressureUncertainty,
        double AnnularPressureUncertainty,
        double KnownBitPressureLossCoefficient = 0.0);

    public sealed record HydraulicCalibrationResidual(
        int SampleIndex,
        double InternalPressureResidual,
        double BitPressureResidual,
        double AnnularPressureResidual);

    public sealed record HydraulicCalibrationResult(
        double InternalFrictionMultiplier,
        double AnnularFrictionMultiplier,
        double BitPressureLossCoefficient,
        double BhaPressureLossCoefficient,
        double NormalizedRootMeanSquareResidual,
        double InternalMultiplierStandardUncertainty,
        double AnnularMultiplierStandardUncertainty,
        double BitCoefficientStandardUncertainty,
        double BhaCoefficientStandardUncertainty,
        IReadOnlyList<HydraulicCalibrationResidual> Residuals,
        ValidationResult Validation)
    {
        public bool IsSuccess => Validation.IsValid;
    }

    public enum MechanicalCalibrationObservable
    {
        TopTorque,
        HookLoad
    }

    /// <summary>
    /// A linearized accepted sliding sample: modeled value = Intercept + SensitivityPerUnitFriction*mu.
    /// Torque values use N.m, force values use N, and uncertainty uses the matching unit.
    /// </summary>
    public sealed record MechanicalCalibrationSample(
        MechanicalCalibrationObservable Observable,
        double MeasuredValue,
        double Intercept,
        double SensitivityPerUnitFriction,
        double Uncertainty);

    public sealed record MechanicalCalibrationResidual(
        int SampleIndex,
        MechanicalCalibrationObservable Observable,
        double Residual,
        double NormalizedResidual);

    public sealed record MechanicalCalibrationResult(
        double CoulombFrictionCoefficient,
        double TorqueNormalizedRootMeanSquareResidual,
        double HookLoadNormalizedRootMeanSquareResidual,
        double CombinedNormalizedRootMeanSquareResidual,
        double CoefficientStandardUncertainty,
        bool IsOnBound,
        IReadOnlyList<MechanicalCalibrationResidual> Residuals,
        ValidationResult Validation)
    {
        public bool IsSuccess => Validation.IsValid;
    }

    public static class ModelCalibration
    {
        public static SimulationCalibration CreateCalibration(
            SimulationSpecification specification,
            CalibrationIdentity identity,
            HydraulicCalibrationResult? hydraulic = null,
            MechanicalCalibrationResult? mechanical = null,
            CalibrationScope? scope = null,
            CalibrationUncertainty? uncertainty = null,
            CalibrationProvenance? provenance = null)
        {
            ArgumentNullException.ThrowIfNull(specification);
            ArgumentNullException.ThrowIfNull(identity);
            if (hydraulic != null && !hydraulic.IsSuccess)
            {
                throw new ArgumentException("Only a successful hydraulic calibration can be applied.", nameof(hydraulic));
            }
            if (mechanical != null && !mechanical.IsSuccess)
            {
                throw new ArgumentException("Only a successful mechanical calibration can be applied.", nameof(mechanical));
            }
            SimulationCalibration basis = specification.Calibration ??
                SimulationCalibration.FromSpecification(specification);
            MechanicalCalibrationParameters mechanics = mechanical == null
                ? basis.Mechanics
                : basis.Mechanics with
                {
                    KineticFrictionCoefficient = mechanical.CoulombFrictionCoefficient,
                    StaticFrictionCoefficient = System.Math.Max(
                        basis.Mechanics.StaticFrictionCoefficient,
                        mechanical.CoulombFrictionCoefficient)
                };
            HydraulicCalibrationParameters hydraulics = hydraulic == null
                ? basis.Hydraulics
                : new HydraulicCalibrationParameters(
                    hydraulic.InternalFrictionMultiplier,
                    hydraulic.AnnularFrictionMultiplier,
                    hydraulic.BitPressureLossCoefficient,
                    hydraulic.BhaPressureLossCoefficient);
            SimulationCalibration calibration = basis with
            {
                Identity = identity,
                Scope = scope ?? basis.Scope,
                Mechanics = mechanics,
                Hydraulics = hydraulics,
                Uncertainty = uncertainty ?? basis.Uncertainty,
                Provenance = provenance ?? basis.Provenance
            };
            ValidationResult validation = calibration.Validate(specification);
            if (!validation.IsValid)
            {
                throw new ArgumentException(string.Join(" ", validation.Issues.Select(issue => issue.Message)), nameof(specification));
            }
            return calibration;
        }

        public static HydraulicCalibrationResult CalibrateHydraulics(
            IReadOnlyList<HydraulicCalibrationSample> samples,
            CalibrationSpecification? options = null)
        {
            ArgumentNullException.ThrowIfNull(samples);
            CalibrationSpecification configured = options ?? CalibrationSpecification.Default;
            ValidationResult validation = configured.Validate();
            if (samples.Count == 0)
            {
                validation.AddError("HYDRAULIC_CALIBRATION_UNDERDETERMINED", "At least one complete hydraulic pressure plateau is required.");
                return new HydraulicCalibrationResult(double.NaN, double.NaN, double.NaN, double.NaN, double.NaN,
                    double.NaN, double.NaN, double.NaN, double.NaN,
                    Array.Empty<HydraulicCalibrationResidual>(), validation);
            }

            List<(double Basis, double Target, double Sigma)> internalData = new();
            List<(double Basis, double Target, double Sigma)> bhaData = new();
            List<(double Basis, double Target, double Sigma)> annularData = new();
            double knownBitCoefficient = samples[0].KnownBitPressureLossCoefficient;
            for (int index = 0; index < samples.Count; index++)
            {
                HydraulicCalibrationSample sample = samples[index];
                if (!HydraulicSampleIsValid(sample))
                {
                    validation.AddError("HYDRAULIC_CALIBRATION_SAMPLE", $"Hydraulic calibration sample {index} contains invalid SI values or uncertainties.");
                    continue;
                }
                if (System.Math.Abs(sample.KnownBitPressureLossCoefficient - knownBitCoefficient) >
                    1.0e-9 * System.Math.Max(1.0, knownBitCoefficient))
                {
                    validation.AddError("HYDRAULIC_CALIBRATION_BIT_REFERENCE",
                        "All hydraulic plateaus in one fit must use the same known bit pressure-loss coefficient.");
                    continue;
                }
                double internalObserved = sample.SurfaceInternalPressure - sample.InternalPressureAboveBit -
                    sample.InternalHydrostaticPressureChange;
                double bitObserved = sample.InternalPressureAboveBit - sample.AnnularPressureAboveBit;
                double annularObserved = sample.AnnularPressureAboveBit - sample.AnnularOutletPressure -
                    sample.AnnularHydrostaticPressureChange;
                internalData.Add((sample.InternalUnitFrictionPressureLoss, internalObserved, sample.InternalPressureUncertainty));
                LocalizedPressureDrops knownLoss = BitRestriction.PressureDrops(
                    sample.KnownBitPressureLossCoefficient, 0.0, sample.BitRestrictionDensity,
                    sample.VolumetricFlowRate);
                bhaData.Add((knownLoss.FlowBasis,
                    bitObserved - knownLoss.BitNozzle,
                    sample.BitPressureUncertainty));
                annularData.Add((sample.AnnularUnitFrictionPressureLoss, annularObserved, sample.AnnularPressureUncertainty));
            }
            if (!validation.IsValid || !TryFitNonnegative(internalData, out double internalMultiplier, out double internalUncertainty) ||
                !TryFitNonnegative(bhaData, out double bhaCoefficient, out double bhaUncertainty) ||
                !TryFitNonnegative(annularData, out double annularMultiplier, out double annularUncertainty))
            {
                if (validation.IsValid)
                {
                    validation.AddError("HYDRAULIC_CALIBRATION_UNDERDETERMINED", "Hydraulic calibration lacks nonzero independent sensitivity for all three loss components.");
                }
                return new HydraulicCalibrationResult(double.NaN, double.NaN, double.NaN, double.NaN, double.NaN,
                    double.NaN, double.NaN, double.NaN, double.NaN,
                    Array.Empty<HydraulicCalibrationResidual>(), validation);
            }

            double bitCoefficient = knownBitCoefficient;

            List<HydraulicCalibrationResidual> residuals = new(samples.Count);
            double normalizedSquareSum = 0.0;
            int normalizedCount = 0;
            for (int index = 0; index < samples.Count; index++)
            {
                HydraulicCalibrationSample sample = samples[index];
                double internalObserved = sample.SurfaceInternalPressure - sample.InternalPressureAboveBit - sample.InternalHydrostaticPressureChange;
                double bitObserved = sample.InternalPressureAboveBit - sample.AnnularPressureAboveBit;
                double annularObserved = sample.AnnularPressureAboveBit - sample.AnnularOutletPressure - sample.AnnularHydrostaticPressureChange;
                double internalResidual = internalMultiplier * sample.InternalUnitFrictionPressureLoss - internalObserved;
                double bitResidual = BitRestriction.PressureDrops(bitCoefficient, bhaCoefficient,
                    sample.BitRestrictionDensity, sample.VolumetricFlowRate).Total - bitObserved;
                double annularResidual = annularMultiplier * sample.AnnularUnitFrictionPressureLoss - annularObserved;
                residuals.Add(new HydraulicCalibrationResidual(index, internalResidual, bitResidual, annularResidual));
                normalizedSquareSum += Square(internalResidual / sample.InternalPressureUncertainty) +
                    Square(bitResidual / sample.BitPressureUncertainty) +
                    Square(annularResidual / sample.AnnularPressureUncertainty);
                normalizedCount += 3;
            }
            double normalizedRms = System.Math.Sqrt(normalizedSquareSum / normalizedCount);
            if (normalizedRms > configured.MaximumNormalizedRootMeanSquareResidual)
            {
                validation.AddError("HYDRAULIC_CALIBRATION_RESIDUAL", "Hydraulic calibration residual exceeds the configured normalized RMS acceptance.");
            }
            return new HydraulicCalibrationResult(
                internalMultiplier, annularMultiplier, bitCoefficient, bhaCoefficient, normalizedRms,
                internalUncertainty, annularUncertainty, 0.0, bhaUncertainty, residuals, validation);
        }

        public static MechanicalCalibrationResult CalibrateMechanicalFriction(
            IReadOnlyList<MechanicalCalibrationSample> samples,
            CalibrationSpecification? options = null)
        {
            ArgumentNullException.ThrowIfNull(samples);
            CalibrationSpecification configured = options ?? CalibrationSpecification.Default;
            ValidationResult validation = configured.Validate();
            if (samples.Count == 0 || samples.Any(sample =>
                !Enum.IsDefined(sample.Observable) || !ValidationNumbers.IsFinite(sample.MeasuredValue) ||
                !ValidationNumbers.IsFinite(sample.Intercept) || !ValidationNumbers.IsFinite(sample.SensitivityPerUnitFriction) ||
                !ValidationNumbers.IsFinite(sample.Uncertainty) || sample.Uncertainty <= 0.0))
            {
                validation.AddError("MECHANICAL_CALIBRATION_SAMPLE", "Mechanical calibration requires finite accepted sliding samples with positive uncertainty.");
                return InvalidMechanical(validation);
            }
            double numerator = 0.0;
            double denominator = 0.0;
            foreach (MechanicalCalibrationSample sample in samples)
            {
                double weight = 1.0 / Square(sample.Uncertainty);
                numerator += weight * sample.SensitivityPerUnitFriction * (sample.MeasuredValue - sample.Intercept);
                denominator += weight * Square(sample.SensitivityPerUnitFriction);
            }
            if (denominator <= 0.0)
            {
                validation.AddError("MECHANICAL_CALIBRATION_UNDERDETERMINED", "Mechanical calibration samples have no friction sensitivity.");
                return InvalidMechanical(validation);
            }
            double unconstrained = numerator / denominator;
            double coefficient = System.Math.Clamp(unconstrained,
                configured.MinimumMechanicalFrictionCoefficient,
                configured.MaximumMechanicalFrictionCoefficient);
            bool onBound = coefficient == configured.MinimumMechanicalFrictionCoefficient ||
                coefficient == configured.MaximumMechanicalFrictionCoefficient;
            List<MechanicalCalibrationResidual> residuals = new(samples.Count);
            foreach ((MechanicalCalibrationSample sample, int index) in samples.Select((sample, index) => (sample, index)))
            {
                double residual = sample.Intercept + sample.SensitivityPerUnitFriction * coefficient - sample.MeasuredValue;
                residuals.Add(new MechanicalCalibrationResidual(index, sample.Observable, residual, residual / sample.Uncertainty));
            }
            double torqueRms = Rms(residuals.Where(item => item.Observable == MechanicalCalibrationObservable.TopTorque));
            double forceRms = Rms(residuals.Where(item => item.Observable == MechanicalCalibrationObservable.HookLoad));
            double combinedRms = Rms(residuals);
            if (combinedRms > configured.MaximumNormalizedRootMeanSquareResidual)
            {
                validation.AddError("MECHANICAL_CALIBRATION_RESIDUAL", "Mechanical calibration residual exceeds the configured normalized RMS acceptance.");
            }
            if (onBound)
            {
                validation.AddWarning("MECHANICAL_CALIBRATION_BOUND", "The fitted friction coefficient lies on a configured bound.");
            }
            return new MechanicalCalibrationResult(
                coefficient, torqueRms, forceRms, combinedRms,
                1.0 / System.Math.Sqrt(denominator), onBound, residuals, validation);
        }

        private static bool HydraulicSampleIsValid(HydraulicCalibrationSample sample) =>
            new[]
            {
                sample.VolumetricFlowRate, sample.SurfaceInternalPressure, sample.InternalPressureAboveBit,
                sample.AnnularPressureAboveBit, sample.AnnularOutletPressure,
                sample.InternalHydrostaticPressureChange, sample.AnnularHydrostaticPressureChange,
                sample.InternalUnitFrictionPressureLoss, sample.AnnularUnitFrictionPressureLoss,
                sample.BitRestrictionDensity, sample.InternalPressureUncertainty,
                sample.BitPressureUncertainty, sample.AnnularPressureUncertainty,
                sample.KnownBitPressureLossCoefficient
            }.All(ValidationNumbers.IsFinite) && sample.BitRestrictionDensity > 0.0 &&
            sample.KnownBitPressureLossCoefficient >= 0.0 &&
            sample.InternalPressureUncertainty > 0.0 && sample.BitPressureUncertainty > 0.0 &&
            sample.AnnularPressureUncertainty > 0.0;

        private static bool TryFitNonnegative(
            IReadOnlyList<(double Basis, double Target, double Sigma)> data,
            out double value,
            out double standardUncertainty)
        {
            double numerator = 0.0;
            double denominator = 0.0;
            foreach ((double basis, double target, double sigma) in data)
            {
                double weight = 1.0 / Square(sigma);
                numerator += weight * basis * target;
                denominator += weight * basis * basis;
            }
            value = denominator > 0.0 ? System.Math.Max(0.0, numerator / denominator) : double.NaN;
            standardUncertainty = denominator > 0.0 ? 1.0 / System.Math.Sqrt(denominator) : double.NaN;
            return denominator > 0.0 && ValidationNumbers.IsFinite(value);
        }

        private static double Rms(IEnumerable<MechanicalCalibrationResidual> values)
        {
            double[] normalized = values.Select(value => value.NormalizedResidual).ToArray();
            return normalized.Length == 0 ? double.NaN : System.Math.Sqrt(normalized.Average(Square));
        }

        private static MechanicalCalibrationResult InvalidMechanical(ValidationResult validation) => new(
            double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, false,
            Array.Empty<MechanicalCalibrationResidual>(), validation);

        private static double Square(double value) => value * value;
    }
}

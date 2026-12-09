namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel;

public sealed record MseSteadyCalibrationSample(
    double WeightOnBit,
    double TorqueOnBit,
    double RateOfPenetration,
    double BitAngularVelocity,
    double ReferenceFormationStrength,
    double TorqueUncertainty,
    double RateOfPenetrationUncertainty);

public sealed record MseSteadyCalibrationResult(
    double KineticFrictionCoefficient,
    double MseToCcsFactor,
    double KineticFrictionStandardUncertainty,
    double MseToCcsStandardUncertainty,
    double NormalizedRootMeanSquareResidual,
    ValidationResult Validation)
{
    public bool IsSuccess => Validation.IsValid;
}

public sealed record DetournaySteadyCalibrationSample(
    double WeightOnBit,
    double TorqueOnBit,
    double RateOfPenetration,
    double BitAngularVelocity,
    double WeightUncertainty,
    double TorqueUncertainty);

public sealed record DetournaySteadyCalibrationResult(
    double IntrinsicSpecificEnergy,
    double CuttingWeightCoefficient,
    double CharacteristicContactLength,
    double KineticFrictionCoefficient,
    double IntrinsicSpecificEnergyStandardUncertainty,
    double CuttingWeightCoefficientStandardUncertainty,
    double CharacteristicContactLengthStandardUncertainty,
    double KineticFrictionStandardUncertainty,
    double NormalizedRootMeanSquareResidual,
    ValidationResult Validation)
{
    public bool IsSuccess => Validation.IsValid;
}

public static class BitModelCalibration
{
    public static MseSteadyCalibrationResult CalibrateMseSteady(
        BitRockSpecification specification,
        IReadOnlyList<MseSteadyCalibrationSample> samples,
        CalibrationSpecification? options = null)
    {
        ArgumentNullException.ThrowIfNull(specification);
        ArgumentNullException.ThrowIfNull(samples);
        CalibrationSpecification configured = options ?? CalibrationSpecification.Default;
        ValidationResult validation = configured.Validate();
        List<(double Friction, double Factor, double FrictionSigma, double FactorSigma)> estimates = new();
        foreach ((MseSteadyCalibrationSample sample, int index) in samples.Select((sample, index) => (sample, index)))
        {
            if (!ValidMseSample(sample))
            {
                validation.AddError("MSE_CALIBRATION_SAMPLE", $"MSE steady sample {index} is not a positive finite drilling observation.");
                continue;
            }
            double observedFriction = sample.TorqueOnBit /
                (specification.BitDiameter * sample.WeightOnBit);
            double denominator = observedFriction * specification.BitDiameter * sample.WeightOnBit *
                sample.BitAngularVelocity / sample.RateOfPenetration;
            double sampleFactor = specification.BitEfficiency * (sample.WeightOnBit + denominator) /
                (sample.ReferenceFormationStrength * specification.BitArea);
            double sampleKinetic = observedFriction * System.Math.Exp(
                specification.StrengthDecayCoefficient * sampleFactor * sample.ReferenceFormationStrength);
            if (!ValidationNumbers.IsFinite(sampleFactor) || sampleFactor <= 0.0 ||
                !ValidationNumbers.IsFinite(sampleKinetic) || sampleKinetic < 0.0)
            {
                validation.AddError("MSE_CALIBRATION_SOLUTION", $"MSE steady sample {index} implies nonphysical parameters.");
                continue;
            }
            double relativeTorque = sample.TorqueUncertainty / sample.TorqueOnBit;
            double relativeRop = sample.RateOfPenetrationUncertainty / sample.RateOfPenetration;
            double sampleFactorSigma = System.Math.Max(1.0e-12,
                sampleFactor * System.Math.Sqrt(relativeTorque * relativeTorque + relativeRop * relativeRop));
            double sampleKineticSigma = System.Math.Max(1.0e-12,
                sampleKinetic * System.Math.Sqrt(relativeTorque * relativeTorque +
                    Square(specification.StrengthDecayCoefficient * sample.ReferenceFormationStrength * sampleFactorSigma)));
            estimates.Add((sampleKinetic, sampleFactor, sampleKineticSigma, sampleFactorSigma));
        }
        if (!validation.IsValid || estimates.Count == 0)
        {
            return InvalidMse(validation);
        }
        (double kinetic, double kineticSigma) = WeightedMean(
            estimates.Select(value => (value.Friction, value.FrictionSigma)));
        (double factor, double factorSigma) = WeightedMean(
            estimates.Select(value => (value.Factor, value.FactorSigma)));
        double normalizedSquares = 0.0;
        int residualCount = 0;
        foreach (MseSteadyCalibrationSample sample in samples)
        {
            double strength = factor * sample.ReferenceFormationStrength;
            double friction = kinetic * System.Math.Exp(-specification.StrengthDecayCoefficient * strength);
            double predictedTorque = friction * specification.BitDiameter * sample.WeightOnBit;
            double protectedDenominator = System.Math.Max(
                strength * specification.BitArea / specification.BitEfficiency - sample.WeightOnBit,
                specification.DenominatorMargin);
            double predictedRop = friction * specification.BitDiameter * sample.WeightOnBit *
                sample.BitAngularVelocity / protectedDenominator;
            normalizedSquares += Square((predictedTorque - sample.TorqueOnBit) / sample.TorqueUncertainty) +
                Square((predictedRop - sample.RateOfPenetration) / sample.RateOfPenetrationUncertainty);
            residualCount += 2;
        }
        double normalizedRms = System.Math.Sqrt(normalizedSquares / residualCount);
        if (normalizedRms > configured.MaximumNormalizedRootMeanSquareResidual)
        {
            validation.AddError("MSE_CALIBRATION_RESIDUAL", "MSE steady calibration residual exceeds the configured normalized RMS acceptance.");
        }
        return new MseSteadyCalibrationResult(
            kinetic, factor, kineticSigma, factorSigma, normalizedRms, validation);
    }

    public static DetournaySteadyCalibrationResult CalibrateDetournayPhaseTwo(
        DetournayBitRockSpecification specification,
        IReadOnlyList<DetournaySteadyCalibrationSample> samples,
        CalibrationSpecification? options = null)
    {
        ArgumentNullException.ThrowIfNull(specification);
        ArgumentNullException.ThrowIfNull(samples);
        CalibrationSpecification configured = options ?? CalibrationSpecification.Default;
        ValidationResult validation = configured.Validate();
        List<(double Depth, double Weight, double Torque, double AngularVelocity, double WeightSigma, double TorqueSigma)> values = new();
        foreach ((DetournaySteadyCalibrationSample sample, int index) in samples.Select((sample, index) => (sample, index)))
        {
            if (!ValidDetournaySample(sample))
            {
                validation.AddError("DETOURNAY_CALIBRATION_SAMPLE", $"Detournay steady sample {index} is not a positive finite drilling observation.");
                continue;
            }
            double depth = 2.0 * System.Math.PI * sample.RateOfPenetration / sample.BitAngularVelocity;
            if (depth < specification.PhaseTransitionDepthOfCut)
            {
                continue;
            }
            double scaledWeight = sample.WeightOnBit /
                (specification.BitRadius * (1.0 - specification.InnerRadiusRatio));
            double scaledTorque = 2.0 * sample.TorqueOnBit /
                (specification.BitRadius * specification.BitRadius *
                 (1.0 - specification.InnerRadiusRatio * specification.InnerRadiusRatio));
            double weightSigma = sample.WeightUncertainty /
                (specification.BitRadius * (1.0 - specification.InnerRadiusRatio));
            double torqueSigma = 2.0 * sample.TorqueUncertainty /
                (specification.BitRadius * specification.BitRadius *
                 (1.0 - specification.InnerRadiusRatio * specification.InnerRadiusRatio));
            values.Add((depth, scaledWeight, scaledTorque, sample.BitAngularVelocity, weightSigma, torqueSigma));
        }
        if (!validation.IsValid || values.Count < 3 ||
            !TryLinearFit(values.Select(value => (value.Depth, value.Weight, value.WeightSigma)),
                out LinearFit weightFit))
        {
            if (validation.IsValid)
            {
                validation.AddError("DETOURNAY_CALIBRATION_UNDERDETERMINED",
                    "At least three sufficiently distinct phase-II depth-of-cut observations are required.");
            }
            return InvalidDetournay(validation);
        }
        double contactProduct = weightFit.Intercept;
        double contactLength = contactProduct / specification.ContactStrength;
        if (contactProduct <= 0.0 || !ValidationNumbers.IsFinite(contactProduct) ||
            !TryDetournayTorqueFit(specification, values, contactProduct,
                out DetournayTorqueFit torqueFit))
        {
            validation.AddError("DETOURNAY_CALIBRATION_SOLUTION",
                "Phase-II observations do not provide an observable positive contact contribution and cutting slope.");
            return InvalidDetournay(validation);
        }
        double epsilon = torqueFit.IntrinsicSpecificEnergy;
        double zeta = weightFit.Slope / epsilon;
        double kinetic = torqueFit.KineticFrictionCoefficient;
        if (epsilon <= 0.0 || zeta <= 0.0 || contactLength <= 0.0 || kinetic < 0.0 ||
            !new[] { epsilon, zeta, contactLength, kinetic }.All(ValidationNumbers.IsFinite))
        {
            validation.AddError("DETOURNAY_CALIBRATION_SOLUTION", "Phase-II regression implies nonphysical Detournay parameters.");
            return InvalidDetournay(validation);
        }
        double epsilonSigma = torqueFit.IntrinsicSpecificEnergyStandardUncertainty;
        double zetaSigma = System.Math.Abs(zeta) * System.Math.Sqrt(
            Square(weightFit.SlopeStandardUncertainty / weightFit.Slope) +
            Square(epsilonSigma / epsilon));
        double contactLengthSigma = weightFit.InterceptStandardUncertainty /
            specification.ContactStrength;
        double kineticSigma = System.Math.Sqrt(
            Square(torqueFit.KineticFrictionStandardUncertainty) +
            Square(kinetic * weightFit.InterceptStandardUncertainty / contactProduct));
        double normalizedRms = System.Math.Sqrt(0.5 *
            (weightFit.NormalizedRootMeanSquareResidual * weightFit.NormalizedRootMeanSquareResidual +
             torqueFit.NormalizedRootMeanSquareResidual * torqueFit.NormalizedRootMeanSquareResidual));
        if (normalizedRms > configured.MaximumNormalizedRootMeanSquareResidual)
        {
            validation.AddError("DETOURNAY_CALIBRATION_RESIDUAL", "Detournay phase-II calibration residual exceeds the configured normalized RMS acceptance.");
        }
        return new DetournaySteadyCalibrationResult(
            epsilon, zeta, contactLength, kinetic,
            epsilonSigma, zetaSigma, contactLengthSigma, kineticSigma,
            normalizedRms, validation);
    }

    private static bool ValidMseSample(MseSteadyCalibrationSample sample) =>
        new[]
        {
            sample.WeightOnBit, sample.TorqueOnBit, sample.RateOfPenetration,
            sample.BitAngularVelocity, sample.ReferenceFormationStrength,
            sample.TorqueUncertainty, sample.RateOfPenetrationUncertainty
        }.All(ValidationNumbers.IsFinite) && sample.WeightOnBit > 0.0 &&
        sample.TorqueOnBit > 0.0 && sample.RateOfPenetration > 0.0 &&
        sample.BitAngularVelocity > 0.0 && sample.ReferenceFormationStrength > 0.0 &&
        sample.TorqueUncertainty > 0.0 && sample.RateOfPenetrationUncertainty > 0.0;

    private static bool ValidDetournaySample(DetournaySteadyCalibrationSample sample) =>
        new[]
        {
            sample.WeightOnBit, sample.TorqueOnBit, sample.RateOfPenetration,
            sample.BitAngularVelocity, sample.WeightUncertainty, sample.TorqueUncertainty
        }.All(ValidationNumbers.IsFinite) && sample.WeightOnBit > 0.0 &&
        sample.TorqueOnBit > 0.0 && sample.RateOfPenetration > 0.0 &&
        sample.BitAngularVelocity > 0.0 && sample.WeightUncertainty > 0.0 &&
        sample.TorqueUncertainty > 0.0;

    private static (double Mean, double StandardUncertainty) WeightedMean(
        IEnumerable<(double Value, double Sigma)> values)
    {
        double numerator = 0.0;
        double denominator = 0.0;
        foreach ((double value, double sigma) in values)
        {
            double weight = 1.0 / Square(sigma);
            numerator += weight * value;
            denominator += weight;
        }
        return (numerator / denominator, 1.0 / System.Math.Sqrt(denominator));
    }

    private static bool TryLinearFit(
        IEnumerable<(double X, double Y, double Sigma)> input,
        out LinearFit fit)
    {
        (double X, double Y, double Sigma)[] values = input.ToArray();
        double s = values.Sum(value => 1.0 / Square(value.Sigma));
        double sx = values.Sum(value => value.X / Square(value.Sigma));
        double sy = values.Sum(value => value.Y / Square(value.Sigma));
        double sxx = values.Sum(value => value.X * value.X / Square(value.Sigma));
        double sxy = values.Sum(value => value.X * value.Y / Square(value.Sigma));
        double determinant = s * sxx - sx * sx;
        if (values.Length < 3 || determinant <= 1.0e-24 * System.Math.Max(1.0, s * sxx))
        {
            fit = default;
            return false;
        }
        double slope = (s * sxy - sx * sy) / determinant;
        double intercept = (sxx * sy - sx * sxy) / determinant;
        double normalizedSquares = values.Sum(value =>
            Square((intercept + slope * value.X - value.Y) / value.Sigma));
        fit = new LinearFit(
            slope,
            intercept,
            System.Math.Sqrt(s / determinant),
            System.Math.Sqrt(sxx / determinant),
            System.Math.Sqrt(normalizedSquares / values.Length));
        return true;
    }

    private static bool TryDetournayTorqueFit(
        DetournayBitRockSpecification specification,
        IReadOnlyList<(double Depth, double Weight, double Torque, double AngularVelocity, double WeightSigma, double TorqueSigma)> values,
        double contactProduct,
        out DetournayTorqueFit fit)
    {
        double normal11 = 0.0;
        double normal12 = 0.0;
        double normal22 = 0.0;
        double right1 = 0.0;
        double right2 = 0.0;
        foreach ((double depth, _, double torque, double angularVelocity, _, double sigma) in values)
        {
            double speed = System.Math.Abs(angularVelocity);
            double stribeckFraction = System.Math.Exp(-System.Math.Pow(
                speed / specification.StribeckAngularVelocity,
                specification.StribeckExponent));
            double x1 = depth;
            double x2 = specification.BitConstant * contactProduct * (1.0 - stribeckFraction);
            double adjustedTorque = torque - specification.BitConstant * contactProduct *
                (specification.StaticFrictionCoefficient * stribeckFraction +
                 specification.ViscousFrictionCoefficient * speed);
            double weight = 1.0 / Square(sigma);
            normal11 += weight * x1 * x1;
            normal12 += weight * x1 * x2;
            normal22 += weight * x2 * x2;
            right1 += weight * x1 * adjustedTorque;
            right2 += weight * x2 * adjustedTorque;
        }
        double determinant = normal11 * normal22 - normal12 * normal12;
        if (determinant <= 1.0e-24 * System.Math.Max(1.0, normal11 * normal22))
        {
            fit = default;
            return false;
        }
        double epsilon = (normal22 * right1 - normal12 * right2) / determinant;
        double kinetic = (normal11 * right2 - normal12 * right1) / determinant;
        double normalizedSquares = 0.0;
        foreach ((double depth, _, double torque, double angularVelocity, _, double sigma) in values)
        {
            double speed = System.Math.Abs(angularVelocity);
            double stribeckFraction = System.Math.Exp(-System.Math.Pow(
                speed / specification.StribeckAngularVelocity,
                specification.StribeckExponent));
            double friction = kinetic * (1.0 - stribeckFraction) +
                specification.StaticFrictionCoefficient * stribeckFraction +
                specification.ViscousFrictionCoefficient * speed;
            double predicted = epsilon * depth +
                specification.BitConstant * contactProduct * friction;
            normalizedSquares += Square((predicted - torque) / sigma);
        }
        fit = new DetournayTorqueFit(
            epsilon,
            kinetic,
            System.Math.Sqrt(normal22 / determinant),
            System.Math.Sqrt(normal11 / determinant),
            System.Math.Sqrt(normalizedSquares / values.Count));
        return true;
    }

    private static MseSteadyCalibrationResult InvalidMse(ValidationResult validation) => new(
        double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, validation);

    private static DetournaySteadyCalibrationResult InvalidDetournay(ValidationResult validation) => new(
        double.NaN, double.NaN, double.NaN, double.NaN,
        double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, validation);

    private static double Square(double value) => value * value;

    private readonly record struct LinearFit(
        double Slope,
        double Intercept,
        double SlopeStandardUncertainty,
        double InterceptStandardUncertainty,
        double NormalizedRootMeanSquareResidual);

    private readonly record struct DetournayTorqueFit(
        double IntrinsicSpecificEnergy,
        double KineticFrictionCoefficient,
        double IntrinsicSpecificEnergyStandardUncertainty,
        double KineticFrictionStandardUncertainty,
        double NormalizedRootMeanSquareResidual);
}

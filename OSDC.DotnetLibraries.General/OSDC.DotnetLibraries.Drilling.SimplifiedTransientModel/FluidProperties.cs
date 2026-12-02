namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    /// <summary>
    /// Six-parameter effective bulk-mud density correlation using pressure in Pa and temperature in K.
    /// </summary>
    public sealed record BulkMudPvtModel(double A, double B, double C, double D, double E, double F)
    {
        private const double MachineEpsilon = 2.2204460492503131e-16;
        /// <summary>
        /// Calculates mass density in kg/m3.
        /// </summary>
        public double Density(double pressure, double temperature)
        {
            return A + B * temperature + (C + D * temperature) * pressure +
                (E + F * temperature) * pressure * pressure;
        }

        /// <summary>
        /// Calculates the isothermal pressure derivative of density in kg/(m3.Pa).
        /// </summary>
        public double DensityPressureDerivative(double pressure, double temperature)
        {
            return C + D * temperature + 2.0 * (E + F * temperature) * pressure;
        }

        /// <summary>
        /// Calculates the effective isothermal bulk modulus in Pa.
        /// </summary>
        public double BulkModulus(double pressure, double temperature)
        {
            return Density(pressure, temperature) / DensityPressureDerivative(pressure, temperature);
        }

        /// <summary>
        /// Returns a six-parameter small-composition correction. A positive fraction replaces
        /// reference mud volume by the other component; a small negative fraction removes HGS.
        /// </summary>
        public BulkMudPvtModel Blend(BulkMudPvtModel other, double fraction)
        {
            ArgumentNullException.ThrowIfNull(other);
            if (!ValidationNumbers.IsFinite(fraction))
            {
                throw new ArgumentOutOfRangeException(nameof(fraction));
            }
            double reference = 1.0 - fraction;
            return new BulkMudPvtModel(
                reference * A + fraction * other.A,
                reference * B + fraction * other.B,
                reference * C + fraction * other.C,
                reference * D + fraction * other.D,
                reference * E + fraction * other.E,
                reference * F + fraction * other.F);
        }

        /// <summary>
        /// Analytically inverts the pressure-quadratic density correlation on a validated monotonic interval.
        /// </summary>
        public bool TryPressureFromDensity(
            double density,
            double temperature,
            double minimumPressure,
            double maximumPressure,
            out double pressure)
        {
            pressure = double.NaN;
            if (!ValidationNumbers.IsFinite(density) || !ValidationNumbers.IsFinite(temperature) ||
                !ValidationNumbers.IsFinite(minimumPressure) || !ValidationNumbers.IsFinite(maximumPressure) ||
                maximumPressure < minimumPressure)
            {
                return false;
            }

            double minimumDensity = Density(minimumPressure, temperature);
            double maximumDensity = Density(maximumPressure, temperature);
            double densityTolerance = 32.0 * MachineEpsilon *
                System.Math.Max(System.Math.Max(System.Math.Abs(minimumDensity), System.Math.Abs(maximumDensity)), 1.0);
            if (density < minimumDensity - densityTolerance || density > maximumDensity + densityTolerance)
            {
                return false;
            }
            double boundedDensity = System.Math.Clamp(density, minimumDensity, maximumDensity);
            double constant = A + B * temperature - boundedDensity;
            double linear = C + D * temperature;
            double quadratic = E + F * temperature;
            if (quadratic == 0.0)
            {
                if (linear == 0.0)
                {
                    return false;
                }
                pressure = System.Math.Clamp(-constant / linear, minimumPressure, maximumPressure);
                return ValidationNumbers.IsFinite(pressure);
            }

            double discriminant = linear * linear - 4.0 * quadratic * constant;
            double discriminantTolerance = 32.0 * MachineEpsilon *
                System.Math.Max(linear * linear + System.Math.Abs(4.0 * quadratic * constant), 1.0);
            if (discriminant < -discriminantTolerance)
            {
                return false;
            }
            double squareRoot = System.Math.Sqrt(System.Math.Max(0.0, discriminant));
            double q = -0.5 * (linear + System.Math.CopySign(squareRoot, linear));
            double first = q / quadratic;
            double second = q == 0.0 ? -linear / (2.0 * quadratic) : constant / q;
            if (IsWithin(first, minimumPressure, maximumPressure))
            {
                pressure = System.Math.Clamp(first, minimumPressure, maximumPressure);
                return true;
            }
            if (IsWithin(second, minimumPressure, maximumPressure))
            {
                pressure = System.Math.Clamp(second, minimumPressure, maximumPressure);
                return true;
            }
            return false;
        }

        private static bool IsWithin(double value, double minimum, double maximum)
        {
            double tolerance = 32.0 * MachineEpsilon *
                System.Math.Max(System.Math.Max(System.Math.Abs(minimum), System.Math.Abs(maximum)), 1.0);
            return ValidationNumbers.IsFinite(value) && value >= minimum - tolerance && value <= maximum + tolerance;
        }

        public ValidationResult Validate(PressureTemperatureRange range)
        {
            ArgumentNullException.ThrowIfNull(range);
            ValidationResult result = new();
            if (!ValidationNumbers.IsFinite(range.MinimumPressure) ||
                !ValidationNumbers.IsFinite(range.MaximumPressure) ||
                range.MinimumPressure < 0.0 ||
                range.MaximumPressure < range.MinimumPressure)
            {
                result.AddError("PVT_PRESSURE_RANGE", "The PVT pressure range must be finite, nonnegative, and ordered in Pa.");
                return result;
            }
            if (!ValidationNumbers.IsFinite(range.MinimumTemperature) ||
                !ValidationNumbers.IsFinite(range.MaximumTemperature) ||
                range.MinimumTemperature <= 0.0 ||
                range.MaximumTemperature < range.MinimumTemperature)
            {
                result.AddError("PVT_TEMPERATURE_RANGE", "The PVT temperature range must be finite, positive, and ordered in K.");
                return result;
            }

            foreach ((double pressure, double temperature) in EvaluationPoints(range))
            {
                double density = Density(pressure, temperature);
                double derivative = DensityPressureDerivative(pressure, temperature);
                if (!ValidationNumbers.IsFinite(density) || density <= 0.0)
                {
                    result.AddError("PVT_NONPOSITIVE_DENSITY", $"Bulk-mud density is not positive at p={pressure:R} Pa and T={temperature:R} K.");
                    break;
                }
                if (!ValidationNumbers.IsFinite(derivative) || derivative <= 0.0)
                {
                    result.AddError("PVT_NONPOSITIVE_COMPRESSIBILITY", $"The pressure derivative of density is not positive at p={pressure:R} Pa and T={temperature:R} K.");
                    break;
                }
            }
            return result;
        }

        private static IEnumerable<(double Pressure, double Temperature)> EvaluationPoints(PressureTemperatureRange range)
        {
            for (int pressureIndex = 0; pressureIndex <= 8; pressureIndex++)
            {
                double pressure = range.MinimumPressure +
                    (range.MaximumPressure - range.MinimumPressure) * pressureIndex / 8.0;
                for (int temperatureIndex = 0; temperatureIndex <= 4; temperatureIndex++)
                {
                    double temperature = range.MinimumTemperature +
                        (range.MaximumTemperature - range.MinimumTemperature) * temperatureIndex / 4.0;
                    yield return (pressure, temperature);
                }
            }
        }
    }

    /// <summary>
    /// Six-coefficient pressure-temperature polynomial for a scalar property in SI.
    /// </summary>
    public sealed record PressureTemperaturePolynomial(double A, double B, double C, double D, double E, double F)
    {
        public double Evaluate(double pressure, double temperature)
        {
            return A + B * temperature + (C + D * temperature) * pressure +
                (E + F * temperature) * pressure * pressure;
        }

        public static PressureTemperaturePolynomial Constant(double value) => new(value, 0.0, 0.0, 0.0, 0.0, 0.0);
    }

    public enum RheologyModelKind
    {
        PowerLaw,
        HerschelBulkley
    }

    public sealed record PowerLawProperties(
        double ConsistencyIndex,
        double FlowIndex,
        double EffectiveViscosity,
        double ShearStress,
        double YieldStress = 0.0);

    /// <summary>
    /// Pressure-temperature-dependent power-law rheology in Pa, s, and K.
    /// </summary>
    public class PowerLawRheologyModel
    {
        public PowerLawRheologyModel(
            PressureTemperaturePolynomial consistencyIndex,
            PressureTemperaturePolynomial flowIndex,
            double minimumShearRate)
        {
            ConsistencyIndex = consistencyIndex ?? throw new ArgumentNullException(nameof(consistencyIndex));
            FlowIndex = flowIndex ?? throw new ArgumentNullException(nameof(flowIndex));
            MinimumShearRate = minimumShearRate;
        }

        public PressureTemperaturePolynomial ConsistencyIndex { get; }
        public PressureTemperaturePolynomial FlowIndex { get; }
        public virtual RheologyModelKind Kind => RheologyModelKind.PowerLaw;

        /// <summary>
        /// Minimum absolute shear rate in 1/s used to regularize effective viscosity.
        /// </summary>
        public double MinimumShearRate { get; }

        public virtual PowerLawProperties Evaluate(double pressure, double temperature, double shearRate)
        {
            double consistency = ConsistencyIndex.Evaluate(pressure, temperature);
            double index = FlowIndex.Evaluate(pressure, temperature);
            double absoluteRate = System.Math.Abs(shearRate);
            double regularizedRate = System.Math.Max(absoluteRate, MinimumShearRate);
            double viscosity = consistency * System.Math.Pow(regularizedRate, index - 1.0);
            double stress = consistency * System.Math.Pow(absoluteRate, index) * System.Math.Sign(shearRate);
            return new PowerLawProperties(consistency, index, viscosity, stress);
        }

        public virtual ValidationResult Validate(PressureTemperatureRange range)
        {
            ArgumentNullException.ThrowIfNull(range);
            ValidationResult result = new();
            if (!ValidationNumbers.IsFinite(MinimumShearRate) || MinimumShearRate <= 0.0)
            {
                result.AddError("RHEOLOGY_MINIMUM_SHEAR_RATE", "Minimum shear rate must be finite and positive in 1/s.");
                return result;
            }

            for (int pressureIndex = 0; pressureIndex <= 8; pressureIndex++)
            {
                double pressure = range.MinimumPressure +
                    (range.MaximumPressure - range.MinimumPressure) * pressureIndex / 8.0;
                for (int temperatureIndex = 0; temperatureIndex <= 4; temperatureIndex++)
                {
                    double temperature = range.MinimumTemperature +
                        (range.MaximumTemperature - range.MinimumTemperature) * temperatureIndex / 4.0;
                    double consistency = ConsistencyIndex.Evaluate(pressure, temperature);
                    double index = FlowIndex.Evaluate(pressure, temperature);
                    if (!ValidationNumbers.IsFinite(consistency) || consistency <= 0.0)
                    {
                        result.AddError("RHEOLOGY_INVALID_CONSISTENCY", $"Consistency index must be positive at p={pressure:R} Pa and T={temperature:R} K.");
                        return result;
                    }
                    if (!ValidationNumbers.IsFinite(index) || index <= 0.0 || index > 1.0)
                    {
                        result.AddError("RHEOLOGY_INVALID_FLOW_INDEX", $"Flow index must be in (0, 1] at p={pressure:R} Pa and T={temperature:R} K.");
                        return result;
                    }
                }
            }
            return result;
        }
    }

    /// <summary>
    /// Pressure-temperature-dependent Herschel-Bulkley rheology. Yield stress is in Pa,
    /// consistency index in Pa.s^n, flow index is dimensionless, and shear rate is in 1/s.
    /// </summary>
    public sealed class HerschelBulkleyRheologyModel : PowerLawRheologyModel
    {
        public HerschelBulkleyRheologyModel(
            PressureTemperaturePolynomial yieldStress,
            PressureTemperaturePolynomial consistencyIndex,
            PressureTemperaturePolynomial flowIndex,
            double minimumShearRate)
            : base(consistencyIndex, flowIndex, minimumShearRate)
        {
            YieldStress = yieldStress ?? throw new ArgumentNullException(nameof(yieldStress));
        }

        public PressureTemperaturePolynomial YieldStress { get; }
        public override RheologyModelKind Kind => RheologyModelKind.HerschelBulkley;

        public override PowerLawProperties Evaluate(double pressure, double temperature, double shearRate)
        {
            PowerLawProperties powerLaw = base.Evaluate(pressure, temperature, shearRate);
            double yieldStress = YieldStress.Evaluate(pressure, temperature);
            double absoluteRate = System.Math.Abs(shearRate);
            double regularizedRate = System.Math.Max(absoluteRate, MinimumShearRate);
            double effectiveViscosity = yieldStress / regularizedRate +
                powerLaw.ConsistencyIndex * System.Math.Pow(regularizedRate, powerLaw.FlowIndex - 1.0);
            double stress = absoluteRate == 0.0
                ? 0.0
                : System.Math.Sign(shearRate) *
                  (yieldStress + powerLaw.ConsistencyIndex * System.Math.Pow(absoluteRate, powerLaw.FlowIndex));
            return powerLaw with
            {
                EffectiveViscosity = effectiveViscosity,
                ShearStress = stress,
                YieldStress = yieldStress
            };
        }

        public override ValidationResult Validate(PressureTemperatureRange range)
        {
            ValidationResult result = base.Validate(range);
            if (!result.IsValid)
            {
                return result;
            }
            for (int pressureIndex = 0; pressureIndex <= 8; pressureIndex++)
            {
                double pressure = range.MinimumPressure +
                    (range.MaximumPressure - range.MinimumPressure) * pressureIndex / 8.0;
                for (int temperatureIndex = 0; temperatureIndex <= 4; temperatureIndex++)
                {
                    double temperature = range.MinimumTemperature +
                        (range.MaximumTemperature - range.MinimumTemperature) * temperatureIndex / 4.0;
                    double yieldStress = YieldStress.Evaluate(pressure, temperature);
                    if (!ValidationNumbers.IsFinite(yieldStress) || yieldStress < 0.0)
                    {
                        result.AddError("RHEOLOGY_INVALID_YIELD_STRESS",
                            $"Yield stress must be nonnegative at p={pressure:R} Pa and T={temperature:R} K.");
                        return result;
                    }
                }
            }
            return result;
        }
    }
}

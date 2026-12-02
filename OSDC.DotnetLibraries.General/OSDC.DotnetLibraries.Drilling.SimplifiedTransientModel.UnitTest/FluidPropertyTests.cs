namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest
{
    [TestFixture]
    public class FluidPropertyTests
    {
        [Test]
        public void SixParameterPvtCalculatesDensityDerivativeAndBulkModulus()
        {
            BulkMudPvtModel model = new(1000.0, -0.1, 5.0e-7, 1.0e-10, 2.0e-15, 0.0);
            const double pressure = 10.0e6;
            const double temperature = 320.0;

            double expectedDensity = 1000.0 - 0.1 * temperature +
                (5.0e-7 + 1.0e-10 * temperature) * pressure + 2.0e-15 * pressure * pressure;
            double expectedDerivative = 5.0e-7 + 1.0e-10 * temperature + 4.0e-15 * pressure;

            Assert.That(model.Density(pressure, temperature), Is.EqualTo(expectedDensity).Within(1.0e-12));
            Assert.That(model.DensityPressureDerivative(pressure, temperature), Is.EqualTo(expectedDerivative).Within(1.0e-18));
            Assert.That(model.BulkModulus(pressure, temperature), Is.EqualTo(expectedDensity / expectedDerivative).Within(1.0e-3));
        }

        [Test]
        public void PvtRejectsNonpositiveCompressibility()
        {
            BulkMudPvtModel model = new(1000.0, 0.0, -1.0e-7, 0.0, 0.0, 0.0);
            ValidationResult result = model.Validate(new PressureTemperatureRange(1.0e5, 50.0e6, 280.0, 400.0));

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Issues.Any(issue => issue.Code == "PVT_NONPOSITIVE_COMPRESSIBILITY"), Is.True);
        }

        [TestCase(100000.0)]
        [TestCase(10000000.0)]
        [TestCase(50000000.0)]
        public void QuadraticPvtDensityInversionRecoversPressure(double expectedPressure)
        {
            BulkMudPvtModel model = new(1000.0, -0.1, 5.0e-7, 1.0e-10, 2.0e-15, 1.0e-18);
            const double temperature = 320.0;
            double density = model.Density(expectedPressure, temperature);

            bool success = model.TryPressureFromDensity(
                density, temperature, 100000.0, 50000000.0, out double pressure);

            Assert.That(success, Is.True);
            Assert.That(pressure, Is.EqualTo(expectedPressure).Within(1.0e-6));
        }

        [Test]
        public void LinearPvtDensityInversionRecoversPressureAndRejectsOutOfRangeDensity()
        {
            BulkMudPvtModel model = new(1000.0, 0.0, 5.0e-7, 0.0, 0.0, 0.0);
            const double temperature = 300.0;
            const double expectedPressure = 12000000.0;

            bool success = model.TryPressureFromDensity(
                model.Density(expectedPressure, temperature), temperature,
                100000.0, 50000000.0, out double pressure);
            bool outside = model.TryPressureFromDensity(
                model.Density(60000000.0, temperature), temperature,
                100000.0, 50000000.0, out _);

            Assert.That(success, Is.True);
            Assert.That(pressure, Is.EqualTo(expectedPressure).Within(1.0e-6));
            Assert.That(outside, Is.False);
        }

        [Test]
        public void PowerLawUsesMinimumShearRateOnlyForEffectiveViscosity()
        {
            PowerLawRheologyModel model = new(
                PressureTemperaturePolynomial.Constant(0.2),
                PressureTemperaturePolynomial.Constant(0.6),
                0.01);

            PowerLawProperties atRest = model.Evaluate(1.0e5, 300.0, 0.0);
            PowerLawProperties flowing = model.Evaluate(1.0e5, 300.0, 4.0);

            Assert.That(atRest.ShearStress, Is.Zero);
            Assert.That(atRest.EffectiveViscosity, Is.EqualTo(0.2 * System.Math.Pow(0.01, -0.4)).Within(1.0e-12));
            Assert.That(flowing.ShearStress, Is.EqualTo(0.2 * System.Math.Pow(4.0, 0.6)).Within(1.0e-12));
        }

        [Test]
        public void HerschelBulkleyAddsYieldStressToFlowingStressAndApparentViscosity()
        {
            HerschelBulkleyRheologyModel model = new(
                PressureTemperaturePolynomial.Constant(5.0),
                PressureTemperaturePolynomial.Constant(0.2),
                PressureTemperaturePolynomial.Constant(0.6),
                0.01);

            PowerLawProperties atRest = model.Evaluate(1.0e5, 300.0, 0.0);
            PowerLawProperties flowing = model.Evaluate(1.0e5, 300.0, 4.0);

            Assert.That(model.Kind, Is.EqualTo(RheologyModelKind.HerschelBulkley));
            Assert.That(atRest.ShearStress, Is.Zero);
            Assert.That(atRest.EffectiveViscosity,
                Is.EqualTo(5.0 / 0.01 + 0.2 * System.Math.Pow(0.01, -0.4)).Within(1.0e-10));
            Assert.That(flowing.ShearStress,
                Is.EqualTo(5.0 + 0.2 * System.Math.Pow(4.0, 0.6)).Within(1.0e-12));
            Assert.That(flowing.YieldStress, Is.EqualTo(5.0));
        }

        [Test]
        public void HerschelBulkleyRejectsNegativeYieldStress()
        {
            HerschelBulkleyRheologyModel model = new(
                PressureTemperaturePolynomial.Constant(-1.0),
                PressureTemperaturePolynomial.Constant(0.2),
                PressureTemperaturePolynomial.Constant(0.6),
                0.01);

            ValidationResult result = model.Validate(
                new PressureTemperatureRange(1.0e5, 50.0e6, 280.0, 400.0));

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Issues.Any(issue => issue.Code == "RHEOLOGY_INVALID_YIELD_STRESS"), Is.True);
        }
    }
}

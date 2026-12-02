namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest
{
    [TestFixture]
    public class PreparedGridTests
    {
        [Test]
        public void BottomCellAccommodatesPipeAboveRotaryTableAndContainsInitialBit()
        {
            SimulationSpecification specification = CreateSpecification(
                blockPosition: 12.0,
                bitDepth: 995.0,
                bottomHoleDepth: 1000.0,
                wellboreBoundary: 900.0);

            GridBuildResult result = PreparedGridBuilder.Build(specification);

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Grid, Is.Not.Null);
            Assert.That(result.Grid!.BottomCell.Length, Is.GreaterThanOrEqualTo(12.0));
            Assert.That(result.Grid.BottomCell.ContainsInitialBit, Is.True);
            Assert.That(result.Grid.BottomCell.InitialActiveLength, Is.EqualTo(7.0).Within(1.0e-9));
            Assert.That(result.Grid.BottomCell.InternalTemperature, Is.GreaterThan(290.0));
            Assert.That(result.Grid.BottomCell.Inclination, Is.Zero.Within(1.0e-12));
        }

        [Test]
        public void ExactBoundaryThatMakesBottomCellTooShortIsRejected()
        {
            SimulationSpecification specification = CreateSpecification(
                blockPosition: 12.0,
                bitDepth: 998.0,
                bottomHoleDepth: 1000.0,
                wellboreBoundary: 995.0);

            GridBuildResult result = PreparedGridBuilder.Build(specification);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Validation.Issues.Any(issue => issue.Code == "GRID_BOTTOM_ELEMENT_TOO_SHORT"), Is.True, JoinIssues(result.Validation));
        }

        [Test]
        public void BottomCellMayBeShorterThanNominalWhenItAccommodatesPipeAboveTable()
        {
            SimulationSpecification specification = CreateSpecification(
                blockPosition: 10.0,
                bitDepth: 998.0,
                bottomHoleDepth: 1000.0,
                wellboreBoundary: 985.0);

            GridBuildResult result = PreparedGridBuilder.Build(specification);

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Grid!.BottomCell.Length, Is.EqualTo(15.0).Within(1.0e-9));
            Assert.That(result.Grid.BottomCell.Length, Is.LessThan(30.0));
        }

        [Test]
        public void DrillStringLengthMustMatchBlockPositionAndBitDepth()
        {
            SimulationSpecification specification = CreateSpecification(
                blockPosition: 12.0,
                bitDepth: 995.0,
                bottomHoleDepth: 1000.0,
                wellboreBoundary: 900.0,
                activeStringLength: 1000.0);

            ValidationResult result = SimulationValidator.Validate(specification);

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Issues.Any(issue => issue.Code == "DRILL_STRING_LENGTH"), Is.True, JoinIssues(result));
        }

        private static SimulationSpecification CreateSpecification(
            double blockPosition,
            double bitDepth,
            double bottomHoleDepth,
            double wellboreBoundary,
            double? activeStringLength = null)
        {
            double stringLength = activeStringLength ?? blockPosition + bitDepth;
            TemperatureProfile internalTemperature = new(new[]
            {
                new TemperaturePoint(0.0, 290.0),
                new TemperaturePoint(bottomHoleDepth, 350.0)
            });
            TemperatureProfile annularTemperature = new(new[]
            {
                new TemperaturePoint(0.0, 288.0),
                new TemperaturePoint(bottomHoleDepth, 345.0)
            });

            return new SimulationSpecification(
                new InitializationGeometry(blockPosition, bitDepth, bottomHoleDepth),
                new GridOptions(30.0, 5.0, 60.0),
                new[]
                {
                    new DrillStringSection(0.0, stringLength, 0.127, 0.1086, 29.0, 2.05e11, 0.29, 0.15)
                },
                new[]
                {
                    new WellboreSection(0.0, wellboreBoundary, 0.216),
                    new WellboreSection(wellboreBoundary, bottomHoleDepth, 0.216)
                },
                new[]
                {
                    new TrajectoryStation(0.0, 0.0, 0.0),
                    new TrajectoryStation(bottomHoleDepth, 0.0, 0.0)
                },
                new FixedTemperatureProfiles(internalTemperature, annularTemperature),
                new BulkMudPvtModel(1000.0, 0.0, 5.0e-7, 0.0, 0.0, 0.0),
                new PowerLawRheologyModel(
                    PressureTemperaturePolynomial.Constant(0.2),
                    PressureTemperaturePolynomial.Constant(0.7),
                    0.01),
                new PressureTemperatureRange(1.0e5, 100.0e6, 280.0, 400.0));
        }

        private static string JoinIssues(ValidationResult result)
        {
            return string.Join(Environment.NewLine, result.Issues.Select(issue => $"{issue.Code}: {issue.Message}"));
        }
    }
}

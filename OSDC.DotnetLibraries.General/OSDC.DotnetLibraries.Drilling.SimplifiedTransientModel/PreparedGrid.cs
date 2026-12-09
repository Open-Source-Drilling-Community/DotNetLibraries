using OSDC.DotnetLibraries.Drilling.Surveying;

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    public sealed record PreparedGridCell(
        int Index,
        double StartMeasuredDepth,
        double EndMeasuredDepth,
        double CenterMeasuredDepth,
        double InitialActiveLength,
        double Inclination,
        double Azimuth,
        double Curvature,
        double InternalTemperature,
        double AnnularTemperature)
    {
        public double Length => EndMeasuredDepth - StartMeasuredDepth;
        public double InitialActiveFraction => InitialActiveLength / Length;
        public bool ContainsInitialBit => InitialActiveLength > 0.0 && InitialActiveLength < Length;
    }

    public sealed class PreparedGrid
    {
        internal PreparedGrid(IEnumerable<PreparedGridCell> cells, double pipeLengthAboveRotaryTable)
        {
            Cells = Array.AsReadOnly(cells.ToArray());
            PipeLengthAboveRotaryTable = pipeLengthAboveRotaryTable;
        }

        public IReadOnlyList<PreparedGridCell> Cells { get; }
        public double PipeLengthAboveRotaryTable { get; }
        public PreparedGridCell BottomCell => Cells[^1];
    }

    public sealed record GridBuildResult(PreparedGrid? Grid, ValidationResult Validation)
    {
        public bool IsSuccess => Grid != null && Validation.IsValid;
    }

    /// <summary>
    /// Builds the SI borehole grid and samples trajectory and fixed-temperature fields.
    /// </summary>
    public static class PreparedGridBuilder
    {
        public static GridBuildResult Build(SimulationSpecification specification)
        {
            ArgumentNullException.ThrowIfNull(specification);
            ValidationResult validation = SimulationValidator.Validate(specification);
            if (!validation.IsValid)
            {
                return new GridBuildResult(null, validation);
            }

            IReadOnlyList<double>? boundaries = BuildBoundaries(specification, validation);
            if (boundaries == null)
            {
                return new GridBuildResult(null, validation);
            }

            List<SurveyPoint>? trajectory = PrepareTrajectory(specification.Trajectory, validation);
            if (trajectory == null)
            {
                return new GridBuildResult(null, validation);
            }

            List<PreparedGridCell> cells = new(boundaries.Count - 1);
            for (int index = 0; index < boundaries.Count - 1; index++)
            {
                double start = boundaries[index];
                double end = boundaries[index + 1];
                double center = 0.5 * (start + end);
                SurveyPoint sampled = new();
                if (!SurveyPoint.InterpolateAtAbscissa(trajectory, center, sampled))
                {
                    validation.AddError("GRID_TRAJECTORY_INTERPOLATION", $"Trajectory interpolation failed at measured depth {center:R} m.");
                    return new GridBuildResult(null, validation);
                }
                double activeLength = System.Math.Clamp(specification.Initialization.BitDepth - start, 0.0, end - start);
                cells.Add(new PreparedGridCell(
                    index,
                    start,
                    end,
                    center,
                    activeLength,
                    sampled.Inclination ?? double.NaN,
                    sampled.Azimuth ?? double.NaN,
                    sampled.Curvature ?? 0.0,
                    specification.Temperatures.Internal.Evaluate(center),
                    specification.Temperatures.Annular.Evaluate(center)));
            }

            return new GridBuildResult(new PreparedGrid(cells, specification.Initialization.PipeLengthAboveRotaryTable), validation);
        }

        private static IReadOnlyList<double>? BuildBoundaries(SimulationSpecification specification, ValidationResult validation)
        {
            InitializationGeometry initialization = specification.Initialization;
            GridOptions options = specification.Grid;
            double bottom = initialization.BottomHoleDepth;
            double requiredBottomLength = System.Math.Max(options.MinimumCellLength, initialization.PipeLengthAboveRotaryTable);
            if (requiredBottomLength > options.MaximumCellLength + options.LengthTolerance ||
                requiredBottomLength > bottom + options.LengthTolerance)
            {
                validation.AddError("GRID_BOTTOM_CELL_CAPACITY", "The configured maximum cell length cannot accommodate the active pipe length above the rotary table.");
                return null;
            }

            SortedSet<double> exact = new() { 0.0, bottom };
            foreach (WellboreSection section in specification.WellboreSections)
            {
                exact.Add(section.StartMeasuredDepth);
                exact.Add(section.EndMeasuredDepth);
            }

            double nearestExact = exact.Where(value => value < bottom - options.LengthTolerance).DefaultIfEmpty(0.0).Max();
            double distanceFromNearest = bottom - nearestExact;
            if (distanceFromNearest + options.LengthTolerance < requiredBottomLength)
            {
                validation.AddError("GRID_BOTTOM_ELEMENT_TOO_SHORT", "An exact wellbore boundary would make the bottom element shorter than the required pipe length above the rotary table.");
                return null;
            }

            double bottomStart = distanceFromNearest <= options.MaximumCellLength + options.LengthTolerance
                ? nearestExact
                : bottom - requiredBottomLength;
            if (bottom - bottomStart < options.MinimumCellLength - options.LengthTolerance)
            {
                validation.AddError("GRID_BOTTOM_ELEMENT_MINIMUM", "The bottom element would be shorter than the configured minimum cell length.");
                return null;
            }
            exact.Add(bottomStart);

            List<double> anchors = exact.Where(value => value <= bottomStart + options.LengthTolerance).OrderBy(value => value).ToList();
            List<double> boundaries = new() { anchors[0] };
            for (int anchorIndex = 1; anchorIndex < anchors.Count; anchorIndex++)
            {
                double intervalStart = anchors[anchorIndex - 1];
                double intervalEnd = anchors[anchorIndex];
                double intervalLength = intervalEnd - intervalStart;
                if (intervalLength <= options.LengthTolerance)
                {
                    continue;
                }
                int count = System.Math.Max(1, (int)System.Math.Ceiling(intervalLength / options.NominalCellLength));
                double length = intervalLength / count;
                if (length < options.MinimumCellLength - options.LengthTolerance ||
                    length > options.MaximumCellLength + options.LengthTolerance)
                {
                    validation.AddError("GRID_INTERVAL_SIZE", $"The interval [{intervalStart:R}, {intervalEnd:R}] m cannot be divided within the configured cell-length limits.");
                    return null;
                }
                for (int cell = 1; cell <= count; cell++)
                {
                    boundaries.Add(intervalStart + intervalLength * cell / count);
                }
            }

            if (boundaries[^1] < bottom - options.LengthTolerance)
            {
                boundaries.Add(bottom);
            }
            double actualBottomLength = boundaries[^1] - boundaries[^2];
            if (actualBottomLength + options.LengthTolerance < initialization.PipeLengthAboveRotaryTable)
            {
                validation.AddError("GRID_BOTTOM_PIPE_PROTRUSION", "The bottom borehole element does not accommodate the active pipe length above the rotary table.");
                return null;
            }
            return boundaries;
        }

        private static List<SurveyPoint>? PrepareTrajectory(IReadOnlyList<TrajectoryStation> stations, ValidationResult validation)
        {
            List<SurveyPoint> points = stations.Select(station => new SurveyPoint
            {
                MD = station.MeasuredDepth,
                Inclination = station.Inclination,
                Azimuth = station.Azimuth
            }).ToList();
            points[0].X = 0.0;
            points[0].Y = 0.0;
            points[0].Z = 0.0;
            if (!SurveyPoint.CompleteSurvey(points))
            {
                validation.AddError("GRID_TRAJECTORY_COMPLETION", "The Surveying library could not complete the supplied trajectory.");
                return null;
            }
            return points;
        }
    }
}

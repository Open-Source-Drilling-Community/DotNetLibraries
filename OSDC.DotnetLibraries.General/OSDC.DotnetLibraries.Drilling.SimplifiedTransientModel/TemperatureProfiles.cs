namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    /// <summary>
    /// Fixed temperature at a measured depth, in m and K.
    /// </summary>
    public sealed record TemperaturePoint(double MeasuredDepth, double Temperature);

    /// <summary>
    /// Immutable piecewise-linear temperature profile.
    /// </summary>
    public sealed class TemperatureProfile
    {
        private readonly TemperaturePoint[] points_;

        public TemperatureProfile(IEnumerable<TemperaturePoint> points)
        {
            points_ = (points ?? throw new ArgumentNullException(nameof(points))).ToArray();
            Points = Array.AsReadOnly(points_);
        }

        public IReadOnlyList<TemperaturePoint> Points { get; }

        public ValidationResult Validate(double requiredEndMeasuredDepth)
        {
            ValidationResult result = new();
            if (points_.Length < 2)
            {
                result.AddError("TEMPERATURE_POINT_COUNT", "A fixed temperature profile requires at least two points.");
                return result;
            }
            for (int index = 0; index < points_.Length; index++)
            {
                TemperaturePoint point = points_[index];
                if (!ValidationNumbers.IsFinite(point.MeasuredDepth) || point.MeasuredDepth < 0.0 ||
                    !ValidationNumbers.IsFinite(point.Temperature) || point.Temperature <= 0.0)
                {
                    result.AddError("TEMPERATURE_INVALID_POINT", $"Temperature point {index} must contain finite nonnegative measured depth in m and positive temperature in K.");
                    return result;
                }
                if (index > 0 && point.MeasuredDepth <= points_[index - 1].MeasuredDepth)
                {
                    result.AddError("TEMPERATURE_NONMONOTONIC", "Temperature-profile measured depths must be strictly increasing.");
                    return result;
                }
            }
            if (points_[0].MeasuredDepth > 0.0 || points_[^1].MeasuredDepth < requiredEndMeasuredDepth)
            {
                result.AddError("TEMPERATURE_COVERAGE", "Temperature profile must cover the rotary-table reference through bottom-hole depth.");
            }
            return result;
        }

        public double Evaluate(double measuredDepth)
        {
            if (points_.Length < 2 || measuredDepth < points_[0].MeasuredDepth || measuredDepth > points_[^1].MeasuredDepth)
            {
                throw new ArgumentOutOfRangeException(nameof(measuredDepth), "Measured depth is outside the fixed temperature profile.");
            }

            int upper = Array.BinarySearch(points_, new TemperaturePoint(measuredDepth, 0.0), TemperaturePointComparer.Instance);
            if (upper >= 0)
            {
                return points_[upper].Temperature;
            }
            upper = ~upper;
            TemperaturePoint lowerPoint = points_[upper - 1];
            TemperaturePoint upperPoint = points_[upper];
            double ratio = (measuredDepth - lowerPoint.MeasuredDepth) /
                (upperPoint.MeasuredDepth - lowerPoint.MeasuredDepth);
            return lowerPoint.Temperature + ratio * (upperPoint.Temperature - lowerPoint.Temperature);
        }

        private sealed class TemperaturePointComparer : IComparer<TemperaturePoint>
        {
            public static TemperaturePointComparer Instance { get; } = new();

            public int Compare(TemperaturePoint? x, TemperaturePoint? y)
            {
                return (x?.MeasuredDepth ?? double.NaN).CompareTo(y?.MeasuredDepth ?? double.NaN);
            }
        }
    }

    public sealed record FixedTemperatureProfiles(TemperatureProfile Internal, TemperatureProfile Annular);
}

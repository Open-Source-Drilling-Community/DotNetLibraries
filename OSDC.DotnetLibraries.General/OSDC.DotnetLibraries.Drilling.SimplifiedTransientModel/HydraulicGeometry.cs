using OSDC.DotnetLibraries.Drilling.Surveying;

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    public enum AnnularPressureLossModel
    {
        ResultantConcentric,
        ThesisEccentricRotationClinging
    }

    public enum HydraulicDynamicsMode
    {
        Transient,
        SteadyState,
        Disabled
    }

    /// <summary>
    /// Reduced free-surface inventory controls. Depths are measured downward from RTE in m and
    /// free-surface pressure is absolute in Pa. Liquid is assumed continuous from the bit upward.
    /// </summary>
    public sealed record LiquidLevelTrackingOptions(
        double InitialInternalLiquidLevelDepth = 0.0,
        double InitialAnnularLiquidLevelDepth = 0.0,
        bool AnnulusAutoFill = true,
        double AnnulusAutoFillTargetDepth = 0.0,
        double FreeSurfacePressure = 101325.0)
    {
        public ValidationResult Validate()
        {
            ValidationResult result = new();
            if (!ValidationNumbers.IsFinite(InitialInternalLiquidLevelDepth) ||
                !ValidationNumbers.IsFinite(InitialAnnularLiquidLevelDepth) || InitialAnnularLiquidLevelDepth < 0.0 ||
                !ValidationNumbers.IsFinite(AnnulusAutoFillTargetDepth) || AnnulusAutoFillTargetDepth < 0.0)
            {
                result.AddError("LIQUID_LEVEL_DEPTH", "The internal level must be finite; annular initial and auto-fill levels must be finite and nonnegative in m below RTE.");
            }
            if (!ValidationNumbers.IsFinite(FreeSurfacePressure) || FreeSurfacePressure <= 0.0)
            {
                result.AddError("LIQUID_LEVEL_PRESSURE", "Free-surface pressure must be finite, positive, and absolute in Pa.");
            }
            return result;
        }
    }

    /// <summary>
    /// Optional thixotropic pressure-transmission model for the closed borehole interval below an off-bottom bit.
    /// Times are in s, gel strengths in Pa, and the shear-rate threshold in 1/s.
    /// </summary>
    public sealed record SubBitGelPressureOptions(
        int CellCount,
        double RestShearRateThreshold,
        double FirstGelTime,
        double FirstGelStrength,
        double SecondGelTime,
        double SecondGelStrength,
        double MaximumGelStrength,
        double FastBreakdownFraction,
        double FastBreakdownTime,
        double SlowBreakdownTime,
        double MinimumModeledClearance = 0.05)
    {
        public ValidationResult Validate()
        {
            ValidationResult result = new();
            if (CellCount < 2)
            {
                result.AddError("SUB_BIT_GEL_CELL_COUNT", "The sub-bit pressure model requires at least two cells.");
            }
            if (!ValidationNumbers.IsFinite(RestShearRateThreshold) || RestShearRateThreshold <= 0.0 ||
                !ValidationNumbers.IsFinite(FirstGelTime) || FirstGelTime <= 0.0 ||
                !ValidationNumbers.IsFinite(SecondGelTime) || SecondGelTime <= FirstGelTime ||
                !ValidationNumbers.IsFinite(FirstGelStrength) || FirstGelStrength < 0.0 ||
                !ValidationNumbers.IsFinite(SecondGelStrength) || SecondGelStrength < FirstGelStrength ||
                !ValidationNumbers.IsFinite(MaximumGelStrength) || MaximumGelStrength < SecondGelStrength)
            {
                result.AddError("SUB_BIT_GEL_BUILDUP", "Gel buildup inputs must define increasing positive times and nondecreasing finite strengths in SI units.");
            }
            if (!ValidationNumbers.IsFinite(FastBreakdownFraction) || FastBreakdownFraction < 0.0 || FastBreakdownFraction > 1.0 ||
                !ValidationNumbers.IsFinite(FastBreakdownTime) || FastBreakdownTime <= 0.0 ||
                !ValidationNumbers.IsFinite(SlowBreakdownTime) || SlowBreakdownTime <= 0.0 ||
                !ValidationNumbers.IsFinite(MinimumModeledClearance) || MinimumModeledClearance <= 0.0)
            {
                result.AddError("SUB_BIT_GEL_BREAKDOWN", "Gel breakdown fraction must be in [0, 1], both time constants positive in s, and minimum modeled clearance positive in m.");
            }
            return result;
        }
    }

    /// <summary>
    /// Time-dependent gel buildup and breakdown in every internal and annular hydraulic cell.
    /// Shear rate is in 1/s, gel strengths Pa, and times s.
    /// </summary>
    public sealed record FullWellGelOptions(
        double RestShearRateThreshold,
        double FirstGelTime,
        double FirstGelStrength,
        double SecondGelTime,
        double SecondGelStrength,
        double MaximumGelStrength,
        double FastBreakdownFraction,
        double FastBreakdownTime,
        double SlowBreakdownTime)
    {
        public ValidationResult Validate()
        {
            ValidationResult result = new();
            if (!ValidationNumbers.IsFinite(RestShearRateThreshold) || RestShearRateThreshold <= 0.0 ||
                !ValidationNumbers.IsFinite(FirstGelTime) || FirstGelTime <= 0.0 ||
                !ValidationNumbers.IsFinite(SecondGelTime) || SecondGelTime <= FirstGelTime ||
                !ValidationNumbers.IsFinite(FirstGelStrength) || FirstGelStrength < 0.0 ||
                !ValidationNumbers.IsFinite(SecondGelStrength) || SecondGelStrength < FirstGelStrength ||
                !ValidationNumbers.IsFinite(MaximumGelStrength) || MaximumGelStrength < SecondGelStrength)
            {
                result.AddError("FULL_WELL_GEL_BUILDUP", "Full-well gel buildup requires increasing positive times and nondecreasing finite strengths.");
            }
            if (!ValidationNumbers.IsFinite(FastBreakdownFraction) || FastBreakdownFraction < 0.0 || FastBreakdownFraction > 1.0 ||
                !ValidationNumbers.IsFinite(FastBreakdownTime) || FastBreakdownTime <= 0.0 ||
                !ValidationNumbers.IsFinite(SlowBreakdownTime) || SlowBreakdownTime <= 0.0)
            {
                result.AddError("FULL_WELL_GEL_BREAKDOWN", "The fast breakdown fraction must be in [0,1] and breakdown times must be positive.");
            }
            return result;
        }
    }

    /// <summary>
    /// Hydraulic controls. Bit and equivalent localized BHA coefficients have units 1/m4;
    /// pressure tolerance is in Pa.
    /// </summary>
    public sealed record HydraulicOptions(
        double InternalFrictionMultiplier,
        double AnnularFrictionMultiplier,
        double BitPressureLossCoefficient,
        double MinimumOpenAnnularAreaFraction,
        double Gravity,
        int MaximumPressureIterations = 30,
        double PressureTolerance = 0.1,
        double MaximumCourantNumber = 0.8,
        int MaximumTransientSubsteps = 100000,
        double RelativeMassResidualTolerance = 1.0e-10,
        AnnularPressureLossModel AnnularPressureLossModel = AnnularPressureLossModel.ResultantConcentric,
        SubBitGelPressureOptions? SubBitGelPressure = null,
        HydraulicDynamicsMode DynamicsMode = HydraulicDynamicsMode.Transient,
        LiquidLevelTrackingOptions? LiquidLevels = null,
        FullWellGelOptions? FullWellGel = null,
        double BhaPressureLossCoefficient = 0.0)
    {
        public static HydraulicOptions Default { get; } = new(1.0, 1.0, 0.0, 0.05, 9.80665);

        public ValidationResult Validate()
        {
            ValidationResult result = new();
            if (!ValidationNumbers.IsFinite(InternalFrictionMultiplier) || InternalFrictionMultiplier < 0.0 ||
                !ValidationNumbers.IsFinite(AnnularFrictionMultiplier) || AnnularFrictionMultiplier < 0.0)
            {
                result.AddError("HYDRAULIC_FRICTION_MULTIPLIER", "Hydraulic friction multipliers must be finite and nonnegative.");
            }
            if (!ValidationNumbers.IsFinite(BitPressureLossCoefficient) || BitPressureLossCoefficient < 0.0)
            {
                result.AddError("HYDRAULIC_BIT_COEFFICIENT", "The bit pressure-loss coefficient must be finite and nonnegative in 1/m4.");
            }
            if (!ValidationNumbers.IsFinite(BhaPressureLossCoefficient) || BhaPressureLossCoefficient < 0.0)
            {
                result.AddError("HYDRAULIC_BHA_COEFFICIENT", "The equivalent localized BHA pressure-loss coefficient must be finite and nonnegative in 1/m4.");
            }
            if (!ValidationNumbers.IsFinite(MinimumOpenAnnularAreaFraction) ||
                MinimumOpenAnnularAreaFraction <= 0.0 || MinimumOpenAnnularAreaFraction > 1.0)
            {
                result.AddError("HYDRAULIC_OPEN_AREA_FRACTION", "Minimum open annular area fraction must be in (0, 1].");
            }
            if (!ValidationNumbers.IsFinite(Gravity) || Gravity <= 0.0 ||
                MaximumPressureIterations <= 0 ||
                !ValidationNumbers.IsFinite(PressureTolerance) || PressureTolerance <= 0.0)
            {
                result.AddError("HYDRAULIC_NUMERICAL_OPTIONS", "Gravity, pressure iteration count, and pressure tolerance must be positive SI values.");
            }
            if (!ValidationNumbers.IsFinite(MaximumCourantNumber) || MaximumCourantNumber <= 0.0 || MaximumCourantNumber > 1.0 ||
                MaximumTransientSubsteps <= 0 ||
                !ValidationNumbers.IsFinite(RelativeMassResidualTolerance) || RelativeMassResidualTolerance <= 0.0)
            {
                result.AddError("HYDRAULIC_TRANSIENT_OPTIONS", "Transient Courant number must be in (0, 1], and substep and mass-residual controls must be positive.");
            }
            if (!Enum.IsDefined(AnnularPressureLossModel))
            {
                result.AddError("HYDRAULIC_ANNULAR_LOSS_MODEL", "The annular pressure-loss model is not supported.");
            }
            if (!Enum.IsDefined(DynamicsMode))
            {
                result.AddError("HYDRAULIC_DYNAMICS_MODE", "The hydraulic dynamics mode is not supported.");
            }
            if (DynamicsMode == HydraulicDynamicsMode.SteadyState && SubBitGelPressure != null)
            {
                result.AddError("HYDRAULIC_STEADY_SUB_BIT_GEL", "Steady hydraulics cannot be combined with the transient sub-bit gel-pressure model.");
            }
            if (SubBitGelPressure != null)
            {
                result.Merge(SubBitGelPressure.Validate());
            }
            if (FullWellGel != null)
            {
                result.Merge(FullWellGel.Validate());
                if (DynamicsMode != HydraulicDynamicsMode.Transient)
                {
                    result.AddError("FULL_WELL_GEL_TRANSIENT_REQUIRED", "Full-well gel evolution requires transient hydraulics.");
                }
            }
            if (LiquidLevels != null)
            {
                result.Merge(LiquidLevels.Validate());
            }
            return result;
        }
    }

    public sealed record HydraulicCellGeometry(
        int Index,
        double StartMeasuredDepth,
        double EndMeasuredDepth,
        double CenterMeasuredDepth,
        double Inclination,
        double Curvature,
        double DrillStringOutsideDiameter,
        double DrillStringInsideDiameter,
        double WellboreInsideDiameter,
        double InternalArea,
        double GeometricAnnularArea,
        double InternalHydraulicDiameter,
        double AnnularHydraulicDiameter,
        double InternalTemperature,
        double AnnularTemperature,
        ToolJointSpecification? ToolJoint = null,
        double Azimuth = 0.0)
    {
        public double Length => EndMeasuredDepth - StartMeasuredDepth;
    }

    public sealed class HydraulicGeometry
    {
        internal HydraulicGeometry(IEnumerable<HydraulicCellGeometry> cells)
        {
            Cells = Array.AsReadOnly(cells.ToArray());
        }

        public IReadOnlyList<HydraulicCellGeometry> Cells { get; }
        public double ActiveLength => Cells.Sum(cell => cell.Length);
    }

    public sealed record HydraulicGeometryBuildResult(HydraulicGeometry? Geometry, ValidationResult Validation)
    {
        public bool IsSuccess => Geometry != null && Validation.IsValid;
    }

    public static class HydraulicGeometryBuilder
    {
        public static HydraulicGeometryBuildResult Build(SimulationSpecification specification, PreparedGrid grid)
            => Build(specification, grid, specification?.Initialization.BitDepth ?? double.NaN);

        /// <summary>
        /// Builds the active hydraulic domain at a current bit depth. Drill-string sections are translated
        /// from material coordinates, while newly drilled hole uses the configured bit diameter.
        /// </summary>
        public static HydraulicGeometryBuildResult Build(
            SimulationSpecification specification,
            PreparedGrid grid,
            double bitDepth)
        {
            ArgumentNullException.ThrowIfNull(specification);
            ArgumentNullException.ThrowIfNull(grid);
            ValidationResult validation = SimulationValidator.Validate(specification);
            if (!validation.IsValid)
            {
                return new HydraulicGeometryBuildResult(null, validation);
            }

            double tolerance = specification.Grid.LengthTolerance;
            if (!ValidationNumbers.IsFinite(bitDepth) || bitDepth <= 0.0 ||
                bitDepth > specification.Initialization.ActiveStringLength + tolerance)
            {
                validation.AddError("HYDRAULIC_BIT_DEPTH_RANGE", "Current bit depth must be positive and cannot exceed the fixed active drill-string length.");
                return new HydraulicGeometryBuildResult(null, validation);
            }
            if (specification.Trajectory.Count == 0 || specification.Trajectory[^1].MeasuredDepth + tolerance < bitDepth)
            {
                validation.AddError("HYDRAULIC_FUTURE_TRAJECTORY", "Trajectory stations must cover the requested current bit depth.");
            }
            if (specification.Temperatures.Internal.Points.Count == 0 ||
                specification.Temperatures.Annular.Points.Count == 0 ||
                specification.Temperatures.Internal.Points[^1].MeasuredDepth + tolerance < bitDepth ||
                specification.Temperatures.Annular.Points[^1].MeasuredDepth + tolerance < bitDepth)
            {
                validation.AddError("HYDRAULIC_FUTURE_TEMPERATURE", "Both fixed-temperature profiles must cover the requested current bit depth.");
            }
            if (bitDepth > specification.Initialization.BottomHoleDepth + tolerance &&
                specification.ConfiguredBitDiameter == null)
            {
                validation.AddError("HYDRAULIC_NEW_HOLE_DIAMETER", "A bit-rock specification is required to define the diameter of newly drilled hole.");
            }
            if (!validation.IsValid)
            {
                return new HydraulicGeometryBuildResult(null, validation);
            }

            List<SurveyPoint>? trajectory = PrepareTrajectory(specification.Trajectory, validation);
            if (trajectory == null)
            {
                return new HydraulicGeometryBuildResult(null, validation);
            }
            IReadOnlyList<double> boundaries = BuildBoundaries(specification, grid, bitDepth);
            double currentPipeAboveRotaryTable = specification.Initialization.ActiveStringLength - bitDepth;
            List<HydraulicCellGeometry> cells = new(boundaries.Count - 1);
            for (int index = 0; index < boundaries.Count - 1; index++)
            {
                double start = boundaries[index];
                double end = boundaries[index + 1];
                double center = 0.5 * (start + end);
                double wellboreDiameter = EffectiveWellboreDiameter(specification, start, end);
                double materialCoordinate = currentPipeAboveRotaryTable + center;
                DrillStringSection pipe = FindDrillStringSection(specification.DrillStringSections, materialCoordinate);
                double internalArea = System.Math.PI * pipe.InsideDiameter * pipe.InsideDiameter / 4.0;
                double annularArea = System.Math.PI *
                    (wellboreDiameter * wellboreDiameter - pipe.OutsideDiameter * pipe.OutsideDiameter) / 4.0;
                double annularDiameter = wellboreDiameter - pipe.OutsideDiameter;
                if (internalArea <= 0.0 || annularArea <= 0.0 || annularDiameter <= 0.0 ||
                    (pipe.ToolJoint != null && pipe.ToolJoint.OutsideDiameter >= wellboreDiameter))
                {
                    validation.AddError("HYDRAULIC_INVALID_AREA", $"Hydraulic area is nonpositive at measured depth {center:R} m.");
                    return new HydraulicGeometryBuildResult(null, validation);
                }
                SurveyPoint sampled = new();
                if (!SurveyPoint.InterpolateAtAbscissa(trajectory, center, sampled))
                {
                    validation.AddError("HYDRAULIC_TRAJECTORY_INTERPOLATION", $"Trajectory interpolation failed at measured depth {center:R} m.");
                    return new HydraulicGeometryBuildResult(null, validation);
                }
                cells.Add(new HydraulicCellGeometry(
                    cells.Count,
                    start,
                    end,
                    center,
                    sampled.Inclination ?? double.NaN,
                    sampled.Curvature ?? 0.0,
                    pipe.OutsideDiameter,
                    pipe.InsideDiameter,
                    wellboreDiameter,
                    internalArea,
                    annularArea,
                    pipe.InsideDiameter,
                    annularDiameter,
                    specification.Temperatures.Internal.Evaluate(center),
                    specification.Temperatures.Annular.Evaluate(center),
                    pipe.ToolJoint,
                    sampled.Azimuth ?? 0.0));
            }
            if (cells.Count == 0 || System.Math.Abs(cells.Sum(cell => cell.Length) - bitDepth) > tolerance)
            {
                validation.AddError("HYDRAULIC_ACTIVE_COVERAGE", "Hydraulic cells must span the rotary-table reference through the requested bit depth.");
                return new HydraulicGeometryBuildResult(null, validation);
            }
            return new HydraulicGeometryBuildResult(new HydraulicGeometry(cells), validation);
        }

        private static IReadOnlyList<double> BuildBoundaries(
            SimulationSpecification specification,
            PreparedGrid grid,
            double bitDepth)
        {
            double tolerance = specification.Grid.LengthTolerance;
            SortedSet<double> boundaries = new() { 0.0, bitDepth };
            foreach (PreparedGridCell cell in grid.Cells)
            {
                bool isOriginalBottom = System.Math.Abs(
                    cell.EndMeasuredDepth - specification.Initialization.BottomHoleDepth) <= tolerance;
                if (cell.EndMeasuredDepth < bitDepth - tolerance &&
                    !(isOriginalBottom && bitDepth > specification.Initialization.BottomHoleDepth))
                {
                    boundaries.Add(cell.EndMeasuredDepth);
                }
            }

            double originalBottom = specification.Initialization.BottomHoleDepth;
            if (bitDepth > originalBottom + tolerance)
            {
                for (double boundary = originalBottom + specification.Grid.NominalCellLength;
                    boundary < bitDepth - tolerance;
                    boundary += specification.Grid.NominalCellLength)
                {
                    boundaries.Add(boundary);
                }
            }

            double minimumCutCellLength = System.Math.Max(
                specification.Grid.MinimumCellLength,
                0.20 * specification.Grid.NominalCellLength);
            // Keep the exact bit depth and absorb a short terminal cut cell into its upstream neighbor.
            // Even one such cell limits the explicit acoustic step throughout the domain.
            while (boundaries.Count > 2)
            {
                double lastInterior = boundaries.Reverse().Skip(1).First();
                if (bitDepth - lastInterior >= minimumCutCellLength - tolerance)
                {
                    break;
                }
                boundaries.Remove(lastInterior);
            }

            // Snap moving pipe interfaces to a neighboring boundary if inserting them would
            // create a short cell, including near the bit after terminal-cell merging.
            double pipeAbove = specification.Initialization.ActiveStringLength - bitDepth;
            for (int index = 1; index < specification.DrillStringSections.Count; index++)
            {
                DrillStringSection above = specification.DrillStringSections[index - 1];
                DrillStringSection below = specification.DrillStringSections[index];
                if (!HydraulicallyEquivalent(above, below))
                {
                    AddMovingHydraulicBoundary(
                        boundaries,
                        below.StartLength - pipeAbove,
                        bitDepth,
                        minimumCutCellLength,
                        tolerance);
                }
            }
            return boundaries.ToArray();
        }

        private static bool HydraulicallyEquivalent(DrillStringSection left, DrillStringSection right) =>
            left.OutsideDiameter == right.OutsideDiameter &&
            left.InsideDiameter == right.InsideDiameter &&
            left.ToolJoint == right.ToolJoint;

        private static double EffectiveWellboreDiameter(
            SimulationSpecification specification,
            double start,
            double end)
        {
            double originalBottom = specification.Initialization.BottomHoleDepth;
            if (start >= originalBottom)
            {
                return specification.ConfiguredBitDiameter!.Value;
            }

            WellboreSection sectionAtCenter = FindWellboreSection(
                specification.WellboreSections, 0.5 * (start + System.Math.Min(end, originalBottom)));
            if (start >= sectionAtCenter.StartMeasuredDepth && end <= sectionAtCenter.EndMeasuredDepth)
            {
                return sectionAtCenter.InternalDiameter;
            }

            // A merged cell can span a casing or original-bottom boundary. Preserve the borehole
            // volume by averaging cross-sectional area over each overlapping interval.
            double diameterSquaredLength = 0.0;
            foreach (WellboreSection section in specification.WellboreSections)
            {
                double overlap = System.Math.Min(end, section.EndMeasuredDepth) -
                    System.Math.Max(start, section.StartMeasuredDepth);
                if (overlap > 0.0)
                {
                    diameterSquaredLength += section.InternalDiameter * section.InternalDiameter * overlap;
                }
            }
            if (end > originalBottom)
            {
                double bitDiameter = specification.ConfiguredBitDiameter!.Value;
                diameterSquaredLength += bitDiameter * bitDiameter * (end - originalBottom);
            }
            return System.Math.Sqrt(diameterSquaredLength / (end - start));
        }

        private static void AddInteriorBoundary(SortedSet<double> boundaries, double value, double end, double tolerance)
        {
            if (value > tolerance && value < end - tolerance)
            {
                boundaries.Add(value);
            }
        }

        private static void AddMovingHydraulicBoundary(
            SortedSet<double> boundaries,
            double value,
            double end,
            double minimumCellLength,
            double tolerance)
        {
            if (value <= tolerance || value >= end - tolerance)
            {
                return;
            }
            double nearestDistance = boundaries.Min(boundary => System.Math.Abs(boundary - value));
            if (nearestDistance < minimumCellLength - tolerance)
            {
                return;
            }
            boundaries.Add(value);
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
                validation.AddError("HYDRAULIC_TRAJECTORY_COMPLETION", "The Surveying library could not complete the supplied trajectory.");
                return null;
            }
            return points;
        }

        private static WellboreSection FindWellboreSection(IReadOnlyList<WellboreSection> sections, double measuredDepth)
        {
            return sections.First(section => measuredDepth >= section.StartMeasuredDepth && measuredDepth <= section.EndMeasuredDepth);
        }

        private static DrillStringSection FindDrillStringSection(IReadOnlyList<DrillStringSection> sections, double materialCoordinate)
        {
            return sections.First(section => materialCoordinate >= section.StartLength && materialCoordinate <= section.EndLength);
        }
    }

    public sealed record EquivalentAnnulusResult(
        double OpenArea,
        double OpenAreaFraction,
        double EquivalentOuterDiameter,
        double HydraulicDiameter,
        ValidationResult Validation)
    {
        public bool IsSuccess => Validation.IsValid;
    }

    public static class EquivalentAnnulus
    {
        public static EquivalentAnnulusResult Calculate(
            double geometricArea,
            double pipeOutsideDiameter,
            double depositedBedArea,
            double minimumOpenAreaFraction)
        {
            ValidationResult validation = new();
            if (!ValidationNumbers.IsFinite(geometricArea) || geometricArea <= 0.0 ||
                !ValidationNumbers.IsFinite(pipeOutsideDiameter) || pipeOutsideDiameter <= 0.0 ||
                !ValidationNumbers.IsFinite(depositedBedArea) || depositedBedArea < 0.0 ||
                !ValidationNumbers.IsFinite(minimumOpenAreaFraction) || minimumOpenAreaFraction <= 0.0 || minimumOpenAreaFraction > 1.0)
            {
                validation.AddError("HYDRAULIC_EQUIVALENT_ANNULUS_INPUT", "Equivalent-annulus inputs must be finite and physically admissible in SI units.");
                return new EquivalentAnnulusResult(double.NaN, double.NaN, double.NaN, double.NaN, validation);
            }
            double openArea = geometricArea - depositedBedArea;
            double fraction = openArea / geometricArea;
            if (openArea <= 0.0 || fraction < minimumOpenAreaFraction)
            {
                validation.AddError("HYDRAULIC_PACK_OFF", "The deposited bed leaves less than the configured minimum open annular area.");
                return new EquivalentAnnulusResult(openArea, fraction, double.NaN, double.NaN, validation);
            }
            double outerDiameter = System.Math.Sqrt(pipeOutsideDiameter * pipeOutsideDiameter + 4.0 * openArea / System.Math.PI);
            return new EquivalentAnnulusResult(openArea, fraction, outerDiameter, outerDiameter - pipeOutsideDiameter, validation);
        }
    }
}

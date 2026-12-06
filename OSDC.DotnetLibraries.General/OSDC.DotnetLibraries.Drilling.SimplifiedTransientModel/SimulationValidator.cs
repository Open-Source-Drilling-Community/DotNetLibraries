namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    /// <summary>
    /// Validates the immutable SI model specification before preparation.
    /// </summary>
    public static class SimulationValidator
    {
        public static ValidationResult Validate(SimulationSpecification specification)
        {
            ArgumentNullException.ThrowIfNull(specification);
            ValidationResult result = new();
            ValidateInitialization(specification.Initialization, result);
            ValidateGrid(specification.Grid, result);
            ValidateDrillString(specification.DrillStringSections, specification.Initialization, result);
            ValidateWellbore(specification.WellboreSections, specification.Initialization.BottomHoleDepth, result);
            ValidateTrajectory(specification.Trajectory, specification.Initialization.BottomHoleDepth, result);
            result.Merge(specification.Temperatures.Internal.Validate(specification.Initialization.BottomHoleDepth));
            result.Merge(specification.Temperatures.Annular.Validate(specification.Initialization.BottomHoleDepth));
            result.Merge(specification.Pvt.Validate(specification.OperatingRange));
            result.Merge(specification.Rheology.Validate(specification.OperatingRange));
            if (specification.MudPropertyVariation != null)
            {
                result.Merge(specification.MudPropertyVariation.Validate(specification.OperatingRange));
            }
            result.Merge(specification.Mechanics.Validate());
            if (specification.LedgeIncident != null)
            {
                result.Merge(specification.LedgeIncident.Validate(specification.Initialization.BottomHoleDepth));
            }
            if (specification.BoreholeWashout != null)
            {
                result.Merge(specification.BoreholeWashout.Validate());
                if (specification.Cuttings == null)
                {
                    result.AddError("WASHOUT_CUTTINGS_REQUIRED",
                        "Borehole washout requires cuttings transport for the locally eroded rock volume.");
                }
            }
            if (specification.BoreholeCollapse != null)
            {
                result.Merge(specification.BoreholeCollapse.Validate(specification.Initialization.BottomHoleDepth));
                if (specification.Cuttings == null)
                {
                    result.AddError("COLLAPSE_CUTTINGS_REQUIRED",
                        "Borehole collapse requires cuttings transport for fragments crushed into ordinary cuttings.");
                }
            }
            result.Merge(specification.Hydraulics.Validate());
            if (specification.Calibration != null)
            {
                result.Merge(specification.Calibration.Validate(specification));
            }
            if (specification.Hydraulics.LiquidLevels is LiquidLevelTrackingOptions liquidLevels)
            {
                double activeLength = specification.Initialization.BitDepth;
                if (liquidLevels.InitialInternalLiquidLevelDepth < -specification.Initialization.PipeLengthAboveRotaryTable ||
                    liquidLevels.InitialInternalLiquidLevelDepth > activeLength ||
                    liquidLevels.InitialAnnularLiquidLevelDepth > activeLength ||
                    liquidLevels.AnnulusAutoFillTargetDepth > activeLength)
                {
                    result.AddError("LIQUID_LEVEL_INITIAL_RANGE",
                        "The internal liquid level must lie between the top of string and bit; annular levels must lie between RTE and bit.");
                }
            }
            result.Merge(specification.ExecutionPlan.ValidateCompatibility());
            if (specification.HeatTransfer != null)
            {
                result.Merge(specification.HeatTransfer.Validate(System.Math.Max(
                    specification.Initialization.BottomHoleDepth,
                    specification.Initialization.ActiveStringLength)));
            }
            if (specification.FloatValve is FloatValveSpecification floatValve &&
                (!ValidationNumbers.IsFinite(floatValve.PressureTolerance) ||
                 floatValve.PressureTolerance < 0.0))
            {
                result.AddError("FLOAT_VALVE_SPECIFICATION", "Float-valve pressure tolerance must be finite and nonnegative in Pa.");
            }
            if (specification.BitRock != null)
            {
                result.Merge(specification.BitRock.Validate());
            }
            if (specification.DetournayBitRock != null)
            {
                result.Merge(specification.DetournayBitRock.Validate());
            }
            if (specification.BitRock != null && specification.DetournayBitRock != null)
            {
                result.AddError("BIT_ROCK_MODEL_SELECTION", "Configure either the MSE bit-rock model or the Detournay-Stribeck model, not both.");
            }
            if (specification.Cuttings != null)
            {
                result.Merge(specification.Cuttings.Validate());
            }
            return result;
        }

        private static void ValidateInitialization(InitializationGeometry geometry, ValidationResult result)
        {
            if (!ValidationNumbers.IsFinite(geometry.BlockPosition) ||
                !ValidationNumbers.IsFinite(geometry.TopOfStringOffset) ||
                !ValidationNumbers.IsFinite(geometry.BitDepth) ||
                !ValidationNumbers.IsFinite(geometry.BottomHoleDepth))
            {
                result.AddError("INITIALIZATION_NONFINITE", "Block position, offset, bit depth, and bottom-hole depth must be finite SI lengths.");
                return;
            }
            if (geometry.PipeLengthAboveRotaryTable < 0.0)
            {
                result.AddError("INITIALIZATION_NEGATIVE_PIPE_ABOVE_TABLE", "Active pipe length above the rotary table cannot be negative.");
            }
            if (geometry.BitDepth <= 0.0)
            {
                result.AddError("INITIALIZATION_BIT_DEPTH", "Initial bit depth must be positive in m.");
            }
            if (geometry.BottomHoleDepth <= geometry.BitDepth)
            {
                result.AddError("INITIALIZATION_CLEARANCE", "Bottom-hole depth must exceed bit depth so the bit starts off bottom.");
            }
        }

        private static void ValidateGrid(GridOptions options, ValidationResult result)
        {
            if (!ValidationNumbers.IsFinite(options.NominalCellLength) || options.NominalCellLength <= 0.0 ||
                !ValidationNumbers.IsFinite(options.MinimumCellLength) || options.MinimumCellLength <= 0.0 ||
                !ValidationNumbers.IsFinite(options.MaximumCellLength) || options.MaximumCellLength < options.NominalCellLength ||
                options.NominalCellLength < options.MinimumCellLength ||
                !ValidationNumbers.IsFinite(options.LengthTolerance) || options.LengthTolerance <= 0.0)
            {
                result.AddError("GRID_OPTIONS", "Grid lengths must be finite, positive, and satisfy minimum <= nominal <= maximum in m.");
            }
        }

        private static void ValidateDrillString(
            IReadOnlyList<DrillStringSection> sections,
            InitializationGeometry geometry,
            ValidationResult result)
        {
            if (sections.Count == 0)
            {
                result.AddError("DRILL_STRING_EMPTY", "At least one drill-string section is required.");
                return;
            }
            double expectedStart = 0.0;
            for (int index = 0; index < sections.Count; index++)
            {
                DrillStringSection section = sections[index];
                if (!AllFinite(section.StartLength, section.EndLength, section.OutsideDiameter, section.InsideDiameter,
                    section.DistributedMass, section.YoungModulus, section.PoissonRatio, section.DistributedMassMomentOfInertia) ||
                    section.StartLength != expectedStart || section.EndLength <= section.StartLength ||
                    section.OutsideDiameter <= 0.0 || section.InsideDiameter < 0.0 || section.InsideDiameter >= section.OutsideDiameter ||
                    section.DistributedMass <= 0.0 || section.YoungModulus <= 0.0 ||
                    section.PoissonRatio <= -1.0 || section.PoissonRatio >= 0.5 ||
                    section.DistributedMassMomentOfInertia <= 0.0)
                {
                    result.AddError("DRILL_STRING_SECTION", $"Drill-string section {index} is invalid or not contiguous in SI units.");
                    return;
                }
                if (section.ToolJoint is ToolJointSpecification toolJoint &&
                    (!AllFinite(toolJoint.OutsideDiameter, toolJoint.InsideDiameter, toolJoint.Length,
                        toolJoint.AverageJointLength, toolJoint.HydraulicEccentricity) ||
                     toolJoint.OutsideDiameter < section.OutsideDiameter ||
                     toolJoint.InsideDiameter < 0.0 || toolJoint.InsideDiameter >= toolJoint.OutsideDiameter ||
                     toolJoint.Length <= 0.0 || toolJoint.AverageJointLength <= toolJoint.Length ||
                     toolJoint.HydraulicEccentricity <= 0.0 || toolJoint.HydraulicEccentricity > 1.0))
                {
                    result.AddError("DRILL_STRING_TOOL_JOINT", $"Tool-joint geometry for drill-string section {index} is invalid in SI units.");
                    return;
                }
                expectedStart = section.EndLength;
            }
            if (System.Math.Abs(expectedStart - geometry.ActiveStringLength) > 1.0e-6)
            {
                result.AddError("DRILL_STRING_LENGTH", "Drill-string sections must cover the active string length implied by block position and bit depth.");
            }
        }

        private static void ValidateWellbore(IReadOnlyList<WellboreSection> sections, double bottomHoleDepth, ValidationResult result)
        {
            if (sections.Count == 0)
            {
                result.AddError("WELLBORE_EMPTY", "At least one wellbore section is required.");
                return;
            }
            double expectedStart = 0.0;
            for (int index = 0; index < sections.Count; index++)
            {
                WellboreSection section = sections[index];
                if (!AllFinite(section.StartMeasuredDepth, section.EndMeasuredDepth, section.InternalDiameter, section.EquivalentRoughness) ||
                    section.StartMeasuredDepth != expectedStart || section.EndMeasuredDepth <= section.StartMeasuredDepth ||
                    section.InternalDiameter <= 0.0 || section.EquivalentRoughness < 0.0)
                {
                    result.AddError("WELLBORE_SECTION", $"Wellbore section {index} is invalid or not contiguous in SI units.");
                    return;
                }
                expectedStart = section.EndMeasuredDepth;
            }
            if (System.Math.Abs(expectedStart - bottomHoleDepth) > 1.0e-6)
            {
                result.AddError("WELLBORE_COVERAGE", "Wellbore sections must cover the rotary-table reference through bottom-hole depth.");
            }
        }

        private static void ValidateTrajectory(IReadOnlyList<TrajectoryStation> stations, double bottomHoleDepth, ValidationResult result)
        {
            if (stations.Count < 2)
            {
                result.AddError("TRAJECTORY_POINT_COUNT", "At least two trajectory stations are required.");
                return;
            }
            for (int index = 0; index < stations.Count; index++)
            {
                TrajectoryStation station = stations[index];
                if (!AllFinite(station.MeasuredDepth, station.Inclination, station.Azimuth) ||
                    station.MeasuredDepth < 0.0 || station.Inclination < 0.0 || station.Inclination > System.Math.PI)
                {
                    result.AddError("TRAJECTORY_STATION", $"Trajectory station {index} is invalid; measured depth must be in m and inclination in [0, pi] rad.");
                    return;
                }
                if (index > 0 && station.MeasuredDepth <= stations[index - 1].MeasuredDepth)
                {
                    result.AddError("TRAJECTORY_NONMONOTONIC", "Trajectory measured depths must be strictly increasing.");
                    return;
                }
            }
            if (stations[0].MeasuredDepth > 0.0 || stations[^1].MeasuredDepth < bottomHoleDepth)
            {
                result.AddError("TRAJECTORY_COVERAGE", "Trajectory must cover the rotary-table reference through bottom-hole depth.");
            }
        }

        private static bool AllFinite(params double[] values) => values.All(ValidationNumbers.IsFinite);
    }
}

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    /// <summary>
    /// Steady hydraulic boundary conditions and local wall motion. Flow is in m3/s, outlet pressure in Pa,
    /// axial wall speed in m/s, angular wall speed in rad/s, and bed area in m2.
    /// </summary>
    public sealed record HydraulicSteadyInputs(
        double InletVolumetricFlowRate,
        double AnnularOutletPressure,
        IReadOnlyList<double>? PipeAxialVelocity = null,
        IReadOnlyList<double>? PipeAngularVelocity = null,
        IReadOnlyList<double>? DepositedBedArea = null,
        IReadOnlyList<double>? PipeEccentricity = null,
        IReadOnlyList<double>? SuspendedVolumeFraction = null,
        IReadOnlyList<double>? InternalTemperature = null,
        IReadOnlyList<double>? AnnularTemperature = null);

    public sealed record HydraulicSteadySnapshot(
        IReadOnlyList<double> FaceMeasuredDepth,
        IReadOnlyList<double> InternalFacePressure,
        IReadOnlyList<double> AnnularFacePressure,
        IReadOnlyList<double> InternalCellDensity,
        IReadOnlyList<double> AnnularCellDensity,
        IReadOnlyList<double> InternalFrictionGradient,
        IReadOnlyList<double> AnnularFrictionGradient,
        IReadOnlyList<double> OpenAnnularArea,
        IReadOnlyList<double> InternalReynoldsNumber,
        IReadOnlyList<double> AnnularReynoldsNumber,
        IReadOnlyList<HydraulicFlowRegime> InternalFlowRegime,
        IReadOnlyList<HydraulicFlowRegime> AnnularFlowRegime,
        double VolumetricFlowRate,
        double InletPressure,
        double InternalPressureAboveBit,
        double AnnularPressureAboveBit,
        double BitPressureDrop);

    public sealed record HydraulicSteadyResult(HydraulicSteadySnapshot? Snapshot, ValidationResult Validation)
    {
        public bool IsSuccess => Snapshot != null && Validation.IsValid;
    }

    /// <summary>
    /// Steady initializer for prescribed surface flow and annular outlet pressure.
    /// Arrays are indexed from the rotary table toward the bit; positive branch velocity is downward.
    /// </summary>
    public static class HydraulicSteadyStateSolver
    {
        public static HydraulicSteadyResult Solve(
            SimulationSpecification specification,
            HydraulicGeometry geometry,
            HydraulicSteadyInputs inputs)
        {
            ArgumentNullException.ThrowIfNull(specification);
            ArgumentNullException.ThrowIfNull(geometry);
            ArgumentNullException.ThrowIfNull(inputs);
            ValidationResult validation = ValidateInputs(specification, geometry, inputs);
            if (!validation.IsValid)
            {
                return new HydraulicSteadyResult(null, validation);
            }

            int count = geometry.Cells.Count;
            double[] axialWall = CopyOrZero(inputs.PipeAxialVelocity, count);
            double[] angularWall = CopyOrZero(inputs.PipeAngularVelocity, count);
            double[] bedArea = CopyOrZero(inputs.DepositedBedArea, count);
            double[] eccentricity = CopyOrZero(inputs.PipeEccentricity, count);
            double[] suspendedFraction = CopyOrZero(inputs.SuspendedVolumeFraction, count);
            double[] internalTemperature = inputs.InternalTemperature?.ToArray() ??
                geometry.Cells.Select(cell => cell.InternalTemperature).ToArray();
            double[] annularTemperature = inputs.AnnularTemperature?.ToArray() ??
                geometry.Cells.Select(cell => cell.AnnularTemperature).ToArray();
            double[] faces = new double[count + 1];
            double[] internalPressure = new double[count + 1];
            double[] annularPressure = new double[count + 1];
            double[] internalDensity = new double[count];
            double[] annularDensity = new double[count];
            double[] internalGradient = new double[count];
            double[] annularGradient = new double[count];
            double[] openArea = new double[count];
            double[] internalReynolds = new double[count];
            double[] annularReynolds = new double[count];
            HydraulicFlowRegime[] internalRegime = new HydraulicFlowRegime[count];
            HydraulicFlowRegime[] annularRegime = new HydraulicFlowRegime[count];
            faces[0] = geometry.Cells[0].StartMeasuredDepth;
            for (int index = 0; index < count; index++)
            {
                faces[index + 1] = geometry.Cells[index].EndMeasuredDepth;
            }

            annularPressure[0] = inputs.AnnularOutletPressure;
            for (int index = 0; index < count; index++)
            {
                HydraulicCellGeometry cell = geometry.Cells[index];
                EquivalentAnnulusResult annulus = EquivalentAnnulus.Calculate(
                    cell.GeometricAnnularArea,
                    cell.DrillStringOutsideDiameter,
                    bedArea[index],
                    specification.Hydraulics.MinimumOpenAnnularAreaFraction);
                validation.Merge(annulus.Validation);
                if (!annulus.IsSuccess)
                {
                    return new HydraulicSteadyResult(null, validation);
                }
                openArea[index] = annulus.OpenArea;
                double velocity = -inputs.InletVolumetricFlowRate / annulus.OpenArea;
                CellIntegration integration = IntegrateCell(
                    specification,
                    cell,
                    annularPressure[index],
                    velocity,
                    axialWall[index],
                    0.5 * cell.DrillStringOutsideDiameter * angularWall[index],
                    annulus.HydraulicDiameter,
                    annularTemperature[index],
                    HydraulicConduit.ConcentricAnnulus,
                    specification.Hydraulics.AnnularFrictionMultiplier,
                    eccentricity[index],
                    suspendedFraction[index],
                    downward: true,
                    validation);
                if (!integration.IsSuccess)
                {
                    return new HydraulicSteadyResult(null, validation);
                }
                annularPressure[index + 1] = integration.EndPressure;
                annularDensity[index] = integration.Density;
                annularGradient[index] = integration.Loss.PressureGradient;
                annularReynolds[index] = integration.Loss.GeneralizedReynoldsNumber;
                annularRegime[index] = integration.Loss.Regime;
            }

            double annularBitPressure = annularPressure[^1];
            double internalBitPressure = annularBitPressure;
            double bitDrop = 0.0;
            bool bitConverged = false;
            for (int iteration = 0; iteration < specification.Hydraulics.MaximumPressureIterations; iteration++)
            {
                double meanPressure = 0.5 * (annularBitPressure + internalBitPressure);
                double bitTemperature = 0.5 * (internalTemperature[^1] + annularTemperature[^1]);
                if (!PropertiesInRange(specification, meanPressure, bitTemperature, validation))
                {
                    return new HydraulicSteadyResult(null, validation);
                }
                double density = specification.Pvt.Density(meanPressure, bitTemperature);
                bitDrop = BitRestriction.PressureDrops(
                    specification.Hydraulics.BitPressureLossCoefficient,
                    specification.Hydraulics.BhaPressureLossCoefficient,
                    density,
                    inputs.InletVolumetricFlowRate,
                    specification.FloatValve == null).Total;
                double updated = annularBitPressure + bitDrop;
                if (System.Math.Abs(updated - internalBitPressure) <= specification.Hydraulics.PressureTolerance)
                {
                    internalBitPressure = updated;
                    bitConverged = true;
                    break;
                }
                internalBitPressure = updated;
            }
            if (!bitConverged)
            {
                validation.AddError("HYDRAULIC_BIT_PRESSURE_CONVERGENCE", "The pressure-dependent bit restriction did not converge.");
                return new HydraulicSteadyResult(null, validation);
            }
            internalPressure[^1] = internalBitPressure;

            for (int index = count - 1; index >= 0; index--)
            {
                HydraulicCellGeometry cell = geometry.Cells[index];
                double velocity = inputs.InletVolumetricFlowRate / cell.InternalArea;
                CellIntegration integration = IntegrateCell(
                    specification,
                    cell,
                    internalPressure[index + 1],
                    velocity,
                    axialWall[index],
                    0.0,
                    cell.InternalHydraulicDiameter,
                    internalTemperature[index],
                    HydraulicConduit.CircularPipe,
                    specification.Hydraulics.InternalFrictionMultiplier,
                    0.0,
                    0.0,
                    downward: false,
                    validation);
                if (!integration.IsSuccess)
                {
                    return new HydraulicSteadyResult(null, validation);
                }
                internalPressure[index] = integration.EndPressure;
                internalDensity[index] = integration.Density;
                internalGradient[index] = integration.Loss.PressureGradient;
                internalReynolds[index] = integration.Loss.GeneralizedReynoldsNumber;
                internalRegime[index] = integration.Loss.Regime;
            }

            HydraulicSteadySnapshot snapshot = new(
                Array.AsReadOnly(faces),
                Array.AsReadOnly(internalPressure),
                Array.AsReadOnly(annularPressure),
                Array.AsReadOnly(internalDensity),
                Array.AsReadOnly(annularDensity),
                Array.AsReadOnly(internalGradient),
                Array.AsReadOnly(annularGradient),
                Array.AsReadOnly(openArea),
                Array.AsReadOnly(internalReynolds),
                Array.AsReadOnly(annularReynolds),
                Array.AsReadOnly(internalRegime),
                Array.AsReadOnly(annularRegime),
                inputs.InletVolumetricFlowRate,
                internalPressure[0],
                internalBitPressure,
                annularBitPressure,
                bitDrop);
            return new HydraulicSteadyResult(snapshot, validation);
        }

        private static CellIntegration IntegrateCell(
            SimulationSpecification specification,
            HydraulicCellGeometry cell,
            double knownPressure,
            double bulkVelocity,
            double wallAxialVelocity,
            double wallTangentialVelocity,
            double hydraulicDiameter,
            double temperature,
            HydraulicConduit conduit,
            double frictionMultiplier,
            double eccentricity,
            double suspendedVolumeFraction,
            bool downward,
            ValidationResult validation)
        {
            double endPressure = knownPressure;
            HydraulicLossResult loss = new(0.0, 0.0, 0.0, HydraulicFlowRegime.Static, bulkVelocity, 0.0);
            double density = double.NaN;
            for (int iteration = 0; iteration < specification.Hydraulics.MaximumPressureIterations; iteration++)
            {
                double meanPressure = 0.5 * (knownPressure + endPressure);
                if (!PropertiesInRange(specification, meanPressure, temperature, validation))
                {
                    return new CellIntegration(false, double.NaN, double.NaN, loss);
                }
                density = specification.Pvt.Density(meanPressure, temperature);
                double mixtureDensity = suspendedVolumeFraction == 0.0
                    ? density
                    : (1.0 - suspendedVolumeFraction) * density +
                        suspendedVolumeFraction * specification.Cuttings!.SolidDensity;
                PowerLawProperties rheology = specification.Rheology.Evaluate(meanPressure, temperature, 1.0);
                double effectiveOuterDiameter = cell.DrillStringOutsideDiameter + hydraulicDiameter;
                double angularVelocity = 2.0 * wallTangentialVelocity / cell.DrillStringOutsideDiameter;
                loss = conduit == HydraulicConduit.ConcentricAnnulus &&
                    specification.Hydraulics.AnnularPressureLossModel == AnnularPressureLossModel.ThesisEccentricRotationClinging
                    ? ThesisAnnularPressureLoss.Evaluate(
                        mixtureDensity,
                        rheology.ConsistencyIndex,
                        rheology.FlowIndex,
                        specification.Rheology.MinimumShearRate,
                        effectiveOuterDiameter,
                        cell.DrillStringOutsideDiameter,
                        bulkVelocity,
                        wallAxialVelocity,
                        angularVelocity,
                        LimitEccentricity(cell, effectiveOuterDiameter, eccentricity),
                        frictionMultiplier,
                        rheology.YieldStress)
                    : RheologyWallLoss.Evaluate(
                        conduit,
                        mixtureDensity,
                        rheology,
                        hydraulicDiameter,
                        bulkVelocity,
                        wallAxialVelocity,
                        wallTangentialVelocity,
                        frictionMultiplier);
                if (conduit == HydraulicConduit.ConcentricAnnulus &&
                    cell.ToolJoint is ToolJointSpecification toolJoint)
                {
                    double openArea = System.Math.PI *
                        (effectiveOuterDiameter * effectiveOuterDiameter -
                         cell.DrillStringOutsideDiameter * cell.DrillStringOutsideDiameter) / 4.0;
                    double volumetricFlowRate = bulkVelocity * openArea;
                    ToolJointHydraulicLossResult toolJointLoss = ToolJointAnnularLoss.Evaluate(
                        mixtureDensity,
                        rheology.ConsistencyIndex,
                        rheology.FlowIndex,
                        specification.Rheology.MinimumShearRate,
                        effectiveOuterDiameter,
                        cell.DrillStringOutsideDiameter,
                        toolJoint,
                        volumetricFlowRate,
                        wallAxialVelocity,
                        angularVelocity,
                        frictionMultiplier,
                        rheology.YieldStress);
                    loss = loss with
                    {
                        PressureGradient = loss.PressureGradient + toolJointLoss.PressureGradient,
                        ToolJointPressureGradient = toolJointLoss.PressureGradient,
                        ToolJointReynoldsNumber = toolJointLoss.GeneralizedReynoldsNumber,
                        ToolJointTaylorNumber = toolJointLoss.TaylorNumber,
                        ToolJointEnvelopeLimited = toolJointLoss.EnvelopeLimited
                    };
                    if (toolJointLoss.EnvelopeLimited && !validation.Issues.Any(issue =>
                        issue.Code == "TOOL_JOINT_CORRELATION_ENVELOPE"))
                    {
                        validation.AddWarning(
                            "TOOL_JOINT_CORRELATION_ENVELOPE",
                            "A tool-joint Reynolds or Taylor number was outside the Enfis correlation envelope; the nearest validated correlation boundary was used.");
                    }
                }
                if (loss.AnnularCorrelationEnvelopeLimited && !validation.Issues.Any(issue =>
                    issue.Code == "ANNULAR_CORRELATION_ENVELOPE"))
                {
                    validation.AddWarning(
                        "ANNULAR_CORRELATION_ENVELOPE",
                        "An eccentric-annulus Reynolds, Taylor, diameter-ratio, eccentricity, or flow-index input was outside the thesis correlation envelope; the nearest validated correlation boundary was used where applicable.");
                }
                double downCoordinateDifference = (mixtureDensity * specification.Hydraulics.Gravity * System.Math.Cos(cell.Inclination) -
                    loss.PressureGradient) * cell.Length;
                double updated = downward
                    ? knownPressure + downCoordinateDifference
                    : knownPressure - downCoordinateDifference;
                if (!ValidationNumbers.IsFinite(updated) || updated <= 0.0)
                {
                    validation.AddError("HYDRAULIC_NONPOSITIVE_PRESSURE", $"Pressure became nonpositive in hydraulic cell {cell.Index}.");
                    return new CellIntegration(false, double.NaN, double.NaN, loss);
                }
                if (System.Math.Abs(updated - endPressure) <= specification.Hydraulics.PressureTolerance)
                {
                    return new CellIntegration(true, updated, density, loss);
                }
                endPressure = updated;
            }
            validation.AddError("HYDRAULIC_PRESSURE_CONVERGENCE", $"Pressure iteration did not converge in hydraulic cell {cell.Index}.");
            return new CellIntegration(false, double.NaN, double.NaN, loss);
        }

        private static double LimitEccentricity(
            HydraulicCellGeometry cell,
            double effectiveOuterDiameter,
            double eccentricity)
        {
            if (eccentricity == 0.0)
            {
                return 0.0;
            }
            double contactDiameter = cell.ToolJoint?.OutsideDiameter ?? cell.DrillStringOutsideDiameter;
            if (effectiveOuterDiameter <= contactDiameter)
            {
                return 0.0;
            }
            return System.Math.Min(
                eccentricity,
                ThesisAnnularPressureLoss.MaximumBodyEccentricity(
                    effectiveOuterDiameter,
                    cell.DrillStringOutsideDiameter,
                    contactDiameter));
        }

        private static bool PropertiesInRange(SimulationSpecification specification, double pressure, double temperature, ValidationResult validation)
        {
            PressureTemperatureRange range = specification.OperatingRange;
            if (!ValidationNumbers.IsFinite(pressure) || pressure < range.MinimumPressure || pressure > range.MaximumPressure ||
                temperature < range.MinimumTemperature || temperature > range.MaximumTemperature)
            {
                validation.AddError("HYDRAULIC_PROPERTY_RANGE", $"Hydraulic property evaluation at p={pressure:R} Pa and T={temperature:R} K is outside the configured range.");
                return false;
            }
            return true;
        }

        private static ValidationResult ValidateInputs(
            SimulationSpecification specification,
            HydraulicGeometry geometry,
            HydraulicSteadyInputs inputs)
        {
            ValidationResult result = new();
            result.Merge(specification.Hydraulics.Validate());
            if (!ValidationNumbers.IsFinite(inputs.InletVolumetricFlowRate) ||
                (inputs.InletVolumetricFlowRate < 0.0 && specification.FloatValve != null))
            {
                result.AddError("HYDRAULIC_INLET_FLOW", "Inlet volumetric flow must be finite, and reverse flow is invalid when a float valve is installed.");
            }
            if (!ValidationNumbers.IsFinite(inputs.AnnularOutletPressure) || inputs.AnnularOutletPressure <= 0.0)
            {
                result.AddError("HYDRAULIC_OUTLET_PRESSURE", "Annular outlet pressure must be finite, positive, and absolute in Pa.");
            }
            ValidateArray(inputs.PipeAxialVelocity, geometry.Cells.Count, false, "HYDRAULIC_AXIAL_WALL_SPEED", result);
            ValidateArray(inputs.PipeAngularVelocity, geometry.Cells.Count, false, "HYDRAULIC_ANGULAR_WALL_SPEED", result);
            ValidateArray(inputs.DepositedBedArea, geometry.Cells.Count, true, "HYDRAULIC_BED_AREA", result);
            ValidateUnitArray(inputs.PipeEccentricity, geometry.Cells.Count, "HYDRAULIC_ECCENTRICITY", result);
            ValidateUnitArray(inputs.SuspendedVolumeFraction, geometry.Cells.Count, "HYDRAULIC_SUSPENDED_FRACTION", result);
            ValidateTemperatureArray(inputs.InternalTemperature, geometry.Cells.Count, specification.OperatingRange,
                "HYDRAULIC_INTERNAL_TEMPERATURE", result);
            ValidateTemperatureArray(inputs.AnnularTemperature, geometry.Cells.Count, specification.OperatingRange,
                "HYDRAULIC_ANNULAR_TEMPERATURE", result);
            if (specification.Cuttings == null && inputs.SuspendedVolumeFraction?.Any(value => value > 0.0) == true)
            {
                result.AddError("HYDRAULIC_SUSPENDED_SPECIFICATION", "A cuttings specification is required for nonzero suspended-solids volume fraction.");
            }
            return result;
        }

        private static void ValidateTemperatureArray(
            IReadOnlyList<double>? values,
            int count,
            PressureTemperatureRange range,
            string code,
            ValidationResult result)
        {
            if (values != null && (values.Count != count || values.Any(value =>
                !ValidationNumbers.IsFinite(value) || value < range.MinimumTemperature || value > range.MaximumTemperature)))
            {
                result.AddError(code, $"The temperature field must contain {count} finite values inside the configured operating range, in K.");
            }
        }

        private static void ValidateUnitArray(
            IReadOnlyList<double>? values,
            int count,
            string code,
            ValidationResult result)
        {
            if (values != null && (values.Count != count || values.Any(value =>
                !ValidationNumbers.IsFinite(value) || value < 0.0 || value > 1.0)))
            {
                result.AddError(code, $"The field must contain {count} finite values in [0, 1].");
            }
        }

        private static void ValidateArray(IReadOnlyList<double>? values, int count, bool nonnegative, string code, ValidationResult result)
        {
            if (values != null && (values.Count != count || values.Any(value =>
                !ValidationNumbers.IsFinite(value) || (nonnegative && value < 0.0))))
            {
                result.AddError(code, $"The hydraulic field must contain {count} finite values{(nonnegative ? " that are nonnegative" : string.Empty)}.");
            }
        }

        private static double[] CopyOrZero(IReadOnlyList<double>? values, int count) => values?.ToArray() ?? new double[count];

        private sealed record CellIntegration(bool IsSuccess, double EndPressure, double Density, HydraulicLossResult Loss);
    }
}

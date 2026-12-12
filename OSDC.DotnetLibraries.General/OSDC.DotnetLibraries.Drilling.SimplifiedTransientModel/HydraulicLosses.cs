namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    public enum HydraulicConduit
    {
        CircularPipe,
        ConcentricAnnulus
    }

    public enum HydraulicFlowRegime
    {
        Static,
        Laminar,
        Transitional,
        Turbulent
    }

    public sealed record HydraulicLossResult(
        double PressureGradient,
        double GeneralizedReynoldsNumber,
        double DarcyFrictionFactor,
        HydraulicFlowRegime Regime,
        double RelativeAxialVelocity,
        double RelativeTangentialVelocity,
        double ToolJointPressureGradient = 0.0,
        double ToolJointReynoldsNumber = 0.0,
        double ToolJointTaylorNumber = 0.0,
        bool ToolJointEnvelopeLimited = false,
        double AnnularEccentricity = 0.0,
        double EccentricityMultiplier = 1.0,
        double RotationMultiplier = 1.0,
        double ClingingFactor = 0.0,
        double TaylorNumber = 0.0,
        bool AnnularCorrelationEnvelopeLimited = false);

    public sealed record ToolJointHydraulicLossResult(
        double PressureGradient,
        double PressureDropPerJoint,
        double GeneralizedReynoldsNumber,
        double TaylorNumber,
        double FrictionFactor,
        double RotationMultiplier,
        bool EnvelopeLimited);

    /// <summary>
    /// Homogenized Enfis tool-joint annular loss. One local loss is distributed over the
    /// average joint length. A nonzero yield stress uses Herschel-Bulkley apparent viscosity.
    /// </summary>
    public static class ToolJointAnnularLoss
    {
        public const double MinimumReynoldsNumber = 30.0;
        public const double MaximumReynoldsNumber = 8600.0;
        public const double MinimumTaylorNumber = 40.0;
        public const double MaximumTaylorNumber = 478000.0;

        public static ToolJointHydraulicLossResult Evaluate(
            double density,
            double consistencyIndex,
            double flowIndex,
            double minimumShearRate,
            double effectiveOuterDiameter,
            double pipeBodyOutsideDiameter,
            ToolJointSpecification toolJoint,
            double volumetricFlowRate,
            double pipeAxialVelocity,
            double pipeAngularVelocity,
            double multiplier = 1.0,
            double yieldStress = 0.0)
        {
            ArgumentNullException.ThrowIfNull(toolJoint);
            if (!ValidationNumbers.IsFinite(density) || density <= 0.0 ||
                !ValidationNumbers.IsFinite(consistencyIndex) || consistencyIndex <= 0.0 ||
                !ValidationNumbers.IsFinite(yieldStress) || yieldStress < 0.0 ||
                !ValidationNumbers.IsFinite(flowIndex) || flowIndex <= 0.0 || flowIndex > 1.0 ||
                !ValidationNumbers.IsFinite(minimumShearRate) || minimumShearRate <= 0.0 ||
                !ValidationNumbers.IsFinite(effectiveOuterDiameter) ||
                effectiveOuterDiameter <= toolJoint.OutsideDiameter ||
                !ValidationNumbers.IsFinite(pipeBodyOutsideDiameter) || pipeBodyOutsideDiameter <= 0.0 ||
                !ValidationNumbers.IsFinite(volumetricFlowRate) ||
                !ValidationNumbers.IsFinite(pipeAxialVelocity) ||
                !ValidationNumbers.IsFinite(pipeAngularVelocity) ||
                !ValidationNumbers.IsFinite(multiplier) || multiplier < 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(density), "Tool-joint loss inputs must be finite and physically admissible in SI units.");
            }

            double toolJointArea = System.Math.PI *
                (effectiveOuterDiameter * effectiveOuterDiameter -
                 toolJoint.OutsideDiameter * toolJoint.OutsideDiameter) / 4.0;
            double hydraulicDiameter = effectiveOuterDiameter - toolJoint.OutsideDiameter;
            double bulkVelocity = volumetricFlowRate / toolJointArea;
            double relativeAxialVelocity = bulkVelocity - 0.5 * pipeAxialVelocity;
            if (relativeAxialVelocity == 0.0 || multiplier == 0.0)
            {
                return new ToolJointHydraulicLossResult(0.0, 0.0, 0.0, 0.0, 0.0, 1.0, false);
            }

            HydraulicLossResult localWallLoss = RheologyWallLoss.Evaluate(
                HydraulicConduit.ConcentricAnnulus,
                density,
                new PowerLawProperties(consistencyIndex, flowIndex, 0.0, 0.0, yieldStress),
                hydraulicDiameter,
                bulkVelocity,
                pipeAxialVelocity,
                0.0);
            double rawReynolds = localWallLoss.GeneralizedReynoldsNumber;
            double reynolds = System.Math.Clamp(rawReynolds, MinimumReynoldsNumber, MaximumReynoldsNumber);
            bool envelopeLimited = rawReynolds < MinimumReynoldsNumber || rawReynolds > MaximumReynoldsNumber;

            double shearRate = System.Math.Max(minimumShearRate,
                6.0 * System.Math.Abs(relativeAxialVelocity) / hydraulicDiameter);
            double effectiveViscosity = yieldStress / shearRate +
                consistencyIndex * System.Math.Pow(shearRate, flowIndex - 1.0);
            double weightedDiameter =
                (toolJoint.PipeBodyLength * pipeBodyOutsideDiameter +
                 toolJoint.Length * toolJoint.OutsideDiameter) /
                toolJoint.AverageJointLength;
            double weightedGap = effectiveOuterDiameter - weightedDiameter;
            double revolutionsPerSecond = System.Math.Abs(pipeAngularVelocity) / (2.0 * System.Math.PI);
            double rawTaylor = weightedDiameter * weightedGap * weightedGap * weightedGap / 16.0 *
                System.Math.Pow(density * revolutionsPerSecond / effectiveViscosity, 2.0);

            double rotationMultiplier = 1.0;
            double reportedTaylor = rawTaylor;
            if (revolutionsPerSecond > 0.0)
            {
                double taylor = System.Math.Clamp(rawTaylor, MinimumTaylorNumber, MaximumTaylorNumber);
                double correlatedMultiplier = 0.773 *
                    System.Math.Pow(0.64, 1.83) *
                    System.Math.Pow(toolJoint.HydraulicEccentricity, 1.06) *
                    System.Math.Pow(flowIndex, 0.183) *
                    System.Math.Pow(taylor, 0.024) *
                    System.Math.Pow(reynolds, 0.022) *
                    System.Math.Pow(effectiveOuterDiameter / pipeBodyOutsideDiameter - 1.0, -0.231);
                rotationMultiplier = rawTaylor < MinimumTaylorNumber
                    ? 1.0 + rawTaylor / MinimumTaylorNumber * (correlatedMultiplier - 1.0)
                    : correlatedMultiplier;
                if (rawTaylor < MinimumTaylorNumber || rawTaylor > MaximumTaylorNumber)
                {
                    envelopeLimited = true;
                }
            }

            double frictionFactor = 2.87 *
                System.Math.Pow(0.308, 0.599) *
                System.Math.Pow(toolJoint.HydraulicEccentricity, -0.97) *
                System.Math.Pow(flowIndex, 0.186) *
                System.Math.Pow(reynolds, -0.63) *
                System.Math.Pow(effectiveOuterDiameter / pipeBodyOutsideDiameter - 1.0, -0.073);
            double pressureDrop = rotationMultiplier * 2.0 * frictionFactor * density *
                relativeAxialVelocity * relativeAxialVelocity / hydraulicDiameter * 5.0 * toolJoint.Length;
            double gradient = multiplier * System.Math.Sign(relativeAxialVelocity) *
                pressureDrop / toolJoint.AverageJointLength;
            return new ToolJointHydraulicLossResult(
                gradient,
                multiplier * pressureDrop,
                rawReynolds,
                reportedTaylor,
                frictionFactor,
                rotationMultiplier,
                envelopeLimited);
        }
    }

    /// <summary>
    /// Power-law wall-loss correlation for circular pipes and thin-slot concentric annuli.
    /// Pressure gradient is signed in the supplied axial coordinate, in Pa/m. The hydraulic diameter is the
    /// pipe diameter, or Do - Di for the annulus (a slot of gap (Do - Di)/2). Laminar Darcy factors are 64/Re
    /// (pipe) and 96/Re (annulus), with Re defined so that the laminar Fanning factors are 16/Re and 24/Re.
    /// </summary>
    public static class PowerLawWallLoss
    {
        public static HydraulicLossResult Evaluate(
            HydraulicConduit conduit,
            double density,
            double consistencyIndex,
            double flowIndex,
            double hydraulicDiameter,
            double bulkAxialVelocity,
            double innerWallAxialVelocity = 0.0,
            double innerWallTangentialVelocity = 0.0,
            double multiplier = 1.0)
        {
            if (!ValidationNumbers.IsFinite(density) || density <= 0.0 ||
                !ValidationNumbers.IsFinite(consistencyIndex) || consistencyIndex <= 0.0 ||
                !ValidationNumbers.IsFinite(flowIndex) || flowIndex <= 0.0 || flowIndex > 1.0 ||
                !ValidationNumbers.IsFinite(hydraulicDiameter) || hydraulicDiameter <= 0.0 ||
                !ValidationNumbers.IsFinite(bulkAxialVelocity) ||
                !ValidationNumbers.IsFinite(innerWallAxialVelocity) ||
                !ValidationNumbers.IsFinite(innerWallTangentialVelocity) ||
                !ValidationNumbers.IsFinite(multiplier) || multiplier < 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(density), "Wall-loss inputs must be finite and physically admissible in SI units.");
            }

            double relativeAxial = conduit == HydraulicConduit.ConcentricAnnulus
                ? bulkAxialVelocity - 0.5 * innerWallAxialVelocity
                : bulkAxialVelocity - innerWallAxialVelocity;
            double relativeTangential = conduit == HydraulicConduit.ConcentricAnnulus
                ? 0.5 * innerWallTangentialVelocity
                : 0.0;
            double resultantVelocity = System.Math.Sqrt(relativeAxial * relativeAxial + relativeTangential * relativeTangential);
            if (resultantVelocity == 0.0 || multiplier == 0.0)
            {
                return new HydraulicLossResult(0.0, 0.0, 0.0, HydraulicFlowRegime.Static, relativeAxial, relativeTangential);
            }

            double geometryFactor = conduit == HydraulicConduit.CircularPipe
                ? System.Math.Pow((3.0 * flowIndex + 1.0) / (4.0 * flowIndex), flowIndex)
                : System.Math.Pow((2.0 * flowIndex + 1.0) / (3.0 * flowIndex), flowIndex);
            // Nominal wall shear rate 8V/D (pipe) or 12V/D (thin slot of gap D/2, D = Do - Di).
            double shearRateScale = conduit == HydraulicConduit.CircularPipe ? 8.0 : 12.0;
            double reynolds = density * System.Math.Pow(resultantVelocity, 2.0 - flowIndex) *
                System.Math.Pow(hydraulicDiameter, flowIndex) /
                (consistencyIndex * System.Math.Pow(shearRateScale, flowIndex - 1.0) * geometryFactor);
            double laminarLimit = 3250.0 - 1150.0 * flowIndex;
            double turbulentLimit = 4150.0 - 1150.0 * flowIndex;
            double laminarCoefficient = conduit == HydraulicConduit.CircularPipe ? 64.0 : 96.0;
            double darcyFactor;
            HydraulicFlowRegime regime;
            if (reynolds <= laminarLimit)
            {
                darcyFactor = laminarCoefficient / reynolds;
                regime = HydraulicFlowRegime.Laminar;
            }
            else if (reynolds >= turbulentLimit)
            {
                darcyFactor = TurbulentDarcyFactor(reynolds, flowIndex);
                regime = HydraulicFlowRegime.Turbulent;
            }
            else
            {
                double lower = laminarCoefficient / laminarLimit;
                double upper = TurbulentDarcyFactor(turbulentLimit, flowIndex);
                double fraction = (reynolds - laminarLimit) / (turbulentLimit - laminarLimit);
                darcyFactor = lower + fraction * (upper - lower);
                regime = HydraulicFlowRegime.Transitional;
            }

            double resultantGradient = multiplier * darcyFactor * density * resultantVelocity * resultantVelocity /
                (2.0 * hydraulicDiameter);
            double axialGradient = resultantGradient * relativeAxial / resultantVelocity;
            return new HydraulicLossResult(axialGradient, reynolds, darcyFactor, regime, relativeAxial, relativeTangential);
        }

        private static double TurbulentDarcyFactor(double reynolds, double flowIndex)
        {
            double coefficient = 4.0 / System.Math.Pow(flowIndex, 0.75);
            double constant = coefficient * System.Math.Log10(reynolds) -
                0.395 / System.Math.Pow(flowIndex, 1.2);
            double logarithmicCoefficient = coefficient * (2.0 - flowIndex);
            double inverseRoot = 10.0;
            // Three safeguarded inverse-interpolation updates are sufficient for the reduced
            // hydraulic model and avoid making the acoustic substeps root-solver dominated.
            for (int iteration = 0; iteration < 3; iteration++)
            {
                double residual = inverseRoot + logarithmicCoefficient * System.Math.Log10(inverseRoot) - constant;
                double derivative = 1.0 + logarithmicCoefficient /
                    (inverseRoot * System.Math.Log(10.0));
                double updated = inverseRoot - residual / derivative;
                if (updated <= 0.0 || !ValidationNumbers.IsFinite(updated))
                {
                    updated = 0.5 * inverseRoot;
                }
                if (System.Math.Abs(updated - inverseRoot) <= 1.0e-12 * System.Math.Max(1.0, inverseRoot))
                {
                    inverseRoot = updated;
                    break;
                }
                inverseRoot = updated;
            }
            return 4.0 / (inverseRoot * inverseRoot);
        }
    }

    public static class RheologyWallLoss
    {
        public static HydraulicLossResult Evaluate(
            HydraulicConduit conduit,
            double density,
            PowerLawProperties rheology,
            double hydraulicDiameter,
            double bulkAxialVelocity,
            double innerWallAxialVelocity = 0.0,
            double innerWallTangentialVelocity = 0.0,
            double multiplier = 1.0)
        {
            ArgumentNullException.ThrowIfNull(rheology);
            return rheology.YieldStress > 0.0
                ? HerschelBulkleyWallLoss.Evaluate(
                    conduit,
                    density,
                    rheology.YieldStress,
                    rheology.ConsistencyIndex,
                    rheology.FlowIndex,
                    hydraulicDiameter,
                    bulkAxialVelocity,
                    innerWallAxialVelocity,
                    innerWallTangentialVelocity,
                    multiplier)
                : PowerLawWallLoss.Evaluate(
                    conduit,
                    density,
                    rheology.ConsistencyIndex,
                    rheology.FlowIndex,
                    hydraulicDiameter,
                    bulkAxialVelocity,
                    innerWallAxialVelocity,
                    innerWallTangentialVelocity,
                    multiplier);
        }
    }

    /// <summary>
    /// Reduced-order Herschel-Bulkley wall loss using apparent consistency at the
    /// geometry-corrected Metzner-Reed shear rate. It reduces exactly to the power-law
    /// implementation at zero yield stress and retains the same transition correlation.
    /// </summary>
    public static class HerschelBulkleyWallLoss
    {
        public static HydraulicLossResult Evaluate(
            HydraulicConduit conduit,
            double density,
            double yieldStress,
            double consistencyIndex,
            double flowIndex,
            double hydraulicDiameter,
            double bulkAxialVelocity,
            double innerWallAxialVelocity = 0.0,
            double innerWallTangentialVelocity = 0.0,
            double multiplier = 1.0)
        {
            if (!ValidationNumbers.IsFinite(yieldStress) || yieldStress < 0.0 ||
                !ValidationNumbers.IsFinite(density) || density <= 0.0 ||
                !ValidationNumbers.IsFinite(consistencyIndex) || consistencyIndex <= 0.0 ||
                !ValidationNumbers.IsFinite(flowIndex) || flowIndex <= 0.0 || flowIndex > 1.0 ||
                !ValidationNumbers.IsFinite(hydraulicDiameter) || hydraulicDiameter <= 0.0 ||
                !ValidationNumbers.IsFinite(bulkAxialVelocity) ||
                !ValidationNumbers.IsFinite(innerWallAxialVelocity) ||
                !ValidationNumbers.IsFinite(innerWallTangentialVelocity) ||
                !ValidationNumbers.IsFinite(multiplier) || multiplier < 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(yieldStress),
                    "Herschel-Bulkley wall-loss inputs must be finite and physically admissible in SI units.");
            }
            if (yieldStress == 0.0)
            {
                return PowerLawWallLoss.Evaluate(
                    conduit, density, consistencyIndex, flowIndex, hydraulicDiameter,
                    bulkAxialVelocity, innerWallAxialVelocity, innerWallTangentialVelocity, multiplier);
            }

            double relativeAxial = conduit == HydraulicConduit.ConcentricAnnulus
                ? bulkAxialVelocity - 0.5 * innerWallAxialVelocity
                : bulkAxialVelocity - innerWallAxialVelocity;
            double relativeTangential = conduit == HydraulicConduit.ConcentricAnnulus
                ? 0.5 * innerWallTangentialVelocity
                : 0.0;
            double resultantVelocity = System.Math.Sqrt(
                relativeAxial * relativeAxial + relativeTangential * relativeTangential);
            if (resultantVelocity == 0.0 || multiplier == 0.0)
            {
                return new HydraulicLossResult(
                    0.0, 0.0, 0.0, HydraulicFlowRegime.Static, relativeAxial, relativeTangential);
            }

            double geometryCorrection = conduit == HydraulicConduit.CircularPipe
                ? (3.0 * flowIndex + 1.0) / (4.0 * flowIndex)
                : (2.0 * flowIndex + 1.0) / (3.0 * flowIndex);
            double shearRateScale = conduit == HydraulicConduit.CircularPipe ? 8.0 : 12.0;
            double characteristicShearRate = shearRateScale * resultantVelocity / hydraulicDiameter *
                geometryCorrection;
            double apparentConsistency = consistencyIndex +
                yieldStress / System.Math.Pow(characteristicShearRate, flowIndex);
            HydraulicLossResult equivalent = PowerLawWallLoss.Evaluate(
                conduit,
                density,
                apparentConsistency,
                flowIndex,
                hydraulicDiameter,
                bulkAxialVelocity,
                innerWallAxialVelocity,
                innerWallTangentialVelocity,
                multiplier);

            return equivalent;
        }
    }

    public readonly record struct LocalizedPressureDrops(double FlowBasis, double BitNozzle, double BhaTools)
    {
        public double Total => BitNozzle + BhaTools;
    }

    public static class BitRestriction
    {
        /// <summary>
        /// Signed pressure drop in Pa for density in kg/m3, flow in m3/s, and coefficient in 1/m4.
        /// </summary>
        public static double PressureDrop(double coefficient, double density, double volumetricFlowRate, bool allowReverseFlow = true)
            => PressureDrops(coefficient, 0.0, density, volumetricFlowRate, allowReverseFlow).BitNozzle;

        /// <summary>Separate nozzle and tool drops in Pa on the same signed density-flow basis.</summary>
        public static LocalizedPressureDrops PressureDrops(
            double bitNozzleCoefficient, double bhaToolCoefficient, double density, double volumetricFlowRate,
            bool allowReverseFlow = true)
        {
            if (!ValidationNumbers.IsFinite(bitNozzleCoefficient) || bitNozzleCoefficient < 0.0 ||
                !ValidationNumbers.IsFinite(bhaToolCoefficient) || bhaToolCoefficient < 0.0 ||
                !ValidationNumbers.IsFinite(density) || density <= 0.0 ||
                !ValidationNumbers.IsFinite(volumetricFlowRate))
            {
                throw new ArgumentOutOfRangeException(nameof(bitNozzleCoefficient),
                    "Localized restriction inputs must be finite and physically admissible in SI units.");
            }
            if (volumetricFlowRate < 0.0 && !allowReverseFlow)
            {
                throw new ArgumentOutOfRangeException(nameof(volumetricFlowRate), "Reverse bit flow is disabled.");
            }
            double basis = density * volumetricFlowRate * System.Math.Abs(volumetricFlowRate);
            return new LocalizedPressureDrops(basis, bitNozzleCoefficient * basis, bhaToolCoefficient * basis);
        }
    }
}

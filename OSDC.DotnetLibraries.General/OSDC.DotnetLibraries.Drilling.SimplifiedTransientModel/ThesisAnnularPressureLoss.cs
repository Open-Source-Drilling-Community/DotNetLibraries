namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    /// <summary>
    /// Reduced annular correction from thesis equations 21-29: Haciislamoglu eccentricity,
    /// Ullrigg rotation, and the Newtonian concentric clinging approximation. All inputs are SI.
    /// </summary>
    public static class ThesisAnnularPressureLoss
    {
        public const double MinimumEccentricReynoldsNumber = 10.0;
        public const double MaximumEccentricReynoldsNumber = 10000.0;
        public const double MinimumRotationReynoldsNumber = 10.0;
        public const double MaximumRotationReynoldsNumber = 2000.0;
        public const double MaximumRotationTaylorNumber = 420000.0;

        public static HydraulicLossResult Evaluate(
            double density,
            double consistencyIndex,
            double flowIndex,
            double minimumShearRate,
            double effectiveOuterDiameter,
            double pipeOutsideDiameter,
            double bulkAxialVelocity,
            double pipeAxialVelocity,
            double pipeAngularVelocity,
            double eccentricity,
            double multiplier = 1.0,
            double yieldStress = 0.0)
        {
            if (!ValidationNumbers.IsFinite(density) || density <= 0.0 ||
                !ValidationNumbers.IsFinite(consistencyIndex) || consistencyIndex <= 0.0 ||
                !ValidationNumbers.IsFinite(yieldStress) || yieldStress < 0.0 ||
                !ValidationNumbers.IsFinite(flowIndex) || flowIndex <= 0.0 || flowIndex > 1.0 ||
                !ValidationNumbers.IsFinite(minimumShearRate) || minimumShearRate <= 0.0 ||
                !ValidationNumbers.IsFinite(effectiveOuterDiameter) ||
                !ValidationNumbers.IsFinite(pipeOutsideDiameter) || pipeOutsideDiameter <= 0.0 ||
                effectiveOuterDiameter <= pipeOutsideDiameter ||
                !ValidationNumbers.IsFinite(bulkAxialVelocity) ||
                !ValidationNumbers.IsFinite(pipeAxialVelocity) ||
                !ValidationNumbers.IsFinite(pipeAngularVelocity) ||
                !ValidationNumbers.IsFinite(eccentricity) || eccentricity < 0.0 || eccentricity > 1.0 ||
                !ValidationNumbers.IsFinite(multiplier) || multiplier < 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(density),
                    "Thesis annular-loss inputs must be finite and physically admissible in SI units.");
            }

            double diameterRatio = pipeOutsideDiameter / effectiveOuterDiameter;
            double clingingFactor = ClingingFactor(diameterRatio);
            double effectiveVelocity = bulkAxialVelocity + clingingFactor * pipeAxialVelocity;
            double hydraulicDiameter = effectiveOuterDiameter - pipeOutsideDiameter;
            HydraulicLossResult concentric = RheologyWallLoss.Evaluate(
                HydraulicConduit.ConcentricAnnulus,
                density,
                new PowerLawProperties(consistencyIndex, flowIndex, 0.0, 0.0, yieldStress),
                hydraulicDiameter,
                effectiveVelocity,
                0.0,
                0.0,
                multiplier);

            if (concentric.Regime == HydraulicFlowRegime.Static)
            {
                return concentric with
                {
                    AnnularEccentricity = eccentricity,
                    ClingingFactor = clingingFactor
                };
            }

            double correlationRatio = System.Math.Clamp(diameterRatio, 0.3, 0.9);
            double correlationFlowIndex = System.Math.Clamp(flowIndex, 0.4, 1.0);
            double laminar = EccentricityMultiplier(
                eccentricity, correlationFlowIndex, correlationRatio, turbulent: false);
            double turbulent = EccentricityMultiplier(
                eccentricity, correlationFlowIndex, correlationRatio, turbulent: true);
            double eccentricMultiplier = concentric.Regime switch
            {
                HydraulicFlowRegime.Laminar => laminar,
                HydraulicFlowRegime.Turbulent => turbulent,
                HydraulicFlowRegime.Transitional => InterpolateTransition(
                    laminar, turbulent, concentric.GeneralizedReynoldsNumber, correlationFlowIndex),
                _ => 1.0
            };

            double shearRate = System.Math.Max(
                minimumShearRate,
                6.0 * System.Math.Abs(effectiveVelocity) / hydraulicDiameter);
            double effectiveViscosity = yieldStress / shearRate + consistencyIndex *
                System.Math.Pow(shearRate, flowIndex - 1.0);
            double revolutionsPerSecond = System.Math.Abs(pipeAngularVelocity) /
                (2.0 * System.Math.PI);
            double rawTaylor = pipeOutsideDiameter * hydraulicDiameter * hydraulicDiameter * hydraulicDiameter / 16.0 *
                System.Math.Pow(density * revolutionsPerSecond / effectiveViscosity, 2.0);
            double rotationMultiplier = 1.0;
            bool envelopeLimited = diameterRatio < 0.3 || diameterRatio > 0.9 ||
                flowIndex < 0.4 || eccentricity > 0.95 ||
                concentric.GeneralizedReynoldsNumber < MinimumEccentricReynoldsNumber ||
                concentric.GeneralizedReynoldsNumber > MaximumEccentricReynoldsNumber;
            if (revolutionsPerSecond > 0.0)
            {
                double rotationReynolds = System.Math.Clamp(
                    concentric.GeneralizedReynoldsNumber,
                    MinimumRotationReynoldsNumber,
                    MaximumRotationReynoldsNumber);
                double taylor = System.Math.Clamp(rawTaylor, 0.0, MaximumRotationTaylorNumber);
                rotationMultiplier = 1.0 + System.Math.Max(0.0, 1.639 - 394.63 / rotationReynolds) *
                    System.Math.Sqrt(taylor) / rotationReynolds;
                envelopeLimited |= concentric.GeneralizedReynoldsNumber < MinimumRotationReynoldsNumber ||
                    concentric.GeneralizedReynoldsNumber > MaximumRotationReynoldsNumber ||
                    rawTaylor > MaximumRotationTaylorNumber;
            }

            double combinedMultiplier = System.Math.Max(0.0, eccentricMultiplier * rotationMultiplier);
            return concentric with
            {
                PressureGradient = concentric.PressureGradient * combinedMultiplier,
                AnnularEccentricity = eccentricity,
                EccentricityMultiplier = eccentricMultiplier,
                RotationMultiplier = rotationMultiplier,
                ClingingFactor = clingingFactor,
                TaylorNumber = rawTaylor,
                AnnularCorrelationEnvelopeLimited = envelopeLimited
            };
        }

        /// <summary>
        /// Maximum normalized pipe-body eccentricity when the larger contact diameter touches the wall.
        /// </summary>
        public static double MaximumBodyEccentricity(
            double outerDiameter,
            double pipeBodyOutsideDiameter,
            double contactOutsideDiameter)
        {
            if (!ValidationNumbers.IsFinite(outerDiameter) ||
                !ValidationNumbers.IsFinite(pipeBodyOutsideDiameter) ||
                !ValidationNumbers.IsFinite(contactOutsideDiameter) ||
                outerDiameter <= contactOutsideDiameter ||
                contactOutsideDiameter < pipeBodyOutsideDiameter ||
                pipeBodyOutsideDiameter <= 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(outerDiameter),
                    "Eccentricity geometry must contain ordered positive diameters.");
            }
            return System.Math.Clamp(
                (outerDiameter - contactOutsideDiameter) /
                (outerDiameter - pipeBodyOutsideDiameter),
                0.0,
                1.0);
        }

        public static double ClingingFactor(double diameterRatio)
        {
            if (!ValidationNumbers.IsFinite(diameterRatio) || diameterRatio <= 0.0 || diameterRatio >= 1.0)
            {
                throw new ArgumentOutOfRangeException(nameof(diameterRatio),
                    "The pipe-to-hole diameter ratio must be in (0, 1).");
            }
            if (diameterRatio > 0.9999)
            {
                return -0.5;
            }
            double squared = diameterRatio * diameterRatio;
            return 0.5 / System.Math.Log(diameterRatio) + squared / (1.0 - squared);
        }

        private static double EccentricityMultiplier(
            double eccentricity,
            double flowIndex,
            double diameterRatio,
            bool turbulent)
        {
            double firstCoefficient = turbulent ? 0.048 : 0.072;
            double secondCoefficient = turbulent ? 2.0 / 3.0 : 1.5;
            double thirdCoefficient = turbulent ? 0.285 : 0.96;
            double eccentricitySquared = eccentricity * eccentricity;
            return 1.0 - firstCoefficient * eccentricity / flowIndex *
                System.Math.Pow(diameterRatio, 0.8454) -
                secondCoefficient * eccentricitySquared * System.Math.Sqrt(flowIndex) *
                System.Math.Pow(diameterRatio, 0.1852) +
                thirdCoefficient * eccentricitySquared * eccentricity * System.Math.Sqrt(flowIndex) *
                System.Math.Pow(diameterRatio, 0.2527);
        }

        private static double InterpolateTransition(
            double laminar,
            double turbulent,
            double reynolds,
            double flowIndex)
        {
            double lower = 3250.0 - 1150.0 * flowIndex;
            double upper = 4150.0 - 1150.0 * flowIndex;
            double fraction = System.Math.Clamp((reynolds - lower) / (upper - lower), 0.0, 1.0);
            return laminar + fraction * (turbulent - laminar);
        }
    }
}

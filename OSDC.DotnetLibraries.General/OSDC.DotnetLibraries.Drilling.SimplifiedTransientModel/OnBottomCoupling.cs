namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    public sealed record OnBottomCouplingOptions(
        int MaximumIterations = 30,
        double WeightOnBitTolerance = 1.0,
        double AngularVelocityTolerance = 1.0e-6,
        double Relaxation = 0.5,
        double MaximumWeightOnBit = 5.0e6,
        bool UseSecantAcceleration = false,
        bool AcceptBestEffortOnNonconvergence = false)
    {
        public ValidationResult Validate()
        {
            ValidationResult result = new();
            if (MaximumIterations <= 0 ||
                !ValidationNumbers.IsFinite(WeightOnBitTolerance) || WeightOnBitTolerance <= 0.0 ||
                !ValidationNumbers.IsFinite(AngularVelocityTolerance) || AngularVelocityTolerance <= 0.0 ||
                !ValidationNumbers.IsFinite(Relaxation) || Relaxation <= 0.0 || Relaxation > 1.0 ||
                !ValidationNumbers.IsFinite(MaximumWeightOnBit) || MaximumWeightOnBit <= 0.0)
            {
                result.AddError("BIT_COUPLING_OPTIONS", "Bit-coupling iteration limits, tolerances, relaxation, and maximum WOB must be physically admissible.");
            }
            return result;
        }
    }

    public sealed record OnBottomStepInputs(
        double TopAxialVelocity,
        double TopAngularVelocity,
        double CurrentBitDepth,
        IReadOnlyList<double>? ExternalAxialForces = null,
        IReadOnlyList<double>? ExternalTorques = null,
        IReadOnlyList<double>? ContactNormalForces = null,
        int? AxialConstraintNode = null,
        double? AxialConstraintDisplacement = null);

    public sealed record OnBottomStepResult(
        MechanicalSnapshot Mechanical,
        BitRockSnapshot BitRock,
        ValidationResult Validation,
        int Iterations,
        double WeightOnBitResidual,
        double AngularVelocityResidual)
    {
        public bool IsSuccess => Validation.IsValid;
    }

    /// <summary>
    /// Solves compression-only bit contact and the bit-rock law together. The operation is atomic for both models.
    /// </summary>
    public static class OnBottomCoupling
    {
        public static OnBottomStepResult Advance(
            MechanicalSystem mechanics,
            BitRockInteractionModel bitRock,
            double timeStep,
            OnBottomStepInputs inputs,
            OnBottomCouplingOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(mechanics);
            ArgumentNullException.ThrowIfNull(bitRock);
            ArgumentNullException.ThrowIfNull(inputs);
            OnBottomCouplingOptions actualOptions = options ?? new OnBottomCouplingOptions();
            ValidationResult validation = actualOptions.Validate();
            if (!ValidationNumbers.IsFinite(timeStep) || timeStep <= 0.0 ||
                !ValidationNumbers.IsFinite(inputs.CurrentBitDepth) || inputs.CurrentBitDepth < 0.0)
            {
                validation.AddError("BIT_COUPLING_INPUT", "On-bottom time step and current bit depth must be finite and physically admissible in SI units.");
            }
            if (System.Math.Abs(mechanics.Time - bitRock.Time) > 1.0e-12)
            {
                validation.AddError("BIT_COUPLING_TIME", "Mechanical and bit-rock model times must be synchronized.");
            }
            if (!validation.IsValid)
            {
                return new OnBottomStepResult(mechanics.GetSnapshot(), bitRock.GetSnapshot(), validation, 0, double.NaN, double.NaN);
            }

            object mechanicalCheckpoint = mechanics.CaptureState();
            object bitCheckpoint = bitRock.CaptureState();
            int nodeCount = mechanics.Mesh.NodeCount;
            double[] baseTorque = CopyLoads(inputs.ExternalTorques, nodeCount);
            double[] torque = new double[nodeCount];
            BitRockSnapshot initialBitState = bitRock.GetSnapshot();
            double weightOnBit = initialBitState.IsOnBottom ? initialBitState.WeightOnBit : 0.0;
            double angularVelocity = mechanics.BottomAngularVelocity;
            double wobResidual = double.PositiveInfinity;
            double angularResidual = double.PositiveInfinity;
            double previousWeightOnBit = double.NaN;
            double previousAngularVelocity = double.NaN;
            double previousWobResidual = double.NaN;
            double previousAngularResidual = double.NaN;
            object? bestMechanicalState = null;
            object? bestBitState = null;
            double bestResidualScore = double.PositiveInfinity;
            double bestWobResidual = double.NaN;
            double bestAngularResidual = double.NaN;
            int bestIteration = 0;
            bool unloadedContactChecked = false;

            for (int iteration = 1; iteration <= actualOptions.MaximumIterations; iteration++)
            {
                mechanics.RestoreState(mechanicalCheckpoint);
                bitRock.RestoreState(bitCheckpoint);
                BitRockStepResult bitTrial = bitRock.Advance(
                    timeStep,
                    inputs.CurrentBitDepth,
                    mechanics.BottomAxialVelocity,
                    angularVelocity,
                    weightOnBit);
                validation.Merge(bitTrial.Validation);
                if (!bitTrial.IsSuccess)
                {
                    mechanics.RestoreState(mechanicalCheckpoint);
                    bitRock.RestoreState(bitCheckpoint);
                    return new OnBottomStepResult(mechanics.GetSnapshot(), bitRock.GetSnapshot(), validation,
                        iteration, double.NaN, double.NaN);
                }

                Array.Copy(baseTorque, torque, nodeCount);
                torque[^1] += bitTrial.Snapshot.ReactionTorque;
                MechanicalAdvanceResult mechanicalTrial = mechanics.AdvanceState(
                    timeStep,
                    new MechanicalStepInputs(
                        inputs.TopAxialVelocity,
                        inputs.TopAngularVelocity,
                        inputs.ExternalAxialForces,
                        torque,
                        inputs.ContactNormalForces,
                        bitTrial.Snapshot.RateOfPenetration,
                        inputs.AxialConstraintNode,
                        inputs.AxialConstraintDisplacement));
                validation.Merge(mechanicalTrial.Validation);
                if (!mechanicalTrial.IsSuccess)
                {
                    mechanics.RestoreState(mechanicalCheckpoint);
                    bitRock.RestoreState(bitCheckpoint);
                    return new OnBottomStepResult(mechanics.GetSnapshot(), bitRock.GetSnapshot(), validation,
                        iteration, double.NaN, double.NaN);
                }

                // A trial with positive WOB can overpredict ROP and create tension. First test
                // the seated bit at zero WOB before deciding that no compressive contact exists.
                bool tensile = mechanicalTrial.BottomForce > actualOptions.WeightOnBitTolerance;
                if (weightOnBit == 0.0)
                {
                    unloadedContactChecked = true;
                    if (tensile)
                    {
                        mechanics.RestoreState(mechanicalCheckpoint);
                        bitRock.RestoreState(bitCheckpoint);
                        return AdvanceReleased(mechanics, bitRock, timeStep, inputs, baseTorque, validation,
                            iteration, mechanicalCheckpoint, bitCheckpoint);
                    }
                }
                else if (tensile && !unloadedContactChecked)
                {
                    weightOnBit = 0.0;
                    angularVelocity = mechanicalTrial.BottomAngularVelocity;
                    previousWeightOnBit = previousWobResidual = double.NaN;
                    previousAngularVelocity = previousAngularResidual = double.NaN;
                    continue;
                }

                double calculatedWeightOnBit = tensile ? -mechanicalTrial.BottomForce :
                    System.Math.Clamp(-mechanicalTrial.BottomForce, 0.0, actualOptions.MaximumWeightOnBit);
                double calculatedAngularVelocity = mechanicalTrial.BottomAngularVelocity;
                wobResidual = calculatedWeightOnBit - weightOnBit;
                angularResidual = calculatedAngularVelocity - angularVelocity;
                double residualScore = System.Math.Abs(wobResidual) / actualOptions.WeightOnBitTolerance +
                    System.Math.Abs(angularResidual) / actualOptions.AngularVelocityTolerance;
                if (!tensile && ValidationNumbers.IsFinite(residualScore) && residualScore < bestResidualScore)
                {
                    bestResidualScore = residualScore;
                    bestMechanicalState = mechanics.CaptureState();
                    bestBitState = bitRock.CaptureState();
                    bestWobResidual = wobResidual;
                    bestAngularResidual = angularResidual;
                    bestIteration = iteration;
                }
                if (!tensile && System.Math.Abs(wobResidual) <= actualOptions.WeightOnBitTolerance &&
                    System.Math.Abs(angularResidual) <= actualOptions.AngularVelocityTolerance)
                {
                    return new OnBottomStepResult(
                        mechanics.GetSnapshot(),
                        bitTrial.Snapshot,
                        validation,
                        iteration,
                        wobResidual,
                        angularResidual);
                }
                double nextWeightOnBit = weightOnBit + actualOptions.Relaxation * wobResidual;
                double nextAngularVelocity = angularVelocity + actualOptions.Relaxation * angularResidual;
                if (actualOptions.UseSecantAcceleration && iteration > 1)
                {
                    nextWeightOnBit = SecantCandidate(
                        weightOnBit, wobResidual, previousWeightOnBit, previousWobResidual,
                        nextWeightOnBit, 0.0, actualOptions.MaximumWeightOnBit);
                    double angularLimit = 2.0 * System.Math.Max(System.Math.Abs(angularVelocity), 1.0);
                    nextAngularVelocity = SecantCandidate(
                        angularVelocity, angularResidual, previousAngularVelocity, previousAngularResidual,
                        nextAngularVelocity, angularVelocity - angularLimit, angularVelocity + angularLimit);
                }
                previousWeightOnBit = weightOnBit;
                previousAngularVelocity = angularVelocity;
                previousWobResidual = wobResidual;
                previousAngularResidual = angularResidual;
                weightOnBit = System.Math.Clamp(nextWeightOnBit, 0.0, actualOptions.MaximumWeightOnBit);
                angularVelocity = nextAngularVelocity;
            }

            if (actualOptions.AcceptBestEffortOnNonconvergence &&
                bestMechanicalState != null && bestBitState != null)
            {
                mechanics.RestoreState(bestMechanicalState);
                bitRock.RestoreState(bestBitState);
                validation.AddWarning(
                    "BIT_COUPLING_APPROXIMATE",
                    $"The coupled bit iteration did not meet both tolerances; the best finite iterate was accepted " +
                    $"(WOB residual {bestWobResidual:R} N, angular-speed residual {bestAngularResidual:R} rad/s).");
                return new OnBottomStepResult(
                    mechanics.GetSnapshot(),
                    bitRock.GetSnapshot(),
                    validation,
                    bestIteration,
                    bestWobResidual,
                    bestAngularResidual);
            }

            mechanics.RestoreState(mechanicalCheckpoint);
            bitRock.RestoreState(bitCheckpoint);
            validation.AddError("BIT_COUPLING_CONVERGENCE", "The coupled WOB, bit torque, angular speed, and ROP iteration did not converge.");
            return new OnBottomStepResult(
                mechanics.GetSnapshot(),
                bitRock.GetSnapshot(),
                validation,
                actualOptions.MaximumIterations,
                wobResidual,
                angularResidual);
        }

        private static OnBottomStepResult AdvanceReleased(
            MechanicalSystem mechanics, BitRockInteractionModel bitRock, double timeStep, OnBottomStepInputs inputs,
            IReadOnlyList<double> externalTorques, ValidationResult validation, int iteration,
            object mechanicalCheckpoint, object bitCheckpoint)
        {
            double displacementBefore = mechanics.BottomAxialDisplacement;
            MechanicalStepResult free = mechanics.Advance(timeStep, new MechanicalStepInputs(
                inputs.TopAxialVelocity, inputs.TopAngularVelocity, inputs.ExternalAxialForces, externalTorques,
                inputs.ContactNormalForces, AxialConstraintNode: inputs.AxialConstraintNode,
                AxialConstraintDisplacement: inputs.AxialConstraintDisplacement));
            validation.Merge(free.Validation);
            if (free.IsSuccess)
            {
                double bitDepth = System.Math.Clamp(
                    inputs.CurrentBitDepth + (free.Snapshot.AxialDisplacement[^1] - displacementBefore),
                    0.0, bitRock.GetSnapshot().BottomHoleDepth);
                BitRockStepResult released = bitRock.AdvanceReleased(
                    timeStep, bitDepth, free.Snapshot.AxialVelocity[^1], free.Snapshot.AngularVelocity[^1]);
                validation.Merge(released.Validation);
                if (released.IsSuccess)
                {
                    return new OnBottomStepResult(free.Snapshot, released.Snapshot, validation, iteration, 0.0, 0.0);
                }
            }
            mechanics.RestoreState(mechanicalCheckpoint);
            bitRock.RestoreState(bitCheckpoint);
            return new OnBottomStepResult(mechanics.GetSnapshot(), bitRock.GetSnapshot(), validation,
                iteration, double.NaN, double.NaN);
        }

        private static double[] CopyLoads(IReadOnlyList<double>? values, int count)
        {
            if (values == null)
            {
                return new double[count];
            }
            if (values.Count != count || values.Any(value => !ValidationNumbers.IsFinite(value)))
            {
                throw new ArgumentException("External torque array does not match the mechanical mesh.", nameof(values));
            }
            return values.ToArray();
        }

        private static double SecantCandidate(
            double value,
            double residual,
            double previousValue,
            double previousResidual,
            double fallback,
            double minimum,
            double maximum)
        {
            double denominator = residual - previousResidual;
            if (!ValidationNumbers.IsFinite(denominator) ||
                System.Math.Abs(denominator) <= 1.0e-14 * System.Math.Max(1.0, System.Math.Abs(residual)))
            {
                return fallback;
            }
            double candidate = value - residual * (value - previousValue) / denominator;
            return ValidationNumbers.IsFinite(candidate) && candidate >= minimum && candidate <= maximum
                ? candidate
                : fallback;
        }
    }
}

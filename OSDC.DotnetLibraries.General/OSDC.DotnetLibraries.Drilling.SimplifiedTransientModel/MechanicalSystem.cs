namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel
{
    public sealed record MechanicalInitialState(
        IReadOnlyList<double>? AxialDisplacement = null,
        IReadOnlyList<double>? AxialVelocity = null,
        IReadOnlyList<double>? AxialAcceleration = null,
        IReadOnlyList<double>? AngularDisplacement = null,
        IReadOnlyList<double>? AngularVelocity = null,
        IReadOnlyList<double>? AngularAcceleration = null);

    /// <summary>
    /// Mechanical loads for one step. Forces are in N, torques in N.m, velocities in m/s and rad/s.
    /// Contact normal forces are lumped nodal resultants in N.
    /// </summary>
    public sealed record MechanicalStepInputs(
        double TopAxialVelocity,
        double TopAngularVelocity,
        IReadOnlyList<double>? ExternalAxialForces = null,
        IReadOnlyList<double>? ExternalTorques = null,
        IReadOnlyList<double>? ContactNormalForces = null,
        double? BottomAxialVelocity = null,
        int? AxialConstraintNode = null,
        double? AxialConstraintDisplacement = null);

    public sealed record MechanicalSnapshot(
        double Time,
        IReadOnlyList<double> AxialDisplacement,
        IReadOnlyList<double> AxialVelocity,
        IReadOnlyList<double> AngularDisplacement,
        IReadOnlyList<double> AngularVelocity,
        IReadOnlyList<double> ElementAxialForce,
        IReadOnlyList<double> ElementTorque,
        IReadOnlyList<double> ContactAxialForce,
        IReadOnlyList<double> ContactTorque,
        double TopForce,
        double TopTorque,
        double BottomForce,
        int? AxialConstraintNode,
        double AxialConstraintForce,
        double KineticEnergy,
        double ElasticEnergy);

    public sealed record MechanicalStepResult(MechanicalSnapshot Snapshot, ValidationResult Validation, int NonlinearIterations)
    {
        public bool IsSuccess => Validation.IsValid;
    }

    internal sealed record MechanicalAdvanceResult(
        ValidationResult Validation,
        int NonlinearIterations,
        double BottomForce,
        double BottomAxialVelocity,
        double BottomAngularVelocity)
    {
        public bool IsSuccess => Validation.IsValid;
    }

    /// <summary>
    /// Stateful lumped finite-element axial/torsional solver using selectable average-acceleration
    /// Newmark dynamics or a quasi-static elastic equilibrium.
    /// The top velocities are prescribed and the bottom node is mechanically free unless external bit loads are supplied.
    /// </summary>
    public sealed class MechanicalSystem
    {
        private const double NewmarkBeta = 0.25;
        private const double NewmarkGamma = 0.5;
        private MechanicalMesh mesh_;
        private MechanicalOptions options_;
        private LinearBranch axial_;
        private LinearBranch torsional_;
        private double[] axialDisplacement_;
        private double[] axialVelocity_;
        private double[] axialAcceleration_;
        private double[] angularDisplacement_;
        private double[] angularVelocity_;
        private double[] angularAcceleration_;
        private double[] lastContactAxialForce_;
        private double[] lastContactTorque_;
        private double time_;
        private double topForce_;
        private double topTorque_;
        private double bottomForce_;
        private int? axialConstraintNode_;
        private double axialConstraintForce_;

        public MechanicalSystem(MechanicalMesh mesh, MechanicalOptions options, MechanicalInitialState? initialState = null)
        {
            mesh_ = mesh ?? throw new ArgumentNullException(nameof(mesh));
            options_ = options ?? throw new ArgumentNullException(nameof(options));
            ValidationResult validation = options.Validate();
            if (!validation.IsValid)
            {
                throw new ArgumentException(string.Join(" ", validation.Issues.Select(issue => issue.Message)), nameof(options));
            }
            if (mesh.NodeCount < 2)
            {
                throw new ArgumentException("The mechanical mesh requires at least two nodes.", nameof(mesh));
            }

            axial_ = LinearBranch.Create(mesh, torsional: false, options.AxialModalDampingRatio);
            torsional_ = LinearBranch.Create(mesh, torsional: true, options.TorsionalModalDampingRatio);
            axialDisplacement_ = CopyState(initialState?.AxialDisplacement, mesh.NodeCount, nameof(initialState.AxialDisplacement));
            axialVelocity_ = CopyState(initialState?.AxialVelocity, mesh.NodeCount, nameof(initialState.AxialVelocity));
            axialAcceleration_ = CopyState(initialState?.AxialAcceleration, mesh.NodeCount, nameof(initialState.AxialAcceleration));
            angularDisplacement_ = CopyState(initialState?.AngularDisplacement, mesh.NodeCount, nameof(initialState.AngularDisplacement));
            angularVelocity_ = CopyState(initialState?.AngularVelocity, mesh.NodeCount, nameof(initialState.AngularVelocity));
            angularAcceleration_ = CopyState(initialState?.AngularAcceleration, mesh.NodeCount, nameof(initialState.AngularAcceleration));
            lastContactAxialForce_ = new double[mesh.NodeCount];
            lastContactTorque_ = new double[mesh.NodeCount];
        }

        public MechanicalMesh Mesh => mesh_;
        public MechanicalOptions Options => options_;
        public double Time => time_;
        internal double BottomAxialVelocity => axialVelocity_[^1];
        internal double BottomAxialDisplacement => axialDisplacement_[^1];
        internal double BottomAngularVelocity => angularVelocity_[^1];

        public MechanicalSnapshot GetSnapshot()
        {
            return CreateSnapshot();
        }

        /// <summary>
        /// Sets the reported mechanical clock to zero without changing any physical state.
        /// </summary>
        public void RebaseTime() => time_ = 0.0;

        internal ValidationResult ApplyOptions(MechanicalOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            ValidationResult validation = options.Validate();
            if (!validation.IsValid)
            {
                return validation;
            }
            options_ = options;
            axial_ = LinearBranch.Create(mesh_, torsional: false, options.AxialModalDampingRatio);
            torsional_ = LinearBranch.Create(mesh_, torsional: true, options.TorsionalModalDampingRatio);
            return validation;
        }

        /// <summary>
        /// Replaces the material mesh while retaining the accepted mechanical state. The old material
        /// coordinate corresponding to the new top is negative when pipe is prepended and positive
        /// when pipe is removed. Newly prepended pipe inherits the former top state.
        /// </summary>
        public ValidationResult Remesh(MechanicalMesh newMesh, double oldCoordinateAtNewTop)
        {
            ArgumentNullException.ThrowIfNull(newMesh);
            ValidationResult validation = new();
            if (!ValidationNumbers.IsFinite(oldCoordinateAtNewTop) || newMesh.NodeCount < 2)
            {
                validation.AddError("MECHANICS_REMESH_INPUT",
                    "Mechanical remeshing requires a finite coordinate shift and at least two nodes.");
                return validation;
            }

            double[] oldCoordinates = mesh_.NodeCoordinates.ToArray();
            double[] newCoordinates = newMesh.NodeCoordinates.ToArray();
            axialDisplacement_ = RemapState(oldCoordinates, axialDisplacement_, newCoordinates, oldCoordinateAtNewTop);
            axialVelocity_ = RemapState(oldCoordinates, axialVelocity_, newCoordinates, oldCoordinateAtNewTop);
            axialAcceleration_ = RemapState(oldCoordinates, axialAcceleration_, newCoordinates, oldCoordinateAtNewTop);
            angularDisplacement_ = RemapState(oldCoordinates, angularDisplacement_, newCoordinates, oldCoordinateAtNewTop);
            angularVelocity_ = RemapState(oldCoordinates, angularVelocity_, newCoordinates, oldCoordinateAtNewTop);
            angularAcceleration_ = RemapState(oldCoordinates, angularAcceleration_, newCoordinates, oldCoordinateAtNewTop);
            lastContactAxialForce_ = RemapState(oldCoordinates, lastContactAxialForce_, newCoordinates, oldCoordinateAtNewTop);
            lastContactTorque_ = RemapState(oldCoordinates, lastContactTorque_, newCoordinates, oldCoordinateAtNewTop);
            mesh_ = newMesh;
            axial_ = LinearBranch.Create(newMesh, torsional: false, options_.AxialModalDampingRatio);
            torsional_ = LinearBranch.Create(newMesh, torsional: true, options_.TorsionalModalDampingRatio);
            return validation;
        }

        internal object CaptureState()
        {
            return new StateCheckpoint(
                (double[])axialDisplacement_.Clone(),
                (double[])axialVelocity_.Clone(),
                (double[])axialAcceleration_.Clone(),
                (double[])angularDisplacement_.Clone(),
                (double[])angularVelocity_.Clone(),
                (double[])angularAcceleration_.Clone(),
                (double[])lastContactAxialForce_.Clone(),
                (double[])lastContactTorque_.Clone(),
                time_,
                topForce_,
                topTorque_,
                bottomForce_,
                axialConstraintNode_,
                axialConstraintForce_);
        }

        internal void RestoreState(object state)
        {
            if (state is not StateCheckpoint checkpoint)
            {
                throw new ArgumentException("State checkpoint belongs to a different solver.", nameof(state));
            }
            axialDisplacement_ = checkpoint.AxialDisplacement;
            axialVelocity_ = checkpoint.AxialVelocity;
            axialAcceleration_ = checkpoint.AxialAcceleration;
            angularDisplacement_ = checkpoint.AngularDisplacement;
            angularVelocity_ = checkpoint.AngularVelocity;
            angularAcceleration_ = checkpoint.AngularAcceleration;
            lastContactAxialForce_ = checkpoint.ContactAxialForce;
            lastContactTorque_ = checkpoint.ContactTorque;
            time_ = checkpoint.Time;
            topForce_ = checkpoint.TopForce;
            topTorque_ = checkpoint.TopTorque;
            bottomForce_ = checkpoint.BottomForce;
            axialConstraintNode_ = checkpoint.AxialConstraintNode;
            axialConstraintForce_ = checkpoint.AxialConstraintForce;
        }

        public MechanicalStepResult Advance(double timeStep, MechanicalStepInputs inputs)
        {
            MechanicalAdvanceResult result = AdvanceState(timeStep, inputs);
            return new MechanicalStepResult(CreateSnapshot(), result.Validation, result.NonlinearIterations);
        }

        internal MechanicalAdvanceResult AdvanceState(double timeStep, MechanicalStepInputs inputs)
        {
            ArgumentNullException.ThrowIfNull(inputs);
            ValidationResult validation = ValidateStep(timeStep, inputs);
            if (!validation.IsValid)
            {
                return CurrentAdvanceResult(validation, 0);
            }
            if (options_.DynamicsMode == MechanicalDynamicsMode.Disabled)
            {
                time_ += timeStep;
                return CurrentAdvanceResult(validation, 0);
            }
            if (options_.DynamicsMode == MechanicalDynamicsMode.SteadyState)
            {
                return AdvanceSteadyState(timeStep, inputs, validation);
            }

            int count = mesh_.NodeCount;
            double[] externalAxial = CopyLoads(inputs.ExternalAxialForces, count);
            double[] externalTorque = CopyLoads(inputs.ExternalTorques, count);
            double[] normal = CopyLoads(inputs.ContactNormalForces, count);
            double[] axialPredictor = DisplacementPredictor(axialDisplacement_, axialVelocity_, axialAcceleration_, timeStep);
            double[] axialVelocityPredictor = VelocityPredictor(axialVelocity_, axialAcceleration_, timeStep);
            double[] angularPredictor = DisplacementPredictor(angularDisplacement_, angularVelocity_, angularAcceleration_, timeStep);
            double[] angularVelocityPredictor = VelocityPredictor(angularVelocity_, angularAcceleration_, timeStep);

            double topAxialAcceleration = (inputs.TopAxialVelocity - axialVelocityPredictor[0]) / (NewmarkGamma * timeStep);
            double topAngularAcceleration = (inputs.TopAngularVelocity - angularVelocityPredictor[0]) / (NewmarkGamma * timeStep);
            double? bottomAxialAcceleration = inputs.BottomAxialVelocity.HasValue
                ? (inputs.BottomAxialVelocity.Value - axialVelocityPredictor[^1]) / (NewmarkGamma * timeStep)
                : null;
            double[] axialGuess = (double[])axialVelocity_.Clone();
            double[] angularGuess = (double[])angularVelocity_.Clone();
            double[] axialAcceleration = new double[count];
            double[] angularAcceleration = new double[count];
            double[] contactAxial = new double[count];
            double[] contactTorque = new double[count];
            bool[] stuck = new bool[count];
            if (options_.FrictionModel == MechanicalFrictionModel.StaticKineticStribeck)
            {
                for (int index = 1; index < count; index++)
                {
                    double tangentialVelocity = mesh_.ContactRadii[index] * angularVelocity_[index];
                    double slipSpeed = System.Math.Sqrt(
                        axialVelocity_[index] * axialVelocity_[index] + tangentialVelocity * tangentialVelocity);
                    stuck[index] = normal[index] > 0.0 &&
                        slipSpeed <= options_.StaticVelocityThreshold &&
                        !(index == count - 1 && inputs.BottomAxialVelocity.HasValue);
                }
            }
            bool[] axialHeld = (bool[])stuck.Clone();
            double[] axialHeldDisplacement = (double[])axialDisplacement_.Clone();
            if (inputs.AxialConstraintNode is int constraintNode)
            {
                axialHeld[constraintNode] = true;
                axialHeldDisplacement[constraintNode] = inputs.AxialConstraintDisplacement!.Value;
            }
            bool converged = false;
            int iteration;

            for (iteration = 1; iteration <= options_.MaximumNonlinearIterations; iteration++)
            {
                Array.Copy(stuck, axialHeld, count);
                if (inputs.AxialConstraintNode is int heldNode)
                {
                    axialHeld[heldNode] = true;
                }
                for (int index = 0; index < count; index++)
                {
                    if (stuck[index])
                    {
                        contactAxial[index] = 0.0;
                        contactTorque[index] = 0.0;
                        continue;
                    }
                    ContactFriction contact = CoulombContact.Evaluate(
                        axialGuess[index], angularGuess[index], mesh_.ContactRadii[index], normal[index], options_);
                    contactAxial[index] = contact.AxialForce;
                    contactTorque[index] = contact.Torque;
                }

                axialAcceleration = SolveBranch(axial_, timeStep, axialPredictor, axialVelocityPredictor,
                    externalAxial, contactAxial, topAxialAcceleration, bottomAxialAcceleration,
                    axialHeld, axialHeldDisplacement);
                angularAcceleration = SolveBranch(torsional_, timeStep, angularPredictor, angularVelocityPredictor,
                    externalTorque, contactTorque, topAngularAcceleration, null,
                    stuck, angularDisplacement_);

                double maximumChange = 0.0;
                double[] axialNewState = CorrectDisplacement(axialPredictor, axialAcceleration, timeStep);
                double[] angularNewState = CorrectDisplacement(angularPredictor, angularAcceleration, timeStep);
                double[] axialVelocityNew = CorrectVelocity(axialVelocityPredictor, axialAcceleration, timeStep);
                double[] angularVelocityNew = CorrectVelocity(angularVelocityPredictor, angularAcceleration, timeStep);
                for (int index = 0; index < count; index++)
                {
                    if (stuck[index])
                    {
                        axialNewState[index] = axialDisplacement_[index];
                        angularNewState[index] = angularDisplacement_[index];
                        axialVelocityNew[index] = 0.0;
                        angularVelocityNew[index] = 0.0;
                        axialAcceleration[index] = 0.0;
                        angularAcceleration[index] = 0.0;
                    }
                }
                if (inputs.AxialConstraintNode is int constrainedNode)
                {
                    axialNewState[constrainedNode] = inputs.AxialConstraintDisplacement!.Value;
                    axialVelocityNew[constrainedNode] = 0.0;
                    axialAcceleration[constrainedNode] =
                        (inputs.AxialConstraintDisplacement.Value - axialPredictor[constrainedNode]) /
                        (NewmarkBeta * timeStep * timeStep);
                }

                bool activeSetChanged = UpdateStaticContacts(
                    stuck,
                    axialNewState,
                    axialVelocityNew,
                    angularNewState,
                    angularVelocityNew,
                    externalAxial,
                    externalTorque,
                    normal,
                    contactAxial,
                    contactTorque);
                for (int index = 0; index < count; index++)
                {
                    double axialNew = axialVelocityNew[index];
                    double angularNew = angularVelocityNew[index];
                    maximumChange = System.Math.Max(maximumChange, System.Math.Abs(axialNew - axialGuess[index]));
                    maximumChange = System.Math.Max(maximumChange,
                        mesh_.ContactRadii[index] * System.Math.Abs(angularNew - angularGuess[index]));
                    axialGuess[index] = axialNew;
                    angularGuess[index] = angularNew;
                }
                if (!activeSetChanged && maximumChange <= options_.NonlinearVelocityTolerance)
                {
                    converged = true;
                    break;
                }
            }

            if (!converged)
            {
                validation.AddError("MECHANICS_NONLINEAR_CONVERGENCE", "The mechanical contact iteration did not converge within the configured iteration limit.");
                return CurrentAdvanceResult(validation, options_.MaximumNonlinearIterations);
            }

            double[] axialDisplacement = CorrectDisplacement(axialPredictor, axialAcceleration, timeStep);
            double[] angularDisplacement = CorrectDisplacement(angularPredictor, angularAcceleration, timeStep);
            double[] axialVelocity = CorrectVelocity(axialVelocityPredictor, axialAcceleration, timeStep);
            double[] angularVelocity = CorrectVelocity(angularVelocityPredictor, angularAcceleration, timeStep);
            for (int index = 0; index < count; index++)
            {
                if (!stuck[index])
                {
                    continue;
                }
                axialDisplacement[index] = axialDisplacement_[index];
                angularDisplacement[index] = angularDisplacement_[index];
                axialVelocity[index] = 0.0;
                angularVelocity[index] = 0.0;
                axialAcceleration[index] = 0.0;
                angularAcceleration[index] = 0.0;
            }
            if (inputs.AxialConstraintNode is int finalConstraintNode)
            {
                axialDisplacement[finalConstraintNode] = inputs.AxialConstraintDisplacement!.Value;
                axialVelocity[finalConstraintNode] = 0.0;
            }
            if (!AllFinite(axialDisplacement, axialVelocity, axialAcceleration, angularDisplacement,
                angularVelocity, angularAcceleration, contactAxial, contactTorque))
            {
                validation.AddError("MECHANICS_NONFINITE_STATE", "The mechanical step produced a non-finite state.");
                return CurrentAdvanceResult(validation, iteration);
            }

            topForce_ = CalculateTopReaction(axial_, axialDisplacement, axialVelocity, axialAcceleration,
                externalAxial[0] + contactAxial[0]);
            topTorque_ = CalculateTopReaction(torsional_, angularDisplacement, angularVelocity, angularAcceleration,
                externalTorque[0] + contactTorque[0]);
            bottomForce_ = inputs.BottomAxialVelocity.HasValue
                ? CalculateBottomReaction(axial_, axialDisplacement, axialVelocity, axialAcceleration,
                    externalAxial[^1] + contactAxial[^1])
                : 0.0;
            axialConstraintNode_ = inputs.AxialConstraintNode;
            axialConstraintForce_ = inputs.AxialConstraintNode is int axialNode
                ? CalculateNodeReaction(axial_, axialNode, axialDisplacement, axialVelocity, axialAcceleration,
                    externalAxial[axialNode] + contactAxial[axialNode])
                : 0.0;
            axialDisplacement_ = axialDisplacement;
            axialVelocity_ = axialVelocity;
            axialAcceleration_ = axialAcceleration;
            angularDisplacement_ = angularDisplacement;
            angularVelocity_ = angularVelocity;
            angularAcceleration_ = angularAcceleration;
            lastContactAxialForce_ = contactAxial;
            lastContactTorque_ = contactTorque;
            time_ += timeStep;
            return CurrentAdvanceResult(validation, iteration);
        }

        private MechanicalAdvanceResult AdvanceSteadyState(
            double timeStep,
            MechanicalStepInputs inputs,
            ValidationResult validation)
        {
            int count = mesh_.NodeCount;
            double[] externalAxial = CopyLoads(inputs.ExternalAxialForces, count);
            double[] externalTorque = CopyLoads(inputs.ExternalTorques, count);
            double[] normal = CopyLoads(inputs.ContactNormalForces, count);
            double[] targetAxialVelocity = new double[count];
            double[] targetAngularVelocity = Enumerable.Repeat(inputs.TopAngularVelocity, count).ToArray();
            double bottomAxialVelocity = inputs.BottomAxialVelocity ?? inputs.TopAxialVelocity;
            double totalLength = mesh_.NodeCoordinates[^1];
            for (int index = 0; index < count; index++)
            {
                double fraction = totalLength > 0.0 ? mesh_.NodeCoordinates[index] / totalLength : 0.0;
                targetAxialVelocity[index] = inputs.TopAxialVelocity +
                    fraction * (bottomAxialVelocity - inputs.TopAxialVelocity);
            }

            double topAxialDisplacement = axialDisplacement_[0] + timeStep * inputs.TopAxialVelocity;
            double? bottomAxialDisplacement = inputs.BottomAxialVelocity.HasValue
                ? axialDisplacement_[^1] + timeStep * inputs.BottomAxialVelocity.Value
                : null;
            double topAngularDisplacement = angularDisplacement_[0] + timeStep * inputs.TopAngularVelocity;
            double[] axialDisplacement = Array.Empty<double>();
            double[] angularDisplacement = Array.Empty<double>();
            double[] axialVelocity = (double[])targetAxialVelocity.Clone();
            double[] angularVelocity = (double[])targetAngularVelocity.Clone();
            double[] contactAxial = new double[count];
            double[] contactTorque = new double[count];
            bool[] stuck = new bool[count];
            if (options_.FrictionModel == MechanicalFrictionModel.StaticKineticStribeck)
            {
                for (int index = 1; index < count; index++)
                {
                    double tangentialVelocity = mesh_.ContactRadii[index] * targetAngularVelocity[index];
                    double slipSpeed = System.Math.Sqrt(
                        targetAxialVelocity[index] * targetAxialVelocity[index] +
                        tangentialVelocity * tangentialVelocity);
                    stuck[index] = normal[index] > 0.0 &&
                        slipSpeed <= options_.StaticVelocityThreshold &&
                        !(index == count - 1 && inputs.BottomAxialVelocity.HasValue);
                }
            }
            bool[] axialHeld = (bool[])stuck.Clone();
            double[] axialHeldDisplacement = (double[])axialDisplacement_.Clone();
            if (inputs.AxialConstraintNode is int constraintNode)
            {
                axialHeld[constraintNode] = true;
                axialHeldDisplacement[constraintNode] = inputs.AxialConstraintDisplacement!.Value;
                double constraintCoordinate = mesh_.NodeCoordinates[constraintNode];
                for (int index = 0; index < count; index++)
                {
                    double coordinate = mesh_.NodeCoordinates[index];
                    if (index <= constraintNode)
                    {
                        targetAxialVelocity[index] = constraintCoordinate > 0.0
                            ? inputs.TopAxialVelocity * (1.0 - coordinate / constraintCoordinate)
                            : 0.0;
                    }
                    else if (inputs.BottomAxialVelocity.HasValue && totalLength > constraintCoordinate)
                    {
                        targetAxialVelocity[index] = inputs.BottomAxialVelocity.Value *
                            (coordinate - constraintCoordinate) / (totalLength - constraintCoordinate);
                    }
                    else
                    {
                        targetAxialVelocity[index] = 0.0;
                    }
                }
            }

            bool converged = false;
            int iteration;
            for (iteration = 1; iteration <= options_.MaximumNonlinearIterations; iteration++)
            {
                Array.Copy(stuck, axialHeld, count);
                if (inputs.AxialConstraintNode is int heldNode)
                {
                    axialHeld[heldNode] = true;
                }
                for (int index = 0; index < count; index++)
                {
                    if (stuck[index])
                    {
                        contactAxial[index] = 0.0;
                        contactTorque[index] = 0.0;
                        axialVelocity[index] = 0.0;
                        angularVelocity[index] = 0.0;
                    }
                    else
                    {
                        axialVelocity[index] = targetAxialVelocity[index];
                        angularVelocity[index] = targetAngularVelocity[index];
                        ContactFriction contact = CoulombContact.Evaluate(
                            axialVelocity[index], angularVelocity[index], mesh_.ContactRadii[index], normal[index], options_);
                        contactAxial[index] = contact.AxialForce;
                        contactTorque[index] = contact.Torque;
                    }
                }

                axialDisplacement = SolveStaticBranch(
                    axial_, externalAxial, contactAxial, topAxialDisplacement, bottomAxialDisplacement,
                    axialHeld, axialHeldDisplacement);
                angularDisplacement = SolveStaticBranch(
                    torsional_, externalTorque, contactTorque, topAngularDisplacement, null,
                    stuck, angularDisplacement_);

                double[] axialStiffness = MultiplyTridiagonal(
                    axial_.StiffnessDiagonal, axial_.StiffnessOffDiagonal, axialDisplacement);
                double[] torsionalStiffness = MultiplyTridiagonal(
                    torsional_.StiffnessDiagonal, torsional_.StiffnessOffDiagonal, angularDisplacement);
                bool activeSetChanged = false;
                for (int index = 1; index < count; index++)
                {
                    if (!stuck[index])
                    {
                        continue;
                    }
                    StaticContactFriction demand = CoulombContact.EvaluateStaticDemand(
                        axialStiffness[index] - externalAxial[index],
                        torsionalStiffness[index] - externalTorque[index],
                        mesh_.ContactRadii[index],
                        normal[index],
                        options_);
                    if (demand.IsWithinStaticLimit)
                    {
                        contactAxial[index] = demand.AxialForce;
                        contactTorque[index] = demand.Torque;
                    }
                    else
                    {
                        stuck[index] = false;
                        activeSetChanged = true;
                    }
                }
                if (!activeSetChanged)
                {
                    converged = true;
                    break;
                }
            }

            if (!converged)
            {
                validation.AddError("MECHANICS_STEADY_CONVERGENCE", "The steady mechanical contact active set did not converge within the configured iteration limit.");
                return CurrentAdvanceResult(validation, options_.MaximumNonlinearIterations);
            }

            double[] zeroAcceleration = new double[count];
            if (!AllFinite(axialDisplacement, axialVelocity, angularDisplacement, angularVelocity, contactAxial, contactTorque))
            {
                validation.AddError("MECHANICS_NONFINITE_STATE", "The steady mechanical balance produced a non-finite state.");
                return CurrentAdvanceResult(validation, iteration);
            }
            topForce_ = CalculateStaticTopReaction(axial_, axialDisplacement, externalAxial[0] + contactAxial[0]);
            topTorque_ = CalculateStaticTopReaction(torsional_, angularDisplacement, externalTorque[0] + contactTorque[0]);
            bottomForce_ = inputs.BottomAxialVelocity.HasValue
                ? CalculateStaticBottomReaction(axial_, axialDisplacement, externalAxial[^1] + contactAxial[^1])
                : 0.0;
            axialConstraintNode_ = inputs.AxialConstraintNode;
            axialConstraintForce_ = inputs.AxialConstraintNode is int axialNode
                ? CalculateNodeReaction(axial_, axialNode, axialDisplacement, axialVelocity, zeroAcceleration,
                    externalAxial[axialNode] + contactAxial[axialNode])
                : 0.0;
            axialDisplacement_ = axialDisplacement;
            axialVelocity_ = axialVelocity;
            axialAcceleration_ = zeroAcceleration;
            angularDisplacement_ = angularDisplacement;
            angularVelocity_ = angularVelocity;
            angularAcceleration_ = new double[count];
            lastContactAxialForce_ = contactAxial;
            lastContactTorque_ = contactTorque;
            time_ += timeStep;
            return CurrentAdvanceResult(validation, iteration);
        }

        private bool UpdateStaticContacts(
            bool[] stuck,
            double[] axialDisplacement,
            double[] axialVelocity,
            double[] angularDisplacement,
            double[] angularVelocity,
            double[] externalAxial,
            double[] externalTorque,
            double[] normal,
            double[] contactAxial,
            double[] contactTorque)
        {
            if (options_.FrictionModel != MechanicalFrictionModel.StaticKineticStribeck)
            {
                return false;
            }

            double[] axialDamping = MultiplyTridiagonal(
                axial_.DampingDiagonal, axial_.DampingOffDiagonal, axialVelocity);
            double[] axialStiffness = MultiplyTridiagonal(
                axial_.StiffnessDiagonal, axial_.StiffnessOffDiagonal, axialDisplacement);
            double[] torsionalDamping = MultiplyTridiagonal(
                torsional_.DampingDiagonal, torsional_.DampingOffDiagonal, angularVelocity);
            double[] torsionalStiffness = MultiplyTridiagonal(
                torsional_.StiffnessDiagonal, torsional_.StiffnessOffDiagonal, angularDisplacement);
            bool changed = false;
            for (int index = 0; index < stuck.Length; index++)
            {
                if (!stuck[index])
                {
                    continue;
                }
                double requiredAxial = axialDamping[index] + axialStiffness[index] - externalAxial[index];
                double requiredTorque = torsionalDamping[index] + torsionalStiffness[index] - externalTorque[index];
                StaticContactFriction result = CoulombContact.EvaluateStaticDemand(
                    requiredAxial,
                    requiredTorque,
                    mesh_.ContactRadii[index],
                    normal[index],
                    options_);
                if (!result.IsWithinStaticLimit)
                {
                    stuck[index] = false;
                    contactAxial[index] = 0.0;
                    contactTorque[index] = 0.0;
                    changed = true;
                }
                else
                {
                    contactAxial[index] = result.AxialForce;
                    contactTorque[index] = result.Torque;
                }
            }
            return changed;
        }

        private MechanicalAdvanceResult CurrentAdvanceResult(ValidationResult validation, int nonlinearIterations) => new(
            validation,
            nonlinearIterations,
            bottomForce_,
            axialVelocity_[^1],
            angularVelocity_[^1]);

        private ValidationResult ValidateStep(double timeStep, MechanicalStepInputs inputs)
        {
            ValidationResult result = new();
            if (!ValidationNumbers.IsFinite(timeStep) || timeStep <= 0.0)
            {
                result.AddError("MECHANICS_TIME_STEP", "Mechanical time step must be finite and positive in s.");
            }
            if (!ValidationNumbers.IsFinite(inputs.TopAxialVelocity) || !ValidationNumbers.IsFinite(inputs.TopAngularVelocity))
            {
                result.AddError("MECHANICS_TOP_BOUNDARY", "Prescribed top velocities must be finite in m/s and rad/s.");
            }
            if (inputs.BottomAxialVelocity.HasValue && !ValidationNumbers.IsFinite(inputs.BottomAxialVelocity.Value))
            {
                result.AddError("MECHANICS_BOTTOM_BOUNDARY", "Prescribed bottom axial velocity must be finite in m/s.");
            }
            if (inputs.AxialConstraintNode.HasValue != inputs.AxialConstraintDisplacement.HasValue ||
                (inputs.AxialConstraintNode is int constraintNode &&
                 (constraintNode <= 0 || constraintNode >= mesh_.NodeCount - 1 ||
                  !ValidationNumbers.IsFinite(inputs.AxialConstraintDisplacement!.Value))))
            {
                result.AddError("MECHANICS_AXIAL_CONSTRAINT",
                    "An axial constraint requires an internal node and a finite prescribed displacement in m.");
            }
            ValidateLoads(inputs.ExternalAxialForces, "MECHANICS_AXIAL_LOADS", result);
            ValidateLoads(inputs.ExternalTorques, "MECHANICS_TORQUE_LOADS", result);
            ValidateLoads(inputs.ContactNormalForces, "MECHANICS_CONTACT_LOADS", result, requireNonnegative: true);
            return result;
        }

        private void ValidateLoads(IReadOnlyList<double>? values, string code, ValidationResult result, bool requireNonnegative = false)
        {
            if (values == null)
            {
                return;
            }
            if (values.Count != mesh_.NodeCount || values.Any(value => !ValidationNumbers.IsFinite(value) || (requireNonnegative && value < 0.0)))
            {
                result.AddError(code, $"The load array must contain {mesh_.NodeCount} finite nodal values{(requireNonnegative ? " that are nonnegative" : string.Empty)}.");
            }
        }

        private MechanicalSnapshot CreateSnapshot()
        {
            double[] elementForce = new double[mesh_.Elements.Count];
            double[] elementTorque = new double[mesh_.Elements.Count];
            double kineticEnergy = 0.0;
            double elasticEnergy = 0.0;
            for (int index = 0; index < mesh_.NodeCount; index++)
            {
                kineticEnergy += 0.5 * mesh_.NodalMasses[index] * axialVelocity_[index] * axialVelocity_[index];
                kineticEnergy += 0.5 * mesh_.NodalMassMomentsOfInertia[index] * angularVelocity_[index] * angularVelocity_[index];
            }
            for (int index = 0; index < mesh_.Elements.Count; index++)
            {
                MechanicalElement element = mesh_.Elements[index];
                double axialDifference = axialDisplacement_[element.EndNode] - axialDisplacement_[element.StartNode];
                double angularDifference = angularDisplacement_[element.EndNode] - angularDisplacement_[element.StartNode];
                elementForce[index] = element.AxialStiffness * axialDifference;
                elementTorque[index] = element.TorsionalStiffness * angularDifference;
                elasticEnergy += 0.5 * element.AxialStiffness * axialDifference * axialDifference;
                elasticEnergy += 0.5 * element.TorsionalStiffness * angularDifference * angularDifference;
            }
            return new MechanicalSnapshot(
                time_,
                Array.AsReadOnly((double[])axialDisplacement_.Clone()),
                Array.AsReadOnly((double[])axialVelocity_.Clone()),
                Array.AsReadOnly((double[])angularDisplacement_.Clone()),
                Array.AsReadOnly((double[])angularVelocity_.Clone()),
                Array.AsReadOnly(elementForce),
                Array.AsReadOnly(elementTorque),
                Array.AsReadOnly((double[])lastContactAxialForce_.Clone()),
                Array.AsReadOnly((double[])lastContactTorque_.Clone()),
                topForce_,
                topTorque_,
                bottomForce_,
                axialConstraintNode_,
                axialConstraintForce_,
                kineticEnergy,
                elasticEnergy);
        }

        private static double[] SolveStaticBranch(
            LinearBranch branch,
            double[] external,
            double[] contact,
            double topDisplacement,
            double? bottomDisplacement,
            bool[] held,
            double[] heldDisplacement)
        {
            int count = branch.Mass.Length;
            int unknownCount = count - 1 - (bottomDisplacement.HasValue ? 1 : 0);
            double[] diagonal = new double[unknownCount];
            double[] lower = new double[System.Math.Max(0, unknownCount - 1)];
            double[] upper = new double[System.Math.Max(0, unknownCount - 1)];
            double[] right = new double[unknownCount];
            int lastUnknownNode = bottomDisplacement.HasValue ? count - 2 : count - 1;
            for (int node = 1; node <= lastUnknownNode; node++)
            {
                int local = node - 1;
                diagonal[local] = branch.StiffnessDiagonal[node];
                right[local] = external[node] + contact[node];
                if (node == 1)
                {
                    right[local] -= branch.StiffnessOffDiagonal[0] * topDisplacement;
                }
                if (local > 0)
                {
                    lower[local - 1] = branch.StiffnessOffDiagonal[node - 1];
                }
                if (local < unknownCount - 1)
                {
                    upper[local] = branch.StiffnessOffDiagonal[node];
                }
                if (bottomDisplacement.HasValue && node == count - 2)
                {
                    right[local] -= branch.StiffnessOffDiagonal[node] * bottomDisplacement.Value;
                }
            }

            for (int node = 1; node <= lastUnknownNode; node++)
            {
                if (!held[node])
                {
                    continue;
                }
                int local = node - 1;
                double prescribed = heldDisplacement[node];
                if (local > 0)
                {
                    right[local - 1] -= upper[local - 1] * prescribed;
                    upper[local - 1] = 0.0;
                    lower[local - 1] = 0.0;
                }
                if (local < unknownCount - 1)
                {
                    right[local + 1] -= lower[local] * prescribed;
                    lower[local] = 0.0;
                    upper[local] = 0.0;
                }
                diagonal[local] = 1.0;
                right[local] = prescribed;
            }

            double[] displacement = new double[count];
            displacement[0] = topDisplacement;
            if (unknownCount > 0)
            {
                double[] unknown = SolveTridiagonal(lower, diagonal, upper, right);
                Array.Copy(unknown, 0, displacement, 1, unknown.Length);
            }
            if (bottomDisplacement.HasValue)
            {
                displacement[^1] = bottomDisplacement.Value;
            }
            return displacement;
        }

        private static double CalculateStaticTopReaction(
            LinearBranch branch,
            double[] displacement,
            double appliedLoad)
        {
            return branch.StiffnessDiagonal[0] * displacement[0] +
                branch.StiffnessOffDiagonal[0] * displacement[1] - appliedLoad;
        }

        private static double CalculateStaticBottomReaction(
            LinearBranch branch,
            double[] displacement,
            double appliedLoad)
        {
            int last = branch.Mass.Length - 1;
            return branch.StiffnessDiagonal[last] * displacement[last] +
                branch.StiffnessOffDiagonal[last - 1] * displacement[last - 1] - appliedLoad;
        }

        private static double[] SolveBranch(LinearBranch branch, double timeStep, double[] displacementPredictor,
            double[] velocityPredictor, double[] external, double[] contact, double topAcceleration,
            double? bottomAcceleration, bool[] stuck, double[] heldDisplacement)
        {
            int count = branch.Mass.Length;
            int unknownCount = count - 1 - (bottomAcceleration.HasValue ? 1 : 0);
            double[] diagonal = new double[unknownCount];
            double[] lower = new double[System.Math.Max(0, unknownCount - 1)];
            double[] upper = new double[System.Math.Max(0, unknownCount - 1)];
            double[] right = new double[unknownCount];
            double factorDamping = NewmarkGamma * timeStep;
            double factorStiffness = NewmarkBeta * timeStep * timeStep;
            double[] dampingVelocity = MultiplyTridiagonal(branch.DampingDiagonal, branch.DampingOffDiagonal, velocityPredictor);
            double[] stiffnessDisplacement = MultiplyTridiagonal(branch.StiffnessDiagonal, branch.StiffnessOffDiagonal, displacementPredictor);

            int lastUnknownNode = bottomAcceleration.HasValue ? count - 2 : count - 1;
            for (int node = 1; node <= lastUnknownNode; node++)
            {
                int local = node - 1;
                diagonal[local] = branch.Mass[node] + factorDamping * branch.DampingDiagonal[node] +
                    factorStiffness * branch.StiffnessDiagonal[node];
                right[local] = external[node] + contact[node] - dampingVelocity[node] - stiffnessDisplacement[node];
                if (node == 1)
                {
                    double coupling = factorDamping * branch.DampingOffDiagonal[0] +
                        factorStiffness * branch.StiffnessOffDiagonal[0];
                    right[local] -= coupling * topAcceleration;
                }
                if (local > 0)
                {
                    lower[local - 1] = factorDamping * branch.DampingOffDiagonal[node - 1] +
                        factorStiffness * branch.StiffnessOffDiagonal[node - 1];
                }
                if (local < unknownCount - 1)
                {
                    upper[local] = factorDamping * branch.DampingOffDiagonal[node] +
                        factorStiffness * branch.StiffnessOffDiagonal[node];
                }
                if (bottomAcceleration.HasValue && node == count - 2)
                {
                    double coupling = factorDamping * branch.DampingOffDiagonal[node] +
                        factorStiffness * branch.StiffnessOffDiagonal[node];
                    right[local] -= coupling * bottomAcceleration.Value;
                }
            }

            for (int node = 1; node <= lastUnknownNode; node++)
            {
                if (!stuck[node])
                {
                    continue;
                }
                int local = node - 1;
                double prescribedAcceleration =
                    (heldDisplacement[node] - displacementPredictor[node]) /
                    (NewmarkBeta * timeStep * timeStep);
                if (local > 0)
                {
                    right[local - 1] -= upper[local - 1] * prescribedAcceleration;
                    upper[local - 1] = 0.0;
                }
                if (local < unknownCount - 1)
                {
                    right[local + 1] -= lower[local] * prescribedAcceleration;
                    lower[local] = 0.0;
                }
                diagonal[local] = 1.0;
                right[local] = prescribedAcceleration;
                if (local > 0)
                {
                    lower[local - 1] = 0.0;
                }
                if (local < unknownCount - 1)
                {
                    upper[local] = 0.0;
                }
            }

            double[] unknown = unknownCount > 0
                ? SolveTridiagonal(lower, diagonal, upper, right)
                : Array.Empty<double>();
            double[] acceleration = new double[count];
            acceleration[0] = topAcceleration;
            Array.Copy(unknown, 0, acceleration, 1, unknown.Length);
            if (bottomAcceleration.HasValue)
            {
                acceleration[^1] = bottomAcceleration.Value;
            }
            return acceleration;
        }

        private static double CalculateTopReaction(LinearBranch branch, double[] displacement, double[] velocity,
            double[] acceleration, double appliedLoad)
        {
            double damping = branch.DampingDiagonal[0] * velocity[0] + branch.DampingOffDiagonal[0] * velocity[1];
            double stiffness = branch.StiffnessDiagonal[0] * displacement[0] + branch.StiffnessOffDiagonal[0] * displacement[1];
            return branch.Mass[0] * acceleration[0] + damping + stiffness - appliedLoad;
        }

        private static double CalculateBottomReaction(LinearBranch branch, double[] displacement, double[] velocity,
            double[] acceleration, double appliedLoad)
        {
            int last = branch.Mass.Length - 1;
            double damping = branch.DampingDiagonal[last] * velocity[last] +
                branch.DampingOffDiagonal[last - 1] * velocity[last - 1];
            double stiffness = branch.StiffnessDiagonal[last] * displacement[last] +
                branch.StiffnessOffDiagonal[last - 1] * displacement[last - 1];
            return branch.Mass[last] * acceleration[last] + damping + stiffness - appliedLoad;
        }

        private static double CalculateNodeReaction(
            LinearBranch branch,
            int node,
            double[] displacement,
            double[] velocity,
            double[] acceleration,
            double appliedLoad)
        {
            double damping = branch.DampingDiagonal[node] * velocity[node] +
                branch.DampingOffDiagonal[node - 1] * velocity[node - 1] +
                branch.DampingOffDiagonal[node] * velocity[node + 1];
            double stiffness = branch.StiffnessDiagonal[node] * displacement[node] +
                branch.StiffnessOffDiagonal[node - 1] * displacement[node - 1] +
                branch.StiffnessOffDiagonal[node] * displacement[node + 1];
            return branch.Mass[node] * acceleration[node] + damping + stiffness - appliedLoad;
        }

        private static double[] DisplacementPredictor(double[] displacement, double[] velocity, double[] acceleration, double timeStep)
        {
            double[] result = new double[displacement.Length];
            for (int index = 0; index < result.Length; index++)
            {
                result[index] = displacement[index] + timeStep * velocity[index] +
                    timeStep * timeStep * (0.5 - NewmarkBeta) * acceleration[index];
            }
            return result;
        }

        private static double[] VelocityPredictor(double[] velocity, double[] acceleration, double timeStep)
        {
            double[] result = new double[velocity.Length];
            for (int index = 0; index < result.Length; index++)
            {
                result[index] = velocity[index] + timeStep * (1.0 - NewmarkGamma) * acceleration[index];
            }
            return result;
        }

        private static double[] CorrectDisplacement(double[] predictor, double[] acceleration, double timeStep)
        {
            return predictor.Select((value, index) => value + NewmarkBeta * timeStep * timeStep * acceleration[index]).ToArray();
        }

        private static double[] CorrectVelocity(double[] predictor, double[] acceleration, double timeStep)
        {
            return predictor.Select((value, index) => value + NewmarkGamma * timeStep * acceleration[index]).ToArray();
        }

        private static double[] MultiplyTridiagonal(double[] diagonal, double[] offDiagonal, double[] vector)
        {
            double[] result = new double[vector.Length];
            for (int index = 0; index < vector.Length; index++)
            {
                result[index] = diagonal[index] * vector[index];
                if (index > 0)
                {
                    result[index] += offDiagonal[index - 1] * vector[index - 1];
                }
                if (index + 1 < vector.Length)
                {
                    result[index] += offDiagonal[index] * vector[index + 1];
                }
            }
            return result;
        }

        private static double[] SolveTridiagonal(double[] lower, double[] diagonal, double[] upper, double[] right)
        {
            int count = diagonal.Length;
            double[] c = (double[])upper.Clone();
            double[] d = (double[])right.Clone();
            double[] b = (double[])diagonal.Clone();
            for (int index = 1; index < count; index++)
            {
                double factor = lower[index - 1] / b[index - 1];
                b[index] -= factor * c[index - 1];
                d[index] -= factor * d[index - 1];
            }
            double[] result = new double[count];
            result[^1] = d[^1] / b[^1];
            for (int index = count - 2; index >= 0; index--)
            {
                result[index] = (d[index] - c[index] * result[index + 1]) / b[index];
            }
            return result;
        }

        private static double[] CopyState(IReadOnlyList<double>? values, int count, string name)
        {
            if (values == null)
            {
                return new double[count];
            }
            if (values.Count != count || values.Any(value => !ValidationNumbers.IsFinite(value)))
            {
                throw new ArgumentException($"{name} must contain {count} finite values.", name);
            }
            return values.ToArray();
        }

        private static double[] CopyLoads(IReadOnlyList<double>? values, int count) => values?.ToArray() ?? new double[count];

        private static double[] RemapState(
            IReadOnlyList<double> oldCoordinates,
            IReadOnlyList<double> oldValues,
            IReadOnlyList<double> newCoordinates,
            double oldCoordinateAtNewTop)
        {
            double[] result = new double[newCoordinates.Count];
            int upper = 1;
            for (int index = 0; index < result.Length; index++)
            {
                double coordinate = System.Math.Clamp(
                    newCoordinates[index] + oldCoordinateAtNewTop,
                    oldCoordinates[0],
                    oldCoordinates[^1]);
                while (upper < oldCoordinates.Count - 1 && oldCoordinates[upper] < coordinate)
                {
                    upper++;
                }
                int lower = System.Math.Max(0, upper - 1);
                double span = oldCoordinates[upper] - oldCoordinates[lower];
                double fraction = span > 0.0 ? (coordinate - oldCoordinates[lower]) / span : 0.0;
                result[index] = oldValues[lower] + fraction * (oldValues[upper] - oldValues[lower]);
            }
            return result;
        }

        private static bool AllFinite(params double[][] arrays) => arrays.All(array => array.All(ValidationNumbers.IsFinite));

        private sealed record StateCheckpoint(
            double[] AxialDisplacement,
            double[] AxialVelocity,
            double[] AxialAcceleration,
            double[] AngularDisplacement,
            double[] AngularVelocity,
            double[] AngularAcceleration,
            double[] ContactAxialForce,
            double[] ContactTorque,
            double Time,
            double TopForce,
            double TopTorque,
            double BottomForce,
            int? AxialConstraintNode,
            double AxialConstraintForce);

        private sealed class LinearBranch
        {
            private LinearBranch(double[] mass, double[] stiffnessDiagonal, double[] stiffnessOffDiagonal,
                double[] dampingDiagonal, double[] dampingOffDiagonal)
            {
                Mass = mass;
                StiffnessDiagonal = stiffnessDiagonal;
                StiffnessOffDiagonal = stiffnessOffDiagonal;
                DampingDiagonal = dampingDiagonal;
                DampingOffDiagonal = dampingOffDiagonal;
            }

            public double[] Mass { get; }
            public double[] StiffnessDiagonal { get; }
            public double[] StiffnessOffDiagonal { get; }
            public double[] DampingDiagonal { get; }
            public double[] DampingOffDiagonal { get; }

            public static LinearBranch Create(MechanicalMesh mesh, bool torsional, double dampingRatio)
            {
                double[] mass = (torsional ? mesh.NodalMassMomentsOfInertia : mesh.NodalMasses).ToArray();
                double[] diagonal = new double[mesh.NodeCount];
                double[] offDiagonal = new double[mesh.NodeCount - 1];
                double minimumWaveSpeed = double.PositiveInfinity;
                double maximumWaveSpeed = 0.0;
                double minimumLength = double.PositiveInfinity;
                foreach (MechanicalElement element in mesh.Elements)
                {
                    double stiffness = torsional ? element.TorsionalStiffness : element.AxialStiffness;
                    double distributedInertia = torsional ? element.DistributedMassMomentOfInertia : element.DistributedMass;
                    double rigidity = torsional ? element.TorsionalRigidity : element.AxialRigidity;
                    diagonal[element.StartNode] += stiffness;
                    diagonal[element.EndNode] += stiffness;
                    offDiagonal[element.Index] = -stiffness;
                    double waveSpeed = System.Math.Sqrt(rigidity / distributedInertia);
                    minimumWaveSpeed = System.Math.Min(minimumWaveSpeed, waveSpeed);
                    maximumWaveSpeed = System.Math.Max(maximumWaveSpeed, waveSpeed);
                    minimumLength = System.Math.Min(minimumLength, element.Length);
                }

                double totalLength = mesh.NodeCoordinates[^1] - mesh.NodeCoordinates[0];
                double lowFrequency = System.Math.PI * minimumWaveSpeed / (2.0 * totalLength);
                double highFrequency = 2.0 * maximumWaveSpeed / minimumLength;
                double massCoefficient = dampingRatio == 0.0 ? 0.0 :
                    2.0 * dampingRatio * lowFrequency * highFrequency / (lowFrequency + highFrequency);
                double stiffnessCoefficient = dampingRatio == 0.0 ? 0.0 :
                    2.0 * dampingRatio / (lowFrequency + highFrequency);
                double[] dampingDiagonal = diagonal.Select((value, index) =>
                    massCoefficient * mass[index] + stiffnessCoefficient * value).ToArray();
                double[] dampingOffDiagonal = offDiagonal.Select(value => stiffnessCoefficient * value).ToArray();
                return new LinearBranch(mass, diagonal, offDiagonal, dampingDiagonal, dampingOffDiagonal);
            }
        }
    }
}

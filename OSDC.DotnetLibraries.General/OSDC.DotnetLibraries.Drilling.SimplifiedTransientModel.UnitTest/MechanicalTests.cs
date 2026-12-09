namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest
{
    [TestFixture]
    public class MechanicalTests
    {
        [Test]
        public void MechanicalMeshPreservesSectionBoundaryAndTotalMass()
        {
            SimulationSpecification specification = CreateSpecification();

            MechanicalMeshBuildResult result = MechanicalMeshBuilder.Build(specification);

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Mesh!.NodeCoordinates, Does.Contain(500.0));
            Assert.That(result.Mesh.Elements.All(element => element.Length >= 5.0 && element.Length <= 60.0), Is.True);
            double expectedMass = 500.0 * 20.0 + 507.0 * 30.0;
            Assert.That(result.Mesh.NodalMasses.Sum(), Is.EqualTo(expectedMass).Within(1.0e-8));
        }

        [Test]
        public void MechanicalMeshUsesToolJointContactRadiusAndAdjustedInertia()
        {
            SimulationSpecification baseline = CreateSpecification();
            ToolJointSpecification toolJoint = new(0.168275, 0.0889, 0.635, 10.0, 1.0);
            DrillStringSection[] sections = baseline.DrillStringSections.ToArray();
            DrillStringSection first = sections[0];
            double adjustedInertia = toolJoint.AdjustedDistributedMassMomentOfInertia(
                first.OutsideDiameter, first.InsideDiameter, first.DistributedMass);
            sections[0] = first with
            {
                DistributedMassMomentOfInertia = adjustedInertia,
                ToolJoint = toolJoint
            };
            SimulationSpecification specification = new(
                baseline.Initialization,
                baseline.Grid,
                sections,
                baseline.WellboreSections,
                baseline.Trajectory,
                baseline.Temperatures,
                baseline.Pvt,
                baseline.Rheology,
                baseline.OperatingRange);

            MechanicalMeshBuildResult result = MechanicalMeshBuilder.Build(specification);

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Mesh!.Elements[0].ContactOutsideDiameter,
                Is.EqualTo(toolJoint.OutsideDiameter));
            Assert.That(result.Mesh.ContactRadii[0], Is.EqualTo(toolJoint.ContactRadius));
            Assert.That(result.Mesh.Elements[0].DistributedMassMomentOfInertia,
                Is.EqualTo(adjustedInertia));
            Assert.That(result.Mesh.NodalMasses.Sum(),
                Is.EqualTo(500.0 * 20.0 + 507.0 * 30.0).Within(1.0e-8));
        }

        [Test]
        public void CoulombContactUsesOneResultantCapacityAndOpposesCombinedSlip()
        {
            MechanicalOptions options = MechanicalOptions.Default with
            {
                CoulombFrictionCoefficient = 0.25,
                AxialRegularizationSpeed = 1.0e-6,
                TangentialRegularizationSpeed = 1.0e-6
            };
            const double radius = 0.10;
            const double axialVelocity = 0.03;
            const double tangentialVelocity = 0.04;

            ContactFriction result = CoulombContact.Evaluate(
                axialVelocity,
                tangentialVelocity / radius,
                radius,
                1000.0,
                options);

            double circumferentialForce = result.Torque / radius;
            double resultant = System.Math.Sqrt(result.AxialForce * result.AxialForce + circumferentialForce * circumferentialForce);
            Assert.That(resultant, Is.EqualTo(250.0).Within(1.0e-8));
            Assert.That(result.AxialForce * axialVelocity + result.Torque * tangentialVelocity / radius, Is.LessThan(0.0));
            Assert.That(result.AxialForce / circumferentialForce, Is.EqualTo(axialVelocity / tangentialVelocity).Within(1.0e-12));
        }

        [Test]
        public void CoulombContactHandlesPureAxialSlip()
        {
            MechanicalOptions options = MechanicalOptions.Default with { CoulombFrictionCoefficient = 0.25 };

            ContactFriction result = CoulombContact.Evaluate(0.03, 0.0, 0.10, 1000.0, options);

            Assert.That(result.AxialForce, Is.LessThan(0.0));
            Assert.That(result.Torque, Is.Zero);
            Assert.That(System.Math.Abs(result.AxialForce), Is.EqualTo(250.0 * result.Regularization).Within(1.0e-10));
        }

        [Test]
        public void CoulombContactHandlesPureRotationalSlip()
        {
            MechanicalOptions options = MechanicalOptions.Default with { CoulombFrictionCoefficient = 0.25 };

            ContactFriction result = CoulombContact.Evaluate(0.0, 2.0, 0.10, 1000.0, options);

            Assert.That(result.AxialForce, Is.Zero);
            Assert.That(result.Torque, Is.LessThan(0.0));
            Assert.That(System.Math.Abs(result.Torque), Is.EqualTo(25.0 * result.Regularization).Within(1.0e-10));
        }

        [Test]
        public void DefaultCoulombContactIsZeroAtRestBecauseStaticFrictionIsExcluded()
        {
            ContactFriction result = CoulombContact.Evaluate(0.0, 0.0, 0.1, 1000.0, MechanicalOptions.Default);

            Assert.That(result.AxialForce, Is.Zero);
            Assert.That(result.Torque, Is.Zero);
        }

        [Test]
        public void StribeckCoefficientFallsFromStaticTowardKineticValue()
        {
            MechanicalOptions options = MechanicalOptions.Default with
            {
                FrictionModel = MechanicalFrictionModel.StaticKineticStribeck,
                CoulombFrictionCoefficient = 0.20,
                StaticFrictionCoefficient = 0.35,
                StribeckCriticalSlipSpeed = 0.01
            };

            Assert.That(CoulombContact.StribeckCoefficient(0.0, options), Is.EqualTo(0.35).Within(1.0e-12));
            Assert.That(CoulombContact.StribeckCoefficient(0.01, options),
                Is.EqualTo(0.20 + 0.15 / System.Math.E).Within(1.0e-12));
            Assert.That(CoulombContact.StribeckCoefficient(1.0, options), Is.EqualTo(0.20).Within(1.0e-12));
        }

        [Test]
        public void StaticContactUsesOneCombinedForceAndTorqueCapacity()
        {
            MechanicalOptions options = MechanicalOptions.Default with
            {
                FrictionModel = MechanicalFrictionModel.StaticKineticStribeck,
                StaticFrictionCoefficient = 0.25
            };

            StaticContactFriction within = CoulombContact.EvaluateStaticDemand(
                150.0, 20.0, 0.10, 1000.0, options);
            StaticContactFriction outside = CoulombContact.EvaluateStaticDemand(
                200.0, 20.0, 0.10, 1000.0, options);

            Assert.That(within.IsWithinStaticLimit, Is.True);
            Assert.That(within.CapacityUtilization, Is.EqualTo(1.0).Within(1.0e-12));
            Assert.That(outside.IsWithinStaticLimit, Is.False);
        }

        [Test]
        public void StaticFrictionHoldsRestingNodeBelowBreakawayLoad()
        {
            MechanicalMesh mesh = MechanicalMeshBuilder.Build(CreateSpecification()).Mesh!;
            MechanicalOptions options = MechanicalOptions.Default with
            {
                FrictionModel = MechanicalFrictionModel.StaticKineticStribeck,
                CoulombFrictionCoefficient = 0.10,
                StaticFrictionCoefficient = 0.20,
                AxialModalDampingRatio = 0.0,
                TorsionalModalDampingRatio = 0.0
            };
            MechanicalSystem system = new(mesh, options);
            double[] external = new double[mesh.NodeCount];
            double[] normal = new double[mesh.NodeCount];
            external[^1] = 100.0;
            normal[^1] = 1000.0;

            MechanicalStepResult result = system.Advance(0.01,
                new MechanicalStepInputs(0.0, 0.0, ExternalAxialForces: external, ContactNormalForces: normal));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.AxialVelocity[^1], Is.Zero);
            Assert.That(result.Snapshot.AxialDisplacement[^1], Is.Zero);
            Assert.That(result.Snapshot.ContactAxialForce[^1], Is.EqualTo(-100.0).Within(1.0e-10));
        }

        [Test]
        public void StaticFrictionReleasesNodeAboveBreakawayLoad()
        {
            MechanicalMesh mesh = MechanicalMeshBuilder.Build(CreateSpecification()).Mesh!;
            MechanicalOptions options = MechanicalOptions.Default with
            {
                FrictionModel = MechanicalFrictionModel.StaticKineticStribeck,
                CoulombFrictionCoefficient = 0.10,
                StaticFrictionCoefficient = 0.20,
                AxialModalDampingRatio = 0.0,
                TorsionalModalDampingRatio = 0.0
            };
            MechanicalSystem system = new(mesh, options);
            double[] external = new double[mesh.NodeCount];
            double[] normal = new double[mesh.NodeCount];
            external[^1] = 300.0;
            normal[^1] = 1000.0;

            MechanicalStepResult result = system.Advance(0.01,
                new MechanicalStepInputs(0.0, 0.0, ExternalAxialForces: external, ContactNormalForces: normal));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.AxialVelocity[^1], Is.GreaterThan(0.0));
            Assert.That(result.Snapshot.AxialDisplacement[^1], Is.GreaterThan(0.0));
        }

        [Test]
        public void ConstrainedContactLoadClampsNegativeResultToZero()
        {
            Assert.That(ConstrainedContactLoad.PerUnitLength(-100.0, 1000.0, 0.05), Is.Zero);
            Assert.That(ConstrainedContactLoad.PerUnitLength(100.0, 1000.0, 0.05), Is.EqualTo(150.0));
        }

        [Test]
        public void UndampedRigidMotionIsPreserved()
        {
            MechanicalMesh mesh = MechanicalMeshBuilder.Build(CreateSpecification()).Mesh!;
            double[] axialVelocity = Enumerable.Repeat(0.2, mesh.NodeCount).ToArray();
            double[] angularVelocity = Enumerable.Repeat(0.5, mesh.NodeCount).ToArray();
            MechanicalOptions options = MechanicalOptions.Default with
            {
                CoulombFrictionCoefficient = 0.0,
                AxialModalDampingRatio = 0.0,
                TorsionalModalDampingRatio = 0.0
            };
            MechanicalSystem system = new(mesh, options,
                new MechanicalInitialState(AxialVelocity: axialVelocity, AngularVelocity: angularVelocity));

            MechanicalStepResult result = system.Advance(0.01, new MechanicalStepInputs(0.2, 0.5));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.AxialVelocity, Is.All.EqualTo(0.2).Within(1.0e-12));
            Assert.That(result.Snapshot.AngularVelocity, Is.All.EqualTo(0.5).Within(1.0e-12));
            Assert.That(result.Snapshot.AxialDisplacement, Is.All.EqualTo(0.002).Within(1.0e-12));
            Assert.That(result.Snapshot.AngularDisplacement, Is.All.EqualTo(0.005).Within(1.0e-12));
            Assert.That(result.Snapshot.TopForce, Is.Zero.Within(1.0e-8));
            Assert.That(result.Snapshot.TopTorque, Is.Zero.Within(1.0e-8));
        }

        [Test]
        public void InvalidLoadArrayRejectsStepWithoutChangingState()
        {
            MechanicalMesh mesh = MechanicalMeshBuilder.Build(CreateSpecification()).Mesh!;
            MechanicalSystem system = new(mesh, MechanicalOptions.Default);

            MechanicalStepResult result = system.Advance(0.01,
                new MechanicalStepInputs(0.0, 0.0, ExternalAxialForces: new[] { 1.0 }));

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(system.Time, Is.Zero);
            Assert.That(result.Validation.Issues.Any(issue => issue.Code == "MECHANICS_AXIAL_LOADS"), Is.True);
        }

        [Test]
        public void PrescribedBottomVelocityReturnsRequiredAxialReaction()
        {
            MechanicalMesh mesh = MechanicalMeshBuilder.Build(CreateSpecification()).Mesh!;
            MechanicalOptions options = MechanicalOptions.Default with
            {
                CoulombFrictionCoefficient = 0.0,
                AxialModalDampingRatio = 0.0,
                TorsionalModalDampingRatio = 0.0
            };
            MechanicalSystem system = new(mesh, options);
            double[] external = new double[mesh.NodeCount];
            external[^1] = 1000.0;

            MechanicalStepResult result = system.Advance(
                0.01,
                new MechanicalStepInputs(
                    0.0,
                    0.0,
                    ExternalAxialForces: external,
                    BottomAxialVelocity: 0.0));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.AxialVelocity[^1], Is.Zero.Within(1.0e-12));
            Assert.That(result.Snapshot.BottomForce, Is.EqualTo(-1000.0).Within(1.0e-8));
        }

        [Test]
        public void SteadyStateMechanicsPropagatesBoundaryMotionWithoutInertia()
        {
            MechanicalMesh mesh = MechanicalMeshBuilder.Build(CreateSpecification()).Mesh!;
            MechanicalOptions options = MechanicalOptions.Default with
            {
                CoulombFrictionCoefficient = 0.0,
                DynamicsMode = MechanicalDynamicsMode.SteadyState
            };
            MechanicalSystem system = new(mesh, options);

            MechanicalStepResult result = system.Advance(
                0.1, new MechanicalStepInputs(0.05, 2.0));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.NonlinearIterations, Is.EqualTo(1));
            Assert.That(result.Snapshot.AxialVelocity, Is.All.EqualTo(0.05).Within(1.0e-12));
            Assert.That(result.Snapshot.AngularVelocity, Is.All.EqualTo(2.0).Within(1.0e-12));
            Assert.That(result.Snapshot.ElementAxialForce, Is.All.EqualTo(0.0).Within(1.0e-6));
            Assert.That(result.Snapshot.ElementTorque, Is.All.EqualTo(0.0).Within(1.0e-6));
            Assert.That(result.Snapshot.TopForce, Is.Zero.Within(1.0e-6));
            Assert.That(result.Snapshot.TopTorque, Is.Zero.Within(1.0e-6));
        }

        [Test]
        public void SteadyStatePrescribedBottomSpeedReturnsStaticReaction()
        {
            MechanicalMesh mesh = MechanicalMeshBuilder.Build(CreateSpecification()).Mesh!;
            MechanicalOptions options = MechanicalOptions.Default with
            {
                CoulombFrictionCoefficient = 0.0,
                DynamicsMode = MechanicalDynamicsMode.SteadyState
            };
            MechanicalSystem system = new(mesh, options);

            MechanicalStepResult result = system.Advance(
                0.1, new MechanicalStepInputs(0.05, 0.0, BottomAxialVelocity: 0.01));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.AxialVelocity[0], Is.EqualTo(0.05).Within(1.0e-12));
            Assert.That(result.Snapshot.AxialVelocity[^1], Is.EqualTo(0.01).Within(1.0e-12));
            Assert.That(result.Snapshot.BottomForce, Is.Not.Zero);
            Assert.That(result.Snapshot.TopForce, Is.EqualTo(-result.Snapshot.BottomForce).Within(1.0e-4));
        }

        [Test]
        public void DisabledMechanicsAdvancesOnlyTheClock()
        {
            MechanicalMesh mesh = MechanicalMeshBuilder.Build(CreateSpecification()).Mesh!;
            MechanicalSystem system = new(
                mesh,
                MechanicalOptions.Default with { DynamicsMode = MechanicalDynamicsMode.Disabled });
            MechanicalSnapshot before = system.GetSnapshot();

            MechanicalStepResult result = system.Advance(
                0.1,
                new MechanicalStepInputs(
                    0.05,
                    2.0,
                    Enumerable.Repeat(1000.0, mesh.NodeCount).ToArray(),
                    Enumerable.Repeat(100.0, mesh.NodeCount).ToArray(),
                    Enumerable.Repeat(500.0, mesh.NodeCount).ToArray()));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.NonlinearIterations, Is.Zero);
            Assert.That(result.Snapshot.Time, Is.EqualTo(0.1).Within(1.0e-12));
            Assert.That(result.Snapshot.AxialDisplacement, Is.EqualTo(before.AxialDisplacement));
            Assert.That(result.Snapshot.AxialVelocity, Is.EqualTo(before.AxialVelocity));
            Assert.That(result.Snapshot.AngularDisplacement, Is.EqualTo(before.AngularDisplacement));
            Assert.That(result.Snapshot.AngularVelocity, Is.EqualTo(before.AngularVelocity));
            Assert.That(result.Snapshot.TopForce, Is.EqualTo(before.TopForce));
            Assert.That(result.Snapshot.TopTorque, Is.EqualTo(before.TopTorque));
        }

        [Test]
        public void ModalDampingReducesFreeVibrationEnergy()
        {
            MechanicalMesh mesh = MechanicalMeshBuilder.Build(CreateSpecification()).Mesh!;
            double totalLength = mesh.NodeCoordinates[^1];
            double[] angularDisplacement = mesh.NodeCoordinates
                .Select(coordinate => 0.01 * System.Math.Sin(0.5 * System.Math.PI * coordinate / totalLength))
                .ToArray();
            MechanicalOptions options = MechanicalOptions.Default with
            {
                CoulombFrictionCoefficient = 0.0,
                AxialModalDampingRatio = 0.05,
                TorsionalModalDampingRatio = 0.05
            };
            MechanicalSystem system = new(mesh, options,
                new MechanicalInitialState(AngularDisplacement: angularDisplacement));
            double initialEnergy = system.GetSnapshot().ElasticEnergy;

            MechanicalStepResult result = system.Advance(0.001, new MechanicalStepInputs(0.0, 0.0));
            for (int index = 1; index < 1500; index++)
            {
                result = system.Advance(0.001, new MechanicalStepInputs(0.0, 0.0));
                Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            }

            double finalEnergy = result.Snapshot.ElasticEnergy + result.Snapshot.KineticEnergy;
            Assert.That(finalEnergy, Is.LessThan(initialEnergy));
        }

        [Test]
        public void UndampedAverageAccelerationConservesDiscreteEnergy()
        {
            MechanicalMesh mesh = MechanicalMeshBuilder.Build(CreateSpecification()).Mesh!;
            double totalLength = mesh.NodeCoordinates[^1];
            double[] angle = mesh.NodeCoordinates
                .Select(coordinate => 0.01 * System.Math.Sin(0.5 * System.Math.PI * coordinate / totalLength))
                .ToArray();
            double[] acceleration = new double[mesh.NodeCount];
            foreach (MechanicalElement element in mesh.Elements)
            {
                double torque = element.TorsionalStiffness * (angle[element.EndNode] - angle[element.StartNode]);
                acceleration[element.StartNode] += torque / mesh.NodalMassMomentsOfInertia[element.StartNode];
                acceleration[element.EndNode] -= torque / mesh.NodalMassMomentsOfInertia[element.EndNode];
            }
            acceleration[0] = 0.0;
            MechanicalOptions options = MechanicalOptions.Default with
            {
                CoulombFrictionCoefficient = 0.0,
                AxialModalDampingRatio = 0.0,
                TorsionalModalDampingRatio = 0.0
            };
            MechanicalSystem system = new(mesh, options,
                new MechanicalInitialState(AngularDisplacement: angle, AngularAcceleration: acceleration));
            MechanicalSnapshot initial = system.GetSnapshot();
            double initialEnergy = initial.KineticEnergy + initial.ElasticEnergy;

            MechanicalStepResult result = system.Advance(0.001, new MechanicalStepInputs(0.0, 0.0));
            for (int index = 1; index < 1000; index++)
            {
                result = system.Advance(0.001, new MechanicalStepInputs(0.0, 0.0));
            }

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            double finalEnergy = result.Snapshot.KineticEnergy + result.Snapshot.ElasticEnergy;
            Assert.That(finalEnergy, Is.EqualTo(initialEnergy).Within(initialEnergy * 1.0e-10));
        }

        [Test]
        public void InvalidMechanicalOptionsAreRejectedByTopLevelValidation()
        {
            SimulationSpecification baseline = CreateSpecification();
            SimulationSpecification specification = new(
                baseline.Initialization,
                baseline.Grid,
                baseline.DrillStringSections,
                baseline.WellboreSections,
                baseline.Trajectory,
                baseline.Temperatures,
                baseline.Pvt,
                baseline.Rheology,
                baseline.OperatingRange,
                MechanicalOptions.Default with { AxialModalDampingRatio = -0.1 });

            ValidationResult result = SimulationValidator.Validate(specification);

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Issues.Any(issue => issue.Code == "MECHANICS_DAMPING_RATIO"), Is.True);
        }

        [Test]
        public void MechanicalRemeshPrependsAndRemovesAStandWithoutMovingTheExistingStringState()
        {
            SimulationSpecification baseline = CreateSpecification();
            MechanicalMesh originalMesh = MechanicalMeshBuilder.Build(baseline).Mesh!;
            double[] displacement = originalMesh.NodeCoordinates.Select(value => 0.001 * value).ToArray();
            MechanicalSystem system = new(originalMesh, MechanicalOptions.Default,
                new MechanicalInitialState(AxialDisplacement: displacement));
            DrillStringSection upper = baseline.DrillStringSections[0];
            const double standLength = 27.0;
            DrillStringSection[] extendedSections = new[]
            {
                upper with { StartLength = 0.0, EndLength = standLength }
            }.Concat(baseline.DrillStringSections.Select(section => section with
            {
                StartLength = section.StartLength + standLength,
                EndLength = section.EndLength + standLength
            })).ToArray();
            SimulationSpecification extended = new(
                baseline.Initialization with { TopOfStringOffset = standLength },
                baseline.Grid,
                extendedSections,
                baseline.WellboreSections,
                baseline.Trajectory,
                baseline.Temperatures,
                baseline.Pvt,
                baseline.Rheology,
                baseline.OperatingRange);
            MechanicalMesh extendedMesh = MechanicalMeshBuilder.Build(extended).Mesh!;

            ValidationResult added = system.Remesh(extendedMesh, -standLength);
            MechanicalSnapshot afterAdd = system.GetSnapshot();
            ValidationResult removed = system.Remesh(originalMesh, standLength);
            MechanicalSnapshot afterRemove = system.GetSnapshot();

            Assert.That(added.IsValid, Is.True, JoinIssues(added));
            Assert.That(afterAdd.AxialDisplacement[0], Is.EqualTo(displacement[0]).Within(1.0e-12));
            Assert.That(afterAdd.AxialDisplacement[^1], Is.EqualTo(displacement[^1]).Within(1.0e-12));
            Assert.That(removed.IsValid, Is.True, JoinIssues(removed));
            Assert.That(afterRemove.AxialDisplacement, Is.EqualTo(displacement).Within(1.0e-12));
        }

        [Test]
        public void InternalAxialConstraintCarriesLoadIndependentlyFromTopHook()
        {
            const double rteMaterialCoordinate = 12.0;
            MechanicalMeshBuildResult build = MechanicalMeshBuilder.Build(
                CreateSpecification(), new[] { rteMaterialCoordinate });
            Assert.That(build.IsSuccess, Is.True, JoinIssues(build.Validation));
            MechanicalMesh mesh = build.Mesh!;
            int slipNode = Enumerable.Range(0, mesh.NodeCount).Single(index =>
                System.Math.Abs(mesh.NodeCoordinates[index] - rteMaterialCoordinate) <= 1.0e-12);
            MechanicalSystem system = new(mesh, MechanicalOptions.Default with
            {
                DynamicsMode = MechanicalDynamicsMode.SteadyState,
                CoulombFrictionCoefficient = 0.0
            });
            double[] external = new double[mesh.NodeCount];
            external[^1] = 10000.0;

            MechanicalStepResult result = system.Advance(
                0.1,
                new MechanicalStepInputs(
                    0.0,
                    0.0,
                    ExternalAxialForces: external,
                    AxialConstraintNode: slipNode,
                    AxialConstraintDisplacement: 0.0));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Snapshot.AxialConstraintNode, Is.EqualTo(slipNode));
            Assert.That(result.Snapshot.TopForce, Is.Zero.Within(1.0e-6));
            Assert.That(System.Math.Abs(result.Snapshot.AxialConstraintForce),
                Is.EqualTo(10000.0).Within(1.0e-4));
            Assert.That(result.Snapshot.AxialVelocity[slipNode], Is.Zero);
        }

        private static SimulationSpecification CreateSpecification()
        {
            const double blockPosition = 12.0;
            const double bitDepth = 995.0;
            const double bottomHoleDepth = 1000.0;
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
                    new DrillStringSection(0.0, 500.0, 0.127, 0.1086, 20.0, 2.05e11, 0.29, 0.10),
                    new DrillStringSection(500.0, 1007.0, 0.165, 0.0714, 30.0, 2.05e11, 0.29, 0.20)
                },
                new[]
                {
                    new WellboreSection(0.0, 900.0, 0.216),
                    new WellboreSection(900.0, bottomHoleDepth, 0.216)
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

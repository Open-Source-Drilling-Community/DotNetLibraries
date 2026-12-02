namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest
{
    [TestFixture]
    public class CalibrationTests
    {
        [Test]
        public void HydraulicCalibrationRetainsKnownBitAndRecoversLocalizedBhaLoss()
        {
            const double internalMultiplier = 1.4;
            const double annularMultiplier = 0.8;
            const double bitCoefficient = 1.2e8;
            const double bhaCoefficient = 0.8e8;
            const double flow = 0.002;
            const double density = 1200.0;
            const double internalHydrostatic = 8.0e6;
            const double annularHydrostatic = 7.5e6;
            const double internalBase = 2.0e5;
            const double annularBase = 3.0e5;
            const double outlet = 1.0e5;
            double annularBit = outlet + annularHydrostatic + annularMultiplier * annularBase;
            double internalBit = annularBit + (bitCoefficient + bhaCoefficient) * density * flow * flow;
            double surface = internalBit + internalHydrostatic + internalMultiplier * internalBase;
            HydraulicCalibrationSample sample = new(
                flow, surface, internalBit, annularBit, outlet,
                internalHydrostatic, annularHydrostatic, internalBase, annularBase, density,
                100.0, 100.0, 100.0, bitCoefficient);

            HydraulicCalibrationResult result = ModelCalibration.CalibrateHydraulics(new[] { sample });

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.InternalFrictionMultiplier, Is.EqualTo(internalMultiplier).Within(1.0e-12));
            Assert.That(result.AnnularFrictionMultiplier, Is.EqualTo(annularMultiplier).Within(1.0e-12));
            Assert.That(result.BitPressureLossCoefficient, Is.EqualTo(bitCoefficient).Within(1.0e-6));
            Assert.That(result.BhaPressureLossCoefficient, Is.EqualTo(bhaCoefficient).Within(1.0e-6));
            Assert.That(result.NormalizedRootMeanSquareResidual, Is.Zero.Within(1.0e-10));
        }

        [Test]
        public void MechanicalCalibrationCombinesTorqueAndHookLoadSamples()
        {
            const double expected = 0.27;
            MechanicalCalibrationSample[] samples =
            {
                new(MechanicalCalibrationObservable.TopTorque, 100.0 + 2000.0 * expected, 100.0, 2000.0, 10.0),
                new(MechanicalCalibrationObservable.HookLoad, 1.0e6 - 2.0e5 * expected, 1.0e6, -2.0e5, 1000.0),
                new(MechanicalCalibrationObservable.HookLoad, 9.0e5 + 1.5e5 * expected, 9.0e5, 1.5e5, 1000.0)
            };

            MechanicalCalibrationResult result = ModelCalibration.CalibrateMechanicalFriction(samples);

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.CoulombFrictionCoefficient, Is.EqualTo(expected).Within(1.0e-12));
            Assert.That(result.CombinedNormalizedRootMeanSquareResidual, Is.Zero.Within(1.0e-12));
            Assert.That(result.IsOnBound, Is.False);
        }

        [TestCase(0.02, 0.10)]
        [TestCase(0.80, 0.50)]
        public void MechanicalCalibrationEnforcesPhysicalFrictionBounds(
            double unconstrainedCoefficient,
            double expectedCoefficient)
        {
            MechanicalCalibrationResult result = ModelCalibration.CalibrateMechanicalFriction(new[]
            {
                new MechanicalCalibrationSample(
                    MechanicalCalibrationObservable.HookLoad,
                    1000.0 + 5000.0 * unconstrainedCoefficient,
                    1000.0,
                    5000.0,
                    100.0)
            });

            Assert.That(result.CoulombFrictionCoefficient,
                Is.EqualTo(expectedCoefficient).Within(1.0e-12));
            Assert.That(result.IsOnBound, Is.True);
        }

        [Test]
        public void CalibrationRejectsUnderdeterminedInputs()
        {
            HydraulicCalibrationResult hydraulic = ModelCalibration.CalibrateHydraulics(Array.Empty<HydraulicCalibrationSample>());
            MechanicalCalibrationResult mechanical = ModelCalibration.CalibrateMechanicalFriction(new[]
            {
                new MechanicalCalibrationSample(MechanicalCalibrationObservable.TopTorque, 1.0, 1.0, 0.0, 1.0)
            });

            Assert.That(hydraulic.IsSuccess, Is.False);
            Assert.That(hydraulic.Validation.Issues.Any(issue =>
                issue.Code == "HYDRAULIC_CALIBRATION_UNDERDETERMINED"), Is.True);
            Assert.That(mechanical.IsSuccess, Is.False);
            Assert.That(mechanical.Validation.Issues.Any(issue =>
                issue.Code == "MECHANICAL_CALIBRATION_UNDERDETERMINED"), Is.True);
        }

        [Test]
        public void CalibrationAggregateAppliesEffectiveMseMechanicalAndHydraulicValues()
        {
            SimulationSpecification reference = CreateSpecification();
            SimulationCalibration basis = SimulationCalibration.FromSpecification(reference);
            CalibrationIdentity identity = new(Guid.NewGuid(), 1,
                new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), "field fit");
            SimulationCalibration calibration = basis with
            {
                Identity = identity,
                Mechanics = basis.Mechanics with
                {
                    KineticFrictionCoefficient = 0.27,
                    StaticFrictionCoefficient = 0.36,
                    StribeckCriticalSlipSpeed = 0.008,
                    HydraulicAxialForceMultiplier = 1.05,
                    SurfaceHookLoadPressureArea = 0.0125
                },
                Hydraulics = new HydraulicCalibrationParameters(1.2, 0.85, 2.0e8, 0.5e8),
                BitRock = new MseBitRockCalibrationParameters(0.11, 1.3)
            };

            SimulationSpecification effective = calibration.ApplyTo(reference);

            Assert.That(effective.Calibration, Is.SameAs(calibration));
            Assert.That(effective.Mechanics.CoulombFrictionCoefficient, Is.EqualTo(0.27));
            Assert.That(effective.Mechanics.StaticFrictionCoefficient, Is.EqualTo(0.36));
            Assert.That(effective.Hydraulics.InternalFrictionMultiplier, Is.EqualTo(1.2));
            Assert.That(effective.Hydraulics.AnnularFrictionMultiplier, Is.EqualTo(0.85));
            Assert.That(effective.Hydraulics.BitPressureLossCoefficient, Is.EqualTo(2.0e8));
            Assert.That(effective.Hydraulics.BhaPressureLossCoefficient, Is.EqualTo(0.5e8));
            Assert.That(effective.Calibration.Mechanics.SurfaceHookLoadPressureArea, Is.EqualTo(0.0125));
            Assert.That(effective.BitRock!.ReferenceSlidingFrictionCoefficient, Is.EqualTo(0.11));
            Assert.That(effective.BitRock.MseToCcsFactor, Is.EqualTo(1.3));
        }

        [Test]
        public void CalibrationRejectsNegativeSurfaceHookLoadPressureArea()
        {
            SimulationSpecification reference = CreateSpecification();
            SimulationCalibration basis = SimulationCalibration.FromSpecification(reference);
            SimulationCalibration calibration = basis with
            {
                Mechanics = basis.Mechanics with { SurfaceHookLoadPressureArea = -1.0e-4 }
            };

            ValidationResult validation = calibration.Validate(reference);

            Assert.That(validation.Issues.Any(issue =>
                issue.Code == "CALIBRATION_SURFACE_PRESSURE_AREA"), Is.True);
        }

        [Test]
        public void StringMassCalibrationScalesMassAndInertiaWithoutCompoundingRevisions()
        {
            SimulationSpecification reference = CreateSpecification();
            SimulationCalibration basis = SimulationCalibration.FromSpecification(reference);
            SimulationCalibration first = basis with
            {
                Mechanics = basis.Mechanics with
                {
                    StringMassParameters = new[]
                    {
                        new DrillStringMassCalibrationParameter("test-string", 1.4, false, 1, 0.10)
                    }
                }
            };
            SimulationSpecification firstEffective = first.ApplyTo(reference);
            SimulationCalibration second = first with
            {
                Mechanics = first.Mechanics with
                {
                    StringMassParameters = new[]
                    {
                        new DrillStringMassCalibrationParameter("test-string", 1.2, false, 2, 0.08)
                    }
                }
            };

            SimulationSpecification secondEffective = second.ApplyTo(firstEffective);

            Assert.That(firstEffective.DrillStringSections[0].DistributedMass,
                Is.EqualTo(35.0).Within(1.0e-12));
            Assert.That(firstEffective.DrillStringSections[0].DistributedMassMomentOfInertia,
                Is.EqualTo(0.168).Within(1.0e-12));
            Assert.That(secondEffective.DrillStringSections[0].DistributedMass,
                Is.EqualTo(30.0).Within(1.0e-12));
            Assert.That(secondEffective.DrillStringSections[0].DistributedMassMomentOfInertia,
                Is.EqualTo(0.144).Within(1.0e-12));
        }

        [Test]
        public void CalibrationManagerEnforcesLifecycleAndBuildsActiveSpecification()
        {
            SimulationSpecification reference = CreateSpecification();
            SimulationCalibrationManager manager = new(reference);
            Guid id = Guid.NewGuid();
            SimulationCalibration proposed = SimulationCalibration.FromSpecification(
                reference,
                new CalibrationIdentity(id, 1, DateTimeOffset.UtcNow, "candidate")) with
            {
                Hydraulics = new HydraulicCalibrationParameters(1.1, 0.9, 1.5e8)
            };

            Assert.That(manager.RegisterProposed(proposed).IsValid, Is.True);
            Assert.That(manager.SetStatus(proposed.Identity, CalibrationLifecycleStatus.Accepted).IsValid, Is.True);
            Assert.That(manager.SetStatus(proposed.Identity, CalibrationLifecycleStatus.Active).IsValid, Is.True);

            SimulationSpecification effective = manager.BuildActiveSpecification();
            Assert.That(manager.ActiveCalibration.Identity, Is.EqualTo(proposed.Identity));
            Assert.That(effective.Hydraulics.InternalFrictionMultiplier, Is.EqualTo(1.1));
            Assert.That(manager.History.Count(version =>
                version.Status == CalibrationLifecycleStatus.Active), Is.EqualTo(1));
            Assert.That(manager.History.Any(version =>
                version.Status == CalibrationLifecycleStatus.Superseded), Is.True);
        }

        [Test]
        public void CoupledSimulatorAppliesCalibrationAtomicallyAndReportsItsIdentity()
        {
            SimulationSpecification reference = CreateSpecification();
            PreparedGrid grid = PreparedGridBuilder.Build(reference).Grid!;
            MechanicalMesh mesh = MechanicalMeshBuilder.Build(reference).Mesh!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(reference, grid).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                reference, geometry, new HydraulicSteadyInputs(0.0, 101325.0)).Snapshot!;
            MechanicalSystem mechanics = new(mesh, reference.Mechanics);
            HydraulicTransientSystem hydraulics = new(reference, geometry, steady);
            CoupledSimulation simulation = new(reference, mechanics, hydraulics, geometry);
            SimulationCalibration basis = simulation.ActiveCalibration;
            SimulationCalibration replacement = basis with
            {
                Identity = new CalibrationIdentity(Guid.NewGuid(), 1, DateTimeOffset.UtcNow, "active"),
                Mechanics = basis.Mechanics with
                {
                    KineticFrictionCoefficient = 0.24,
                    StaticFrictionCoefficient = 0.32,
                    StringMassParameters = new[]
                    {
                        new DrillStringMassCalibrationParameter("test-string", 1.2, false, 1, 0.10)
                    }
                },
                Hydraulics = basis.Hydraulics with
                {
                    InternalPressureLossMultiplier = 1.15
                }
            };

            ValidationResult result = simulation.ApplyCalibration(replacement);

            Assert.That(result.IsValid, Is.True, JoinIssues(result));
            Assert.That(simulation.ActiveCalibration, Is.SameAs(replacement));
            Assert.That(simulation.GetSnapshot().Calibration, Is.EqualTo(replacement.Identity));
            Assert.That(mechanics.Options.CoulombFrictionCoefficient, Is.EqualTo(0.24));
            Assert.That(mechanics.Mesh.Elements.All(element =>
                System.Math.Abs(element.DistributedMass - 30.0) <= 1.0e-12), Is.True);
        }

        [Test]
        public async Task OffBottomRotaryWindowFitsTorqueInSixSecondsWithoutHydraulicEvidence()
        {
            SimulationSpecification reference = CreateSpecification();
            List<StreamingCalibrationResult> results = new();
            DateTimeOffset start = DateTimeOffset.UnixEpoch;
            await using (StreamingCalibrationEngine engine = new(reference, new SimulationCalibrationManager(reference),
                new StreamingCalibrationOptions(MinimumWindowDuration: 8.0, MinimumSamples: 8,
                    MinimumRotaryWindowDuration: 6.0, MinimumRotarySamples: 7)))
            {
                engine.CalibrationCompleted += results.Add;

                for (int index = 0; index <= 6; index++)
                {
                    Assert.That(engine.Push(new CalibrationSignalFrame(
                        start.AddSeconds(index), 0.02, 0.0, 0.01, false, false, 95.0, 100.0,
                        MeasuredHookLoad: 10_000.0,
                        MechanicalBasis: new(HookLoadIntercept: 0.0, HookLoadSensitivityPerUnitFriction: 50_000.0)))
                        .IsValid, Is.True);
                }
                engine.Flush();

                for (int index = 0; index <= 6; index++)
                {
                    Assert.That(engine.Push(new CalibrationSignalFrame(
                        start.AddSeconds(10 + index), 0.0, 10.0, 0.01, false, false, 95.0, 100.0,
                        MeasuredTopTorque: 3_000.0,
                        MechanicalBasis: new(TopTorqueIntercept: 0.0, TopTorqueSensitivityPerUnitFriction: 15_000.0)))
                        .IsValid, Is.True);
                }
                engine.Flush();
            }

            Assert.That(results, Has.Count.EqualTo(1), "The axial-only window still needs eight seconds.");
            StreamingCalibrationResult result = results.Single();
            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Window.Kind, Is.EqualTo(CalibrationWindowKind.OffBottomMechanicalSliding));
            Assert.That(result.Window.Duration, Is.EqualTo(6.0));
            Assert.That(result.Candidate!.Mechanics.KineticFrictionCoefficient, Is.EqualTo(0.20).Within(1.0e-12));
        }

        [Test]
        public async Task StreamingCalibrationDetectsHydraulicPlateauAndActivatesCandidate()
        {
            const double internalMultiplier = 1.4;
            const double annularMultiplier = 0.8;
            const double bitCoefficient = 1.2e8;
            const double bhaCoefficient = 0.8e8;
            const double flow = 0.002;
            const double density = 1200.0;
            const double internalHydrostatic = 8.0e6;
            const double annularHydrostatic = 7.5e6;
            const double internalBase = 2.0e5;
            const double annularBase = 3.0e5;
            const double outlet = 1.0e5;
            double annularBit = outlet + annularHydrostatic + annularMultiplier * annularBase;
            double internalBit = annularBit + (bitCoefficient + bhaCoefficient) * density * flow * flow;
            double surface = internalBit + internalHydrostatic + internalMultiplier * internalBase;
            SimulationSpecification reference = CreateSpecification();
            SimulationCalibrationManager manager = new(reference);
            TaskCompletionSource<StreamingCalibrationResult> completion = new(
                TaskCreationOptions.RunContinuationsAsynchronously);
            await using StreamingCalibrationEngine engine = new(
                reference,
                manager,
                new StreamingCalibrationOptions(
                    MinimumWindowDuration: 4.0,
                    MinimumSamples: 5,
                    AutomaticallyAccept: true,
                    AutomaticallyActivate: true));
            engine.CalibrationCompleted += result => completion.TrySetResult(result);
            DateTimeOffset start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            HydraulicCalibrationBasis basis = new(
                internalHydrostatic, annularHydrostatic, internalBase, annularBase, density,
                bitCoefficient);
            for (int index = 0; index < 5; index++)
            {
                ValidationResult pushed = engine.Push(new CalibrationSignalFrame(
                    start.AddSeconds(index), 0.0, 0.0, flow, false, false,
                    95.0, 100.0,
                    MeasuredSurfacePressure: surface,
                    MeasuredInternalPressureAboveBit: internalBit,
                    MeasuredAnnularPressureAboveBit: annularBit,
                    MeasuredAnnularOutletPressure: outlet,
                    HydraulicBasis: basis,
                    Uncertainty: new CalibrationMeasurementUncertainty(
                        SurfacePressure: 100.0,
                        InternalBitPressure: 100.0,
                        AnnularBitPressure: 100.0)));
                Assert.That(pushed.IsValid, Is.True, JoinIssues(pushed));
            }
            engine.Push(new CalibrationSignalFrame(
                start.AddSeconds(5.0), 0.0, 0.0, 0.0, false, false, 95.0, 100.0));

            StreamingCalibrationResult result = await completion.Task.WaitAsync(TimeSpan.FromSeconds(5.0));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Window.Kind, Is.EqualTo(CalibrationWindowKind.OffBottomHydraulicPlateau));
            Assert.That(result.Candidate!.Hydraulics.InternalPressureLossMultiplier,
                Is.EqualTo(internalMultiplier).Within(1.0e-12));
            Assert.That(result.Candidate.Hydraulics.AnnularPressureLossMultiplier,
                Is.EqualTo(annularMultiplier).Within(1.0e-12));
            Assert.That(result.Candidate.Hydraulics.BitPressureLossCoefficient,
                Is.EqualTo(bitCoefficient).Within(1.0e-6));
            Assert.That(result.Candidate.Hydraulics.BhaPressureLossCoefficient,
                Is.EqualTo(bhaCoefficient).Within(1.0e-6));
            Assert.That(manager.ActiveCalibration.Identity, Is.EqualTo(result.Candidate.Identity));
            Assert.That(result.Candidate.Uncertainty.Parameters, Has.Count.EqualTo(4));
        }

        [Test]
        public void MseSteadyCalibrationRecoversFrictionAndStrengthFactor()
        {
            BitRockSpecification specification = CreateSpecification().BitRock!;
            const double expectedFriction = 0.12;
            const double expectedFactor = 1.3;
            const double referenceStrength = 50.0e6;
            const double angularVelocity = 10.0;
            List<MseSteadyCalibrationSample> samples = new();
            foreach (double weightOnBit in new[] { 8.0e4, 1.0e5, 1.2e5 })
            {
                double strength = expectedFactor * referenceStrength;
                double sliding = expectedFriction * System.Math.Exp(
                    -specification.StrengthDecayCoefficient * strength);
                double torque = sliding * specification.BitDiameter * weightOnBit;
                double denominator = strength * specification.BitArea /
                    specification.BitEfficiency - weightOnBit;
                double rop = sliding * specification.BitDiameter * weightOnBit *
                    angularVelocity / denominator;
                samples.Add(new MseSteadyCalibrationSample(
                    weightOnBit, torque, rop, angularVelocity, referenceStrength,
                    TorqueUncertainty: 1.0, RateOfPenetrationUncertainty: 1.0e-8));
            }

            MseSteadyCalibrationResult result = BitModelCalibration.CalibrateMseSteady(
                specification, samples);

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.KineticFrictionCoefficient,
                Is.EqualTo(expectedFriction).Within(1.0e-12));
            Assert.That(result.MseToCcsFactor,
                Is.EqualTo(expectedFactor).Within(1.0e-12));
        }

        [Test]
        public async Task StreamingCalibrationPeriodicallyCompletesSustainedMseDrillingPlateau()
        {
            SimulationSpecification reference = CreateSpecification();
            BitRockSpecification specification = reference.BitRock!;
            SimulationCalibrationManager manager = new(reference);
            TaskCompletionSource<StreamingCalibrationResult> completion = new(
                TaskCreationOptions.RunContinuationsAsynchronously);
            await using StreamingCalibrationEngine engine = new(
                reference,
                manager,
                new StreamingCalibrationOptions(
                    MinimumWindowDuration: 4.0,
                    MinimumSamples: 5,
                    AutomaticallyAccept: true,
                    AutomaticallyActivate: true,
                    MaximumWindowDuration: 4.0));
            engine.CalibrationCompleted += result => completion.TrySetResult(result);
            const double expectedFriction = 0.12;
            const double expectedFactor = 1.3;
            const double referenceStrength = 50.0e6;
            const double weightOnBit = 1.0e5;
            const double angularVelocity = 10.0;
            double strength = expectedFactor * referenceStrength;
            double sliding = expectedFriction * System.Math.Exp(
                -specification.StrengthDecayCoefficient * strength);
            double torque = sliding * specification.BitDiameter * weightOnBit;
            double rop = sliding * specification.BitDiameter * weightOnBit * angularVelocity /
                (strength * specification.BitArea / specification.BitEfficiency - weightOnBit);
            DateTimeOffset start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            for (int index = 0; index < 5; index++)
            {
                ValidationResult pushed = engine.Push(new CalibrationSignalFrame(
                    start.AddSeconds(index), 0.0, angularVelocity, 0.0, true, false,
                    95.0, 100.0,
                    MeasuredWeightOnBit: weightOnBit,
                    MeasuredTorqueOnBit: torque,
                    MeasuredRateOfPenetration: rop,
                    MeasuredBitAngularVelocity: angularVelocity,
                    Uncertainty: new CalibrationMeasurementUncertainty(
                        TorqueOnBit: 1.0,
                        RateOfPenetration: 1.0e-8)));
                Assert.That(pushed.IsValid, Is.True, JoinIssues(pushed));
            }
            StreamingCalibrationResult result = await completion.Task.WaitAsync(TimeSpan.FromSeconds(5.0));

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.Window.Kind, Is.EqualTo(CalibrationWindowKind.OnBottomSteadyDrilling));
            MseBitRockCalibrationParameters calibrated =
                (MseBitRockCalibrationParameters)result.Candidate!.BitRock!;
            Assert.That(calibrated.KineticFrictionCoefficient,
                Is.EqualTo(expectedFriction).Within(1.0e-12));
            Assert.That(calibrated.MseToCcsFactor,
                Is.EqualTo(expectedFactor).Within(1.0e-12));
            Assert.That(manager.ActiveCalibration.Identity, Is.EqualTo(result.Candidate.Identity));
        }

        [Test]
        public void DetournayPhaseTwoCalibrationRecoversObservableParameters()
        {
            DetournayBitRockSpecification specification = new(
                BitDiameter: 0.2,
                InnerRadiusRatio: 0.0,
                IntrinsicSpecificEnergy: 100.0e6,
                CuttingWeightCoefficient: 0.6,
                ContactLengthRate: 2.0,
                CharacteristicContactLength: 0.002,
                ContactStrength: 50.0e6,
                BitConstant: 1.2,
                StaticFrictionCoefficient: 0.5,
                KineticFrictionCoefficient: 0.3,
                StribeckAngularVelocity: 2.0,
                StribeckExponent: 2.0,
                ViscousFrictionCoefficient: 0.0,
                AngularRegularizationSpeed: 0.01,
                MaximumDepthOfCutPerRevolution: 0.01,
                MaximumRateOfPenetration: 0.1,
                AngularSpeedAveragingWindow: 0.1,
                ContactTolerance: 1.0e-6);
            List<DetournaySteadyCalibrationSample> samples = new();
            foreach ((double depthOfCut, double angularVelocity) in new[]
            {
                (0.002, 1.0), (0.003, 2.0), (0.004, 5.0), (0.005, 10.0)
            })
            {
                double contactWeight = specification.CharacteristicContactLength *
                    specification.ContactStrength;
                double scaledWeight = specification.CuttingWeightCoefficient *
                    specification.IntrinsicSpecificEnergy * depthOfCut + contactWeight;
                double stribeckFraction = System.Math.Exp(-System.Math.Pow(
                    angularVelocity / specification.StribeckAngularVelocity,
                    specification.StribeckExponent));
                double friction = specification.KineticFrictionCoefficient +
                    (specification.StaticFrictionCoefficient - specification.KineticFrictionCoefficient) *
                    stribeckFraction + specification.ViscousFrictionCoefficient * angularVelocity;
                double scaledTorque = specification.IntrinsicSpecificEnergy * depthOfCut +
                    friction * specification.BitConstant * contactWeight;
                double weightOnBit = scaledWeight * specification.BitRadius;
                double torqueOnBit = 0.5 * scaledTorque * specification.BitRadius *
                    specification.BitRadius;
                double rop = depthOfCut * angularVelocity / (2.0 * System.Math.PI);
                samples.Add(new DetournaySteadyCalibrationSample(
                    weightOnBit, torqueOnBit, rop, angularVelocity,
                    WeightUncertainty: 1.0, TorqueUncertainty: 1.0));
            }

            DetournaySteadyCalibrationResult result =
                BitModelCalibration.CalibrateDetournayPhaseTwo(specification, samples);

            Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
            Assert.That(result.IntrinsicSpecificEnergy,
                Is.EqualTo(specification.IntrinsicSpecificEnergy).Within(1.0e-6));
            Assert.That(result.CuttingWeightCoefficient,
                Is.EqualTo(specification.CuttingWeightCoefficient).Within(1.0e-12));
            Assert.That(result.CharacteristicContactLength,
                Is.EqualTo(specification.CharacteristicContactLength).Within(1.0e-12));
            Assert.That(result.KineticFrictionCoefficient,
                Is.EqualTo(specification.KineticFrictionCoefficient).Within(1.0e-12));
        }

        private static SimulationSpecification CreateSpecification()
        {
            const double bitDepth = 95.0;
            const double bottomHoleDepth = 100.0;
            const double futureDepth = 110.0;
            TemperatureProfile temperature = new(new[]
            {
                new TemperaturePoint(0.0, 300.0),
                new TemperaturePoint(futureDepth, 300.0)
            });
            return new SimulationSpecification(
                new InitializationGeometry(10.0, bitDepth, bottomHoleDepth),
                new GridOptions(10.0, 2.0, 20.0),
                new[] { new DrillStringSection(0.0, 105.0, 0.127, 0.100, 25.0, 2.05e11, 0.29, 0.12,
                    CalibrationKey: "test-string") },
                new[] { new WellboreSection(0.0, bottomHoleDepth, 0.216) },
                new[]
                {
                    new TrajectoryStation(0.0, 0.0, 0.0),
                    new TrajectoryStation(futureDepth, 0.0, 0.0)
                },
                new FixedTemperatureProfiles(temperature, temperature),
                new BulkMudPvtModel(1000.0, 0.0, 5.0e-7, 0.0, 0.0, 0.0),
                new PowerLawRheologyModel(
                    PressureTemperaturePolynomial.Constant(0.05),
                    PressureTemperaturePolynomial.Constant(1.0),
                    0.01),
                new PressureTemperatureRange(1.0e5, 50.0e6, 280.0, 350.0),
                hydraulics: HydraulicOptions.Default with
                {
                    BitPressureLossCoefficient = 1.0e8,
                    PressureTolerance = 1.0e-5
                },
                bitRock: new BitRockSpecification(
                    0.216, 0.35, 0.09402, 1.16e-9, 0.02, 1000.0, 0.1, 1.0e-4,
                    new FormationStrengthProfile(new[]
                    {
                        new FormationStrengthPoint(90.0, 50.0e6),
                        new FormationStrengthPoint(futureDepth, 50.0e6)
                    })));
        }

        private static string JoinIssues(ValidationResult result) => string.Join(
            Environment.NewLine,
            result.Issues.Select(issue => $"{issue.Code}: {issue.Message}"));
    }
}

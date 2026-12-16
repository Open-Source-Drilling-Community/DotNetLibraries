namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest
{
    /// <summary>
    /// Fluid loads on the string: pressure end forces plus wall shear. Expected values are written
    /// from control-volume balances of the model's own reported pressures and densities, so they do not
    /// restate the mapper. Positive loads are downward; hook load is the sum of all nodal loads.
    /// </summary>
    [TestFixture]
    public class FluidDragTests
    {
        private const double OutletPressure = 101325.0;
        private const double Gravity = 9.80665;
        private const double PipeOutsideDiameter = 0.127;
        private const double PipeInsideDiameter = 0.100;
        private const double HoleDiameter = 0.216;

        [Test]
        public void PipeShareOfAnnularFrictionMatchesTheLambVelocityProfile()
        {
            foreach (double ratio in new[] { 0.2, 0.4, 0.588, 0.8, 0.95 })
            {
                double inner = ratio;
                double outer = 1.0;
                // Newtonian laminar annulus, unit pressure gradient and viscosity:
                // u(r) = (outer^2 - r^2 + (outer^2 - inner^2) ln(r / outer) / ln(outer / inner)) / 4.
                double Velocity(double r) => 0.25 * (outer * outer - r * r +
                    (outer * outer - inner * inner) * System.Math.Log(r / outer) / System.Math.Log(outer / inner));
                double step = 1.0e-6;
                double innerShear = System.Math.Abs((Velocity(inner + step) - Velocity(inner)) / step);
                double force = 2.0 * inner * innerShear;
                double total = outer * outer - inner * inner;

                Assert.That(CouplingMapper.PipeShareOfAnnularFriction(2.0 * inner, 2.0 * outer),
                    Is.EqualTo(force / total).Within(1.0e-4), $"diameter ratio {ratio}");
            }
            Assert.That(CouplingMapper.PipeShareOfAnnularFriction(0.99999, 1.0), Is.EqualTo(0.5).Within(1.0e-4));
        }

        [TestCase(0.05, 120.0, 0.0)]
        [TestCase(0.05, 120.0, 30.0)]
        [TestCase(0.005, 1800.0, 0.0)]
        public void PumpingChangesHookLoadOnlyThroughTheAnnulus(double consistency, double litresPerMinute, double inclinationDegrees)
        {
            Case pumping = Build(consistency, litresPerMinute, inclinationDegrees);
            Case still = Build(consistency, 0.0, inclinationDegrees);

            double bore = pumping.InternalFriction;
            double annulus = pumping.AnnularFriction;
            double share = Share();
            double annularArea = System.Math.PI * (HoleDiameter * HoleDiameter - PipeOutsideDiameter * PipeOutsideDiameter) / 4.0;
            Assert.That(bore * pumping.InternalArea, Is.GreaterThan(100.0), "bore friction must be large enough to matter");

            double change = pumping.HookLoad - still.HookLoad;
            // Weight of the contained and displaced mud follows the model's own densities.
            double mudWeightChange = (pumping.ContainedMudWeight - still.ContainedMudWeight) -
                pumping.OutsideArea * (pumping.DisplacedColumn - still.DisplacedColumn);
            double expected = mudWeightChange - (pumping.OutsideArea + share * annularArea) * annulus;
            // Same model but without the bore shear only: the annular shear stays, so the gap is the bore load alone.
            double withoutShear = mudWeightChange - bore * pumping.InternalArea - (pumping.OutsideArea + share * annularArea) * annulus;

            Assert.That(change, Is.EqualTo(expected).Within(1.0e-4 * System.Math.Abs(expected) + 1.0));
            Assert.That(System.Math.Abs(change - withoutShear), Is.GreaterThan(0.5 * bore * pumping.InternalArea),
                "bore friction must not reduce the hook load");
        }

        [Test]
        public void NoAnnularShearActsOnPipeAboveTheAnnulusLiquidLevel()
        {
            Case run = Build(0.05, 1800.0, 0.0);
            double pipeAbove = run.Specification.Initialization.ActiveStringLength - run.Geometry.ActiveLength;
            double level = 50.0;
            MechanicalCouplingLoads Loads(double annularLevel) => CouplingMapper.BuildMechanicalLoads(
                run.Specification, run.Mesh, run.MechanicalSnapshot, run.Geometry,
                run.Snapshot with { AnnularLiquidLevelDepth = annularLevel }, OutletPressure);
            MechanicalCouplingLoads wet = Loads(0.0);
            MechanicalCouplingLoads half = Loads(level);
            MechanicalCouplingLoads dry = Loads(run.Geometry.ActiveLength + 1.0);

            // Annular shear on the pipe is -(share * A_annulus * dp_friction,annulus) over the wet length.
            Assert.That(System.Math.Abs(wet.ExternalAxialForces.Sum() - dry.ExternalAxialForces.Sum()), Is.GreaterThan(100.0),
                "the wet annulus must carry a shear load for this check to mean anything");
            for (int node = 0; node < run.Mesh.NodeCount; node++)
            {
                double depth = run.Mesh.NodeCoordinates[node] - pipeAbove;
                // Nodes more than one element away from the level only see elements on one side of it.
                if (depth < level - 25.0)
                {
                    Assert.That(half.ExternalAxialForces[node], Is.EqualTo(dry.ExternalAxialForces[node]).Within(1.0e-6),
                        $"dry annulus at {depth} m");
                }
                else if (depth > level + 25.0)
                {
                    Assert.That(half.ExternalAxialForces[node], Is.EqualTo(wet.ExternalAxialForces[node]).Within(1.0e-6),
                        $"wet annulus at {depth} m");
                }
            }
        }

        [TestCase(0.05, 120.0, 0.0, 0.0)]
        [TestCase(0.05, 120.0, 30.0, 0.0)]
        [TestCase(0.005, 1800.0, 0.0, 0.0)]
        [TestCase(0.005, 1800.0, 30.0, 0.0)]
        [TestCase(0.05, 120.0, 0.0, 0.5)]
        [TestCase(0.05, 120.0, 0.0, -0.5)]
        public void HookLoadClosesTheStringAndBoreFluidControlVolume(
            double consistency, double litresPerMinute, double inclinationDegrees, double pipeSpeed)
        {
            Case run = Build(consistency, litresPerMinute, inclinationDegrees, pipeSpeed);
            double annularArea = System.Math.PI * (HoleDiameter * HoleDiameter - PipeOutsideDiameter * PipeOutsideDiameter) / 4.0;

            // Control volume: steel string plus the mud in its bore, cut across the bore at the rotary
            // table (inlet pressure) and just above the bit. Vertical balance, downward positive:
            //   hook load = steel weight + bore mud weight - bottom-hole annular pressure on the outside area
            //               - pipe-wall drag from the annulus.
            // The standpipe pressure and the bore friction and bit pressure drop appear on both sides and cancel.
            // The nozzle jet momentum is not modelled and is not part of the balance.
            double expected = run.SteelWeight + run.ContainedMudWeight
                - run.OutsideArea * (run.AnnularBitPressure - OutletPressure)
                - Share() * annularArea * run.AnnularFriction;

            Assert.That(run.HookLoad, Is.EqualTo(expected).Within(2.0e-4 * System.Math.Abs(expected) + 5.0));

            // The mechanical solver's top reaction must equal the sum of all loads on the steel.
            MechanicalSystem mechanics = new(run.Mesh, run.Specification.Mechanics with
            {
                DynamicsMode = MechanicalDynamicsMode.SteadyState
            });
            MechanicalStepResult step = mechanics.Advance(1.0, new MechanicalStepInputs(
                0.0, 0.0, run.Loads.ExternalAxialForces, ContactNormalForces: run.Loads.ContactNormalForces));
            Assert.That(step.IsSuccess, Is.True);
            Assert.That(System.Math.Abs(step.Snapshot.TopForce), Is.EqualTo(System.Math.Abs(run.HookLoad)).Within(1.0));
        }

        [TestCase(0.0)]
        [TestCase(30.0)]
        public void StaticStringKeepsArchimedesLoadUnchanged(double inclinationDegrees)
        {
            Case still = Build(0.05, 0.0, inclinationDegrees);
            HydraulicTransientSnapshot withoutFriction = still.Snapshot with
            {
                InternalFrictionGradient = null,
                AnnularFrictionGradient = null
            };
            MechanicalCouplingLoads reference = CouplingMapper.BuildMechanicalLoads(
                still.Specification, still.Mesh, still.MechanicalSnapshot, still.Geometry, withoutFriction, OutletPressure);

            Assert.That(still.Loads.ExternalAxialForces, Is.EqualTo(reference.ExternalAxialForces).Within(1.0e-7));
            Assert.That(still.Loads.ContactNormalForces, Is.EqualTo(reference.ContactNormalForces).Within(1.0e-7));
        }

        [Test]
        public void TransientSolverReportsTheFrictionItApplied()
        {
            Case run = Build(0.05, 120.0, 0.0);
            HydraulicTransientSystem system = new(run.Specification, run.Geometry, run.Steady);
            int count = run.Geometry.Cells.Count;
            HydraulicTransientStepResult step = system.Advance(
                0.05, new HydraulicTransientInputs(120.0 / 60000.0, OutletPressure));
            Assert.That(step.IsSuccess, Is.True, string.Join("; ", step.Validation.Issues.Select(issue => issue.Message)));

            IReadOnlyList<double> internalGradient = step.Snapshot.InternalFrictionGradient!;
            IReadOnlyList<double> annularGradient = step.Snapshot.AnnularFrictionGradient!;
            for (int index = 1; index < count - 1; index++)
            {
                Assert.That(internalGradient[index], Is.EqualTo(run.Steady.InternalFrictionGradient[index]).Within(
                    0.02 * System.Math.Abs(run.Steady.InternalFrictionGradient[index])), $"bore cell {index}");
                Assert.That(annularGradient[index], Is.EqualTo(run.Steady.AnnularFrictionGradient[index]).Within(
                    0.02 * System.Math.Abs(run.Steady.AnnularFrictionGradient[index])), $"annulus cell {index}");
            }
            Assert.That(internalGradient[count / 2], Is.GreaterThan(0.0), "downward bore flow is positive");
            Assert.That(annularGradient[count / 2], Is.LessThan(0.0), "upward annular flow is negative");
        }

        private static double Share()
        {
            // Lamb split written out here so the test does not call the code under test.
            double ratio = PipeOutsideDiameter / HoleDiameter;
            double squared = ratio * ratio;
            return 1.0 / (2.0 * System.Math.Log(1.0 / ratio)) - squared / (1.0 - squared);
        }

        private static Case Build(double consistency, double litresPerMinute, double inclinationDegrees, double pipeSpeed = 0.0)
        {
            const double bitDepth = 995.0;
            const double bottomHoleDepth = 1000.0;
            double inclination = inclinationDegrees * System.Math.PI / 180.0;
            TemperatureProfile temperature = new(new[]
            {
                new TemperaturePoint(0.0, 300.0),
                new TemperaturePoint(bottomHoleDepth, 300.0)
            });
            SimulationSpecification specification = new(
                new InitializationGeometry(10.0, bitDepth, bottomHoleDepth),
                new GridOptions(10.0, 2.0, 20.0),
                new[]
                {
                    new DrillStringSection(0.0, bitDepth + 10.0, PipeOutsideDiameter, PipeInsideDiameter, 25.0, 2.05e11, 0.29, 0.12)
                },
                new[] { new WellboreSection(0.0, bottomHoleDepth, HoleDiameter) },
                new[]
                {
                    new TrajectoryStation(0.0, inclination, 0.0),
                    new TrajectoryStation(bottomHoleDepth, inclination, 0.0)
                },
                new FixedTemperatureProfiles(temperature, temperature),
                new BulkMudPvtModel(1000.0, 0.0, 5.0e-7, 0.0, 0.0, 0.0),
                new PowerLawRheologyModel(
                    PressureTemperaturePolynomial.Constant(consistency),
                    PressureTemperaturePolynomial.Constant(1.0),
                    0.01),
                new PressureTemperatureRange(1.0e5, 50.0e6, 280.0, 350.0),
                hydraulics: HydraulicOptions.Default with
                {
                    BitPressureLossCoefficient = 1.0e7,
                    PressureTolerance = 1.0e-5,
                    // Pumping needs a full bore: the liquid reaches the top of the pipe above the rotary table.
                    LiquidLevels = new LiquidLevelTrackingOptions(InitialInternalLiquidLevelDepth: -10.0)
                });
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            MechanicalMesh mesh = MechanicalMeshBuilder.Build(specification).Mesh!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            double[] wallSpeed = Enumerable.Repeat(pipeSpeed, geometry.Cells.Count).ToArray();
            HydraulicSteadyResult solved = HydraulicSteadyStateSolver.Solve(
                specification,
                geometry,
                new HydraulicSteadyInputs(litresPerMinute / 60000.0, OutletPressure, PipeAxialVelocity: wallSpeed));
            Assert.That(solved.IsSuccess, Is.True, string.Join("; ", solved.Validation.Issues.Select(issue => issue.Message)));
            HydraulicSteadySnapshot steady = solved.Snapshot!;
            MechanicalSystem mechanics = new(mesh, specification.Mechanics);
            HydraulicTransientSystem hydraulics = new(specification, geometry, steady);
            HydraulicTransientSnapshot snapshot = hydraulics.GetSnapshot();
            MechanicalSnapshot mechanicalSnapshot = mechanics.GetSnapshot();
            MechanicalCouplingLoads loads = CouplingMapper.BuildMechanicalLoads(
                specification, mesh, mechanicalSnapshot, geometry, snapshot, OutletPressure);

            double activeLength = geometry.ActiveLength;
            double pipeAbove = specification.Initialization.ActiveStringLength - activeLength;
            double steelWeight = 0.0;
            foreach (MechanicalElement element in mesh.Elements)
            {
                double center = 0.5 * (element.StartMaterialCoordinate + element.EndMaterialCoordinate) - pipeAbove;
                double cosine = center > 0.0 && center < activeLength ? System.Math.Cos(inclination) : 1.0;
                steelWeight += element.DistributedMass * Gravity * cosine * element.Length;
            }
            double internalArea = System.Math.PI * PipeInsideDiameter * PipeInsideDiameter / 4.0;
            double outsideArea = System.Math.PI * PipeOutsideDiameter * PipeOutsideDiameter / 4.0;
            double containedColumn = 0.0;
            double displacedColumn = 0.0;
            for (int index = 0; index < geometry.Cells.Count; index++)
            {
                double length = geometry.Cells[index].Length;
                containedColumn += steady.InternalCellDensity[index] * Gravity * System.Math.Cos(inclination) * length;
                displacedColumn += steady.AnnularCellDensity[index] * Gravity * System.Math.Cos(inclination) * length;
            }
            // Frictional pressure drops from the pressure profile: total drop minus the hydrostatic part.
            double internalFriction = steady.InletPressure - steady.InternalPressureAboveBit + containedColumn;
            double annularFriction = steady.AnnularPressureAboveBit - OutletPressure - displacedColumn;
            return new Case(
                specification, mesh, geometry, steady, snapshot, mechanicalSnapshot, loads,
                loads.ExternalAxialForces.Sum(), steelWeight, containedColumn * internalArea, displacedColumn,
                steady.AnnularPressureAboveBit, internalFriction, annularFriction, internalArea, outsideArea);
        }

        private sealed record Case(
            SimulationSpecification Specification,
            MechanicalMesh Mesh,
            HydraulicGeometry Geometry,
            HydraulicSteadySnapshot Steady,
            HydraulicTransientSnapshot Snapshot,
            MechanicalSnapshot MechanicalSnapshot,
            MechanicalCouplingLoads Loads,
            double HookLoad,
            double SteelWeight,
            double ContainedMudWeight,
            double DisplacedColumn,
            double AnnularBitPressure,
            double InternalFriction,
            double AnnularFriction,
            double InternalArea,
            double OutsideArea);
    }
}

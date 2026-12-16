namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest
{
    /// <summary>
    /// Wall contact of a soft string in a curved hole: the normal load per length is the magnitude of the
    /// vector sum of the weight side load and the tension-curvature load (Johancsik, Friesen and Dawson, 1984;
    /// Sheppard, Wick and Burgess, 1987), N' = sqrt((T a' - w sin a)^2 + (T phi' sin a)^2) with s increasing downhole.
    /// </summary>
    [TestFixture]
    public class SoftStringContactTests
    {
        private const double Gravity = 9.80665;
        private const double SteelDensity = 7850.0;
        private const double MudDensity = 1200.0;
        private const double Friction = 0.2;
        private const double AirWeightAboveTable = 1.0; // m of pipe above the rotary table
        private static readonly double Deg = System.Math.PI / 180.0;

        // Hand-computed: w = 100 N/m, T = 1000 N, 60 deg, curvatures in rad/m.
        [TestCase(100.0, 1000.0, 60.0, 0.0, 0.0, 86.60254037844386, TestName = "Straight inclined hole: weight side load only")]
        [TestCase(100.0, 1000.0, 0.0, 0.0, 0.0, 0.0, TestName = "Vertical straight hole: no contact")]
        [TestCase(100.0, 1000.0, 90.0, 0.05, 0.0, 50.0, TestName = "Build under tension: tension load relieves the weight side load")]
        [TestCase(100.0, 1000.0, 90.0, -0.05, 0.0, 150.0, TestName = "Drop under tension: tension load adds to the weight side load")]
        [TestCase(100.0, 1000.0, 90.0, 0.1, 0.0, 0.0, TestName = "Build where tension load balances weight: no contact")]
        [TestCase(100.0, 1000.0, 90.0, 0.0, 0.05, 111.80339887498948, TestName = "Pure turn in a horizontal hole: weight and tension loads at right angles")]
        [TestCase(100.0, 1000.0, 90.0, 0.0, -0.05, 111.80339887498948, TestName = "Turn to the left gives the same magnitude")]
        [TestCase(100.0, -1000.0, 90.0, 0.05, 0.0, 150.0, TestName = "Build in compression: tension load reverses and adds")]
        [TestCase(100.0, -1000.0, 90.0, -0.05, 0.0, 50.0, TestName = "Drop in compression: tension load reverses and relieves")]
        [TestCase(0.0, 1000.0, 90.0, 0.03, 0.04, 50.0, TestName = "Weightless string: tension load only, sqrt(30^2 + 40^2)")]
        public void ContactLoadIsMagnitudeOfWeightAndTensionSideLoads(
            double weight, double tension, double inclinationDeg, double inclinationCurvature, double azimuthCurvature,
            double expected)
        {
            double actual = ConstrainedContactLoad.PerUnitLength(
                weight, tension, inclinationDeg * Deg, inclinationCurvature, azimuthCurvature);

            Assert.That(actual, Is.EqualTo(expected).Within(1.0e-9));
        }

        // Reference: the soft-string equations integrated bottom to top with a small step, not using the library.
        [Test]
        public void BuildAndHoldWellHookLoadsMatchFineStepSoftStringIntegration()
        {
            AssertHookLoads(new WellPath().Add(300.0).Add(600.0, 0.1).Add(600.0));
        }

        [Test]
        public void SShapedWellHookLoadsMatchFineStepSoftStringIntegration()
        {
            AssertHookLoads(new WellPath().Add(300.0).Add(600.0, 0.1).Add(300.0).Add(400.0, -0.1).Add(300.0));
        }

        [Test]
        public void TurningWellHookLoadsMatchFineStepSoftStringIntegration()
        {
            AssertHookLoads(new WellPath(60.0).Add(1500.0, 0.0, 0.1));
        }

        [Test]
        public void BuildingAndTurningWellHookLoadsMatchFineStepSoftStringIntegration()
        {
            AssertHookLoads(new WellPath(20.0).Add(400.0).Add(800.0, 0.05, 0.1).Add(400.0));
        }

        [Test]
        public void DropOnlyWellHookLoadsStillMatchFineStepSoftStringIntegration()
        {
            AssertHookLoads(new WellPath(60.0).Add(500.0).Add(400.0, -0.1).Add(500.0));
        }

        private static void AssertHookLoads(WellPath path)
        {
            double pipeArea = System.Math.PI / 4.0 * (0.127 * 0.127 - 0.1086 * 0.1086);
            double airWeight = SteelDensity * pipeArea * Gravity;
            double buoyedWeight = (SteelDensity - MudDensity) * pipeArea * Gravity;
            foreach (int direction in new[] { 1, -1 })
            {
                double expected = airWeight * AirWeightAboveTable +
                    SoftStringTension(path, buoyedWeight, Friction, direction);
                double actual = SteadyHookLoad(path, direction);

                Assert.That(actual, Is.EqualTo(expected).Within(0.005 * expected),
                    direction > 0 ? "pick-up hook load" : "slack-off hook load");
            }
        }

        /// <summary>Effective tension at the rotary table, integrated upwards from the bit with RK4 (0.1 m step).</summary>
        private static double SoftStringTension(WellPath path, double weight, double friction, int direction)
        {
            double length = path.Length;
            int count = (int)System.Math.Round(length / 0.1);
            double step = length / count;
            double tension = 0.0;
            double Rate(double fromBottom, double t)
            {
                (double inclination, double buildRate, double turnRate) = path.At(length - fromBottom);
                double inPlane = weight * System.Math.Sin(inclination) - t * buildRate;
                double outOfPlane = t * System.Math.Sin(inclination) * turnRate;
                double normal = System.Math.Sqrt(inPlane * inPlane + outOfPlane * outOfPlane);
                return weight * System.Math.Cos(inclination) + direction * friction * normal;
            }
            for (int index = 0; index < count; index++)
            {
                double position = index * step;
                double k1 = Rate(position, tension);
                double k2 = Rate(position + 0.5 * step, tension + 0.5 * step * k1);
                double k3 = Rate(position + 0.5 * step, tension + 0.5 * step * k2);
                double k4 = Rate(position + step, tension + step * k3);
                tension += step / 6.0 * (k1 + 2.0 * k2 + 2.0 * k3 + k4);
            }
            return tension;
        }

        /// <summary>Hook load of the library at steady state while picking up (+1) or slacking off (-1).</summary>
        private static double SteadyHookLoad(WellPath path, int direction)
        {
            const double pipeAboveTable = AirWeightAboveTable;
            double bitDepth = path.Length;
            double bottomHoleDepth = bitDepth + 5.0;
            double pipeArea = System.Math.PI / 4.0 * (0.127 * 0.127 - 0.1086 * 0.1086);
            TemperatureProfile temperature = new(new[]
            {
                new TemperaturePoint(0.0, 300.0),
                new TemperaturePoint(bottomHoleDepth + 2000.0, 300.0)
            });
            // Nearly incompressible mud so that the density is constant along the hole.
            double compressibility = MudDensity / 1.0e13;
            SimulationSpecification specification = new(
                new InitializationGeometry(pipeAboveTable, bitDepth, bottomHoleDepth),
                new GridOptions(5.0, 2.5, 10.0),
                new[]
                {
                    new DrillStringSection(0.0, bitDepth + pipeAboveTable, 0.127, 0.1086,
                        SteelDensity * pipeArea, 2.05e11, 0.29, SteelDensity * pipeArea * (0.127 * 0.127 + 0.1086 * 0.1086) / 8.0)
                },
                new[] { new WellboreSection(0.0, bottomHoleDepth, 0.3) },
                path.Stations(10.0, bottomHoleDepth),
                new FixedTemperatureProfiles(temperature, temperature),
                new BulkMudPvtModel(MudDensity - compressibility * 101325.0, 0.0, compressibility, 0.0, 0.0, 0.0),
                new PowerLawRheologyModel(
                    PressureTemperaturePolynomial.Constant(0.05),
                    PressureTemperaturePolynomial.Constant(1.0),
                    0.01),
                new PressureTemperatureRange(1.0e4, 2.0e8, 280.0, 350.0),
                MechanicalOptions.Default with
                {
                    DynamicsMode = MechanicalDynamicsMode.SteadyState,
                    CoulombFrictionCoefficient = Friction,
                    StaticFrictionCoefficient = 0.3,
                    MaximumNonlinearIterations = 500,
                    NonlinearVelocityTolerance = 1.0e-6
                },
                HydraulicOptions.Default with
                {
                    DynamicsMode = HydraulicDynamicsMode.Disabled,
                    LiquidLevels = new LiquidLevelTrackingOptions(-pipeAboveTable, 0.0, true, 0.0, 101325.0)
                });
            PreparedGrid grid = PreparedGridBuilder.Build(specification).Grid!;
            MechanicalMesh mesh = MechanicalMeshBuilder.Build(specification, new[] { pipeAboveTable }).Mesh!;
            HydraulicGeometry geometry = HydraulicGeometryBuilder.Build(specification, grid).Geometry!;
            HydraulicSteadySnapshot steady = HydraulicSteadyStateSolver.Solve(
                specification, geometry, new HydraulicSteadyInputs(0.0, 101325.0)).Snapshot!;
            HydraulicTransientSystem hydraulics = new(specification, geometry, steady);
            MechanicalSystem mechanics = new(mesh, specification.Mechanics);
            CoupledSimulation simulation = new(specification, mechanics, hydraulics, geometry, new CouplingOptions(0.01));

            // Top speed is positive downwards. The contact load uses the tension of the previous step, so iterate to rest.
            double speed = -0.1 * direction;
            double previous = double.NaN;
            double hookLoad = double.NaN;
            for (int step = 0; step < 1500; step++)
            {
                CoupledStepResult result = simulation.Advance(1.0, new CoupledStepInputs(speed, 0.0, 0.0, 101325.0));
                Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.Validation.Issues.Select(i => i.Code)));
                hookLoad = -result.Snapshot.Mechanics.TopForce;
                if (step > 5 && System.Math.Abs(hookLoad - previous) <= 1.0e-9 * System.Math.Abs(hookLoad))
                {
                    break;
                }
                previous = hookLoad;
            }
            return hookLoad;
        }

        /// <summary>Hole made of segments with constant inclination and azimuth rates (deg/m), independent of the survey code.</summary>
        private sealed class WellPath
        {
            private readonly List<(double Length, double Build, double Turn)> segments_ = new();
            private readonly double inclination0_;

            public WellPath(double inclinationDeg = 0.0) { inclination0_ = inclinationDeg * Deg; }

            public double Length => segments_.Sum(segment => segment.Length);

            public WellPath Add(double length, double buildDegPerM = 0.0, double turnDegPerM = 0.0)
            {
                segments_.Add((length, buildDegPerM * Deg, turnDegPerM * Deg));
                return this;
            }

            /// <summary>Inclination (rad), d inclination/ds and d azimuth/ds (rad/m) at measured depth s.</summary>
            public (double Inclination, double BuildRate, double TurnRate) At(double s)
            {
                double inclination = inclination0_;
                double start = 0.0;
                foreach ((double length, double build, double turn) in segments_)
                {
                    if (s <= start + length)
                    {
                        return (inclination + build * (s - start), build, turn);
                    }
                    inclination += build * length;
                    start += length;
                }
                return (inclination, 0.0, 0.0);
            }

            public List<TrajectoryStation> Stations(double step, double bottomHoleDepth)
            {
                SortedSet<double> depths = new() { 0.0, bottomHoleDepth };
                double start = 0.0;
                foreach (var segment in segments_)
                {
                    start += segment.Length;
                    depths.Add(start);
                }
                for (double depth = 0.0; depth < Length; depth += step)
                {
                    depths.Add(System.Math.Round(depth, 6));
                }
                List<TrajectoryStation> stations = new();
                foreach (double depth in depths.Where(depth => depth <= Length + 1.0e-9))
                {
                    double azimuth = 0.0;
                    double begin = 0.0;
                    foreach ((double length, double build, double turn) in segments_)
                    {
                        azimuth += turn * System.Math.Max(0.0, System.Math.Min(depth - begin, length));
                        begin += length;
                    }
                    stations.Add(new TrajectoryStation(depth, At(depth).Inclination, azimuth));
                }
                (double lastInclination, _, _) = At(Length);
                stations.Add(new TrajectoryStation(bottomHoleDepth, lastInclination, stations[^1].Azimuth));
                return stations;
            }
        }
    }
}

using OSDC.DotnetLibraries.Drilling.StiffBha;

namespace OSDC.DotnetLibraries.Drilling.StiffBha.UnitTest;

[TestFixture]
public class StiffBhaTests
{
    private const double OuterD = 0.17, InnerD = 0.07;
    private static readonly double EI = 2.05e11 * Math.PI / 64.0 * (Math.Pow(OuterD, 4) - Math.Pow(InnerD, 4));

    /// <summary>One uniform component, the first node being the "bit".</summary>
    private static BhaDescription Uniform(double length, double massPerLength = 100.0) => new()
    {
        Name = "uniform",
        BitDiameter = OuterD,
        Components =
        {
            new BhaComponent { Name = "tube", Length = length, OuterDiameter = OuterD, InnerDiameter = InnerD, MassPerLength = massPerLength },
        },
    };

    private static StiffBhaOptions Opt(double weightOnBit = 0, double elementLength = 0.5) => new()
    {
        BitMeasuredDepth = 1000, WeightOnBit = weightOnBit, MudDensity = 0, MaxElementLength = elementLength,
    };

    private static HoleDefinition HorizontalHole(double diameter) => HoleDefinition.Straight(Math.PI / 2, 0, diameter);

    [Test]
    public void SimplySupportedBeamUnderUniformWeight_MatchesClosedForm()
    {
        double L = 20, m = 100, w = m * 9.80665;
        var res = StiffBhaModel.Solve(Uniform(L, m), HorizontalHole(5.0), Opt());
        Assert.That(res.Converged, Is.True);
        int mid = Array.FindIndex(res.Distance, s => Math.Abs(s - L / 2) < 1e-9);
        double expected = 5 * w * Math.Pow(L, 4) / (384 * EI);
        Assert.That(res.Offset1[mid], Is.EqualTo(-expected).Within(1e-6 * expected), "sag toward the low side");
        Assert.That(Math.Abs(res.Offset2[mid]), Is.LessThan(1e-12));
        Assert.That(Math.Abs(res.Moment1[mid]), Is.EqualTo(w * L * L / 8).Within(2e-3 * w * L * L / 8));
        Assert.That(res.BitReaction.F1, Is.EqualTo(w * L / 2).Within(1e-6 * w * L));
        Assert.That(res.TopReaction.F1, Is.EqualTo(w * L / 2).Within(1e-6 * w * L));
        Assert.That(res.ContactNodes, Is.Empty);
    }

    [Test]
    public void BeamColumnUnderCompression_AmplifiesTheSag()
    {
        double L = 20, m = 100, w = m * 9.80665;
        double pcr = Math.PI * Math.PI * EI / (L * L);
        double P = 0.4 * pcr;
        var res = StiffBhaModel.Solve(Uniform(L, m), HorizontalHole(5.0), Opt(weightOnBit: P));
        Assert.That(res.Converged, Is.True);
        int mid = Array.FindIndex(res.Distance, s => Math.Abs(s - L / 2) < 1e-9);
        double k = Math.Sqrt(P / EI);
        double secant = 1.0 / Math.Cos(k * L / 2);
        double expected = w / (P * k * k) * (secant - 1) - w * L * L / (8 * P);
        Assert.That(Math.Abs(res.Offset1[mid]), Is.EqualTo(expected).Within(2e-3 * expected));
        double linear = 5 * w * Math.Pow(L, 4) / (384 * EI);
        Assert.That(expected / linear, Is.GreaterThan(1.5), "the test is meaningful only if compression amplifies the sag");
    }

    [Test]
    public void BeamColumnUnderTension_ReducesTheSag()
    {
        double L = 20, m = 100, w = m * 9.80665;
        double P = -0.5 * Math.PI * Math.PI * EI / (L * L); // negative weight on bit = pull
        var res = StiffBhaModel.Solve(Uniform(L, m), HorizontalHole(5.0), Opt(weightOnBit: P));
        int mid = Array.FindIndex(res.Distance, s => Math.Abs(s - L / 2) < 1e-9);
        double T = -P, k = Math.Sqrt(T / EI);
        double expected = w * L * L / (8 * T) - w / (T * k * k) * (1 - 1.0 / Math.Cosh(k * L / 2));
        double nominal = 5 * w * Math.Pow(L, 4) / (384 * EI);
        Assert.That(expected, Is.LessThan(0.8 * nominal), "tension must reduce the sag for the test to be meaningful");
        Assert.That(Math.Abs(res.Offset1[mid]), Is.EqualTo(expected).Within(2e-3 * expected));
    }

    [Test]
    public void StraightChordInCurvedHole_SagsByKappaL2Over8_WithoutBending()
    {
        double L = 20, kappa = 3.0 * Math.PI / 180 / 30; // 3 deg per 30 m
        var hole = HoleDefinition.VerticalPlaneArc(Math.PI / 4, 990, kappa, 0.3, 5.0, 900, 1100, 5);
        var opt = Opt();
        opt.WeightScale = 0;
        var res = StiffBhaModel.Solve(Uniform(L, 100), hole, opt);
        Assert.That(res.Converged, Is.True);
        int mid = Array.FindIndex(res.Distance, s => Math.Abs(s - L / 2) < 1e-9);
        double offset = Math.Sqrt(res.Offset1[mid] * res.Offset1[mid] + res.Offset2[mid] * res.Offset2[mid]);
        Assert.That(offset, Is.EqualTo(kappa * L * L / 8).Within(0.02 * kappa * L * L / 8));
        Assert.That(res.MomentMagnitude.Max(), Is.LessThan(1e-3 * EI * kappa), "a pinned straight beam carries no moment");
        // the string mid point lies on the chord between the two supports
        var a = res.StringPosition[0]; var b = res.StringPosition[^1]; var s = res.StringPosition[mid];
        var chordMid = ((a.X + b.X) / 2, (a.Y + b.Y) / 2, (a.Z + b.Z) / 2);
        double err = Math.Sqrt(Math.Pow(s.X - chordMid.Item1, 2) + Math.Pow(s.Y - chordMid.Item2, 2) + Math.Pow(s.Z - chordMid.Item3, 2));
        Assert.That(err, Is.LessThan(0.02 * kappa * L * L / 8));
    }

    [Test]
    public void WallContact_LimitsTheSagAndCarriesPartOfTheWeight()
    {
        double L = 20, m = 100, w = m * 9.80665, c = 0.01;
        var res = StiffBhaModel.Solve(Uniform(L, m), HorizontalHole(OuterD + 2 * c), Opt());
        Assert.That(res.Converged, Is.True);
        double free = 5 * w * Math.Pow(L, 4) / (384 * EI);
        Assert.That(free, Is.GreaterThan(2 * c), "the unconstrained sag must exceed the clearance for the test to be meaningful");
        double maxOffset = res.Offset1.Zip(res.Offset2, (a, b) => Math.Sqrt(a * a + b * b)).Max();
        Assert.That(maxOffset, Is.LessThanOrEqualTo(c + 1e-6));
        Assert.That(res.ContactNodes.Any(), Is.True);
        // all contacts push toward the high side
        foreach (int i in res.ContactNodes) Assert.That(res.Contact1[i], Is.GreaterThan(0));
        // vertical equilibrium
        double total = res.Contact1.Sum() + res.BitReaction.F1 + res.TopReaction.F1;
        Assert.That(total, Is.EqualTo(w * L).Within(1e-5 * w * L));
        int mid = Array.FindIndex(res.Distance, s => Math.Abs(s - L / 2) < 1e-9);
        Assert.That(Math.Abs(res.Moment1[mid]), Is.LessThan(w * L * L / 8));
    }

    [Test]
    public void NoGravityNoLoadStraightHole_GivesZeroResponse()
    {
        var opt = Opt(); opt.WeightScale = 0;
        var res = StiffBhaModel.Solve(Uniform(10), HoleDefinition.Straight(0.5, 1.0, 0.3), opt);
        Assert.That(res.Offset1.Concat(res.Offset2).Max(Math.Abs), Is.LessThan(1e-12));
        Assert.That(res.MomentMagnitude.Max(), Is.LessThan(1e-6));
    }

    [Test]
    public void StraightInclinedHole_TransverseEquilibriumHolds()
    {
        var bha = BhaFromFile().Truncated(120);
        double incl = 60 * Math.PI / 180;
        var opt = new StiffBhaOptions { BitMeasuredDepth = 3000, WeightOnBit = 20e3, MudDensity = 1100 };
        var res = StiffBhaModel.Solve(bha, HoleDefinition.Straight(incl, 0.7, 0.2159), opt);
        Assert.That(res.Converged, Is.True);
        double buoy = 1 - 1100.0 / 7850.0;
        double weight = bha.TotalMassInAir * 9.80665 * buoy;
        double transverse = weight * Math.Sin(incl);
        double sum1 = res.Contact1.Sum() + res.BitReaction.F1 + res.TopReaction.F1;
        double sum2 = res.Contact2.Sum() + res.BitReaction.F2 + res.TopReaction.F2;
        Assert.That(sum1, Is.EqualTo(transverse).Within(1e-4 * transverse));
        Assert.That(Math.Abs(sum2), Is.LessThan(1e-4 * transverse));
    }

    [Test]
    public void AnonymizedBha_BuildingHole_ConvergesWithStabilizerContacts()
    {
        var bha = BhaFromFile().Truncated(150);
        var buildHole = HoleDefinition.VerticalPlaneArc(80 * Math.PI / 180, 3000, 3.0 * Math.PI / 180 / 30, 1.0, 0.2159, 2700, 3100);
        var opt = new StiffBhaOptions { BitMeasuredDepth = 3000, WeightOnBit = 30e3, MudDensity = 1100 };
        var res = StiffBhaModel.Solve(bha, buildHole, opt);
        Assert.That(res.Converged, Is.True, "iterations: " + res.Iterations);
        Assert.That(res.ContactNodes.Count(), Is.GreaterThan(2));
        Assert.That(res.MomentMagnitude.Max(), Is.GreaterThan(1e3).And.LessThan(5e5));
        double maxOffset = res.Offset1.Zip(res.Offset2, (a, b) => Math.Sqrt(a * a + b * b)).Max();
        Assert.That(maxOffset, Is.LessThan(0.1), "offsets must stay small for the linearised model");

        var straight = StiffBhaModel.Solve(bha, HoleDefinition.Straight(80 * Math.PI / 180, 1.0, 0.2159), opt);
        double sf(StiffBhaResult r) => Math.Sqrt(r.SideForceOnFormation.F1 * r.SideForceOnFormation.F1 + r.SideForceOnFormation.F2 * r.SideForceOnFormation.F2);
        Assert.That(Math.Abs(sf(res) - sf(straight)), Is.GreaterThan(1.0), "hole curvature must change the bit side force");
    }

    [Test]
    public void MoreCompression_DoesNotReduceTheBendingMomentNearTheBit()
    {
        var bha = BhaFromFile().Truncated(150);
        var hole = HoleDefinition.Straight(85 * Math.PI / 180, 0.0, 0.2159);
        double M(double wob)
        {
            var r = StiffBhaModel.Solve(bha, hole, new StiffBhaOptions { BitMeasuredDepth = 3000, WeightOnBit = wob, MudDensity = 1100 });
            Assert.That(r.Converged, Is.True);
            return r.MomentMagnitude.Take(40).Max();
        }
        Assert.That(M(60e3), Is.GreaterThanOrEqualTo(M(0) * 0.99));
    }

    [Test]
    public void BandedSolver_MatchesDenseSolution()
    {
        var rnd = new Random(7);
        int n = 60, kl = 5, ku = 5;
        var a = new BandedMatrix(n, kl, ku);
        var dense = new double[n, n];
        for (int i = 0; i < n; i++)
            for (int j = Math.Max(0, i - kl); j <= Math.Min(n - 1, i + ku); j++)
            {
                double v = rnd.NextDouble() - 0.5 + (i == j ? 0.2 : 0);
                a[i, j] = v; dense[i, j] = v;
            }
        var b = Enumerable.Range(0, n).Select(_ => rnd.NextDouble()).ToArray();
        var x = a.Solve(b);
        for (int i = 0; i < n; i++)
        {
            double s = 0;
            for (int j = 0; j < n; j++) s += dense[i, j] * x[j];
            Assert.That(s, Is.EqualTo(b[i]).Within(1e-8));
        }
    }

    // ---- anonymized data -----------------------------------------------------------------------------------------------------

    private static string DataPath => Path.Combine(TestContext.CurrentContext.TestDirectory, "TestData", "AnonymizedBhaA.json");
    private static BhaDescription BhaFromFile() => BhaDescription.FromFile(DataPath);

    [Test]
    public void AnonymizedBha_HasTheTallyMasses()
    {
        var bha = BhaFromFile();
        Assert.That(bha.Components.Count, Is.EqualTo(36 - 0));
        Assert.That(bha.Components[0].Name, Is.EqualTo("Bit"));
        double belowJar = bha.Components.Take(31).Sum(c => c.Length * c.MassPerLength);
        Assert.That(belowJar, Is.EqualTo(15550).Within(15), "mass of the components below the jar, kg");
        Assert.That(bha.TotalLength, Is.EqualTo(316.75).Within(0.01));
        Assert.That(bha.BitDiameter, Is.EqualTo(0.2159).Within(1e-4));
    }

    [Test]
    public void AnonymizedBha_ContainsNoIdentifyingText()
    {
        string text = File.ReadAllText(DataPath);
        string[] forbidden =
        {
            "EarthStar", "iStar", "BrightStar", "StrataStar", "LithoStar", "PulseStar", "BaseStar", "BlackBox", "BlackBlack", "PixStar", "iCruise",
            "Shockforce", "Well-ID", "WellID", "Halliburton", "Baker", "Schlumberger", "AkerBP", "Aker BP", "Omega", "Alfa", "Deepsea", "Stavanger",
            "25/1", "25_1", "HDBS", "HDi", "NOV", "wDelta", "Delta 576", "NC50", "HAL50", "DS50",
        };
        foreach (var f in forbidden)
            Assert.That(text, Does.Not.Contain(f).IgnoreCase, $"identifying text '{f}' found");
        Assert.That(System.Text.RegularExpressions.Regex.IsMatch(text, @"\b\d{7,}\b"), Is.False, "no serial-number-like digit strings");
    }

    [Test]
    public void BhaJson_RoundTrips()
    {
        var bha = BhaFromFile();
        var copy = BhaDescription.FromJson(bha.ToJson());
        Assert.That(copy.Components.Count, Is.EqualTo(bha.Components.Count));
        Assert.That(copy.TotalMassInAir, Is.EqualTo(bha.TotalMassInAir).Within(1e-6));
        Assert.That(copy.Components.Sum(c => c.ContactRings.Count), Is.EqualTo(bha.Components.Sum(c => c.ContactRings.Count)));
    }
}

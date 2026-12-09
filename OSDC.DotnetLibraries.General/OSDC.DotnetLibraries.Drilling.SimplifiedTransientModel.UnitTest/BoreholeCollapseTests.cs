using NUnit.Framework;

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest;

[TestFixture]
public sealed class BoreholeCollapseTests
{
    [Test]
    public void PressureDeficitMustAccumulateIncubationBeforeDamage()
    {
        HydraulicGeometry geometry = CreateGeometry();
        BoreholeCollapseModel model = new(CreateOptions(incubationExposure: 10.0), geometry, 0.0);
        HydraulicTransientSnapshot hydraulics = CreateHydraulics(geometry, 1.0e6, 0.0);
        double[] zero = new double[geometry.Cells.Count];

        BoreholeCollapseStepResult result = model.Advance(
            1.0, geometry, hydraulics, 2.5, zero, zero);

        Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
        Assert.That(result.GeometryChanged, Is.False);
        Assert.That(result.Snapshot.Exposure.Any(value => value > 0.0), Is.True);
        Assert.That(result.Snapshot.Damage, Is.All.Zero);
        Assert.That(result.Snapshot.BreakoutEventCount, Is.Zero);
    }

    [Test]
    public void BreakoutEnlargesHoleAndConservesCoarseFragmentVolume()
    {
        HydraulicGeometry geometry = CreateGeometry();
        BoreholeCollapseOptions options = CreateOptions(incubationExposure: 0.0);
        BoreholeCollapseModel model = new(options, geometry, 0.0);
        HydraulicTransientSnapshot hydraulics = CreateHydraulics(geometry, 1.0e6, 0.0);
        double[] zero = new double[geometry.Cells.Count];

        BoreholeCollapseStepResult result = model.Advance(
            1.0, geometry, hydraulics, 2.5, zero, zero);

        Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
        Assert.That(result.GeometryChanged, Is.True);
        Assert.That(result.Snapshot.BreakoutEventCount, Is.GreaterThan(0));
        Assert.That(result.Snapshot.EquivalentDiameter.Zip(
            geometry.Cells.Select(cell => cell.WellboreInsideDiameter),
            (current, original) => current > original).Any(value => value), Is.True);
        double retainedSolidVolume = result.Snapshot.MobileFragmentSolidArea
            .Select((area, index) => area * geometry.Cells[index].Length).Sum() +
            result.Snapshot.DepositedFragmentSolidArea
                .Select((area, index) => area * geometry.Cells[index].Length).Sum();
        double releasedSolidVolume = (1.0 - options.FormationPorosity) *
            result.Snapshot.CumulativeReleasedRockVolume;
        Assert.That(retainedSolidVolume + result.Snapshot.CumulativeFragmentOutletVolume +
            result.Snapshot.CumulativeCrushedToCuttingsVolume,
            Is.EqualTo(releasedSolidVolume).Within(1.0e-12));
    }

    [Test]
    public void DepositedFragmentsBridgeAndOpposeStringMotion()
    {
        HydraulicGeometry geometry = CreateGeometry();
        BoreholeCollapseModel model = new(CreateOptions(incubationExposure: 0.0), geometry, 0.0);
        HydraulicTransientSnapshot hydraulics = CreateHydraulics(geometry, 1.0e6, 0.0);
        double[] zero = new double[geometry.Cells.Count];
        BoreholeCollapseStepResult collapse = model.Advance(
            1.0, geometry, hydraulics, 2.5, zero, zero);

        BoreholeCollapseLoads downward = model.EvaluateLoads(2.5, 0.1, 1.0);
        BoreholeCollapseLoads upward = model.EvaluateLoads(2.5, -0.1, -1.0);

        Assert.That(collapse.Snapshot.FragmentObstructionArea.Any(area => area > 0.0), Is.True);
        Assert.That(collapse.Snapshot.State.Any(state => state == BoreholeCollapseState.Bridged), Is.True);
        Assert.That(downward.AxialForce, Is.LessThan(0.0));
        Assert.That(downward.Torque, Is.LessThan(0.0));
        Assert.That(upward.AxialForce, Is.GreaterThan(0.0));
        Assert.That(upward.Torque, Is.GreaterThan(0.0));
    }

    [Test]
    public void PressureRecoveryStopsDamageButDoesNotHealBreakout()
    {
        HydraulicGeometry geometry = CreateGeometry();
        BoreholeCollapseModel model = new(CreateOptions(incubationExposure: 0.0), geometry, 0.0);
        double[] zero = new double[geometry.Cells.Count];
        BoreholeCollapseStepResult collapsed = model.Advance(
            1.0, geometry, CreateHydraulics(geometry, 1.0e6, 0.0), 2.5, zero, zero);

        BoreholeCollapseStepResult stabilized = model.Advance(
            10.0, collapsed.Geometry, CreateHydraulics(collapsed.Geometry, 3.0e6, 0.0),
            2.5, zero, zero, freezeFragmentTransport: true);

        Assert.That(stabilized.Snapshot.BreakoutEventCount,
            Is.EqualTo(collapsed.Snapshot.BreakoutEventCount));
        Assert.That(stabilized.Snapshot.BreakoutArea,
            Is.EqualTo(collapsed.Snapshot.BreakoutArea));
        Assert.That(stabilized.Snapshot.EquivalentDiameter,
            Is.EqualTo(collapsed.Snapshot.EquivalentDiameter));
    }

    private static BoreholeCollapseOptions CreateOptions(double incubationExposure) => new(
        new[]
        {
            new CollapsePressurePoint(0.0, 2.0e6),
            new CollapsePressurePoint(3.0, 2.0e6)
        },
        IncubationExposure: incubationExposure,
        PressureDeficitExponent: 1.0,
        DamageRate: 1.0,
        BreakoutDamageIncrement: 0.1,
        MaximumBreakoutAreaFraction: 0.4,
        DepositionTime: 0.1,
        BridgingAreaFraction: 0.01);

    private static HydraulicGeometry CreateGeometry()
    {
        const double pipeOutside = 0.10;
        const double pipeInside = 0.08;
        const double hole = 0.20;
        double internalArea = System.Math.PI * pipeInside * pipeInside / 4.0;
        double annularArea = System.Math.PI * (hole * hole - pipeOutside * pipeOutside) / 4.0;
        return new HydraulicGeometry(Enumerable.Range(0, 3).Select(index =>
            new HydraulicCellGeometry(index, index, index + 1.0, index + 0.5,
                0.0, 0.0, pipeOutside, pipeInside, hole, internalArea, annularArea,
                pipeInside, hole - pipeOutside, 300.0, 300.0)));
    }

    private static HydraulicTransientSnapshot CreateHydraulics(
        HydraulicGeometry geometry,
        double annularPressure,
        double flow)
    {
        int count = geometry.Cells.Count;
        double[] density = Enumerable.Repeat(1200.0, count).ToArray();
        double[] internalPressure = Enumerable.Repeat(3.0e6, count).ToArray();
        double[] annular = Enumerable.Repeat(annularPressure, count).ToArray();
        double[] faceFlow = Enumerable.Repeat(flow, count + 1).ToArray();
        return new HydraulicTransientSnapshot(
            0.0, geometry.Cells.Select(cell => cell.CenterMeasuredDepth).ToArray(),
            internalPressure, annular, density, density, faceFlow, faceFlow,
            geometry.Cells.Select(cell => cell.GeometricAnnularArea).ToArray(),
            internalPressure[0], internalPressure[^1], annular[^1], 0.0, 0.0, 0.0, 0.0);
    }

    private static string JoinIssues(ValidationResult result) => string.Join(
        Environment.NewLine,
        result.Issues.Select(issue => $"{issue.Code}: {issue.Message}"));
}

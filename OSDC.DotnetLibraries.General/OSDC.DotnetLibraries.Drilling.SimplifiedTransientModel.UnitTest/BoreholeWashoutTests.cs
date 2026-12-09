using NUnit.Framework;

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.UnitTest;

[TestFixture]
public sealed class BoreholeWashoutTests
{
    [Test]
    public void FlowBelowThresholdDoesNotErodeFormation()
    {
        HydraulicGeometry geometry = CreateGeometry();
        BoreholeWashoutModel model = new(new BoreholeWashoutOptions(), geometry, 0.0);

        BoreholeWashoutStepResult result = model.Advance(
            10.0, geometry, CreateHydraulics(geometry, 0.0), 2.5, 0.0);

        Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
        Assert.That(result.GeometryChanged, Is.False);
        Assert.That(result.Snapshot.CurrentDiameter,
            Is.EqualTo(result.Snapshot.OriginalDiameter));
        Assert.That(result.DistributedSolidVolumeRate.All(rate => rate == 0.0), Is.True);
    }

    [Test]
    public void SupercriticalJetErodesLocallyAndConservesGeneratedSolidVolume()
    {
        HydraulicGeometry geometry = CreateGeometry();
        BoreholeWashoutOptions options = new(
            EffectiveNozzleArea: 1.0e-3,
            CriticalJetDynamicPressure: 1.0e5,
            IncubationExposure: 0.0,
            Erodibility: 1.0e-5,
            FormationPorosity: 0.25,
            MaximumDiameterIncreasePerStep: 0.01);
        BoreholeWashoutModel model = new(options, geometry, 0.0);

        BoreholeWashoutStepResult result = model.Advance(
            1.0, geometry, CreateHydraulics(geometry, 0.02), 2.5, 0.02);

        Assert.That(result.IsSuccess, Is.True, JoinIssues(result.Validation));
        Assert.That(result.GeometryChanged, Is.True);
        Assert.That(result.Snapshot.CurrentDiameter.Zip(
            result.Snapshot.OriginalDiameter, (current, original) => current > original).Any(value => value), Is.True);
        Assert.That(result.DistributedSolidVolumeRate.Sum(),
            Is.EqualTo(result.Snapshot.CumulativeGeneratedSolidVolume).Within(1.0e-15));
        Assert.That(result.Snapshot.CumulativeGeneratedSolidVolume,
            Is.EqualTo((1.0 - options.FormationPorosity) *
                result.Snapshot.CumulativeRemovedRockVolume).Within(1.0e-15));
    }

    [Test]
    public void ErosionPersistsWhenTheGridIsRebuilt()
    {
        HydraulicGeometry geometry = CreateGeometry();
        BoreholeWashoutOptions options = new(
            EffectiveNozzleArea: 1.0e-3,
            CriticalJetDynamicPressure: 1.0e5,
            IncubationExposure: 0.0,
            Erodibility: 1.0e-5,
            MaximumDiameterIncreasePerStep: 0.01);
        BoreholeWashoutModel model = new(options, geometry, 0.0);
        BoreholeWashoutStepResult eroded = model.Advance(
            1.0, geometry, CreateHydraulics(geometry, 0.02), 2.5, 0.02);
        HydraulicGeometry rebuilt = CreateGeometry();

        BoreholeWashoutStepResult restored = model.Advance(
            1.0, rebuilt, CreateHydraulics(rebuilt, 0.0), 2.5, 0.0);

        Assert.That(eroded.GeometryChanged, Is.True);
        Assert.That(restored.GeometryChanged, Is.True);
        Assert.That(restored.Snapshot.CurrentDiameter,
            Is.EqualTo(eroded.Snapshot.CurrentDiameter));
        Assert.That(restored.Geometry.Cells.Select(cell => cell.WellboreInsideDiameter),
            Is.EqualTo(eroded.Snapshot.CurrentDiameter));
    }

    private static HydraulicGeometry CreateGeometry()
    {
        const double stringOutsideDiameter = 0.10;
        const double stringInsideDiameter = 0.08;
        const double wellboreDiameter = 0.20;
        double internalArea = System.Math.PI * stringInsideDiameter * stringInsideDiameter / 4.0;
        double annularArea = System.Math.PI *
            (wellboreDiameter * wellboreDiameter - stringOutsideDiameter * stringOutsideDiameter) / 4.0;
        return new HydraulicGeometry(Enumerable.Range(0, 3).Select(index =>
            new HydraulicCellGeometry(
                index,
                index,
                index + 1.0,
                index + 0.5,
                0.0,
                0.0,
                stringOutsideDiameter,
                stringInsideDiameter,
                wellboreDiameter,
                internalArea,
                annularArea,
                stringInsideDiameter,
                wellboreDiameter - stringOutsideDiameter,
                300.0,
                300.0)));
    }

    private static HydraulicTransientSnapshot CreateHydraulics(HydraulicGeometry geometry, double flow)
    {
        int count = geometry.Cells.Count;
        double[] density = Enumerable.Repeat(1200.0, count).ToArray();
        double[] pressure = Enumerable.Repeat(2.0e7, count).ToArray();
        double[] faceFlow = Enumerable.Repeat(flow, count + 1).ToArray();
        return new HydraulicTransientSnapshot(
            0.0,
            geometry.Cells.Select(cell => cell.CenterMeasuredDepth).ToArray(),
            pressure,
            pressure,
            density,
            density,
            faceFlow,
            faceFlow,
            geometry.Cells.Select(cell => cell.GeometricAnnularArea).ToArray(),
            pressure[0],
            pressure[^1],
            pressure[^1],
            0.0,
            0.0,
            0.0,
            0.0);
    }

    private static string JoinIssues(ValidationResult result) => string.Join(
        Environment.NewLine,
        result.Issues.Select(issue => $"{issue.Code}: {issue.Message}"));
}

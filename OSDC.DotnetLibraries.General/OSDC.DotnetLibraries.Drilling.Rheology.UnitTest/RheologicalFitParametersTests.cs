using OSDC.DotnetLibraries.Drilling.Rheology;

namespace OSDC.DotnetLibraries.Drilling.Rheology.UnitTest;

/// <summary>Mapping of DrillingFluid fits to laws.</summary>
public class RheologicalFitParametersTests
{
    [Test]
    public void EachModelMapsToItsLawWithTheCorrectedNames()
    {
        var hb = new RheologicalFitParameters
        {
            Model = RheologicalModelKind.HerschelBulkley,
            HerschelBulkleyYieldStress = 4.0,
            HerschelBulkleyViscosityInfty = 0.3,
            HerschelBulkleyConsistencyIndex = 0.7,
        }.ToLaw();
        Assert.That(hb, Is.TypeOf<HerschelBulkleyLaw>());
        Assert.That(hb.ShearStress(100.0), Is.EqualTo(4.0 + 0.3 * Math.Pow(100.0, 0.7)).Within(1e-12).Percent);

        var bingham = new RheologicalFitParameters
        {
            Model = RheologicalModelKind.Bingham, BinghamYieldStress = 5.0, BinghamViscosityInfty = 0.02,
        }.ToLaw();
        Assert.That(bingham.ShearStress(100.0), Is.EqualTo(7.0).Within(1e-12).Percent);

        var powerLaw = new RheologicalFitParameters
        {
            Model = RheologicalModelKind.PowerLaw, PowerLawViscosityInfty = 0.5, PowerLawConsistencyIndex = 0.6,
        }.ToLaw();
        Assert.That(powerLaw.ShearStress(100.0), Is.EqualTo(0.5 * Math.Pow(100.0, 0.6)).Within(1e-12).Percent);

        var rs = new RheologicalFitParameters
        {
            Model = RheologicalModelKind.RobertsonStiff,
            RobertsonStiffYieldStress = 6.0,
            RobertsonStiffCharacteristicShearRate = 40.0,
            RobertsonStiffConsistencyIndex = 0.5,
        }.ToLaw();
        Assert.That(rs.ShearStress(100.0), Is.EqualTo(6.0 * Math.Pow(1.0 + 100.0 / 40.0, 0.5)).Within(1e-12).Percent);

        var quemada = new RheologicalFitParameters
        {
            Model = RheologicalModelKind.Quemada,
            QuemadaViscosityInfty = 0.01,
            QuemadaCharacteristicShearRate = 20.0,
            QuemadaConsistencyIndex = 0.8,
            QuemadaXi = 0.2,
        }.ToLaw();
        Assert.That(quemada, Is.TypeOf<QuemadaLaw>());
    }

    [Test]
    public void MissingOrInvalidParametersAreReportedWithTheConditions()
    {
        var missing = new RheologicalFitParameters { Model = RheologicalModelKind.Bingham, BinghamYieldStress = 5.0, Pressure = 1e5, Temperature = 300.0 };
        var exception = Assert.Throws<ArgumentException>(() => missing.ToLaw());
        Assert.That(exception!.Message, Does.Contain("BinghamViscosityInfty").And.Contain("100000").And.Contain("300"));

        // the DrillingFluid service can return τy < 0; such a fit is rejected rather than giving undefined pressure drops
        var negative = new RheologicalFitParameters
        {
            Model = RheologicalModelKind.HerschelBulkley,
            HerschelBulkleyYieldStress = -0.5,
            HerschelBulkleyViscosityInfty = 0.3,
            HerschelBulkleyConsistencyIndex = 0.7,
        };
        Assert.Throws<ArgumentException>(() => negative.ToLaw());
        Assert.Throws<ArgumentException>(() => new RheologicalFitParameters { Model = RheologicalModelKind.Unknown }.ToLaw());
    }
}

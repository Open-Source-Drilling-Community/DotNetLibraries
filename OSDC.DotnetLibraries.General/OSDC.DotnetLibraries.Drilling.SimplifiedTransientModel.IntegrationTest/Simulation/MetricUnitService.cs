using OSDC.UnitConversion.Conversion.DrillingEngineering;
using OSDC.UnitConversion.Conversion.UnitSystem.DrillingEngineering;

namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest.Simulation;

public sealed class MetricUnitService
{
    private readonly DrillingUnitSystem units_ = DrillingUnitSystem.MetricUnitSystem;

    public string Unit(DrillingPhysicalQuantity.QuantityEnum quantity) =>
        units_.GetUnitLabel(quantity);

    public double FromSi(DrillingPhysicalQuantity.QuantityEnum quantity, double value) =>
        units_.FromSI(quantity, value) ?? value;

    public double ToSi(DrillingPhysicalQuantity.QuantityEnum quantity, double value) =>
        units_.ToSI(quantity, value) ?? value;

    public string Format(DrillingPhysicalQuantity.QuantityEnum quantity, double value, string format = "G5") =>
        $"{FromSi(quantity, value).ToString(format, System.Globalization.CultureInfo.CurrentCulture)} {Unit(quantity)}";
}

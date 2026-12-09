namespace OSDC.DotnetLibraries.Drilling.SimplifiedTransientModel.IntegrationTest.Components.Shared;

public sealed record ChartSeries(
    string Name,
    string Color,
    IReadOnlyList<double> X,
    IReadOnlyList<double> Y);

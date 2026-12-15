namespace OSDC.DotnetLibraries.Drilling.StiffBha;

/// <summary>Survey station: measured depth (m), inclination (rad), azimuth (rad, from north toward east).</summary>
public readonly record struct SurveyStation(double MeasuredDepth, double Inclination, double Azimuth);

/// <summary>
/// Hole axis described by survey stations, with a constant hole diameter. Coordinates are north, east, down.
/// The tangent between stations follows the minimum curvature method (spherical interpolation of the unit tangent).
/// </summary>
public sealed class HoleDefinition
{
    private readonly SurveyStation[] stations;

    /// <summary>Hole (gauge) diameter, m.</summary>
    public double HoleDiameter { get; }

    public IReadOnlyList<SurveyStation> Stations => stations;

    public HoleDefinition(IEnumerable<SurveyStation> stations, double holeDiameter)
    {
        this.stations = stations.OrderBy(s => s.MeasuredDepth).ToArray();
        if (this.stations.Length < 2) throw new ArgumentException("At least two survey stations are required.");
        if (holeDiameter <= 0) throw new ArgumentException("Hole diameter must be positive.");
        HoleDiameter = holeDiameter;
    }

    /// <summary>Straight hole of constant inclination and azimuth.</summary>
    public static HoleDefinition Straight(double inclination, double azimuth, double holeDiameter, double fromMd = 0, double toMd = 20000)
        => new(new[] { new SurveyStation(fromMd, inclination, azimuth), new SurveyStation(toMd, inclination, azimuth) }, holeDiameter);

    /// <summary>
    /// Circular arc in the vertical plane at constant azimuth: inclination <paramref name="inclinationAtRef"/> at measured depth <paramref name="refMd"/>,
    /// changing by <paramref name="buildRate"/> (rad per m, positive increases inclination).
    /// </summary>
    public static HoleDefinition VerticalPlaneArc(double inclinationAtRef, double refMd, double buildRate, double azimuth, double holeDiameter,
        double fromMd, double toMd, double stationSpacing = 10)
    {
        var list = new List<SurveyStation>();
        for (double md = fromMd; md < toMd + 1e-9; md += stationSpacing)
            list.Add(new SurveyStation(md, inclinationAtRef + buildRate * (md - refMd), azimuth));
        return new HoleDefinition(list, holeDiameter);
    }

    /// <summary>Unit tangent pointing downhole (toward increasing measured depth) at the given measured depth.</summary>
    public (double X, double Y, double Z) TangentAt(double md)
    {
        int n = stations.Length;
        if (md <= stations[0].MeasuredDepth) return Unit(stations[0]);
        if (md >= stations[n - 1].MeasuredDepth) return Unit(stations[n - 1]);
        int lo = 0, hi = n - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (stations[mid].MeasuredDepth <= md) lo = mid; else hi = mid;
        }
        var a = Unit(stations[lo]);
        var b = Unit(stations[hi]);
        double f = (md - stations[lo].MeasuredDepth) / (stations[hi].MeasuredDepth - stations[lo].MeasuredDepth);
        double dot = Math.Clamp(a.X * b.X + a.Y * b.Y + a.Z * b.Z, -1, 1);
        double omega = Math.Acos(dot);
        if (omega < 1e-9) return a;
        double sa = Math.Sin((1 - f) * omega) / Math.Sin(omega);
        double sb = Math.Sin(f * omega) / Math.Sin(omega);
        return (sa * a.X + sb * b.X, sa * a.Y + sb * b.Y, sa * a.Z + sb * b.Z);
    }

    private static (double X, double Y, double Z) Unit(SurveyStation s) =>
        (Math.Sin(s.Inclination) * Math.Cos(s.Azimuth), Math.Sin(s.Inclination) * Math.Sin(s.Azimuth), Math.Cos(s.Inclination));
}

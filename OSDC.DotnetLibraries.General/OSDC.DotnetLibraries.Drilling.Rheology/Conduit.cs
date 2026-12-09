namespace OSDC.DotnetLibraries.Drilling.Rheology;

/// <summary>Cross-section shape of a conduit.</summary>
public enum ConduitShape
{
    /// <summary>Circular pipe.</summary>
    Pipe,

    /// <summary>Concentric annulus, treated as a narrow slot of gap h = (Do − Di)/2 and hydraulic diameter Dh = 2h.</summary>
    Annulus,
}

/// <summary>
/// Conduit cross-section in metres. A pipe has <see cref="InnerDiameter"/> 0.
/// The nominal (Newtonian) wall shear rate is 8v/D in a pipe and 12v/Dh = 6v/h in the slot that represents an annulus.
/// </summary>
public readonly record struct Conduit
{
    private Conduit(ConduitShape shape, double outerDiameter, double innerDiameter)
    {
        Shape = shape;
        OuterDiameter = outerDiameter;
        InnerDiameter = innerDiameter;
    }

    /// <summary>Shape of the cross-section.</summary>
    public ConduitShape Shape { get; }

    /// <summary>Pipe diameter or annulus outer diameter [m].</summary>
    public double OuterDiameter { get; }

    /// <summary>Annulus inner diameter [m]; 0 for a pipe.</summary>
    public double InnerDiameter { get; }

    /// <summary>A circular pipe of diameter D &gt; 0 [m].</summary>
    public static Conduit Pipe(double diameter)
    {
        if (!(diameter > 0.0) || double.IsInfinity(diameter))
        {
            throw new ArgumentOutOfRangeException(nameof(diameter), diameter, "The pipe diameter must be positive and finite.");
        }
        return new Conduit(ConduitShape.Pipe, diameter, 0.0);
    }

    /// <summary>A concentric annulus with outer diameter Do &gt; inner diameter Di ≥ 0 [m].</summary>
    public static Conduit Annulus(double outerDiameter, double innerDiameter)
    {
        if (!(outerDiameter > 0.0) || double.IsInfinity(outerDiameter))
        {
            throw new ArgumentOutOfRangeException(nameof(outerDiameter), outerDiameter, "The outer diameter must be positive and finite.");
        }
        if (!(innerDiameter >= 0.0) || !(innerDiameter < outerDiameter))
        {
            throw new ArgumentOutOfRangeException(nameof(innerDiameter), innerDiameter, "The inner diameter must be in [0, outer diameter).");
        }
        return new Conduit(ConduitShape.Annulus, outerDiameter, innerDiameter);
    }

    /// <summary>Hydraulic diameter Dh [m]: D for a pipe, Do − Di for an annulus.</summary>
    public double HydraulicDiameter => Shape == ConduitShape.Pipe ? OuterDiameter : OuterDiameter - InnerDiameter;

    /// <summary>Flow area [m²].</summary>
    public double FlowArea => Math.PI / 4.0 * (OuterDiameter * OuterDiameter - InnerDiameter * InnerDiameter);

    /// <summary>Ratio of the nominal wall shear rate to v/Dh: 8 for a pipe, 12 for a slot.</summary>
    public double NominalShearRateFactor => NominalShearRateFactorOf(Shape);

    /// <summary>Nominal wall shear rate γ̇N [1/s] at the mean velocity v [m/s]: 8v/D (pipe) or 12v/Dh (slot). Odd in v.</summary>
    public double NominalShearRate(double meanVelocity) => NominalShearRateFactor * meanVelocity / HydraulicDiameter;

    /// <summary>Mean velocity v [m/s] at the nominal wall shear rate γ̇N [1/s].</summary>
    public double MeanVelocity(double nominalShearRate) => nominalShearRate * HydraulicDiameter / NominalShearRateFactor;

    /// <summary>Ratio of the nominal wall shear rate to v/Dh for a shape: 8 for a pipe, 12 for a slot.</summary>
    public static double NominalShearRateFactorOf(ConduitShape shape) => shape == ConduitShape.Pipe ? 8.0 : 12.0;
}

namespace OSDC.DotnetLibraries.Drilling.Rheology;

/// <summary>A flow curve at the bob of a rheometer, corrected for non-Newtonian flow, in the order of the readings.</summary>
/// <param name="ShearRates">Shear rates at the bob [1/s].</param>
/// <param name="ShearStresses">Shear stresses at the bob [Pa].</param>
/// <param name="Fit">
/// The Herschel–Bulkley law fitted to the corrected flow curve, which the corrections belong to. <see cref="RheogramFit.Converged"/> is
/// false when the corrections still changed at the iteration limit.
/// </param>
public sealed record CorrectedRheogram(IReadOnlyList<double> ShearRates, IReadOnlyList<double> ShearStresses, RheogramFit Fit)
{
    /// <summary>The law of <see cref="Fit"/>.</summary>
    public HerschelBulkleyLaw Law => (HerschelBulkleyLaw)Fit.Law;
}

/// <summary>
/// Corrects the readings of a concentric-cylinder rheometer for the non-Newtonian flow in the gap (Skadsem and Saasen 2019) and at the ends
/// of the bob (Lac and Parry 2017). Both corrections depend on the fluid, which is described by the Herschel–Bulkley law.
/// </summary>
public static class RheometerCorrection
{
    private const double Tolerance = 1e-9;
    private const int MaximumPasses = 100;

    /// <summary>
    /// The corrected flow curve of the readings. It starts from a Newtonian fluid and alternates between correcting the readings with the
    /// fitted law and fitting the law to the corrected readings (<see cref="RheogramFitting.FitHerschelBulkley"/>), until no shear rate or
    /// stress changes by more than 1e-9 of its value.
    /// <para>
    /// Other laws can be fitted to the corrected flow curve afterwards. Needs three distinct speeds. Returns null when no Herschel–Bulkley
    /// law fits the readings, for example when the torque does not increase with the speed.
    /// </para>
    /// </summary>
    /// <param name="rheometer">The rheometer.</param>
    /// <param name="angularSpeeds">Angular speeds Ω &gt; 0 [rad/s].</param>
    /// <param name="torques">
    /// Torques on the bob [N·m], not corrected for end effects. <see cref="CouetteRheometer.Torque(double, double)"/> gives them from
    /// stresses that were derived with a constant end effect, such as 0.064.
    /// </param>
    /// <param name="standardDeviations">Standard deviations of the shear stresses [Pa]. They only enter the χ² of the fit.</param>
    /// <param name="correctShearRates">False leaves the shear rates as for a Newtonian fluid.</param>
    /// <param name="correctEndEffects">False takes the end effect as <see cref="CouetteRheometer.ConstantEndEffect"/> for every reading.</param>
    public static CorrectedRheogram? Correct(CouetteRheometer rheometer, IReadOnlyList<double> angularSpeeds, IReadOnlyList<double> torques,
        IReadOnlyList<double>? standardDeviations = null, bool correctShearRates = true, bool correctEndEffects = true)
    {
        ArgumentNullException.ThrowIfNull(rheometer);
        Validate(angularSpeeds, torques);
        int count = angularSpeeds.Count;
        var shearRates = new double[count];
        var shearStresses = new double[count];
        var law = new HerschelBulkleyLaw(0.0, 1.0, 1.0);
        for (int pass = 1; ; pass++)
        {
            double change = 0.0;
            for (int i = 0; i < count; i++)
            {
                double speed = angularSpeeds[i];
                double shearRate = correctShearRates ? rheometer.ShearRate(law, speed) : rheometer.NewtonianShearRate(speed);
                double endEffect = correctEndEffects ? rheometer.EndEffect(law, speed) : rheometer.ConstantEndEffect;
                double shearStress = rheometer.ShearStress(torques[i], endEffect);
                change = Math.Max(change, Math.Max(Math.Abs(shearRate / shearRates[i] - 1.0), Math.Abs(shearStress / shearStresses[i] - 1.0)));
                shearRates[i] = shearRate;
                shearStresses[i] = shearStress;
            }
            RheogramFit? fit = RheogramFitting.FitHerschelBulkley(shearRates, shearStresses, standardDeviations);
            if (fit == null)
            {
                return null;
            }
            law = (HerschelBulkleyLaw)fit.Law;
            if (change < Tolerance || pass == MaximumPasses)
            {
                return new CorrectedRheogram(shearRates, shearStresses, fit with { Converged = change < Tolerance });
            }
        }
    }

    private static void Validate(IReadOnlyList<double> angularSpeeds, IReadOnlyList<double> torques)
    {
        ArgumentNullException.ThrowIfNull(angularSpeeds);
        ArgumentNullException.ThrowIfNull(torques);
        if (angularSpeeds.Count != torques.Count)
        {
            throw new ArgumentException("There must be as many torques as angular speeds.", nameof(torques));
        }
        for (int i = 0; i < angularSpeeds.Count; i++)
        {
            if (!(angularSpeeds[i] > 0.0) || double.IsInfinity(angularSpeeds[i]))
            {
                throw new ArgumentException($"Angular speed {i} must be positive and finite.", nameof(angularSpeeds));
            }
            if (!(torques[i] > 0.0) || double.IsInfinity(torques[i]))
            {
                throw new ArgumentException($"Torque {i} must be positive and finite.", nameof(torques));
            }
        }
        if (angularSpeeds.Distinct().Count() < 3)
        {
            throw new ArgumentException("At least three distinct angular speeds are needed.", nameof(angularSpeeds));
        }
    }
}

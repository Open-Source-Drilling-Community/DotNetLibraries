namespace OSDC.DotnetLibraries.Drilling.Rheology;

/// <summary>Adaptive Gauss–Kronrod (7, 15) quadrature for smooth or mildly singular integrands on a finite interval.</summary>
internal static class Quadrature
{
    /// <summary>Most segments one integral may be split into.</summary>
    private const int MaximumSegments = 4000;

    /// <summary>
    /// Segment errors below this multiple of the rounding error of the segment sum are accepted: the Kronrod–Gauss difference
    /// cannot fall below rounding noise, for example when the integrand is a small difference of large terms.
    /// </summary>
    private const double RoundoffFactor = 50.0 * 2.220446049250313e-16;

    private static readonly double[] KronrodNodes =
    {
        0.991455371120812639206854697526329,
        0.949107912342758524526189684047851,
        0.864864423359769072789712788640926,
        0.741531185599394439863864773280788,
        0.586087235467691130294144845693013,
        0.405845151377397166906606412076961,
        0.207784955007898467600689403773245,
        0.000000000000000000000000000000000,
    };

    private static readonly double[] KronrodWeights =
    {
        0.022935322010529224963732008058970,
        0.063092092629978553290700663189204,
        0.104790010322250183839876322541518,
        0.140653259715525918745189590510238,
        0.169004726639267902826583426598550,
        0.190350578064785409913256402421014,
        0.204432940075298892414161999234649,
        0.209482141084727828012999174891714,
    };

    // Gauss weights for the nodes with odd index in KronrodNodes (1, 3, 5) and for the centre.
    private static readonly double[] GaussWeights =
    {
        0.129484966168869693270611432679082,
        0.279705391489276667901467771423780,
        0.381830050505118944950369775488975,
        0.417959183673469387755102040816327,
    };

    /// <summary>∫ from a to b of f, to a relative tolerance on the whole integral.</summary>
    internal static double Integrate(Func<double, double> f, double a, double b, double relativeTolerance)
    {
        double whole = Segment(f, a, b, out double error, out double roundoff);
        if (double.IsNaN(whole))
        {
            return double.NaN;
        }
        double tolerance = relativeTolerance * Math.Abs(whole) + 1e-300;
        if (error <= Math.Max(tolerance, roundoff))
        {
            return whole;
        }
        int budget = MaximumSegments;
        return Refine(f, a, b, tolerance, 0, ref budget);
    }

    private static double Refine(Func<double, double> f, double a, double b, double tolerance, int depth, ref int budget)
    {
        double middle = 0.5 * (a + b);
        double left = Segment(f, a, middle, out double leftError, out double leftRoundoff);
        double right = Segment(f, middle, b, out double rightError, out double rightRoundoff);
        budget -= 2;
        if (depth >= 50 || budget <= 0 || double.IsNaN(left + right)
            || leftError + rightError <= Math.Max(tolerance, leftRoundoff + rightRoundoff))
        {
            return left + right;
        }
        double half = 0.5 * tolerance;
        double leftValue = leftError <= Math.Max(half, leftRoundoff) ? left : Refine(f, a, middle, half, depth + 1, ref budget);
        double rightValue = rightError <= Math.Max(half, rightRoundoff) ? right : Refine(f, middle, b, half, depth + 1, ref budget);
        return leftValue + rightValue;
    }

    private static double Segment(Func<double, double> f, double a, double b, out double error, out double roundoff)
    {
        double centre = 0.5 * (a + b);
        double halfLength = 0.5 * (b - a);
        double fCentre = f(centre);
        double kronrod = KronrodWeights[7] * fCentre;
        double absolute = KronrodWeights[7] * Math.Abs(fCentre);
        double gauss = GaussWeights[3] * fCentre;
        for (int i = 0; i < 7; i++)
        {
            double dx = halfLength * KronrodNodes[i];
            double fLeft = f(centre - dx);
            double fRight = f(centre + dx);
            double sum = fLeft + fRight;
            kronrod += KronrodWeights[i] * sum;
            absolute += KronrodWeights[i] * (Math.Abs(fLeft) + Math.Abs(fRight));
            if (i % 2 == 1)
            {
                gauss += GaussWeights[i / 2] * sum;
            }
        }
        kronrod *= halfLength;
        gauss *= halfLength;
        error = Math.Abs(kronrod - gauss);
        roundoff = RoundoffFactor * absolute * halfLength;
        return kronrod;
    }
}

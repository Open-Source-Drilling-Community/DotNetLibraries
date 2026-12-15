namespace OSDC.DotnetLibraries.Drilling.StiffBha;

/// <summary>
/// General banded matrix (lower bandwidth kl, upper bandwidth ku) with Gaussian elimination and partial pivoting.
/// </summary>
internal sealed class BandedMatrix
{
    private readonly int n, kl, ku, w;
    private readonly double[][] rows; // row i stores columns [i-kl, i+ku+kl]

    public int Size => n;

    public BandedMatrix(int n, int kl, int ku)
    {
        this.n = n; this.kl = kl; this.ku = ku;
        w = 2 * kl + ku + 1;
        rows = new double[n][];
        for (int i = 0; i < n; i++) rows[i] = new double[w];
    }

    public BandedMatrix Clone()
    {
        var c = new BandedMatrix(n, kl, ku);
        for (int i = 0; i < n; i++) Array.Copy(rows[i], c.rows[i], w);
        return c;
    }

    public double this[int i, int j]
    {
        get
        {
            int k = j - i + kl;
            return k < 0 || k >= w ? 0.0 : rows[i][k];
        }
        set
        {
            int k = j - i + kl;
            if (k < 0 || k >= w) throw new IndexOutOfRangeException($"({i},{j}) outside the band");
            rows[i][k] = value;
        }
    }

    public void Add(int i, int j, double v) => this[i, j] += v;

    /// <summary>Matrix-vector product (only the stored band, i.e. columns i-kl .. i+ku, is used).</summary>
    public double[] Multiply(double[] v)
    {
        var r = new double[n];
        for (int i = 0; i < n; i++)
        {
            double s = 0;
            int j0 = Math.Max(0, i - kl), j1 = Math.Min(n - 1, i + ku);
            var row = rows[i];
            for (int j = j0; j <= j1; j++) s += row[j - i + kl] * v[j];
            r[i] = s;
        }
        return r;
    }

    /// <summary>Imposes x[i] = value (the right-hand side must be set by the caller as value).</summary>
    public void FixDof(int i, double[] rhs, double value)
    {
        int j0 = Math.Max(0, i - kl), j1 = Math.Min(n - 1, i + ku);
        for (int j = j0; j <= j1; j++)
        {
            if (j == i) continue;
            // move the known value to the right-hand side of the other rows, then clear the column
            rhs[j] -= this[j, i] * value;
            this[j, i] = 0.0;
            this[i, j] = 0.0;
        }
        this[i, i] = 1.0;
        rhs[i] = value;
    }

    /// <summary>Solves A x = b; A and b are left untouched.</summary>
    public double[] Solve(double[] b)
    {
        var a = Clone();
        var x = (double[])b.Clone();
        int top = ku + kl;
        for (int k = 0; k < n; k++)
        {
            int last = Math.Min(n - 1, k + kl);
            int p = k;
            double best = Math.Abs(a[k, k]);
            for (int i = k + 1; i <= last; i++)
            {
                double v = Math.Abs(a[i, k]);
                if (v > best) { best = v; p = i; }
            }
            if (best < 1e-300) throw new InvalidOperationException("Singular stiffness matrix");
            int jEnd = Math.Min(n - 1, k + top);
            if (p != k)
            {
                for (int j = k; j <= jEnd; j++)
                {
                    double t = a[k, j]; a[k, j] = a[p, j]; a[p, j] = t;
                }
                (x[k], x[p]) = (x[p], x[k]);
            }
            double piv = a[k, k];
            for (int i = k + 1; i <= last; i++)
            {
                double m = a[i, k] / piv;
                if (m == 0.0) continue;
                for (int j = k; j <= jEnd; j++) a[i, j] -= m * a[k, j];
                x[i] -= m * x[k];
            }
        }
        for (int i = n - 1; i >= 0; i--)
        {
            double s = x[i];
            int jEnd = Math.Min(n - 1, i + top);
            for (int j = i + 1; j <= jEnd; j++) s -= a[i, j] * x[j];
            x[i] = s / a[i, i];
        }
        return x;
    }
}

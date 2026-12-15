namespace OSDC.DotnetLibraries.Drilling.StiffBha;

/// <summary>How the top end of the modelled string is supported laterally.</summary>
public enum TopBoundary
{
    /// <summary>Held on the hole axis, free to rotate.</summary>
    PinnedOnAxis,
    /// <summary>Free (only the contact with the wall holds it).</summary>
    Free,
}

public sealed class StiffBhaOptions
{
    /// <summary>Measured depth of the bit, m.</summary>
    public double BitMeasuredDepth { get; set; } = 3000;

    /// <summary>Weight on bit (compressive force at the bit), N.</summary>
    public double WeightOnBit { get; set; } = 0;

    /// <summary>Mud density, kg/m3 (buoyancy of the submerged weight).</summary>
    public double MudDensity { get; set; } = 1100;

    /// <summary>Steel density, kg/m3.</summary>
    public double SteelDensity { get; set; } = 7850;

    /// <summary>Young modulus, Pa.</summary>
    public double YoungModulus { get; set; } = 2.05e11;

    /// <summary>Gravity, m/s2.</summary>
    public double Gravity { get; set; } = 9.80665;

    /// <summary>Largest element length, m.</summary>
    public double MaxElementLength { get; set; } = 0.5;

    public TopBoundary TopBoundary { get; set; } = TopBoundary.PinnedOnAxis;

    /// <summary>Smallest radial clearance accepted at a contact node, m (guards against zero or negative clearances).</summary>
    public double MinimumClearance { get; set; } = 1e-4;

    /// <summary>Augmented-Lagrangian penalty relative to the largest EI/L^3 of the model (affects the convergence speed, not the solution).</summary>
    public double PenaltyFactor { get; set; } = 1e3;

    /// <summary>Convergence tolerance on penetration, m.</summary>
    public double PenetrationTolerance { get; set; } = 1e-7;

    /// <summary>Convergence tolerance on the change of the contact forces relative to the largest contact force.</summary>
    public double ForceTolerance { get; set; } = 1e-6;

    /// <summary>Number of sides of the polygon that represents the hole wall in the cross-section.</summary>
    public int ContactDirections { get; set; } = 16;

    /// <summary>Maximum multiplier updates per load step.</summary>
    public int MaxIterations { get; set; } = 60;

    /// <summary>Maximum active-set iterations for each multiplier update.</summary>
    public int MaxInnerIterations { get; set; } = 200;

    /// <summary>Number of load steps (weight and weight on bit are ramped from 1/n to 1).</summary>
    public int LoadSteps { get; set; } = 10;

    /// <summary>Optional diagnostic callback: iteration, largest penetration (m), largest contact force (N), active node count.</summary>
    public Action<int, double, double, int>? IterationTrace { get; set; }

    /// <summary>Multiplier applied to the submerged weight (set to 0 to switch gravity off).</summary>
    public double WeightScale { get; set; } = 1.0;
}

/// <summary>
/// Results by node, with the node index running from the bit (0) toward the surface. Offsets, forces and moments are expressed
/// in the transported cross-section frame (e1 = high side at the bit, e2 = e3 x e1 where e3 points uphole).
/// </summary>
public sealed class StiffBhaResult
{
    public bool Converged { get; init; }
    public int Iterations { get; init; }
    public int NodeCount => Distance.Length;

    /// <summary>Distance from the bit along the hole, m.</summary>
    public required double[] Distance { get; init; }
    public required double[] MeasuredDepth { get; init; }

    /// <summary>String axis offset from the hole axis along e1 and e2, m.</summary>
    public required double[] Offset1 { get; init; }
    public required double[] Offset2 { get; init; }

    /// <summary>Total bending moment components EI(k0 + u''), N.m, averaged over the elements adjacent to the node.</summary>
    public required double[] Moment1 { get; init; }
    public required double[] Moment2 { get; init; }
    public double[] MomentMagnitude => Moment1.Zip(Moment2, (a, b) => Math.Sqrt(a * a + b * b)).ToArray();

    /// <summary>Effective axial force (tension positive), N, at the node.</summary>
    public required double[] AxialForce { get; init; }

    /// <summary>Force from the wall on the string at the node (components along e1 and e2), N. Zero where there is no contact.</summary>
    public required double[] Contact1 { get; init; }
    public required double[] Contact2 { get; init; }
    public double[] ContactMagnitude => Contact1.Zip(Contact2, (a, b) => Math.Sqrt(a * a + b * b)).ToArray();

    /// <summary>Curvature vector of the hole axis (components along e1 and e2), rad/m, averaged over the elements adjacent to the node.</summary>
    public required double[] HoleCurvature1 { get; init; }
    public required double[] HoleCurvature2 { get; init; }

    /// <summary>Radial clearance at the node, m.</summary>
    public required double[] Clearance { get; init; }

    /// <summary>Contact diameter at the node, m.</summary>
    public required double[] ContactDiameter { get; init; }

    /// <summary>Unit vectors (north, east, down) of e1 and e2 at each node.</summary>
    public required (double X, double Y, double Z)[] E1 { get; init; }
    public required (double X, double Y, double Z)[] E2 { get; init; }

    /// <summary>Hole axis and string axis positions (north, east, down) relative to the bit, m.</summary>
    public required (double X, double Y, double Z)[] HolePosition { get; init; }
    public required (double X, double Y, double Z)[] StringPosition { get; init; }

    /// <summary>Force from the hole on the string at the bit node (e1, e2), N. The force of the bit on the rock is its opposite.</summary>
    public (double F1, double F2) BitReaction { get; init; }

    /// <summary>Force from the support on the string at the top node (e1, e2), N (zero when the top is free).</summary>
    public (double F1, double F2) TopReaction { get; init; }

    /// <summary>Side force applied by the bit on the formation, N: positive along e1 means pushing toward the high side.</summary>
    public (double F1, double F2) SideForceOnFormation => (-BitReaction.F1, -BitReaction.F2);

    /// <summary>Indices of the nodes in contact with the wall.</summary>
    public IEnumerable<int> ContactNodes => Enumerable.Range(0, NodeCount).Where(i => Contact1[i] != 0 || Contact2[i] != 0);
}

/// <summary>
/// Static model of a stiff string (BHA) in a hole, using beam-column finite elements.
/// <para>
/// Formulation. The string axis is described by its lateral offset (u1, u2) from the hole axis, in a frame transported along the hole.
/// For each of the two transverse directions an Euler-Bernoulli Hermite element is used (offset and slope per node). The potential energy is
/// <c>1/2 EI |k0 + u''|^2 + 1/2 N |u'|^2 - N k0.u - q.u</c> where k0 is the curvature vector of the hole axis, N the effective axial force
/// (tension positive, from the weight on bit and the submerged weight along the hole) and q the transverse component of the submerged weight.
/// This is a small-offset linearisation: the offsets (millimetres to centimetres) must be small compared with the radius of curvature of the hole.
/// The wall is a unilateral radial constraint |u| &lt;= clearance at the nodes (polygonal wall, augmented Lagrangian with an active set updated at each iteration).
/// The bit node is held on the hole axis and free to rotate. Friction, torque, shear deformation, dynamics and the axial/transverse
/// coupling of large rotations are not modelled.
/// </para>
/// </summary>
public static class StiffBhaModel
{
    private const int Dof = 4; // per node: u1, theta1, u2, theta2
    private const int Band = 7;

    private sealed class Element
    {
        public int I, J;
        public double L, EI, N, W; // length, stiffness, axial force at mid (tension+), submerged weight per length (N/m)
        public double K1, K2;      // curvature vector of the hole (e1, e2) over the element
        public double Q1, Q2;      // transverse load per length along e1, e2
    }

    public static StiffBhaResult Solve(BhaDescription bha, HoleDefinition hole, StiffBhaOptions options)
    {
        if (bha.Components.Count == 0) throw new ArgumentException("Empty BHA.");

        // ---- mesh ---------------------------------------------------------------------------------------------------------
        var breaks = new SortedSet<double> { 0.0 };
        double total = bha.TotalLength;
        var ringAt = new List<(double s, double diameter)>();
        double bottom = 0;
        foreach (var c in bha.Components)
        {
            breaks.Add(Round(bottom));
            breaks.Add(Round(bottom + c.Length));
            foreach (var r in c.ContactRings)
            {
                double s = Round(bottom + r.DistanceFromBottom);
                breaks.Add(s);
                ringAt.Add((s, r.Diameter));
            }
            bottom += c.Length;
        }
        var nodeS = new List<double> { 0.0 };
        var bl = breaks.ToList();
        for (int b = 0; b + 1 < bl.Count; b++)
        {
            double len = bl[b + 1] - bl[b];
            if (len < 1e-9) continue;
            int m = Math.Max(1, (int)Math.Ceiling(len / options.MaxElementLength - 1e-9));
            for (int k = 1; k <= m; k++) nodeS.Add(bl[b] + len * k / m);
        }
        int nNodes = nodeS.Count;
        int nDof = nNodes * Dof;

        // component lookup (for the element between s_a and s_b, use the component at its mid point)
        var starts = new double[bha.Components.Count + 1];
        for (int i = 0; i < bha.Components.Count; i++) starts[i + 1] = starts[i] + bha.Components[i].Length;
        int ComponentAt(double s)
        {
            for (int i = 0; i < bha.Components.Count; i++) if (s <= starts[i + 1] + 1e-12) return i;
            return bha.Components.Count - 1;
        }

        // ---- hole geometry and frames --------------------------------------------------------------------------------------
        double w2g = options.Gravity;
        double buoy = 1.0 - options.MudDensity / options.SteelDensity;
        var t = new (double X, double Y, double Z)[nNodes]; // tangent pointing uphole
        var md = new double[nNodes];
        for (int k = 0; k < nNodes; k++)
        {
            md[k] = options.BitMeasuredDepth - nodeS[k];
            var d = hole.TangentAt(md[k]);
            t[k] = (-d.X, -d.Y, -d.Z);
        }
        var e1 = new (double X, double Y, double Z)[nNodes];
        var e2 = new (double X, double Y, double Z)[nNodes];
        {
            // e1 at the bit: high side of the hole (up, projected on the cross-section), or north when the hole is vertical
            var up = (X: 0.0, Y: 0.0, Z: -1.0);
            var v = Remove(up, t[0]);
            if (Norm(v) < 1e-6) v = Remove((1.0, 0.0, 0.0), t[0]);
            e1[0] = Normalize(v);
            e2[0] = Normalize(Cross(t[0], e1[0]));
            for (int k = 1; k < nNodes; k++)
            {
                e1[k] = Normalize(Remove(e1[k - 1], t[k]));
                e2[k] = Normalize(Cross(t[k], e1[k]));
            }
        }

        var elements = new List<Element>();
        var axialAtNode = new double[nNodes];
        double axial = -options.WeightOnBit; // effective axial force at the bit (tension positive)
        axialAtNode[0] = axial;
        double maxEiOverL3 = 0;
        for (int k = 0; k + 1 < nNodes; k++)
        {
            double L = nodeS[k + 1] - nodeS[k];
            int ci = ComponentAt(0.5 * (nodeS[k] + nodeS[k + 1]));
            var c = bha.Components[ci];
            double EI = options.YoungModulus * c.SecondMomentOfArea;
            double w = c.MassPerLength * w2g * buoy * options.WeightScale;
            // frame at the element mid point
            var m1 = Normalize(Add(e1[k], e1[k + 1]));
            var m2 = Normalize(Add(e2[k], e2[k + 1]));
            var tm = Normalize(Add(t[k], t[k + 1]));
            // gravity unit vector (down) projected on the frame; axial component along the downhole direction
            double gTan = -tm.Z;                   // g . (downhole tangent) = -g . t_uphole ; down is +Z
            double Nmid = axial + 0.5 * w * gTan * L;
            axial += w * gTan * L;
            axialAtNode[k + 1] = axial;
            var dt = ((t[k + 1].X - t[k].X) / L, (t[k + 1].Y - t[k].Y) / L, (t[k + 1].Z - t[k].Z) / L);
            elements.Add(new Element
            {
                I = k, J = k + 1, L = L, EI = EI, N = Nmid, W = w,
                K1 = Dot(dt, m1), K2 = Dot(dt, m2),
                Q1 = w * m1.Z, Q2 = w * m2.Z,
            });
            maxEiOverL3 = Math.Max(maxEiOverL3, EI / (L * L * L));
        }

        // ---- contact diameters / clearances --------------------------------------------------------------------------------
        var contactD = new double[nNodes];
        var clearance = new double[nNodes];
        for (int k = 0; k < nNodes; k++)
        {
            double s = nodeS[k];
            double dmax = 0;
            // body diameters of adjacent components
            int cLo = ComponentAt(s - 1e-9 < 0 ? 0 : s - 1e-9), cHi = ComponentAt(s + 1e-9 > total ? total : s + 1e-9);
            dmax = Math.Max(bha.Components[cLo].OuterDiameter, bha.Components[cHi].OuterDiameter);
            foreach (var (rs, rd) in ringAt) if (Math.Abs(rs - s) < 1e-6) dmax = Math.Max(dmax, rd);
            if (k == 0) dmax = Math.Max(dmax, bha.BitDiameter);
            contactD[k] = dmax;
            clearance[k] = Math.Max(options.MinimumClearance, 0.5 * (hole.HoleDiameter - dmax));
        }

        // ---- system ---------------------------------------------------------------------------------------------------------
        bool fixTop = options.TopBoundary == TopBoundary.PinnedOnAxis;
        int top = nNodes - 1;
        var fixedDofs = new List<int> { 0, 2 };
        if (fixTop) { fixedDofs.Add(top * Dof); fixedDofs.Add(top * Dof + 2); }

        (BandedMatrix K, double[] F) Build(double scale)
        {
            var km = new BandedMatrix(nDof, Band, Band);
            var fv = new double[nDof];
            foreach (var e in elements)
            {
                // loads (weight, axial force) are ramped; the curvature of the hole is always applied in full
                var es = new Element { I = e.I, J = e.J, L = e.L, EI = e.EI, N = e.N * scale, W = e.W * scale, K1 = e.K1, K2 = e.K2, Q1 = e.Q1 * scale, Q2 = e.Q2 * scale };
                AssembleElement(km, fv, es, ElementStiffness(es));
            }
            return (km, fv);
        }

        double penalty = options.PenaltyFactor * maxEiOverL3;
        // The round hole wall is represented by a regular polygon (tangent to the clearance circle) of fixed unit normals: every contact
        // constraint is then linear, n_m . u <= clearance, and the problem is a convex quadratic program with simple unilateral
        // constraints. (Updating one radial direction from the current offset was found to be unstable when the active set is wrong.)
        int nDir = Math.Max(4, options.ContactDirections);
        var cs = new double[nDir]; var sn = new double[nDir];
        for (int m = 0; m < nDir; m++) { cs[m] = Math.Cos(2 * Math.PI * m / nDir); sn[m] = Math.Sin(2 * Math.PI * m / nDir); }
        var lam = new double[nNodes, nDir];
        var act = new bool[nNodes, nDir];
        double[] x = new double[nDof];
        bool converged = false; int iter = 0, totalIterations = 0;
        var pForce1 = new double[nNodes]; var pForce2 = new double[nNodes];
        int firstContact = 1, lastContact = fixTop ? nNodes - 2 : nNodes - 1;
        BandedMatrix kBase = null!;
        double[] fBase = null!;
        int steps = Math.Max(1, options.LoadSteps);
        var lowSide = new int[nNodes];
        for (int k = 0; k < nNodes; k++)
        {
            double q1 = 0, q2 = 0;
            if (k > 0) { q1 += elements[k - 1].Q1; q2 += elements[k - 1].Q2; }
            if (k < elements.Count) { q1 += elements[k].Q1; q2 += elements[k].Q2; }
            double ang = Math.Atan2(q2, q1);
            if (Math.Sqrt(q1 * q1 + q2 * q2) < 1e-12) ang = 0;
            lowSide[k] = ((int)Math.Round(ang / (2 * Math.PI / nDir)) % nDir + nDir) % nDir;
        }
        double Phi(double[] xv)
        {
            // augmented Lagrangian: 1/2 x.K.x - f.x + sum (max(0, lam + rho g)^2 - lam^2) / (2 rho)
            var kxv = kBase.Multiply(xv);
            double v = 0;
            for (int i = 0; i < nDof; i++) v += 0.5 * xv[i] * kxv[i] - fBase[i] * xv[i];
            for (int k = firstContact; k <= lastContact; k++)
                for (int m = 0; m < nDir; m++)
                {
                    double g = cs[m] * xv[k * Dof] + sn[m] * xv[k * Dof + 2] - clearance[k];
                    double t = Math.Max(0.0, lam[k, m] + penalty * g);
                    v += (t * t - lam[k, m] * lam[k, m]) / (2 * penalty);
                }
            return v;
        }
        for (int step = 1; step <= steps; step++)
        {
            // Load stepping: the multipliers of the previous step are the starting point of the next one (weight and weight on bit are ramped).
            (kBase, fBase) = Build((double)step / steps);
            converged = false;
            for (iter = 1; iter <= options.MaxIterations; iter++)
            {
                // inner problem: minimise the augmented Lagrangian for fixed multipliers. It is piecewise quadratic and convex; the
                // set of active constraints (lam + penalty * g > 0) is iterated until it no longer changes (semi-smooth Newton).
                bool[,]? used = null;
                for (int inner = 1; inner <= options.MaxInnerIterations; inner++)
                {
                    var now = new bool[nNodes, nDir];
                    bool same = used != null;
                    bool starting = step == 1 && iter == 1 && inner == 1;
                    for (int k = firstContact; k <= lastContact; k++)
                        for (int m = 0; m < nDir; m++)
                        {
                            double g = cs[m] * x[k * Dof] + sn[m] * x[k * Dof + 2] - clearance[k];
                            // starting point: every node on the low side of the hole, which makes the first system positive definite even when
                            // the string is compressed beyond its free buckling load
                            now[k, m] = starting ? m == lowSide[k] : lam[k, m] + penalty * g > 0;
                            if (used != null && used[k, m] != now[k, m]) same = false;
                        }
                    if (same) break;
                    totalIterations++;
                    var a = kBase.Clone();
                    var rhs = (double[])fBase.Clone();
                    for (int k = firstContact; k <= lastContact; k++)
                    {
                        int i1 = k * Dof, i2 = k * Dof + 2;
                        for (int m = 0; m < nDir; m++)
                        {
                            if (!now[k, m]) continue;
                            a.Add(i1, i1, penalty * cs[m] * cs[m]);
                            a.Add(i1, i2, penalty * cs[m] * sn[m]);
                            a.Add(i2, i1, penalty * sn[m] * cs[m]);
                            a.Add(i2, i2, penalty * sn[m] * sn[m]);
                            double q = penalty * clearance[k] - lam[k, m];
                            rhs[i1] += q * cs[m];
                            rhs[i2] += q * sn[m];
                        }
                    }
                    foreach (int d in fixedDofs) a.FixDof(d, rhs, 0.0);
                    var xs = a.Solve(rhs);
                    // damped step: the semi-smooth Newton direction is accepted only with a decrease of the augmented Lagrangian
                    double phi0 = starting ? double.PositiveInfinity : Phi(x);
                    double alpha = 1.0;
                    var xt = xs;
                    for (int ls = 0; ls < 30; ls++)
                    {
                        if (alpha != 1.0) { xt = new double[nDof]; for (int i = 0; i < nDof; i++) xt[i] = x[i] + alpha * (xs[i] - x[i]); }
                        if (starting || Phi(xt) <= phi0 + 1e-12 * Math.Abs(phi0)) break;
                        alpha *= 0.5;
                    }
                    x = xt;
                    used = alpha < 1.0 ? null : now; // a damped step is not a fixed point of the active set: iterate again
                }

                // multiplier update
                double maxPen = 0, maxDp = 0, maxP = 0; int nAct = 0;
                for (int k = firstContact; k <= lastContact; k++)
                {
                    int i1 = k * Dof, i2 = k * Dof + 2;
                    double f1 = 0, f2 = 0;
                    for (int m = 0; m < nDir; m++)
                    {
                        double g = cs[m] * x[i1] + sn[m] * x[i2] - clearance[k];
                        maxPen = Math.Max(maxPen, g);
                        double p = Math.Max(0.0, lam[k, m] + penalty * g);
                        maxDp = Math.Max(maxDp, Math.Abs(p - lam[k, m]));
                        if (p > 0) nAct++;
                        lam[k, m] = p;
                        f1 -= p * cs[m]; f2 -= p * sn[m];
                        maxP = Math.Max(maxP, p);
                    }
                    pForce1[k] = f1; pForce2[k] = f2;
                }
                options.IterationTrace?.Invoke(totalIterations, maxPen, maxP, nAct);
                if (maxPen <= options.PenetrationTolerance && maxDp <= options.ForceTolerance * Math.Max(maxP, 1.0))
                {
                    converged = true;
                    break;
                }
            }
        }
        iter = totalIterations;

        // ---- bending moments -----------------------------------------------------------------------------------------------
        var m1n = new double[nNodes]; var m2n = new double[nNodes]; var cnt = new int[nNodes];
        foreach (var e in elements)
        {
            for (int plane = 0; plane < 2; plane++)
            {
                int o = plane * 2;
                double ui = x[e.I * Dof + o], ti = x[e.I * Dof + o + 1], uj = x[e.J * Dof + o], tj = x[e.J * Dof + o + 1];
                double L = e.L;
                double k0 = plane == 0 ? e.K1 : e.K2;
                double curvI = -6.0 / (L * L) * (ui - uj) - 4.0 * ti / L - 2.0 * tj / L;
                double curvJ = 6.0 / (L * L) * (ui - uj) + 2.0 * ti / L + 4.0 * tj / L;
                double mi = e.EI * (k0 + curvI), mj = e.EI * (k0 + curvJ);
                if (plane == 0) { m1n[e.I] += mi; m1n[e.J] += mj; } else { m2n[e.I] += mi; m2n[e.J] += mj; }
            }
            cnt[e.I]++; cnt[e.J]++;
        }
        var kap1 = new double[nNodes]; var kap2 = new double[nNodes];
        foreach (var e in elements) { kap1[e.I] += e.K1; kap1[e.J] += e.K1; kap2[e.I] += e.K2; kap2[e.J] += e.K2; }
        for (int k = 0; k < nNodes; k++) { m1n[k] /= cnt[k]; m2n[k] /= cnt[k]; kap1[k] /= cnt[k]; kap2[k] /= cnt[k]; }

        // ---- support reactions -----------------------------------------------------------------------------------------------
        var kx = new double[nDof];
        foreach (var e in elements) AccumulateKu(kx, e, x);
        double bitR1 = kx[0] - fBase[0], bitR2 = kx[2] - fBase[2];
        double topR1 = 0, topR2 = 0;
        if (fixTop) { topR1 = kx[top * Dof] - fBase[top * Dof]; topR2 = kx[top * Dof + 2] - fBase[top * Dof + 2]; }

        // ---- output arrays ---------------------------------------------------------------------------------------------------
        var off1 = new double[nNodes]; var off2 = new double[nNodes];
        var c1 = new double[nNodes]; var c2 = new double[nNodes];
        var holePos = new (double X, double Y, double Z)[nNodes];
        var strPos = new (double X, double Y, double Z)[nNodes];
        var pos = (X: 0.0, Y: 0.0, Z: 0.0);
        for (int k = 0; k < nNodes; k++)
        {
            off1[k] = x[k * Dof]; off2[k] = x[k * Dof + 2];
            if (k >= firstContact && k <= lastContact) { c1[k] = pForce1[k]; c2[k] = pForce2[k]; }
            if (k > 0)
            {
                double L = nodeS[k] - nodeS[k - 1];
                var tm = Normalize(Add(t[k - 1], t[k]));
                pos = (pos.X + tm.X * L, pos.Y + tm.Y * L, pos.Z + tm.Z * L);
            }
            holePos[k] = pos;
            strPos[k] = (pos.X + off1[k] * e1[k].X + off2[k] * e2[k].X,
                         pos.Y + off1[k] * e1[k].Y + off2[k] * e2[k].Y,
                         pos.Z + off1[k] * e1[k].Z + off2[k] * e2[k].Z);
        }

        return new StiffBhaResult
        {
            Converged = converged, Iterations = iter,
            Distance = nodeS.ToArray(), MeasuredDepth = md,
            HoleCurvature1 = kap1, HoleCurvature2 = kap2, Offset1 = off1, Offset2 = off2, Moment1 = m1n, Moment2 = m2n, AxialForce = axialAtNode,
            Contact1 = c1, Contact2 = c2, Clearance = clearance, ContactDiameter = contactD,
            E1 = e1, E2 = e2, HolePosition = holePos, StringPosition = strPos,
            BitReaction = (bitR1, bitR2), TopReaction = (topR1, topR2),
        };
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    private static double[,] ElementStiffness(Element e)
    {
        double L = e.L, L2 = L * L, c = e.EI / (L2 * L), g = e.N / (30.0 * L);
        var k = new double[4, 4];
        double[,] kb =
        {
            { 12, 6 * L, -12, 6 * L },
            { 6 * L, 4 * L2, -6 * L, 2 * L2 },
            { -12, -6 * L, 12, -6 * L },
            { 6 * L, 2 * L2, -6 * L, 4 * L2 },
        };
        double[,] kg =
        {
            { 36, 3 * L, -36, 3 * L },
            { 3 * L, 4 * L2, -3 * L, -L2 },
            { -36, -3 * L, 36, -3 * L },
            { 3 * L, -L2, -3 * L, 4 * L2 },
        };
        for (int i = 0; i < 4; i++) for (int j = 0; j < 4; j++) k[i, j] = c * kb[i, j] + g * kg[i, j];
        return k;
    }

    // Plane 0: dofs (u1, theta1) of both nodes -> local offsets 0 and 1 in the node block; plane 1 uses offsets 2 and 3.
    private static int[] DofMap(Element e, int plane)
    {
        int o = plane * 2;
        return new[] { e.I * Dof + o, e.I * Dof + o + 1, e.J * Dof + o, e.J * Dof + o + 1 };
    }

    private static void AssembleElement(BandedMatrix a, double[] f, Element e, double[,] ke)
    {
        double L = e.L;
        for (int plane = 0; plane < 2; plane++)
        {
            var map = DofMap(e, plane);
            for (int i = 0; i < 4; i++) for (int j = 0; j < 4; j++) a.Add(map[i], map[j], ke[i, j]);
            double k0 = plane == 0 ? e.K1 : e.K2;
            double q = plane == 0 ? e.Q1 : e.Q2;
            double load = e.N * k0 + q;
            // consistent load of a constant distributed load, and curvature moment of the pre-curved hole
            f[map[0]] += load * L / 2;
            f[map[1]] += load * L * L / 12 + e.EI * k0;
            f[map[2]] += load * L / 2;
            f[map[3]] += -load * L * L / 12 - e.EI * k0;
        }
    }

    private static void AccumulateKu(double[] ku, Element e, double[] x)
    {
        var ke = ElementStiffness(e);
        for (int plane = 0; plane < 2; plane++)
        {
            var map = DofMap(e, plane);
            for (int i = 0; i < 4; i++)
            {
                double s = 0;
                for (int j = 0; j < 4; j++) s += ke[i, j] * x[map[j]];
                ku[map[i]] += s;
            }
        }
    }

    private static double Round(double v) => Math.Round(v, 9);
    private static double Sq(double v) => v * v;
    private static double Dot((double X, double Y, double Z) a, (double X, double Y, double Z) b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    private static (double X, double Y, double Z) Add((double X, double Y, double Z) a, (double X, double Y, double Z) b) => (a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    private static (double X, double Y, double Z) Cross((double X, double Y, double Z) a, (double X, double Y, double Z) b) =>
        (a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    private static double Norm((double X, double Y, double Z) a) => Math.Sqrt(Dot(a, a));
    private static (double X, double Y, double Z) Normalize((double X, double Y, double Z) a)
    {
        double n = Norm(a);
        return n < 1e-300 ? a : (a.X / n, a.Y / n, a.Z / n);
    }
    private static (double X, double Y, double Z) Remove((double X, double Y, double Z) v, (double X, double Y, double Z) t)
    {
        double d = Dot(v, t);
        return (v.X - d * t.X, v.Y - d * t.Y, v.Z - d * t.Z);
    }
}

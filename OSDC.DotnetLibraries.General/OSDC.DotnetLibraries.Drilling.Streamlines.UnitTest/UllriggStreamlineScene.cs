using System.Globalization;
using System.Text;
using NUnit.Framework;
using OSDC.DotnetLibraries.Drilling.Streamlines.Generation;
using OSDC.DotnetLibraries.General.Math;

namespace OSDC.DotnetLibraries.Drilling.Streamlines.UnitTest
{
    /// <summary>
    /// The streamlines alone, for display: the four Ullrigg cases solved against the wellbore position
    /// uncertainties and nothing else. No faults, no bundling, no factories, no routes — what the flow
    /// itself proposes, each path carrying how sharply it turns so that the view can filter on it.
    /// </summary>
    public partial class UllriggFactoryScene
    {
        /// <summary>
        /// how far apart the exported positions are, m. Fine enough for the eye; the curvature carried
        /// with each streamline is measured on the full path, not on these.
        /// </summary>
        private const double ExportSpacing = 15.0;

        /// <summary>
        /// the longer of the two windows curvature is read over, m. Real curvature reads the same over
        /// any window; a corner is a fixed angle and falls as one over the window, so the pair says
        /// which a high reading is.
        /// </summary>
        private const double LongStation = 120.0;

        /// <summary>
        /// Solves each case with only the uncertainty volumes as constraints and writes every
        /// streamline that reached the target, for the streamline view.
        /// <para>
        /// Invoke with <c>dotnet test --filter "FullyQualifiedName~WriteStreamlineScenes"</c>, then
        /// <c>python build_streamline_view.py</c>.
        /// </para>
        /// </summary>
        [Test]
        [Explicit("one generation per case; writes a scene file")]
        public void WriteStreamlineScenes()
        {
            Cluster whole = LoadUllrigg();
            double[] origin = whole.Wellhead;
            StringBuilder json = new StringBuilder();
            json.Append("{\"origin\":[").Append(Num(origin[0])).Append(',').Append(Num(origin[1]))
                .Append(",0],");
            json.Append("\"ground\":").Append(Num(Ground)).Append(',');
            json.Append("\"spacing\":").Append(Num(ExportSpacing)).Append(',');
            json.Append("\"longStation\":").Append(Num(LongStation));
            AppendWells(json, whole, origin);
            json.Append(",\"cases\":[");
            for (int c = 0; c < Cases.Length; c++)
            {
                if (c > 0) { json.Append(','); }
                AppendStreamlineCase(json, Cases[c], null, null);
            }
            json.Append("]}");
            string output = Path.Combine(Path.GetTempPath(), "ullrigg-streamline-scene.json");
            File.WriteAllText(output, json.ToString());
            TestContext.Progress.WriteLine($"wrote {new FileInfo(output).Length / 1024} kB to {output}");
        }

        /// <summary>
        /// The same four cases with the faults taken into account as well: the fault medium steers the
        /// flow to cross faults squarely rather than run along them, and every streamline carries the
        /// faults it goes through and how far off square, so that the view can filter on that too.
        /// <para>
        /// Invoke with <c>dotnet test --filter "FullyQualifiedName~WriteFaultedStreamlineScenes"</c>,
        /// then <c>python build_streamline_view.py --faults</c>.
        /// </para>
        /// </summary>
        [Test]
        [Explicit("one generation per case with the fault medium; writes a scene file")]
        public void WriteFaultedStreamlineScenes()
        {
            WriteFaultedScenes(false, "ullrigg-faulted-streamline-scene.json");
        }

        /// <summary>
        /// The faulted scene carried one step further along the chain: each bundle is turned into a
        /// factory — a corridor — by <see cref="StreamlineFactorySetBuilder"/>, which splits a bundle that
        /// will not fit one convex tolerance region, and each corridor is then pulled back from the faults
        /// it only grazes by <see cref="FaultTrim"/>, as the factory scene does. Every corridor is written
        /// with its bundle, its route, its room, the curvature of its median, the faults it goes through,
        /// its median, its cross-section outlines and a few paths drawn from it.
        /// <para>
        /// Invoke with <c>dotnet test --filter "FullyQualifiedName~WriteCorridorScenes"</c>, then
        /// <c>python build_streamline_view.py --corridors</c>.
        /// </para>
        /// </summary>
        [Test]
        [Explicit("one generation, bundling and factory set per case; writes a scene file")]
        public void WriteCorridorScenes()
        {
            WriteFaultedScenes(true, "ullrigg-corridor-scene.json");
        }

        /// <summary>
        /// The corridors grouped into routes — the corridors no forbidden ground separates, which is what
        /// <see cref="StreamlineFactorySet.GetRoutes"/> hands a caller to draw realizations from — and
        /// without the fault post-processing: no corridor is pulled back from a fault it grazes and no
        /// corridor is given up for one. The fault medium still shapes the flow, and the crossings are
        /// still measured. Realizations are drawn from each corridor in proportion to the streamlines it
        /// was built from, the same weighting a route uses to choose the corridor a realization comes
        /// from, so that what is drawn is what the route would produce.
        /// <para>
        /// Invoke with <c>dotnet test --filter "FullyQualifiedName~WriteRouteScenes"</c>, then
        /// <c>python build_streamline_view.py --routes</c>.
        /// </para>
        /// </summary>
        [Test]
        [Explicit("one generation, bundling and factory set per case; writes a scene file")]
        public void WriteRouteScenes()
        {
            WriteFaultedScenes(true, "ullrigg-route-scene.json", trim: false, realizationsPerCase: 300);
        }

        /// <summary>
        /// The routes with the fault post-processing: every corridor is pulled back from the faults it
        /// only grazes, as <see cref="FaultTrim"/> does, before its crossings are measured. Giving up a
        /// route's corridors for a fault the rest of the route passes by depends on which corridors pass the
        /// filters, so that last step, <see cref="FaultRouteAvoidance"/>, is worked out by the view, with the
        /// same rule.
        /// <para>
        /// Invoke with <c>dotnet test --filter "FullyQualifiedName~WriteFinalRouteScenes"</c>, then
        /// <c>python build_streamline_view.py --final</c>.
        /// </para>
        /// </summary>
        [Test]
        [Explicit("one generation, bundling, factory set and fault trim per case; writes a scene file")]
        public void WriteFinalRouteScenes()
        {
            WriteFaultedScenes(true, "ullrigg-final-scene.json", trim: true, realizationsPerCase: 300);
        }

        /// <summary>how many cross-sections apart the outlines written for a corridor are</summary>
        private const int CorridorOutlineStride = 8;

        /// <summary>how many paths are drawn from each corridor for display</summary>
        private const int CorridorDraws = 8;

        private void WriteFaultedScenes(bool corridors, string fileName, bool trim = true,
                                        int realizationsPerCase = 0)
        {
            Cluster whole = LoadUllrigg();
            double[] origin = whole.Wellhead;
            List<FaultSurface> faults = FaultSet.ReadAll(
                Path.Combine(TestContext.CurrentContext.TestDirectory, "UllriggFaults"));
            StringBuilder json = new StringBuilder();
            json.Append("{\"origin\":[").Append(Num(origin[0])).Append(',').Append(Num(origin[1]))
                .Append(",0],");
            json.Append("\"ground\":").Append(Num(Ground)).Append(',');
            json.Append("\"spacing\":").Append(Num(ExportSpacing)).Append(',');
            json.Append("\"longStation\":").Append(Num(LongStation)).Append(',');
            json.Append("\"faultBandWidth\":").Append(Num(FaultBandWidth)).Append(',');
            json.Append("\"faultContrast\":").Append(Num(FaultContrast)).Append(',');
            json.Append("\"faultExpansion\":").Append(Num(ReportedFaultExpansion));
            AppendWells(json, whole, origin);
            // only the faults some case is steered by or some path goes through are written; the rest
            // are a long way off and would only make the file larger
            HashSet<string> relevant = new HashSet<string>(StringComparer.Ordinal);
            StringBuilder cases = new StringBuilder();
            for (int c = 0; c < Cases.Length; c++)
            {
                if (c > 0) { cases.Append(','); }
                AppendStreamlineCase(cases, Cases[c], faults, relevant, corridors, trim, realizationsPerCase);
            }
            AppendFaults(json, faults.Where(f => relevant.Contains(f.Name ?? "")).ToList(), origin);
            json.Append(",\"cases\":[").Append(cases).Append("]}");
            string output = Path.Combine(Path.GetTempPath(), fileName);
            File.WriteAllText(output, json.ToString());
            TestContext.Progress.WriteLine($"wrote {new FileInfo(output).Length / 1024} kB to {output}");
        }

        private static void AppendStreamlineCase(StringBuilder json, SceneCase one,
                                                 IReadOnlyList<FaultSurface>? faults,
                                                 HashSet<string>? relevant, bool corridors = false,
                                                 bool trim = true, int realizationsPerCase = 0)
        {
            Cluster cluster = LoadUllrigg(one.DropParentUncertainty ? one.ParentWell : null);
            double[] origin = cluster.Wellhead;
            List<Point3D> corners = BuildTarget(origin, one.InclinationDegrees, out double floorVertical);
            StreamlineSource start = BuildStart(cluster, one);
            // the same target and the same settings as the factory scene, so that the two views differ
            // only in what is done with the streamlines afterwards — and with no fault medium
            TargetPolygon target = new TargetPolygon(corners, 20.0)
            {
                Incidence = TargetIncidence.Through,
                ThroughLength = 60.0
            };
            StreamlineGeneratorOptions options = BuildOptions(floorVertical);
            // the faults this case is steered by: those within reach of the box holding its start and
            // the middle of its target, the same choice the factory scene makes
            List<FaultSurface> chosen = new List<FaultSurface>();
            if (faults != null)
            {
                double[] boxMinimum = new double[3];
                double[] boxMaximum = new double[3];
                FaultSet.GetBox(start.Position!, target.GetCentre(), ReportedFaultExpansion,
                                boxMinimum, boxMaximum);
                chosen = FaultSet.Select(faults, boxMinimum, boxMaximum);
                if (chosen.Count > 0)
                {
                    options.SuppliedMobility = new FaultMobilityField(chosen, FaultBandWidth, FaultContrast);
                }
                foreach (FaultSurface f in chosen) { relevant?.Add(f.Name ?? ""); }
                TestContext.Progress.WriteLine($"{one.Name}: {chosen.Count} faults steer the flow,"
                                               + $" band {FaultBandWidth:0} m, contrast {FaultContrast:0}");
            }
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            StreamlineGenerationResult got = StreamlineGenerator.GenerateChannelled(
                cluster.Field, new[] { start }, target, options, 1);
            double seconds = watch.Elapsed.TotalSeconds;
            TestContext.Progress.WriteLine($"=== {one.Name}: " + got.Describe());

            const double toDegrees = 180.0 / System.Math.PI;
            List<(Streamline Line, double Short, double Long, double Length, double Arrival)> kept
                = new List<(Streamline, double, double, double, double)>();
            List<List<FaultCrossing>> crossingsOf = new List<List<FaultCrossing>>();
            for (int s = 0; s < got.Streamlines.Count; s++)
            {
                if (s < got.StreamlineOutcomes.Count && got.StreamlineOutcomes[s] != TraceOutcome.ReachedSink)
                {
                    continue;
                }
                Streamline line = got.Streamlines[s];
                List<Point3D> positions = line.Positions!;
                if (positions.Count < 2) { continue; }
                // both readings quoted per thirty metres
                double worstShort = StreamlineCurvature.GetWorst(line) * toDegrees;
                double worstLong = StreamlineCurvature.GetWorst(line, LongStation) * toDegrees
                                   * StreamlineCurvature.StandardStation / LongStation;
                double length = 0;
                for (int i = 1; i < positions.Count; i++)
                {
                    double dn = positions[i].X!.Value - positions[i - 1].X!.Value;
                    double de = positions[i].Y!.Value - positions[i - 1].Y!.Value;
                    double dv = positions[i].Z!.Value - positions[i - 1].Z!.Value;
                    length += System.Math.Sqrt(dn * dn + de * de + dv * dv);
                }
                double arrival = double.NaN;
                for (int i = positions.Count - 1; i > 0; i--)
                {
                    double dn = positions[i].X!.Value - positions[i - 1].X!.Value;
                    double de = positions[i].Y!.Value - positions[i - 1].Y!.Value;
                    double dv = positions[i].Z!.Value - positions[i - 1].Z!.Value;
                    if (!(dn * dn + de * de + dv * dv > 1e-18)) { continue; }
                    arrival = System.Math.Atan2(System.Math.Sqrt(dn * dn + de * de), dv) * toDegrees;
                    break;
                }
                kept.Add((line, worstShort, worstLong, length, arrival));
                // measured against every fault read, not only the ones that steer the flow: a crossing
                // is a fact about the path
                List<FaultCrossing> crossings = faults != null
                    ? FaultCrossings.Find(positions, faults) : new List<FaultCrossing>();
                foreach (FaultCrossing crossing in crossings) { relevant?.Add(crossing.Fault); }
                crossingsOf.Add(crossings);
            }

            // The paths grouped by proximity: two streamlines share a bundle when they travel in the same
            // local group at every cross-section both reach, with the library's default rule. Bundles are
            // numbered from the largest down, so that a bundle's number, and the colour that follows it,
            // depends on the bundle and not on the order the bundler happened to find it in.
            StreamlineBundlingResult bundling = new StreamlineBundler().Bundle(kept.Select(k => k.Line).ToList());
            List<StreamlineBundle> bySize = bundling.Bundles
                .OrderByDescending(b => b.StreamlineIndices.Count).ThenBy(b => b.Index).ToList();
            Dictionary<int, int> rankOf = new Dictionary<int, int>();
            for (int r = 0; r < bySize.Count; r++) { rankOf[bySize[r].Index] = r; }
            TestContext.Progress.WriteLine(
                $"bundles: {bySize.Count}, sizes {string.Join(" ", bySize.Select(b => b.StreamlineIndices.Count))}");

            List<double> shorts = kept.Select(k => k.Short).OrderBy(x => x).ToList();
            List<double> longs = kept.Select(k => k.Long).OrderBy(x => x).ToList();
            if (kept.Count > 0)
            {
                TestContext.Progress.WriteLine(
                    $"{kept.Count} of {got.Streamlines.Count} reached the target in {seconds:0.0} s;"
                    + $" worst turn over 30 m stations: gentlest {shorts[0]:0.0}, median"
                    + $" {shorts[shorts.Count / 2]:0.0}, p90 {shorts[(int)(0.9 * (shorts.Count - 1))]:0.0}"
                    + $" deg/30 m; over 120 m: gentlest {longs[0]:0.0}, median {longs[longs.Count / 2]:0.0},"
                    + $" p90 {longs[(int)(0.9 * (longs.Count - 1))]:0.0} deg/30 m");
                if (faults != null)
                {
                    List<double> worst = crossingsOf.Where(c => c.Count > 0)
                        .Select(c => c.Max(x => x.Obliquity)).OrderBy(x => x).ToList();
                    TestContext.Progress.WriteLine(
                        $"fault crossings: {worst.Count} of {kept.Count} paths cross a fault"
                        + (worst.Count > 0
                           ? $"; worst crossing off square median {worst[worst.Count / 2]:0},"
                             + $" p90 {worst[(int)(0.9 * (worst.Count - 1))]:0} deg" : ""));
                }
            }

            start.GetUnitDirection(out double sn, out double se, out double sv);
            json.Append("{\"name\":\"").Append(one.Name).Append('"');
            json.Append(",\"inclination\":").Append(one.InclinationDegrees.ToString("0", Invariant));
            json.Append(",\"parent\":")
                .Append(one.ParentWell == null ? "null" : "\"" + one.ParentWell + "\"");
            json.Append(",\"excluded\":[");
            if (one.ParentWell != null && one.DropParentUncertainty)
            {
                json.Append('"').Append(one.ParentWell).Append('"');
            }
            json.Append(']');
            json.Append(",\"start\":").Append(Point(new[] { start.Position!.X!.Value,
                                                            start.Position.Y!.Value,
                                                            start.Position.Z!.Value }, origin));
            json.Append(",\"departure\":")
                .Append((System.Math.Atan2(System.Math.Sqrt(sn * sn + se * se), sv) * toDegrees)
                        .ToString("0.#", Invariant));
            json.Append(",\"launched\":").Append(got.Streamlines.Count);
            json.Append(",\"seconds\":").Append(seconds.ToString("0.#", Invariant));
            if (faults != null)
            {
                json.Append(",\"steeredBy\":[")
                    .Append(string.Join(",", chosen.Select(f => "\"" + f.Name + "\""))).Append(']');
            }
            json.Append(",\"target\":[");
            for (int c = 0; c < corners.Count; c++)
            {
                if (c > 0) { json.Append(','); }
                json.Append(Point(new[] { corners[c].X!.Value, corners[c].Y!.Value, corners[c].Z!.Value },
                                  origin));
            }
            json.Append(']');
            json.Append(",\"bundleSizes\":[")
                .Append(string.Join(",", bySize.Select(b => b.StreamlineIndices.Count))).Append(']');
            json.Append(",\"streamlines\":[");
            for (int k = 0; k < kept.Count; k++)
            {
                if (k > 0) { json.Append(','); }
                int bundle = k < bundling.BundleIndexOfStreamline.Length
                             && rankOf.TryGetValue(bundling.BundleIndexOfStreamline[k], out int rank) ? rank : -1;
                json.Append("{\"b\":").Append(bundle);
                json.Append(",\"c30\":").Append(kept[k].Short.ToString("0.##", Invariant));
                json.Append(",\"c120\":").Append(kept[k].Long.ToString("0.##", Invariant));
                json.Append(",\"length\":").Append(kept[k].Length.ToString("0", Invariant));
                json.Append(",\"arrival\":").Append(kept[k].Arrival.ToString("0.#", Invariant));
                if (faults != null)
                {
                    // each fault gone through once, at its most oblique crossing
                    json.Append(",\"faults\":[");
                    bool firstFault = true;
                    foreach (IGrouping<string, FaultCrossing> fault in crossingsOf[k].GroupBy(x => x.Fault))
                    {
                        if (!firstFault) { json.Append(','); }
                        firstFault = false;
                        json.Append("[\"").Append(fault.Key).Append("\",")
                            .Append(fault.Max(x => x.Obliquity).ToString("0.#", Invariant)).Append(']');
                    }
                    json.Append(']');
                }
                json.Append(",\"p\":[");
                // evenly spaced for the eye, with the last position kept so that every path ends on
                // the target rather than up to one spacing short of it
                List<Point3D> stations = StreamlineCurvature.Resample(kept[k].Line, ExportSpacing);
                Point3D last = kept[k].Line.Positions![kept[k].Line.Positions!.Count - 1];
                stations.Add(last);
                for (int i = 0; i < stations.Count; i++)
                {
                    if (i > 0) { json.Append(','); }
                    json.Append(Point(new[] { stations[i].X!.Value, stations[i].Y!.Value,
                                              stations[i].Z!.Value }, origin));
                }
                json.Append("]}");
            }
            json.Append(']');
            if (corridors)
            {
                AppendCorridors(json, cluster, kept.Select(k => k.Line).ToList(), bundling, rankOf,
                                faults ?? new List<FaultSurface>(), chosen, origin, relevant, trim,
                                realizationsPerCase);
            }
            json.Append('}');
        }

        private static void AppendCorridors(StringBuilder json, Cluster cluster, List<Streamline> lines,
                                            StreamlineBundlingResult bundling, Dictionary<int, int> rankOf,
                                            IReadOnlyList<FaultSurface> faults, List<FaultSurface> chosen,
                                            double[] origin, HashSet<string>? relevant, bool trim = true,
                                            int realizationsPerCase = 0)
        {
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            StreamlineListSource source = new StreamlineListSource(lines);
            List<IReadOnlyList<int>> asIndices = bundling.Bundles
                .Select(b => (IReadOnlyList<int>)b.StreamlineIndices).ToList();
            StreamlineFactorySet set = new StreamlineFactorySetBuilder().Build(source, asIndices, cluster.Field);
            List<FaultTrimOutcome> trims = new List<FaultTrimOutcome>();
            for (int f = 0; f < set.Factories.Count; f++)
            {
                if (!trim)
                {
                    // the fault post-processing left out: an untouched outcome, nothing pulled back
                    trims.Add(new FaultTrimOutcome());
                    continue;
                }
                List<Streamline> held = set.Members[f].Select(m => lines[m]).ToList();
                trims.Add(FaultTrim.Apply(set.Factories[f], chosen, held, FaultOverlapLimit));
            }
            double totalWeight = set.Factories.Sum(x => (double)System.Math.Max(1, x.SourceStreamlineCount));
            double seconds = watch.Elapsed.TotalSeconds;
            foreach (StreamlineMetaFactory route in set.GetRoutes())
            {
                TestContext.Progress.WriteLine(
                    $"  route {route.Route}: {route.Corridors.Count} corridors,"
                    + $" {route.Corridors.Sum(x => x.SourceStreamlineCount)} streamlines behind them,"
                    + $" roomiest {route.Corridors.Max(x => x.LeastRoom):0.0} m");
            }
            TestContext.Progress.WriteLine(
                $"corridors: {set.Factories.Count} from {bundling.Bundles.Count} bundles,"
                + $" {set.SplitCount} splits, {set.Refused.Count} bundles too small for a factory,"
                + $" {set.Tolerance?.GroupCount ?? 0} routes, {trims.Count(t => t.Changed)} pulled back"
                + $" from a fault, in {seconds:0.0} s");

            const double toDegreesPerStation = 180.0 / System.Math.PI * StreamlineCurvature.StandardStation;
            Random random = new Random(20261123);
            json.Append(",\"corridorSeconds\":").Append(seconds.ToString("0.#", Invariant));
            json.Append(",\"refusedBundles\":").Append(set.Refused.Count);
            json.Append(",\"corridors\":[");
            for (int f = 0; f < set.Factories.Count; f++)
            {
                StreamlineBundleFactory factory = set.Factories[f];
                // the bundle a corridor came from: a split leaves every part in its parent bundle, so the
                // members agree; the most common is taken all the same
                int bundle = set.Members[f]
                    .Where(m => m < bundling.BundleIndexOfStreamline.Length)
                    .Select(m => rankOf.TryGetValue(bundling.BundleIndexOfStreamline[m], out int r) ? r : -1)
                    .GroupBy(r => r).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault(-1);
                List<FaultCrossing> crossings = FaultCrossings.FindThroughTube(factory, faults);
                foreach (FaultCrossing crossing in crossings) { relevant?.Add(crossing.Fault); }
                if (f > 0) { json.Append(','); }
                json.Append("{\"bundle\":").Append(bundle);
                json.Append(",\"members\":").Append(set.Members[f].Count);
                json.Append(",\"weight\":").Append(System.Math.Max(1, factory.SourceStreamlineCount));
                json.Append(",\"route\":").Append(set.Tolerance != null && f < set.Tolerance.Group.Length
                                                       ? set.Tolerance.Group[f] : 0);
                json.Append(",\"room\":").Append(factory.LeastRoom.ToString("0.##", Invariant));
                json.Append(",\"c30\":").Append((factory.MedianCurvature * toDegreesPerStation).ToString("0.##", Invariant));
                json.Append(",\"c120\":").Append((factory.MedianCurvatureLong * toDegreesPerStation).ToString("0.##", Invariant));
                json.Append(",\"trimLoss\":").Append((100.0 * trims[f].AreaFractionLost).ToString("0.#", Invariant));
                json.Append(",\"trimmed\":[")
                    .Append(string.Join(",", trims[f].Trimmed.Select(n => "\"" + n + "\""))).Append(']');
                json.Append(",\"faults\":[");
                bool firstFault = true;
                foreach (IGrouping<string, FaultCrossing> fault in crossings.GroupBy(x => x.Fault))
                {
                    if (!firstFault) { json.Append(','); }
                    firstFault = false;
                    json.Append("[\"").Append(fault.Key).Append("\",")
                        .Append(fault.Max(x => x.Obliquity).ToString("0.#", Invariant)).Append(']');
                }
                json.Append(']');

                // the median, with the shared head in front so that it starts where the well does
                List<Point3D> spine = new List<Point3D>(factory.SharedHead);
                spine.AddRange(factory.GetMedianCurve().Positions!);
                List<Point3D> medianStations = StreamlineCurvature.Resample(new Streamline(spine), ExportSpacing);
                medianStations.Add(spine[spine.Count - 1]);
                json.Append(",\"median\":[");
                for (int i = 0; i < medianStations.Count; i++)
                {
                    if (i > 0) { json.Append(','); }
                    json.Append(Point(new[] { medianStations[i].X!.Value, medianStations[i].Y!.Value,
                                              medianStations[i].Z!.Value }, origin));
                }
                json.Append(']');

                // the outline of every few cross-sections, each as the boundary at the same normalised
                // directions, so that consecutive rings can be joined point to point into the corridor's skin
                json.Append(",\"rings\":[");
                bool firstRing = true;
                for (int at = 0; at < factory.Stations.Count; at += CorridorOutlineStride)
                {
                    AppendRing(json, factory.Stations[at], origin, ref firstRing);
                }
                if ((factory.Stations.Count - 1) % CorridorOutlineStride != 0)
                {
                    AppendRing(json, factory.Stations[factory.Stations.Count - 1], origin, ref firstRing);
                }
                json.Append(']');

                json.Append(",\"draws\":[");
                int drawn = 0;
                // with realizations asked for, as many from this corridor as its share of the flow gives it
                int draws = realizationsPerCase > 0
                    ? System.Math.Max(1, (int)System.Math.Round(realizationsPerCase
                                                                * System.Math.Max(1, factory.SourceStreamlineCount)
                                                                / totalWeight))
                    : CorridorDraws;
                for (int d = 0; d < draws; d++)
                {
                    Streamline? one = factory.Draw(random);
                    if (one == null || one.Count < 2) { continue; }
                    List<Point3D> stations = StreamlineCurvature.Resample(one, 2 * ExportSpacing);
                    stations.Add(one.Positions![one.Positions!.Count - 1]);
                    if (drawn++ > 0) { json.Append(','); }
                    json.Append('[');
                    for (int i = 0; i < stations.Count; i++)
                    {
                        if (i > 0) { json.Append(','); }
                        json.Append(Point(new[] { stations[i].X!.Value, stations[i].Y!.Value,
                                                  stations[i].Z!.Value }, origin));
                    }
                    json.Append(']');
                }
                json.Append("]}");
            }
            json.Append(']');
        }

        private static void AppendRing(StringBuilder json, CrossSectionStation station, double[] origin,
                                       ref bool first)
        {
            if (station.Polygon == null) { return; }
            int sectors = station.Polygon.DirectionCount;
            List<string> points = new List<string>();
            for (int k = 0; k < sectors; k++)
            {
                Point3D? at = station.GetPosition(1.0, 2.0 * System.Math.PI * (k + 0.5) / sectors);
                if (at == null) { return; }
                points.Add(Point(new[] { at.X!.Value, at.Y!.Value, at.Z!.Value }, origin));
            }
            if (!first) { json.Append(','); }
            first = false;
            json.Append('[').Append(string.Join(",", points)).Append(']');
        }
    }
}

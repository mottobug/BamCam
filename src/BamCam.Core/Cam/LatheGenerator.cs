using BamCam.Core.Geometry;
using BamCam.Core.Localization;

namespace BamCam.Core.Cam;

/// <summary>
/// Toolpaths of a lathe (turning) operation, following CamBam's output (verified against G-code of lathe-test.cb).
/// <para>
/// The drawing shows the part profile on one side of the spindle axis, which runs through the machining origin
/// parallel to drawing X. Computation happens in lathe coordinates: Z along the axis (drawing X - origin X) and
/// X as radius. The tool nose centre keeps nose radius + Roughing Clearance away from the material (the region
/// between axis and profile, closed down to the axis at both profile ends); the output point is the virtual tool
/// tip, one nose radius from the centre against X and against the cutting direction.
/// </para>
/// <para>
/// Roughing: tip levels every Depth Increment below Stock Surface down to the axis; each level is cut where the
/// centre stays outside the material, from the stock end (plus one nose radius) towards the profile start, with
/// a radial plunge and a 45° lead out. Then (and for finishing only) one pass along the contour.
/// </para>
/// Moves are stored in drawing coordinates (Z = 0); the post processor maps them to lathe X/Z.
/// </summary>
internal static class LatheGenerator
{
    public static void Generate(GenContext ctx, LatheOp op, Toolpath tp)
    {
        var sources = ctx.SourcePaths().Select(s => s.Path).Where(p => p.Count >= 2).ToList();
        if (sources.Count == 0) return;
        var origin = ctx.Part?.MachiningOrigin.Point?.XY ?? ctx.Doc.Machining.MachiningOrigin.Point?.XY ?? Point2.Zero;
        var r = ctx.ToolRadius;
        var clearance = Math.Max(0, op.RoughingClearance.Value);
        var leadOut = Math.Max(0, op.LatheLeadOutLength.Value) * Math.Sqrt(2);
        var dir = op.LatheCutDirection.Value == LatheCutDirection.RightHand ? -1.0 : 1.0; // cutting direction along Z
        var roughing = op.RoughingFinishing.Value == RoughingFinishing.Roughing;
        var increment = op.DepthIncrement.Value;
        // Rapid approach ends this far above the cutting height: Depth Increment + 0.1 (CamBam reference output,
        // roughing with increment 0.25 → 0.35, finishing with 0.4 → 0.5).
        var approach = Math.Max(0, increment) + 0.1;
        var stock = ctx.Stock;
        var bore = op.TurningSide.Value == TurningSide.Internal;

        foreach (var source in sources)
        {
            var side = source.Flatten(ToolpathGenerator.ChordTolerance).Average(p => p.Y - origin.Y) < 0 ? -1.0 : 1.0;
            var mirror = Matrix4.Translation(-origin.X, -origin.Y, 0) * Matrix4.Scale(1, side, 1);
            var profile = source.Transformed(mirror);
            // Internal turning works in a frame mirrored at the largest profile radius k (x' = k - x): the material
            // between bore wall and k then lies between the profile and the "axis" x' = 0, as in external turning,
            // and the tool tip is on the outward side of the nose.
            var k = bore ? profile.Flatten(ToolpathGenerator.ChordTolerance).Max(p => p.Y) : 0;
            if (bore) profile = profile.Transformed(Matrix4.Scale(1, -1, 1) * Matrix4.Translation(0, k, 0));
            // Face turning works in a frame with Z and X swapped, measured from the deepest point of the profile
            // (z' = x, x' = z - back): the face contour then is a longitudinal one, the material between it and x' = 0,
            // the passes run along z' (across the face) and step down in x' (into the part).
            var face = op.TurningDirection.Value == TurningDirection.Face;
            if (face && bore)
            {
                tp.Warnings.Add(Tr.F("{0}: face turning works on the outside only (Turning Side External).", op.Name));
                continue;
            }
            var back = face ? profile.Flatten(ToolpathGenerator.ChordTolerance).Min(p => p.X) : 0;
            if (face) profile = profile.Transformed(Matrix4.Translation(-back, 0, 0) * Swap);
            Point3 ToDrawing(double z, double x) => face
                ? new(origin.X + x + back, origin.Y + z * side, 0)
                : new(origin.X + z, origin.Y + (bore ? k - x : x) * side, 0);
            // Face: the front of the stock (else of the profile), and the clearance as far in front of it as the
            // Clearance Plane is outside the stock surface (at least 1). The stock of a turned part is given in lathe
            // coordinates, from the machining origin.
            var front = (stock.IsEmpty ? profile.Flatten(ToolpathGenerator.ChordTolerance).Max(p => p.Y) + back : stock.PMax.X) - back;
            var stockSurface = face ? front : bore ? k - ctx.StockSurface : ctx.StockSurface;
            // Inside a bore the clearance radius lies below the stock surface (ctx.Clearance is raised above it).
            var clearanceX = face ? front + Math.Max(ctx.Clearance - ctx.StockSurface, 1)
                : bore ? k - op.ClearancePlane.Value : ctx.Clearance;
            if (bore && (ctx.StockSurface >= k || op.ClearancePlane.Value >= ctx.StockSurface))
                tp.Warnings.Add(Tr.F("{0}: internal turning needs Stock Surface (radius of the pre-drilled hole) below the bore and Clearance Plane below Stock Surface.", op.Name));

            var d = r + clearance;
            var outline = Outline(profile, d);
            var contour = outline == null ? null : CenterContour(profile, outline, d);
            if (outline == null || contour == null)
            {
                tp.Warnings.Add(Tr.F("{0}: the profile could not be offset for the tool.", op.Name));
                continue;
            }
            // With an insert shape the whole insert has to stay out of the part, not only its nose: where the nose path
            // would take the insert into the part, the insert rides along the edge of the area it must keep out of,
            // and material is left there.
            Path2? blocked = null;
            if (LatheInsert.Outline(ctx.LibraryTool, r, leftHand: dir > 0) is { } insert)
            {
                var grown = clearance > 1e-9
                    ? Polygons.Offset([insert], clearance).OrderByDescending(p => Math.Abs(p.SignedArea())).First()
                    : insert;
                blocked = InsertOutline(profile, grown);
                var gouges = Collisions(contour, blocked);
                if (blocked != null && gouges.Count > 0)
                {
                    if (CenterContour(profile, blocked, d, analytic: false) is { } riding) contour = riding;
                    var tool = ctx.LibraryTool!;
                    foreach (var (z0, z1) in gouges)
                        // Face turning: the frame's Z is the radius.
                        tp.Warnings.Add(Tr.F(face
                                ? "{0}: the insert ({1}, approach angle {2}°, down at most {3}°) cannot follow the profile between radius {4} and radius {5}; material is left there."
                                : "{0}: the insert ({1}, approach angle {2}°, down at most {3}°) cannot follow the profile between Z {4} and Z {5}; material is left there.",
                            op.Name, tool.InsertShape, tool.ApproachAngle.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture),
                            LatheInsert.MaxPlungeAngle(tool).ToString("0.#", System.Globalization.CultureInfo.CurrentCulture),
                            z0.ToString("0.###", System.Globalization.CultureInfo.CurrentCulture), z1.ToString("0.###", System.Globalization.CultureInfo.CurrentCulture)));
                    if (op.NoseCompensation.Value == NoseCompensation.Machine)
                        tp.Warnings.Add(Tr.F("{0}: with the machine's nose radius compensation the control follows the profile and the insert would cut into it there. Use Nose Compensation Computed.", op.Name));
                }
            }
            if (dir > 0) contour = contour.Reversed();

            // Arcs turn round where the frame is mirrored against the drawing (below the axis, in a bore, on the face).
            var moves = new LatheMoves(tp, ToDrawing, clearanceX, ctx.PlungeFeed, ctx.CutFeed, r, dir, (bore ^ face) ? -side : side);
            if (roughing && increment > 0)
            {
                var pts = profile.Flatten(ToolpathGenerator.ChordTolerance);
                var zMin = pts.Min(p => p.X);
                // Face: across from the outside of the stock (its radius).
                var zMax = (face ? ctx.StockSurface : stock.IsEmpty ? pts.Max(p => p.X) + d : stock.PMax.X) + r;
                var ring = blocked ?? ExactOutline(profile, outline, d);
                // The end face made by a facing operation before: below the radius of the profile there, the passes from the
                // stock end would only take off what is gone already.
                var faced = face ? null : FacedEnd.Before(ctx.Doc, op);
                tp.FacedEnd = faced;
                var endZ = pts.Max(p => p.X);
                var endX = pts.Where(p => p.X > endZ - 1e-3).Max(p => p.Y);
                bool Gone(double tip)
                {
                    if (faced is not { } f || f.Z > endZ + clearance + 0.01 || tip > endX + clearance - 1e-9) return false;
                    // The radii that the pass would take off.
                    var (inner, outer) = bore ? (k - tip - increment, k - Math.Max(0, tip)) : (Math.Max(0, tip), tip + increment);
                    return inner > f.InnerRadius - 1e-6 && outer < f.OuterRadius + 1e-6;
                }
                for (var tip = stockSurface - increment; tip + r > 1e-9; tip -= increment)
                {
                    foreach (var (from, to) in FreeIntervals(ring, tip + r, zMin, zMax, dir))
                    {
                        if (Math.Max(from, to) > zMax - 1e-9 && Gone(tip)) continue;
                        moves.StraightPass(from, to, tip, approach, leadOut);
                    }
                }
            }
            if (op.NoseCompensation.Value == NoseCompensation.Machine)
            {
                // The control offsets the part contour (plus clearance) by the nose radius of its tool table.
                var programmed = clearance > 1e-9 ? CenterContour(profile, Outline(profile, clearance)!, clearance) : ByDecreasingZ(profile);
                if (programmed == null)
                {
                    tp.Warnings.Add(Tr.F("{0}: the profile could not be offset for the tool.", op.Name));
                    continue;
                }
                if (dir > 0) programmed = programmed.Reversed();
                // External turning towards the chuck (right hand) has the tool on the right of the path: G42; boring
                // towards the chuck G41; facing towards the axis (right hand) G41, the frame being mirrored.
                var right = (dir < 0) ^ bore ^ face;
                moves.CompensatedContourPass(contour, programmed, right ? CutterSide.Right : CutterSide.Left, approach, leadOut);
            }
            else
            {
                moves.ContourPass(contour, approach, leadOut);
            }
        }
    }

    /// <summary>Swaps Z and X (lathe coordinates): the frame of face turning, and back.</summary>
    internal static readonly Matrix4 Swap = Matrix4.Mirror(Point2.Zero, new Point2(1, 1));

    /// <summary>The profile itself, ordered by decreasing Z like <see cref="CenterContour"/>.</summary>
    private static Path2 ByDecreasingZ(Path2 profile)
    {
        var pts = profile.Flatten(ToolpathGenerator.ChordTolerance);
        return pts[^1].X >= pts[0].X ? profile.Reversed() : profile;
    }

    /// <summary>Material region (profile closed to the axis) grown by <paramref name="d"/>: where the nose centre must not go.</summary>
    internal static Path2? Outline(Path2 profile, double d)
    {
        var start = profile.Vertices[0].Point;
        var end = profile.Vertices[^1].Point;
        var region = new List<Vertex>(profile.Vertices.Take(profile.Count - 1))
        {
            new(end), new(end with { Y = 0 }), new(start with { Y = 0 }),
        };
        var grown = Polygons.Offset([new Path2(region, true)], Math.Max(d, 1e-6));
        return grown.OrderByDescending(p => Math.Abs(p.SignedArea())).FirstOrDefault();
    }

    /// <summary>
    /// Where the nose centre must not go so that the whole insert (<paramref name="insert"/>, around the nose centre)
    /// stays out of the material: the material region (profile closed to the axis) grown by the mirrored insert.
    /// </summary>
    internal static Path2? InsertOutline(Path2 profile, Path2 insert)
    {
        var start = profile.Vertices[0].Point;
        var end = profile.Vertices[^1].Point;
        var region = new Path2(new List<Vertex>(profile.Vertices.Take(profile.Count - 1))
            { new(end), new(end with { Y = 0 }), new(start with { Y = 0 }) }, true);
        var mirrored = insert.Transformed(Matrix4.Scale(-1, -1, 1));
        return Polygons.MinkowskiSum(mirrored, region, closed: true, ToolpathGenerator.ChordTolerance)
            .OrderByDescending(p => Math.Abs(p.SignedArea())).FirstOrDefault();
    }

    /// <summary>Z ranges where the nose centre path lies inside the blocked area (the insert would cut into the part).</summary>
    internal static List<(double Z0, double Z1)> Collisions(Path2 contour, Path2? blocked)
    {
        var result = new List<(double, double)>();
        if (blocked == null) return result;
        (double Lo, double Hi)? run = null;
        foreach (var p in contour.Flatten(0.005))
        {
            var inside = blocked.Contains(p) && blocked.DistanceTo(p) > 0.002;
            if (inside) run = run is { } r ? (Math.Min(r.Lo, p.X), Math.Max(r.Hi, p.X)) : (p.X, p.X);
            else if (run is { } done)
            {
                result.Add(done);
                run = null;
            }
        }
        if (run is { } last) result.Add(last);
        return result.Select(r => (Math.Round(r.Item1, 3), Math.Round(r.Item2, 3))).ToList();
    }

    /// <summary>The grown outline with exact arcs and lines (for exact pass end points).</summary>
    internal static Path2 ExactOutline(Path2 profile, Path2 outline, double d)
    {
        var start = profile.Vertices[0].Point;
        var end = profile.Vertices[^1].Point;
        var region = new Path2(new List<Vertex>(profile.Vertices.Take(profile.Count - 1))
            { new(end), new(end with { Y = 0 }), new(start with { Y = 0 }) }, true);
        var ring = outline.Flatten(ToolpathGenerator.ChordTolerance);
        var fitted = ArcFitter.Fit(Path2.FromPoints(Densify([.. ring, ring[0]], 0.25).SkipLast(1), true), 0.001);
        return OffsetSnapper.Snap(fitted, [region], d, 0.005);
    }

    /// <summary>
    /// Nose centre path along the profile (lathe coordinates Z, X), ordered by decreasing Z: the part of the grown
    /// outline between the profile end points, each moved by <paramref name="d"/> perpendicular to the profile.
    /// Arcs and lines are snapped to the exact offset geometry.
    /// </summary>
    internal static Path2? CenterContour(Path2 profile, Path2 outline, double d, bool analytic = true)
    {
        var pts = profile.Flatten(ToolpathGenerator.ChordTolerance);
        if (pts.Count < 2) return null;
        // The profile may be drawn in either direction; the outer side is away from the axis.
        var increasing = pts[^1].X >= pts[0].X;
        // Exact offset where possible (tiny corner arcs exactly like CamBam), the polygon offset otherwise.
        if (analytic && AnalyticOffset(profile, d) is { } exact) return increasing ? exact.Reversed() : exact;
        Point2 Normal(Point2 a, Point2 b)
        {
            var t = (b - a).Normalized();
            return increasing ? new Point2(-t.Y, t.X) : new Point2(t.Y, -t.X);
        }
        var startOffset = pts[0] + Normal(pts[0], pts[1]) * d;
        var endOffset = pts[^1] + Normal(pts[^2], pts[^1]) * d;
        var right = increasing ? endOffset : startOffset; // larger Z
        var left = increasing ? startOffset : endOffset;

        var ring = outline.Flatten(ToolpathGenerator.ChordTolerance);
        if (Path2.FromPoints(ring, true).IsClockwise) ring.Reverse();
        var n = ring.Count;
        int Nearest(Point2 q) => Enumerable.Range(0, n).OrderBy(i => Point2.Distance(ring[i], q)).First();
        var i0 = Nearest(right);
        var i1 = Nearest(left);
        // Counter-clockwise in (Z right, X up): from the right end the ring runs over the top to the left end.
        var chain = new List<Point2> { right };
        for (var i = (i0 + 1) % n; i != i1; i = (i + 1) % n) chain.Add(ring[i]);
        chain.Add(left);
        chain = chain.Where((p, k) => k == 0 || !p.AlmostEquals(chain[k - 1], 1e-9)).ToList();
        if (chain.Count < 2) return null;

        var fitted = ArcFitter.Fit(Path2.FromPoints(Densify(chain, 0.25), false), 0.001);
        return MergeLines(OffsetSnapper.Snap(fitted, [profile], d, 0.005), 1e-4);
    }

    /// <summary>
    /// Stretches of the horizontal line X = <paramref name="centerX"/> outside the outline (where the nose centre can
    /// cut), limited to [zMin, zMax], as (start Z, end Z) in cutting direction, starting at the stock end.
    /// </summary>
    internal static List<(double From, double To)> FreeIntervals(Path2 outline, double centerX, double zMin, double zMax, double dir)
    {
        // Inside/outside from the flattened outline (half-open rule: robust where the line meets a vertex),
        // positions then refined on the exact lines and arcs (exact pass ends).
        var ring = outline.Flatten(ToolpathGenerator.ChordTolerance);
        var exact = ExactCrossings(outline, centerX);
        var crossings = new List<double>();
        for (var i = 0; i < ring.Count; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % ring.Count];
            if ((a.Y > centerX) == (b.Y > centerX)) continue;
            var z = a.X + (b.X - a.X) * (centerX - a.Y) / (b.Y - a.Y);
            var nearest = exact.Count == 0 ? z : exact.MinBy(e => Math.Abs(e - z));
            crossings.Add(Math.Abs(nearest - z) < 0.01 ? nearest : z);
        }
        crossings.Sort();
        // Inside the outline between pairs of crossings; outside before the first and after the last.
        var free = new List<(double Lo, double Hi)>();
        var lo = double.NegativeInfinity;
        for (var k = 0; k + 1 < crossings.Count; k += 2)
        {
            free.Add((lo, crossings[k]));
            lo = crossings[k + 1];
        }
        free.Add((lo, double.PositiveInfinity));
        var result = new List<(double, double)>();
        foreach (var (a, b) in free)
        {
            var from = Math.Max(a, zMin);
            var to = Math.Min(b, zMax);
            if (to - from < 1e-6) continue;
            result.Add(dir < 0 ? (to, from) : (from, to));
        }
        return dir < 0 ? result.OrderByDescending(p => p.Item1).ToList() : result.OrderBy(p => p.Item1).ToList();
    }

    /// <summary>One element of an analytic offset: a line or an arc (centre, direction).</summary>
    private sealed class OffsetElement
    {
        public Point2 Start;
        public Point2 End;
        public bool IsArc;
        public Point2 Center;
        public bool Ccw;

        public double Radius => Point2.Distance(Start, Center);

        /// <summary>Unit tangent in travel direction at a point of the element.</summary>
        public Point2 Tangent(Point2 at)
        {
            if (!IsArc) return (End - Start).Normalized();
            var r = (at - Center).Normalized();
            return Ccw ? new Point2(-r.Y, r.X) : new Point2(r.Y, -r.X);
        }
    }

    /// <summary>
    /// Exact offset of an open profile by <paramref name="d"/> to its outer side (away from the axis): segments moved
    /// in parallel, arcs around convex corners, intersections at concave corners. Returns null when an element
    /// collapses or the result comes closer than <paramref name="d"/> to the profile (narrow grooves), so that the
    /// caller can fall back to the polygon offset.
    /// </summary>
    internal static Path2? AnalyticOffset(Path2 profile, double d)
    {
        var segs = profile.Segments().Where(s => !s.Start.XY.AlmostEquals(s.End.XY, 1e-9)).ToList();
        if (segs.Count == 0) return null;
        var pts = profile.Flatten(ToolpathGenerator.ChordTolerance);
        // Outer side: left of the travel direction when the profile is drawn with increasing Z, right otherwise.
        var left = pts[^1].X >= pts[0].X ? 1.0 : -1.0;
        Point2 Outward(Point2 t) => left > 0 ? new Point2(-t.Y, t.X) : new Point2(t.Y, -t.X);

        var elements = new List<OffsetElement>();
        foreach (var s in segs)
        {
            var a = s.Start.XY;
            var b = s.End.XY;
            if (!s.IsArc)
            {
                var n = Outward((b - a).Normalized()) * d;
                elements.Add(new OffsetElement { Start = a + n, End = b + n });
                continue;
            }
            var arc = s.ToArc();
            var ccw = arc.Sweep > 0;
            // Outer side away from the centre: the radius grows, otherwise it shrinks.
            var away = Point2.Dot(Outward(new OffsetElement { Start = a, End = b, IsArc = true, Center = arc.Center, Ccw = ccw }.Tangent(a)), a - arc.Center) > 0;
            var radius = arc.Radius + (away ? d : -d);
            if (radius <= 1e-9) return null;
            elements.Add(new OffsetElement
            {
                IsArc = true, Center = arc.Center, Ccw = ccw,
                Start = arc.Center + (a - arc.Center).Normalized() * radius,
                End = arc.Center + (b - arc.Center).Normalized() * radius,
            });
        }

        var result = new List<OffsetElement> { elements[0] };
        for (var i = 1; i < elements.Count; i++)
        {
            var prev = result[^1];
            var next = elements[i];
            var corner = segs[i].Start.XY;
            if (prev.End.AlmostEquals(next.Start, 1e-9))
            {
                result.Add(next);
                continue;
            }
            var turn = Point2.Cross(prev.Tangent(prev.End), next.Tangent(next.Start));
            if (turn * left < 0)
            {
                // Convex corner (turning away from the outer side): round it with the offset distance.
                result.Add(new OffsetElement { IsArc = true, Center = corner, Ccw = left < 0, Start = prev.End, End = next.Start });
                result.Add(next);
            }
            else
            {
                // Concave corner: both elements end at their intersection next to the corner.
                if (Intersect(prev, next, corner) is not { } x) return null;
                prev.End = x;
                next.Start = x;
                result.Add(next);
            }
        }

        var vertices = new List<Vertex>();
        foreach (var e in result)
        {
            var bulge = 0.0;
            if (e.IsArc)
            {
                var a0 = (e.Start - e.Center).Angle;
                var a1 = (e.End - e.Center).Angle;
                var sweep = e.Ccw ? Angles.Normalize(a1 - a0) : -Angles.Normalize(a0 - a1);
                bulge = Math.Tan(sweep / 4);
            }
            vertices.Add(new Vertex(e.Start.ToPoint3(), bulge));
        }
        vertices.Add(new Vertex(result[^1].End.ToPoint3()));
        var path = new Path2(vertices, false);

        // Valid only if the tool never comes closer than d to the profile (no self-overlapping offset).
        foreach (var p in path.Flatten(0.001))
            if (profile.DistanceTo(p) < d - 1e-6) return null;
        return path;
    }

    private static Point2? Intersect(OffsetElement a, OffsetElement b, Point2 near)
    {
        var candidates = new List<Point2>();
        if (!a.IsArc && !b.IsArc)
        {
            var da = a.End - a.Start;
            var db = b.End - b.Start;
            var den = Point2.Cross(da, db);
            if (Math.Abs(den) < 1e-15) return null;
            candidates.Add(a.Start + da * (Point2.Cross(b.Start - a.Start, db) / den));
        }
        else if (a.IsArc && b.IsArc)
        {
            candidates.AddRange(CircleCircle(a.Center, a.Radius, b.Center, b.Radius));
        }
        else
        {
            var line = a.IsArc ? b : a;
            var circle = a.IsArc ? a : b;
            candidates.AddRange(LineCircle(line.Start, line.End, circle.Center, circle.Radius));
        }
        return candidates.Count == 0 ? null : candidates.OrderBy(c => Point2.Distance(c, near)).First();
    }

    private static IEnumerable<Point2> LineCircle(Point2 p, Point2 q, Point2 c, double r)
    {
        var d = (q - p).Normalized();
        var f = p - c;
        var b = Point2.Dot(f, d);
        var disc = b * b - (f.LengthSquared - r * r);
        if (disc < 0) yield break;
        var s = Math.Sqrt(disc);
        yield return p + d * (-b - s);
        yield return p + d * (-b + s);
    }

    private static IEnumerable<Point2> CircleCircle(Point2 c0, double r0, Point2 c1, double r1)
    {
        var dist = Point2.Distance(c0, c1);
        if (dist < 1e-12 || dist > r0 + r1 || dist < Math.Abs(r0 - r1)) yield break;
        var a = (r0 * r0 - r1 * r1 + dist * dist) / (2 * dist);
        var h = Math.Sqrt(Math.Max(0, r0 * r0 - a * a));
        var u = (c1 - c0) / dist;
        var m = c0 + u * a;
        yield return m + new Point2(-u.Y, u.X) * h;
        yield return m - new Point2(-u.Y, u.X) * h;
    }

    /// <summary>All intersections of the line X = <paramref name="centerX"/> with the exact outline elements (Z values).</summary>
    private static List<double> ExactCrossings(Path2 outline, double centerX)
    {
        var result = new List<double>();
        foreach (var s in outline.Segments())
        {
            var a = s.Start.XY;
            var b = s.End.XY;
            if (!s.IsArc)
            {
                if (Math.Abs(b.Y - a.Y) > 1e-15 && (a.Y - centerX) * (b.Y - centerX) <= 0)
                    result.Add(a.X + (b.X - a.X) * (centerX - a.Y) / (b.Y - a.Y));
                continue;
            }
            var arc = s.ToArc();
            var dy = centerX - arc.Center.Y;
            if (Math.Abs(dy) > arc.Radius) continue;
            var dz = Math.Sqrt(Math.Max(0, arc.Radius * arc.Radius - dy * dy));
            foreach (var z in new[] { arc.Center.X - dz, arc.Center.X + dz })
            {
                var p = new Point2(z, centerX);
                if (arc.ContainsAngle((p - arc.Center).Angle) || p.AlmostEquals(a, 1e-9) || p.AlmostEquals(b, 1e-9)) result.Add(z);
            }
        }
        return result;
    }
    /// <summary>Inserts points so that no segment is longer than <paramref name="maxLength"/>.</summary>
    internal static List<Point2> Densify(List<Point2> pts, double maxLength)
    {
        var result = new List<Point2> { pts[0] };
        for (var i = 1; i < pts.Count; i++)
        {
            var a = pts[i - 1];
            var b = pts[i];
            var n = (int)Math.Ceiling(Point2.Distance(a, b) / maxLength);
            for (var k = 1; k < n; k++) result.Add(Point2.Lerp(a, b, (double)k / n));
            result.Add(b);
        }
        return result;
    }

    /// <summary>Joins consecutive straight segments whose inner points lie within <paramref name="tol"/> of one line.</summary>
    internal static Path2 MergeLines(Path2 path, double tol)
    {
        var v = path.Vertices;
        var result = new List<Vertex> { v[0] };
        var i = 0;
        while (i < v.Count - 1)
        {
            if (Math.Abs(v[i].Bulge) > 1e-12)
            {
                result.Add(v[i + 1]);
                i++;
                continue;
            }
            var j = i + 1;
            while (j + 1 < v.Count && Math.Abs(v[j].Bulge) < 1e-12)
            {
                var a = v[i].Point.XY;
                var c = v[j + 1].Point.XY;
                var ok = true;
                for (var k = i + 1; k <= j && ok; k++) ok = Path2.DistanceToSegment(v[k].Point.XY, a, c) <= tol;
                if (!ok) break;
                j++;
            }
            result.Add(v[j]);
            i = j;
        }
        return new Path2(result, false);
    }

    /// <summary>Move output: nose centre positions in lathe coordinates, written as tool tip in drawing coordinates.</summary>
    private sealed class LatheMoves(Toolpath tp, Func<double, double, Point3> toDrawing, double clearanceX, double plungeFeed,
        double cutFeed, double noseRadius, double dir, double side)
    {
        private (double Z, double X)? _tip;

        // Virtual tool tip: one nose radius below the centre and ahead of it in cutting direction.
        private double TipZ(double centerZ) => centerZ + dir * noseRadius;

        private void Rapid(double z, double x)
        {
            if (_tip is { } p && Math.Abs(p.Z - z) < 1e-9 && Math.Abs(p.X - x) < 1e-9) return;
            tp.Add(Move.Rapid(toDrawing(z, x)));
            _tip = (z, x);
        }

        private void Feed(double z, double x, double feed)
        {
            if (_tip is { } p && Math.Abs(p.Z - z) < 1e-9 && Math.Abs(p.X - x) < 1e-9) return;
            tp.Add(Move.Line(toDrawing(z, x), feed));
            _tip = (z, x);
        }

        /// <summary>Radial retract, travel along Z, rapid down to just above the cut, then plunge.</summary>
        private void Approach(double z, double x, double approach)
        {
            if (_tip is { } p && p.X < clearanceX) Rapid(p.Z, clearanceX);
            Rapid(z, clearanceX);
            Rapid(z, Math.Min(clearanceX, x + approach));
            Feed(z, x, plungeFeed);
        }

        private void LeadOut(double leadOut)
        {
            if (leadOut <= 0 || _tip is not { } p) return;
            Feed(p.Z - dir * leadOut, p.X + leadOut, cutFeed);
        }

        public void StraightPass(double fromCenterZ, double toCenterZ, double tipX, double approach, double leadOut)
        {
            Approach(TipZ(fromCenterZ), tipX, approach);
            Feed(TipZ(toCenterZ), tipX, cutFeed);
            LeadOut(leadOut);
        }

        public void ContourPass(Path2 contour, double approach, double leadOut)
        {
            var first = contour.Vertices[0].Point;
            Approach(TipZ(first.X), first.Y - noseRadius, approach);
            AlongContour(contour);
            LeadOut(leadOut);
        }

        /// <summary>Contour segments as tool tip moves; <paramref name="shift"/> false = the points themselves.</summary>
        private void AlongContour(Path2 contour, bool shift = true, List<Move>? into = null)
        {
            (double Z, double X) Tip(double cz, double cx) => shift ? (TipZ(cz), cx - noseRadius) : (cz, cx);
            foreach (var s in contour.Segments())
            {
                var tip = Tip(s.End.X, s.End.Y);
                var end = toDrawing(tip.Z, tip.X);
                Move move;
                if (s.IsArc)
                {
                    var arc = s.ToArc();
                    var c = Tip(arc.Center.X, arc.Center.Y);
                    // Mapping to the drawing mirrors the lathe view when the profile lies below the axis.
                    move = Move.Arc(end, toDrawing(c.Z, c.X).XY, arc.IsClockwise ^ (side < 0), cutFeed);
                }
                else
                {
                    move = Move.Line(end, cutFeed);
                }
                if (into != null)
                {
                    into.Add(move);
                    continue;
                }
                tp.Add(move);
                _tip = tip;
            }
        }

        /// <summary>
        /// Contour pass for the machine's nose radius compensation: rapid to a point in front of the contour start (at
        /// least two nose radii against the cutting direction), compensation on, an axial start-up move onto the
        /// contour, the cut (computed tip moves for display, <paramref name="programmed"/> part contour for the G-code),
        /// lead out, compensation off with the radial retract.
        /// </summary>
        public void CompensatedContourPass(Path2 contour, Path2 programmed, CutterSide comp, double approach, double leadOut)
        {
            var first = contour.Vertices[0].Point;
            var z = TipZ(first.X);
            var x = first.Y - noseRadius;
            var start = programmed.Vertices[0].Point;
            var entryZ = start.X - dir * Math.Max(approach, 2 * noseRadius + 0.1);
            if (_tip is { } p && p.X < clearanceX) Rapid(p.Z, clearanceX);
            Rapid(entryZ, clearanceX);
            Rapid(entryZ, start.Y);

            var code = new List<Move> { Move.Line(toDrawing(start.X, start.Y), plungeFeed) };
            AlongContour(programmed, shift: false, into: code);
            var end = programmed.Vertices[^1].Point;
            if (leadOut > 0) code.Add(Move.Line(toDrawing(end.X - dir * leadOut, end.Y + leadOut), cutFeed));

            tp.Add(Move.CompOn(comp, code));
            Feed(z, x, plungeFeed);
            AlongContour(contour);
            LeadOut(leadOut);
            tp.Add(Move.CompOff());
            if (_tip is { } q) Rapid(q.Z, clearanceX);
        }
    }
}

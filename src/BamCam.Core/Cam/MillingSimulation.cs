using BamCam.Core.Geometry;
using BamCam.Core.Cam;
using BamCam.Core.Model;

namespace BamCam.Core.Simulation;

/// <summary>
/// Material of the stock as a height field (Z map): one height per cell of a regular XY grid. Cutting lowers the
/// heights under the tool. <see cref="Target"/> holds the height each operation is meant to reach (NaN where no
/// operation defines one), for showing the material left above it.
/// </summary>
public sealed class HeightField
{
    public HeightField(double x0, double y0, double cell, int nx, int ny, double top, double bottom)
    {
        X0 = x0;
        Y0 = y0;
        Cell = cell;
        Nx = nx;
        Ny = ny;
        Top = top;
        Bottom = bottom;
        Z = new float[nx * ny];
        Target = new float[nx * ny];
        Low = new float[nx * ny];
        TargetLow = new float[nx * ny];
        Reset();
        Array.Fill(Target, float.NaN);
        Array.Fill(TargetLow, float.NaN);
    }

    public double X0 { get; }
    public double Y0 { get; }
    public double Cell { get; }
    public int Nx { get; }
    public int Ny { get; }
    public double Top { get; }
    public double Bottom { get; }
    public float[] Z { get; }
    public float[] Target { get; }

    /// <summary>
    /// Height of the underside of the material per cell: <see cref="Bottom"/> until a back face operation (3D profile
    /// with Back Face, cut with the part turned over) cuts it from below. Where it reaches <see cref="Z"/> the cut goes
    /// through. <see cref="TargetLow"/> is the underside those operations are meant to reach (NaN where none).
    /// </summary>
    public float[] Low { get; }
    public float[] TargetLow { get; }

    public void Reset()
    {
        Array.Fill(Z, (float)Top);
        Array.Fill(Low, (float)Bottom);
        foreach (var (_, field) in IndexFields) field.Reset();
        Version++;
    }

    /// <summary>
    /// On a rotary axis (this field the radius round it): the material as the indexed operations cut it, one height
    /// field per index angle in the machine frame with the axis at that angle (X across the axis, Y along it, Z up). The
    /// workpiece is what lies inside all of them (see <see cref="RotarySimulation"/>). Empty elsewhere.
    /// </summary>
    public List<(double Angle, HeightField Field)> IndexFields { get; } = [];

    /// <summary>A copy of the heights, top and underside (with those of the index fields), for <see cref="Restore"/>.</summary>
    public object Snapshot() => new[] { (float[])Z.Clone(), (float[])Low.Clone() }.Concat(IndexFields.Select(x => (float[])x.Field.Z.Clone())).ToArray();

    /// <summary>Back to a copy made by <see cref="Snapshot"/>.</summary>
    public void Restore(object snapshot)
    {
        var copies = (float[][])snapshot;
        Array.Copy(copies[0], Z, Z.Length);
        Array.Copy(copies[1], Low, Low.Length);
        for (var k = 0; k < IndexFields.Count && k + 2 < copies.Length; k++)
            Array.Copy(copies[k + 2], IndexFields[k].Field.Z, IndexFields[k].Field.Z.Length);
        Version++;
    }

    /// <summary>
    /// For showing the material as a surface over a grid of nodes: where it is cut through, top and underside meet at the
    /// height the cuts left, e.g. deep below a part that is undercut from below, and a wall drawn from the last node with
    /// material went down to there like a skin. The nodes beside material get the height of its underside instead.
    /// </summary>
    public static void EndWallsAtUnderside(float[] top, float[] under, int nx, int ny)
    {
        const float through = 1e-4f;
        List<(int Node, float Height)> changed = [];
        for (var j = 0; j < ny; j++)
        for (var i = 0; i < nx; i++)
        {
            var k = j * nx + i;
            if (top[k] > under[k] + through) continue;
            float lowest = float.MaxValue, highest = float.MinValue;
            for (var b = Math.Max(0, j - 1); b <= Math.Min(ny - 1, j + 1); b++)
            for (var a = Math.Max(0, i - 1); a <= Math.Min(nx - 1, i + 1); a++)
            {
                var n = b * nx + a;
                if (top[n] <= under[n] + through) continue;
                lowest = Math.Min(lowest, top[n]);
                highest = Math.Max(highest, under[n]);
            }
            if (highest > float.MinValue) changed.Add((k, Math.Min(highest, lowest)));
        }
        foreach (var (node, height) in changed) top[node] = under[node] = height;
    }

    /// <summary>
    /// How far the material between four neighbouring nodes is off the target: what all of them with a target share, so
    /// that a wall, whose nodes reach the target at its foot or at its top, counts as reached. Above the target (material
    /// left) positive, on the underside below it; NaN without a target.
    /// </summary>
    public static double Deviation(float[] heights, float[] target, bool underside, int a, int b, int c, int d)
    {
        var result = double.NaN;
        foreach (var k in (ReadOnlySpan<int>)[a, b, c, d])
        {
            if (float.IsNaN(target[k])) continue;
            var e = underside ? target[k] - heights[k] : heights[k] - target[k];
            if (double.IsNaN(result) || Math.Abs(e) < Math.Abs(result)) result = e;
        }
        return result;
    }

    /// <summary>
    /// The material against the target, as the simulation colours it: the squares of the grid (a cell in size, top and
    /// underside counted by themselves) with material left or cut too deep by more than the tolerance, and how far the
    /// material left is from the target surface at most, by the shortest way: beside a steep wall a thin rest is as high as the wall.
    /// </summary>
    public (int Left, double MostLeft, int TooDeep) CompareWithTarget(double tolerance)
    {
        const float through = 1e-4f;
        int rest = 0, tooDeep = 0;
        var maxRest = 0.0;
        (int I, int J) wayTop = (0, 0), wayUnder = (0, 0);
        void Count(float[] heights, float[] target, bool underside, int a, int b, int c, int d, ref (int I, int J) way)
        {
            var e = Deviation(heights, target, underside, a, b, c, d);
            if (e > tolerance)
            {
                rest++;
                // A slightly larger one is not looked for: smooth faces would need a search for nearly every node.
                var enough = maxRest * 1.02;
                if (e <= enough) return;
                foreach (var k in (ReadOnlySpan<int>)[a, b, c, d])
                    if (Math.Abs((underside ? target[k] - heights[k] : heights[k] - target[k]) - e) < 1e-6)
                    {
                        // Not more than enough: the search ended early, its value is only an upper bound.
                        var distance = DistanceToTarget(heights, target, underside, k, e, enough, ref way);
                        if (distance > enough) maxRest = distance;
                        break;
                    }
            }
            else if (e < -tolerance) tooDeep++;
        }
        for (var j = 0; j + 1 < Ny; j++)
        for (var i = 0; i + 1 < Nx; i++)
        {
            int a = j * Nx + i, b = a + 1, c = a + Nx, d = c + 1;
            // Cut through: nothing left there to compare.
            if (Z[a] <= Low[a] + through && Z[b] <= Low[b] + through && Z[c] <= Low[c] + through && Z[d] <= Low[d] + through) continue;
            Count(Z, Target, false, a, b, c, d, ref wayTop);
            Count(Low, TargetLow, true, a, b, c, d, ref wayUnder);
        }
        return (rest, maxRest, tooDeep);
    }

    /// <summary>
    /// Shortest way from the material at a node, which stands 'above' the target there, to the target surface. Looked for
    /// in rings round the node, the farther out the coarser, after the way found for the node before
    /// (it mostly fits its neighbour too); ends early once it cannot exceed 'enough'.
    /// </summary>
    private double DistanceToTarget(float[] heights, float[] target, bool underside, int node, double above, double enough, ref (int I, int J) way)
    {
        int i = node % Nx, j = node / Nx;
        var best = above;
        var found = way;
        void Look(int di, int dj)
        {
            int a = i + di, b = j + dj;
            if (a < 0 || b < 0 || a >= Nx || b >= Ny || float.IsNaN(target[b * Nx + a])) return;
            var up = Math.Max(0, underside ? target[b * Nx + a] - heights[node] : heights[node] - target[b * Nx + a]);
            var distance = Math.Sqrt((di * di + dj * dj) * Cell * Cell + up * up);
            if (distance >= best) return;
            best = distance;
            found = (di, dj);
        }
        Look(way.I, way.J);
        for (var r = 1; r * Cell < best && best > enough; r += Math.Max(1, r / 8))
        for (var s = -r; s < r; s += Math.Max(1, r / 8))
        {
            Look(s, -r);
            Look(r, s);
            Look(-s, r);
            Look(-r, -s);
        }
        way = found;
        return best;
    }

    /// <summary>Counts the changes of the material (moves cut, reset, restored), so that a view can keep what it made of it.</summary>
    public int Version { get; set; }

    /// <summary>Number of heights, top and underside, with those of the index fields (for the size of copies).</summary>
    public long Size => Z.Length + Low.Length + IndexFields.Sum(x => (long)x.Field.Z.Length);

    /// <summary>Centre of cell (i, j).</summary>
    public Point2 CellCentre(int i, int j) => new(X0 + (i + 0.5) * Cell, Y0 + (j + 0.5) * Cell);

    public float this[int i, int j] => Z[j * Nx + i];

    /// <summary>Underside of cell (i, j).</summary>
    public float LowAt(int i, int j) => Low[j * Nx + i];
}

/// <summary>Cutting part of a tool: height of its surface above the tip at a distance from its axis.</summary>
public sealed class SimTool
{
    public SimTool(double radius, ToolProfile profile, double cornerRadius = 0, double veeAngle = 0, double tipRadius = 0)
    {
        Radius = Math.Max(radius, 1e-3);
        Profile = profile;
        CornerRadius = profile == ToolProfile.BullNose ? Math.Clamp(cornerRadius <= 0 ? Radius / 2 : cornerRadius, 0, Radius) : 0;
        TipRadius = Math.Clamp(tipRadius, 0, Radius);
        VeeTan = Math.Tan(Angles.ToRadians(Math.Clamp(veeAngle <= 0 ? 90 : veeAngle, 1, 179) / 2));
    }

    public double Radius { get; }
    public ToolProfile Profile { get; }
    public double CornerRadius { get; }
    public double TipRadius { get; }

    /// <summary>Cuts through the whole stock wherever it moves (a plasma torch, its radius is half the kerf).</summary>
    public bool Through { get; init; }
    private double VeeTan { get; }

    public double HeightAt(double d) => Profile switch
    {
        ToolProfile.BallNose => Radius - Math.Sqrt(Math.Max(0, Radius * Radius - d * d)),
        ToolProfile.BullNose when d > Radius - CornerRadius =>
            CornerRadius - Math.Sqrt(Math.Max(0, CornerRadius * CornerRadius - Math.Pow(d - (Radius - CornerRadius), 2))),
        ToolProfile.VCutter => Math.Max(0, d - TipRadius) / VeeTan,
        _ => 0,
    };

    public override string ToString() => $"{Profile} r{Radius:0.###}";
}

/// <summary>Milling simulation on a height field (3-axis: no undercuts).</summary>
public static class MillingSimulation
{
    /// <summary>Operations the simulation shows on a block (milling, and plasma as a cut through it; not turning or drag knife).</summary>
    public static bool IsMilling(MachineOp op) => op is not (TurningOp or DragKnifeOp);

    /// <summary>Operations the 3D simulation shows: milling on a block, or turning (see <see cref="Cam.TurningSimulation"/>).</summary>
    public static bool CanSimulate(MachineOp op) => IsMilling(op) || op is TurningOp;

    /// <summary>The tool of an operation for the simulation.</summary>
    public static SimTool ToolOf(CadDocument doc, MachineOp op)
    {
        var radius = op.EffectiveToolDiameter(doc) / 2;
        return op switch
        {
            // V-bit: as wide as its cone at the deepest cut.
            VEngraveOp v => new SimTool(v.TipDiameter.Value / 2 + (Math.Abs(v.StockSurface.Value - v.TargetDepth.Value) + 0.5)
                * Math.Tan(Angles.ToRadians(Math.Clamp(v.VAngle.Value, 1, 179) / 2)), ToolProfile.VCutter, veeAngle: v.VAngle.Value, tipRadius: v.TipDiameter.Value / 2),
            Profile3DOp p3 => new SimTool(radius, p3.ToolProfile.Value, p3.CornerRadius.Value),
            // Photo engraving: the V-bit as wide as its cone at the deepest groove.
            PhotoEngraveOp photo => new SimTool(photo.MaxGrooveWidth / 2 + 0.5 * Math.Tan(Angles.ToRadians(Math.Clamp(photo.VBitAngle.Value, 1, 179) / 2)),
                ToolProfile.VCutter, veeAngle: photo.VBitAngle.Value),
            // Plasma: every cut goes through the sheet, as wide as the kerf.
            PlasmaOp plasma => new SimTool(Math.Max(plasma.KerfWidth.Value, 0.01) / 2, ToolProfile.EndMill) { Through = true },
            _ => new SimTool(radius, op.ToolProfile.Value, veeAngle: ToolVeeAngle(doc, op)),
        };
    }

    private static double ToolVeeAngle(CadDocument doc, MachineOp op)
    {
        var part = doc.Parts.FirstOrDefault(p => p.Operations.Contains(op));
        return CamLibraries.FindTool(doc, part, op.EffectiveToolNumber(doc)) is { VeeAngle: > 0 } t ? t.VeeAngle : 90;
    }

    /// <summary>Most cells along a side of the height field; a smaller cell size is enlarged to stay within it.</summary>
    public const int MaxCells = 4000;

    /// <summary>
    /// Height field over the stock (or, without stock, over the cut moves plus the tool radius), with cells of
    /// <paramref name="cell"/> (0 = about 600 cells along the longer side). A cell size that would need more than
    /// <see cref="MaxCells"/> cells along a side is enlarged, so that the field still covers everything.
    /// </summary>
    public static HeightField Create(CadDocument doc, IReadOnlyList<(MachineOp Op, Toolpath Toolpath)> jobs, double cell = 0)
    {
        var part = jobs.Select(j => doc.Parts.FirstOrDefault(p => p.Operations.Contains(j.Op))).FirstOrDefault();
        var stock = part is { Stock.IsEmpty: false } ? part.Stock : doc.Machining.Stock;
        double x0, y0, x1, y1, top, bottom;
        // Back face toolpaths turned back into drawing coordinates: they cut the underside.
        var cuts = jobs.SelectMany(j =>
        {
            var side = PartSetup.BackFaceOf(doc, j.Op);
            return j.Toolpath.DisplaySegments(0.05).Where(s => s.Kind != MoveKind.Rapid)
                .Select(s => (j.Op, From: PartSetup.TurnOver(side, s.From), To: PartSetup.TurnOver(side, s.To), Below: side != null));
        }).ToList();
        var fromAbove = cuts.Where(s => !s.Below).ToList();
        var lowest = fromAbove.Count == 0 ? 0 : fromAbove.Min(s => Math.Min(s.From.Z, s.To.Z));
        if (!stock.IsEmpty)
        {
            (x0, y0, x1, y1) = (stock.PMin.X, stock.PMin.Y, stock.PMax.X, stock.PMax.Y);
            // Cuts from above that go on below the stock lengthen it (its floor would be missing), but not when the underside
            // is cut too: it is then where the stock ends.
            (top, bottom) = (stock.PMax.Z, cuts.Any(s => s.Below) ? stock.PMin.Z : Math.Min(stock.PMin.Z, lowest));
        }
        else
        {
            var margin = jobs.Select(j => ToolOf(doc, j.Op).Radius).DefaultIfEmpty(1).Max() * 1.5 + 1;
            if (cuts.Count == 0) (x0, y0, x1, y1) = (0, 0, 10, 10);
            else
            {
                x0 = cuts.Min(s => Math.Min(s.From.X, s.To.X)) - margin;
                y0 = cuts.Min(s => Math.Min(s.From.Y, s.To.Y)) - margin;
                x1 = cuts.Max(s => Math.Max(s.From.X, s.To.X)) + margin;
                y1 = cuts.Max(s => Math.Max(s.From.Y, s.To.Y)) + margin;
            }
            var front = jobs.Where(j => PartSetup.BackFaceOf(doc, j.Op) == null).ToList();
            top = front.Count > 0 || cuts.Count == 0
                ? front.Select(j => j.Op.StockSurface.Value).DefaultIfEmpty(0).Max()
                : cuts.Max(s => Math.Max(s.From.Z, s.To.Z)) + 1; // only back faces: a little above their highest cut
            // Plasma cuts above the sheet: its thickness comes from the cut data (1 without).
            var sheet = jobs.Select(j => j.Op).OfType<PlasmaOp>()
                .Select(p => CamLibraries.FindCutData(doc, p.CutData.Value) is { } data ? data.Thickness * CamLibraries.CutDataScale(doc, data) : 0).DefaultIfEmpty(0).Max();
            bottom = Math.Min(Math.Min(lowest, top) - 1, top - sheet);
            // A profile reaching the deepest cut cuts the part out: the material ends there, so that no floor of
            // 1 mm stays under the outline (a pocket alone keeps its floor).
            var profiles = fromAbove.Where(s => s.Op is ProfileOp || s.Op.GetType().Name.EndsWith("ProfileOp", StringComparison.Ordinal)).ToList();
            if (lowest < top && profiles.Count > 0 && profiles.Min(s => Math.Min(s.From.Z, s.To.Z)) <= lowest + 1e-6)
                bottom = Math.Min(lowest, top - sheet);
            // A back face starts at its stock surface, turned over: the underside of the material.
            foreach (var (op, _) in jobs)
                if (PartSetup.BackFaceOf(doc, op) is { } side) bottom = Math.Min(bottom, PartSetup.TurnOver(side, new Point3(0, 0, op.StockSurface.Value)).Z);
        }
        var widest = Math.Max(x1 - x0, y1 - y0);
        if (cell <= 0) cell = Math.Max(widest / 600, 0.01);
        // More cells than allowed: larger cells, not a field that ends before the stock does.
        if (widest / cell > MaxCells) cell = widest / MaxCells * (1 + 1e-9);
        var nx = Math.Clamp((int)Math.Ceiling((x1 - x0) / cell), 2, MaxCells);
        var ny = Math.Clamp((int)Math.Ceiling((y1 - y0) / cell), 2, MaxCells);
        return new HeightField(x0, y0, cell, nx, ny, top, bottom);
    }

    /// <summary>
    /// The material as a closed triangle mesh: the cut surface through the centres of the cells, the underside (flat at
    /// the bottom of the field unless a back face operation cut it) and the sides between them. With more than
    /// <paramref name="maxTriangles"/> it takes every n-th cell.
    /// </summary>
    public static SurfaceEntity ToSurface(HeightField f, int maxTriangles = 1_000_000)
    {
        static List<int> Samples(int count, int step)
        {
            var list = new List<int>();
            for (var i = 0; i < count - 1; i += step) list.Add(i);
            list.Add(count - 1);
            return list;
        }
        var step = 1;
        List<int> xs, ys;
        while (true)
        {
            xs = Samples(f.Nx, step);
            ys = Samples(f.Ny, step);
            long ring = 2L * (xs.Count - 1 + ys.Count - 1);
            if (4L * (xs.Count - 1) * (ys.Count - 1) + 2 * ring <= Math.Max(maxTriangles, 100) || step >= Math.Max(f.Nx, f.Ny)) break;
            step++;
        }

        var surface = new SurfaceEntity();
        var (gx, gy) = (xs.Count, ys.Count);
        var tops = ys.SelectMany(j => xs.Select(i => f[i, j])).ToArray();
        var unders = ys.SelectMany(j => xs.Select(i => Math.Min(f.LowAt(i, j), f[i, j]))).ToArray();
        HeightField.EndWallsAtUnderside(tops, unders, gx, gy);
        void Vertices(float[] heights)
        {
            for (var j = 0; j < gy; j++)
            for (var i = 0; i < gx; i++)
                surface.Vertices.Add(f.CellCentre(xs[i], ys[j]).ToPoint3(heights[j * gx + i]));
        }
        Vertices(tops);
        int Top(int i, int j) => j * gx + i;
        void Face(int a, int b, int c)
        {
            var (p, q, r) = (surface.Vertices[a], surface.Vertices[b], surface.Vertices[c]);
            if (Point3.Cross(q - p, r - p).Length < 1e-12) return; // a side where the cut reached the bottom
            surface.Faces.AddRange([a, b, c]);
        }
        // The cut surface, counter-clockwise seen from above.
        for (var j = 0; j + 1 < gy; j++)
        for (var i = 0; i + 1 < gx; i++)
        {
            Face(Top(i, j), Top(i + 1, j), Top(i + 1, j + 1));
            Face(Top(i, j), Top(i + 1, j + 1), Top(i, j + 1));
        }
        // The underside (flat at the bottom unless a back face operation cut it), facing down.
        var under = surface.Vertices.Count;
        Vertices(unders);
        int Under(int i, int j) => under + j * gx + i;
        for (var j = 0; j + 1 < gy; j++)
        for (var i = 0; i + 1 < gx; i++)
        {
            Face(Under(i, j), Under(i + 1, j + 1), Under(i + 1, j));
            Face(Under(i, j), Under(i, j + 1), Under(i + 1, j + 1));
        }
        // The border, counter-clockwise seen from above, and the sides from the top down to the underside.
        var border = new List<(int I, int J)>();
        for (var i = 0; i < gx - 1; i++) border.Add((i, 0));
        for (var j = 0; j < gy - 1; j++) border.Add((gx - 1, j));
        for (var i = gx - 1; i > 0; i--) border.Add((i, gy - 1));
        for (var j = gy - 1; j > 0; j--) border.Add((0, j));
        for (var k = 0; k < border.Count; k++)
        {
            var (a, b) = (border[k], border[(k + 1) % border.Count]);
            Face(Top(a.I, a.J), Under(a.I, a.J), Under(b.I, b.J));
            Face(Top(a.I, a.J), Under(b.I, b.J), Top(b.I, b.J));
        }
        return surface;
    }

    /// <summary>
    /// One straight piece of a move, in drawing coordinates. <paramref name="FromBelow"/>: a back face operation, whose
    /// toolpath is for the part turned over; turned back, its tool points up and cuts the underside.
    /// </summary>
    public readonly record struct Step(Point3 From, Point3 To, SimTool Tool, MachineOp Op, bool FromBelow = false)
    {
        /// <summary>
        /// A step of an indexed operation on a rotary axis (issue 54), in the machine frame on the axis, with the part
        /// turned to this angle in degrees (see <see cref="RotarySimulation"/>); NaN for a step on a block.
        /// </summary>
        public double IndexAngle { get; init; } = double.NaN;
    }

    /// <summary>
    /// One move of a toolpath (G0, G1, G2/G3, a drilling cycle) as the straight pieces it is cut in; arcs are split
    /// into lines. Rapids are moves too but cut nothing. For a back face operation the points are turned back into
    /// drawing coordinates (<see cref="FromBelow"/>).
    /// </summary>
    public sealed record SimMove(MachineOp Op, Move Move, int Index, Point3 From, IReadOnlyList<Step> Pieces, bool FromBelow = false, Point3? EndPoint = null)
    {
        /// <summary>About how long the machine takes for the move, in seconds (see <see cref="Toolpath.MoveSeconds"/>).</summary>
        public double Seconds { get; init; }

        /// <summary>On a rotary axis: its angle in degrees at the end of the move (null on a block).</summary>
        public double? Angle { get; init; }

        /// <summary>On a rotary axis: the tool tip at the end of the move in the machine frame on the axis.</summary>
        public Point3? Tip { get; init; }

        public Point3 End => Pieces.Count > 0 ? Pieces[^1].To : EndPoint ?? Move.To;
    }

    /// <summary>All moves of the jobs in order (<see cref="SimMove.Index"/> counts within each toolpath, from 1).</summary>
    public static List<SimMove> Moves(CadDocument doc, IReadOnlyList<(MachineOp Op, Toolpath Toolpath)> jobs, double tolerance)
    {
        var moves = new List<SimMove>();
        foreach (var (op, toolpath) in jobs)
        {
            var tool = ToolOf(doc, op);
            Point3? pos = toolpath.StartPosition;
            var index = 0;
            var side = PartSetup.BackFaceOf(doc, op);
            var below = side != null;
            foreach (var m in toolpath.Moves)
            {
                if (!m.IsMotion && m.Kind is not (MoveKind.DrillCycle or MoveKind.ThreadCycle)) continue;
                index++;
                var single = new Toolpath { StartPosition = pos };
                single.Moves.Add(m);
                var pieces = single.DisplaySegments(tolerance)
                    .Where(s => s.Kind != MoveKind.Rapid).Select(s => new Step(PartSetup.TurnOver(side, s.From), PartSetup.TurnOver(side, s.To), tool, op, below)).ToList();
                var start = pos ?? m.To;
                moves.Add((below
                    ? new SimMove(op, m, index, PartSetup.TurnOver(side, start), pieces, true, PartSetup.TurnOver(side, m.To))
                    : new SimMove(op, m, index, start, pieces)) with { Seconds = Toolpath.MoveSeconds(pos, m, op.SpindleSpeed.Value) });
                pos = m.Kind == MoveKind.DrillCycle ? start with { X = m.To.X, Y = m.To.Y } : m.To;
            }
        }
        return moves;
    }

    /// <summary>Applies one move to the height field.</summary>
    public static void Cut(HeightField f, SimMove move)
    {
        foreach (var piece in move.Pieces) Cut(f, piece);
        f.Version++;
    }

    /// <summary>Lowers the heights under the tool moving along one straight step (raises the underside from below).</summary>
    public static void Cut(HeightField f, Step step)
    {
        if (!double.IsNaN(step.IndexAngle))
        {
            RotarySimulation.CutIndexed(f, step);
            return;
        }
        if (step.FromBelow)
        {
            CutFromBelow(f, step);
            return;
        }
        var tool = step.Tool;
        var r = Reach(f, tool);
        if (tool.Through || Math.Abs(step.From.Z - step.To.Z) < 1e-9)
        {
            // Level move: every cell is cut by the tool at its nearest point of the move (exact and fast). A torch cuts
            // through to the bottom, whatever its height above the sheet.
            var z0 = tool.Through ? f.Bottom : step.From.Z;
            if (z0 >= f.Top) return;
            Point2 a = step.From.XY, b = step.To.XY;
            int i0 = Math.Max(0, (int)Math.Floor((Math.Min(a.X, b.X) - r - f.X0) / f.Cell));
            int i1 = Math.Min(f.Nx - 1, (int)Math.Floor((Math.Max(a.X, b.X) + r - f.X0) / f.Cell));
            int j0 = Math.Max(0, (int)Math.Floor((Math.Min(a.Y, b.Y) - r - f.Y0) / f.Cell));
            int j1 = Math.Min(f.Ny - 1, (int)Math.Floor((Math.Max(a.Y, b.Y) + r - f.Y0) / f.Cell));
            for (var j = j0; j <= j1; j++)
            for (var i = i0; i <= i1; i++)
            {
                var d = Path2.DistanceToSegment(new Point2(f.X0 + (i + 0.5) * f.Cell, f.Y0 + (j + 0.5) * f.Cell), a, b);
                if (d > r) continue;
                var z = (float)Math.Max(z0 + tool.HeightAt(d), f.Bottom);
                var idx = j * f.Nx + i;
                if (z < f.Z[idx]) f.Z[idx] = z;
            }
            return;
        }
        var stamp = Stamp(f.Cell, tool);
        var length = Point3.Distance(step.From, step.To);
        var n = Math.Max(1, (int)Math.Ceiling(length / (f.Cell * 0.5)));
        for (var k = 0; k <= n; k++)
        {
            var p = step.From + (step.To - step.From) * ((double)k / n);
            if (p.Z >= f.Top) continue;
            var ci = (int)Math.Floor((p.X - f.X0) / f.Cell);
            var cj = (int)Math.Floor((p.Y - f.Y0) / f.Cell);
            // Offset of the tool axis from the centre of its cell: distances to the cell centres are exact.
            var fx = p.X - (f.X0 + (ci + 0.5) * f.Cell);
            var fy = p.Y - (f.Y0 + (cj + 0.5) * f.Cell);
            foreach (var (di, dj) in stamp)
            {
                int i = ci + di, j = cj + dj;
                if ((uint)i >= (uint)f.Nx || (uint)j >= (uint)f.Ny) continue;
                double dx = di * f.Cell - fx, dy = dj * f.Cell - fy;
                var d2 = dx * dx + dy * dy;
                if (d2 > r * r) continue;
                var z = (float)Math.Max(p.Z + tool.HeightAt(Math.Sqrt(d2)), f.Bottom);
                var idx = j * f.Nx + i;
                if (z < f.Z[idx]) f.Z[idx] = z;
            }
        }
    }

    /// <summary>
    /// A back face step turned back into drawing coordinates: the tool points up, its tip at the step, and raises the
    /// underside of the cells it reaches. As from above: level moves exactly, others sampled along the step.
    /// </summary>
    private static void CutFromBelow(HeightField f, Step step)
    {
        var tool = step.Tool;
        var r = Reach(f, tool);
        if (Math.Abs(step.From.Z - step.To.Z) < 1e-9)
        {
            if (step.From.Z <= f.Bottom) return;
            Point2 a = step.From.XY, b = step.To.XY;
            int i0 = Math.Max(0, (int)Math.Floor((Math.Min(a.X, b.X) - r - f.X0) / f.Cell));
            int i1 = Math.Min(f.Nx - 1, (int)Math.Floor((Math.Max(a.X, b.X) + r - f.X0) / f.Cell));
            int j0 = Math.Max(0, (int)Math.Floor((Math.Min(a.Y, b.Y) - r - f.Y0) / f.Cell));
            int j1 = Math.Min(f.Ny - 1, (int)Math.Floor((Math.Max(a.Y, b.Y) + r - f.Y0) / f.Cell));
            for (var j = j0; j <= j1; j++)
            for (var i = i0; i <= i1; i++)
            {
                var d = Path2.DistanceToSegment(new Point2(f.X0 + (i + 0.5) * f.Cell, f.Y0 + (j + 0.5) * f.Cell), a, b);
                if (d > r) continue;
                var z = (float)(step.From.Z - tool.HeightAt(d));
                var idx = j * f.Nx + i;
                if (z > f.Low[idx]) f.Low[idx] = z;
            }
            return;
        }
        var stamp = Stamp(f.Cell, tool);
        var length = Point3.Distance(step.From, step.To);
        var n = Math.Max(1, (int)Math.Ceiling(length / (f.Cell * 0.5)));
        for (var k = 0; k <= n; k++)
        {
            var p = step.From + (step.To - step.From) * ((double)k / n);
            if (p.Z <= f.Bottom) continue;
            var ci = (int)Math.Floor((p.X - f.X0) / f.Cell);
            var cj = (int)Math.Floor((p.Y - f.Y0) / f.Cell);
            var fx = p.X - (f.X0 + (ci + 0.5) * f.Cell);
            var fy = p.Y - (f.Y0 + (cj + 0.5) * f.Cell);
            foreach (var (di, dj) in stamp)
            {
                int i = ci + di, j = cj + dj;
                if ((uint)i >= (uint)f.Nx || (uint)j >= (uint)f.Ny) continue;
                double dx = di * f.Cell - fx, dy = dj * f.Cell - fy;
                var d2 = dx * dx + dy * dy;
                if (d2 > r * r) continue;
                var z = (float)(p.Z - tool.HeightAt(Math.Sqrt(d2)));
                var idx = j * f.Nx + i;
                if (z > f.Low[idx]) f.Low[idx] = z;
            }
        }
    }

    /// <summary>
    /// How far from its axis the tool cuts in the height field: its radius, but at least half the diagonal of a cell, so
    /// that a tool thinner than a cell (or one without a diameter, which runs on the line) still marks the cells it passes.
    /// </summary>
    private static double Reach(HeightField f, SimTool tool) => Math.Max(tool.Radius, f.Cell * 0.71);

    private static readonly Dictionary<(double, double), List<(int, int)>> Stamps = [];

    /// <summary>Cells the tool may reach, as offsets from the cell of its axis.</summary>
    private static List<(int Di, int Dj)> Stamp(double cell, SimTool tool)
    {
        lock (Stamps)
        {
            if (Stamps.TryGetValue((cell, tool.Radius), out var s)) return s;
            s = [];
            var reach = (int)Math.Ceiling(tool.Radius / cell) + 1;
            for (var di = -reach; di <= reach; di++)
            for (var dj = -reach; dj <= reach; dj++)
                if (Math.Sqrt(di * di + dj * dj) * cell <= tool.Radius + cell) s.Add((di, dj));
            if (Stamps.Count > 64) Stamps.Clear();
            Stamps[(cell, tool.Radius)] = s;
            return s;
        }
    }

    /// <summary>
    /// Heights the operations are meant to reach: pockets their whole area, profiles the band of their cut width,
    /// drill holes their circle, all at target depth; 3D profiles the surface of their meshes. Areas are shrunk by
    /// a cell so that walls are not reported as rest material.
    /// </summary>
    public static void SetTargets(HeightField f, CadDocument doc, IEnumerable<MachineOp> ops)
    {
        Array.Fill(f.Target, float.NaN);
        Array.Fill(f.TargetLow, float.NaN);
        foreach (var op in ops)
        {
            var stock = PartSetup.StockOf(doc, op);
            var paths = op.SourcePaths(doc).Select(s => s.Path)
                .Select(p => op.MOPTransform.Value.IsIdentity ? p : p.Transformed(op.MOPTransform.Value)).ToList();
            var closed = paths.Where(p => p.Closed && p.Count > 1).ToList();
            // Clamps chosen in a profile that goes round them are no outlines to cut.
            if (op is ProfileOp { OnTheLine.Value: false, GoAroundClamps.Value: true })
                closed = op.SourcePaths(doc).Where(s => s.Entity.Layer is not { IsClamp: true }).Select(s => s.Path)
                    .Select(p => op.MOPTransform.Value.IsIdentity ? p : p.Transformed(op.MOPTransform.Value)).Where(p => p.Closed && p.Count > 1).ToList();
            var dia = op.EffectiveToolDiameter(doc);
            var depth = op is DepthOp d
                ? (d.TargetDepth.State == ParamState.Auto && !stock.IsEmpty ? stock.PMin.Z : d.TargetDepth.Value)
                : double.NaN;
            List<Shape>? region = op switch
            {
                PocketOp or MachineOp { XmlName: "MOPTrochopock" } => Polygons.BuildShapes(closed), // and the pocket of the matmill plugin
                ProfileOp p when closed.Count > 0 => ProfileBand(closed, p, dia, doc, depth),
                DrillOp drill => Polygons.BuildShapes(DrillPoints(paths).Select(c =>
                    Circle(c, (drill.HoleDiameter.Value > 0 ? drill.HoleDiameter.Value : dia) / 2))),
                _ => null,
            };
            if (region != null && !double.IsNaN(depth))
            {
                var inner = region.SelectMany(s => Polygons.InsetShape(s, f.Cell * 1.5)).ToList();
                if (PartSetup.BackFaceOf(doc, op) is { } side)
                    Fill(f, Polygons.BuildShapes(inner.SelectMany(s => s.Holes.Prepend(s.Outer)).Select(p => Path2.FromPoints(p.Flatten(f.Cell / 4).Select(q => PartSetup.TurnOver(side, q.ToPoint3(0)).XY), closed: true))),
                        (float)PartSetup.TurnOver(side, new Point3(0, 0, depth)).Z, underside: true);
                else Fill(f, inner, (float)depth);
            }
            else if (op is Profile3DOp { BackFace.Value: false, Mold.Value: false, Additive.Value: false, MoldHalf.Value: MoldHalf.None })
            {
                foreach (var s in op.PrimitiveIds.Select(doc.FindEntity).OfType<SurfaceEntity>()) Surface(f, s, op.MOPTransform.Value);
            }
            else if (op is Profile3DOp { BackFace.Value: true, Mold.Value: false, Additive.Value: false, MoldHalf.Value: MoldHalf.None })
            {
                // Cut with the part turned over: the underside of the surface, in drawing coordinates.
                foreach (var s in op.PrimitiveIds.Select(doc.FindEntity).OfType<SurfaceEntity>()) Surface(f, s, op.MOPTransform.Value, underside: true);
            }
        }
    }

    /// <summary>A clamp as the simulation shows it: its outline from the stock up to its top, in drawing coordinates.</summary>
    public sealed record ClampBlock(List<Point2> Outline, double Bottom, double Top, Layer Layer);

    /// <summary>
    /// The clamps of the drawing round the material: on the stock where they reach over it, else beside it from its underside
    /// up. With back face operations only, they hold the part turned over and are turned back with it, below the stock.
    /// </summary>
    public static List<ClampBlock> ClampBlocks(CadDocument doc, HeightField f, IReadOnlyCollection<MachineOp> ops)
    {
        var sides = ops.Select(o => PartSetup.BackFaceOf(doc, o)).ToList();
        var side = sides.Count > 0 && sides.All(s => s != null) ? sides[0] : null;
        double x1 = f.X0 + f.Nx * f.Cell, y1 = f.Y0 + f.Ny * f.Cell;
        var stock = Path2.FromPoints([new(f.X0, f.Y0), new(x1, f.Y0), new(x1, y1), new(f.X0, y1)], true);
        var result = new List<ClampBlock>();
        foreach (var region in Clamps.Of(doc, 0)?.Regions ?? [])
        {
            var outline = region.Outline.Select(p => PartSetup.TurnOver(side, p.ToPoint3(0)).XY).ToList();
            var top = PartSetup.TurnOver(side, new Point3(0, 0, region.Top)).Z;
            // Seen from the tool: the near and the far face of the material.
            var (near, far) = side == null ? (f.Top, f.Bottom) : (f.Bottom, f.Top);
            var above = side == null ? top > near + 1e-9 : top < near - 1e-9;
            var over = Polygons.Intersection([Path2.FromPoints(outline, true)], [stock]).Count > 0;
            // Sunk into the stock it would hide in the material: shown only where it stands out or beside it.
            if (over && !above) continue;
            result.Add(new ClampBlock(outline, over ? near : far, top, doc.Layers.First(l => l.Name == region.Layer)));
        }
        return result;
    }

    private static List<Shape> ProfileBand(List<Path2> closed, ProfileOp op, double dia, CadDocument doc, double depth)
    {
        var width = Math.Max(op.CutWidth.Value, dia);
        var outer = op.InsideOutside.Value == InsideOutside.Outside;
        var moved = Polygons.Offset(closed, outer ? width : -width);
        var band = outer ? Polygons.Difference(moved, closed) : Polygons.Difference(closed, moved);
        if (op is { OnTheLine.Value: false, GoAroundClamps.Value: true })
        {
            // What the tool leaves on its way round the clamps is not to be cut now: their outlines with the room round
            // them, and the corners between them and the wall it does not get into.
            var room = doc.Units == DrawingUnits.Inches ? ToolpathGenerator.ClampRoom / 25.4 : ToolpathGenerator.ClampRoom;
            var clamps = Clamps.KeepOut(doc, depth, room);
            if (clamps.Count > 0)
                band = outer
                    ? Polygons.Difference(band, Polygons.Offset(Polygons.Offset(Polygons.Union(closed, clamps), dia / 2), -dia / 2))
                    : Polygons.Intersection(band, Polygons.Offset(Polygons.Offset(Polygons.Difference(closed, clamps), -dia / 2), dia / 2));
        }
        return Polygons.BuildShapes(band);
    }

    private static IEnumerable<Point2> DrillPoints(List<Path2> paths)
    {
        foreach (var p in paths)
        {
            if (p.Closed && p.Count > 1) yield return p.Bounds() is var b ? new Point2((b.Min.X + b.Max.X) / 2, (b.Min.Y + b.Max.Y) / 2) : default;
            else foreach (var v in p.Vertices) yield return v.XY;
        }
    }

    private static Path2 Circle(Point2 c, double r) => new([
        new Vertex(new Point3(c.X + r, c.Y, 0), 1), new Vertex(new Point3(c.X - r, c.Y, 0), 1)], true);

    /// <summary>Sets the target of the cells whose centre lies in the shapes (lowest target wins; for the underside the highest).</summary>
    private static void Fill(HeightField f, List<Shape> shapes, float z, bool underside = false)
    {
        foreach (var shape in shapes)
        {
            var b = shape.Outer.Bounds();
            int i0 = Math.Max(0, (int)((b.Min.X - f.X0) / f.Cell)), i1 = Math.Min(f.Nx - 1, (int)((b.Max.X - f.X0) / f.Cell));
            int j0 = Math.Max(0, (int)((b.Min.Y - f.Y0) / f.Cell)), j1 = Math.Min(f.Ny - 1, (int)((b.Max.Y - f.Y0) / f.Cell));
            var loops = new[] { shape.Outer }.Concat(shape.Holes).Select(l => l.Flatten(f.Cell / 4)).ToList();
            for (var j = j0; j <= j1; j++)
            {
                // Crossings of the row through the cell centres.
                var y = f.Y0 + (j + 0.5) * f.Cell;
                var xs = new List<double>();
                foreach (var pts in loops)
                    for (int a = 0, c = pts.Count - 1; a < pts.Count; c = a++)
                        if ((pts[a].Y > y) != (pts[c].Y > y))
                            xs.Add(pts[a].X + (y - pts[a].Y) * (pts[c].X - pts[a].X) / (pts[c].Y - pts[a].Y));
                xs.Sort();
                for (var k = 0; k + 1 < xs.Count; k += 2)
                {
                    var from = Math.Max(i0, (int)Math.Ceiling((xs[k] - f.X0) / f.Cell - 0.5));
                    var to = Math.Min(i1, (int)Math.Floor((xs[k + 1] - f.X0) / f.Cell - 0.5));
                    for (var i = from; i <= to; i++)
                    {
                        var idx = j * f.Nx + i;
                        if (underside)
                        {
                            if (float.IsNaN(f.TargetLow[idx]) || z > f.TargetLow[idx]) f.TargetLow[idx] = z;
                        }
                        else if (float.IsNaN(f.Target[idx]) || z < f.Target[idx]) f.Target[idx] = z;
                    }
                }
            }
        }
    }

    /// <summary>
    /// The surface as target, moved, turned or mirrored with the transform of the operation, as it is cut: its highest
    /// point per cell for the top, with <paramref name="underside"/> its lowest point for the underside.
    /// </summary>
    private static void Surface(HeightField f, SurfaceEntity s, Matrix4 transform, bool underside = false)
    {
        var v = s.WorldVertices().Select(p => transform.IsIdentity ? p : transform.Transform(p)).ToList();
        var surface = new float[f.Target.Length];
        Array.Fill(surface, float.NaN);
        for (var t = 0; t + 2 < s.Faces.Count; t += 3)
        {
            Point3 a = v[s.Faces[t]], b = v[s.Faces[t + 1]], c = v[s.Faces[t + 2]];
            var det = (b.Y - c.Y) * (a.X - c.X) + (c.X - b.X) * (a.Y - c.Y);
            if (Math.Abs(det) < 1e-12) continue;
            int i0 = Math.Max(0, (int)((Math.Min(a.X, Math.Min(b.X, c.X)) - f.X0) / f.Cell));
            int i1 = Math.Min(f.Nx - 1, (int)((Math.Max(a.X, Math.Max(b.X, c.X)) - f.X0) / f.Cell));
            int j0 = Math.Max(0, (int)((Math.Min(a.Y, Math.Min(b.Y, c.Y)) - f.Y0) / f.Cell));
            int j1 = Math.Min(f.Ny - 1, (int)((Math.Max(a.Y, Math.Max(b.Y, c.Y)) - f.Y0) / f.Cell));
            for (var j = j0; j <= j1; j++)
            for (var i = i0; i <= i1; i++)
            {
                var p = f.CellCentre(i, j);
                var l1 = ((b.Y - c.Y) * (p.X - c.X) + (c.X - b.X) * (p.Y - c.Y)) / det;
                var l2 = ((c.Y - a.Y) * (p.X - c.X) + (a.X - c.X) * (p.Y - c.Y)) / det;
                var l3 = 1 - l1 - l2;
                if (l1 < 0 || l2 < 0 || l3 < 0) continue;
                var z = (float)(l1 * a.Z + l2 * b.Z + l3 * c.Z);
                var idx = j * f.Nx + i;
                if (float.IsNaN(surface[idx]) || (underside ? z < surface[idx] : z > surface[idx])) surface[idx] = z;
            }
        }
        // Several operations: the deepest target wins (on the underside the highest).
        var target = underside ? f.TargetLow : f.Target;
        for (var idx = 0; idx < surface.Length; idx++)
            if (!float.IsNaN(surface[idx]) && (float.IsNaN(target[idx]) || (underside ? surface[idx] > target[idx] : surface[idx] < target[idx])))
                target[idx] = surface[idx];
    }
}

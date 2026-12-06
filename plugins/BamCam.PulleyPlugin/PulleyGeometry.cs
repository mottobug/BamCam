using BamCam.Core.Geometry;

namespace TimingPulley;

/// <summary>
/// The outline of a timing pulley: the outside circle with one groove per tooth of the belt. Each groove is the same
/// shape, centred on a radius: a bottom, two straight flanks and roundings at the bottom corners and at the outside circle.
/// </summary>
public sealed class PulleyGeometry
{
    private readonly int _teeth;
    private readonly List<(Point2 Point, double Bulge)>? _half;
    private readonly List<string> _notes = [];

    public double PitchRadius { get; }
    public double OutsideRadius { get; }
    public double RootRadius { get; }
    public double LargestToolDiameter { get; }
    public string Note => string.Join(" ", _notes);

    /// <summary>False when the groove does not fit: the outline is then only the outside circle.</summary>
    public bool HasGrooves => _half != null;

    public PulleyGeometry(int teeth, double pitch, double differential, double diameterAdjust, double depth, double bottomWidth,
        double flankAngle, double rootRadius, double tipRadius)
    {
        _teeth = Math.Clamp(teeth, 3, 2000);
        pitch = Math.Max(Finite(pitch, 5), 0.1);
        PitchRadius = _teeth * pitch / Math.PI / 2;
        OutsideRadius = Math.Max(PitchRadius - Math.Max(Finite(differential, 0), 0) + Finite(diameterAdjust, 0) / 2, 0.01);
        var h = Math.Clamp(Finite(depth, 1), 0.001, OutsideRadius * 0.9);
        RootRadius = OutsideRadius - h;
        var phi = Math.Clamp(Finite(flankAngle, 40), 0, 120) / 2 * Math.PI / 180;
        var rr = Math.Max(Finite(rootRadius, 0), 0);
        var rt = Math.Max(Finite(tipRadius, 0), 0);
        LargestToolDiameter = 2 * rr;

        // A bottom narrower than two root roundings would let them cross the middle: then the bottom is round.
        var round = 2 * rr * (1 - Math.Sin(phi)) / Math.Cos(phi);
        var bw = Math.Max(Finite(bottomWidth, 0), round);
        if (Finite(bottomWidth, 0) > 1e-9 && Finite(bottomWidth, 0) < round - 1e-9)
            _notes.Add("The bottom is round: it cannot be narrower with this root radius.");

        var bottom = RootRadius;
        Curve[] curves =
        [
            new LineCurve(new Point2(bottom, 0), new Point2(1, 0)),
            new LineCurve(new Point2(bottom, bw / 2), new Point2(Math.Sin(phi), -Math.Cos(phi))),
            new CircleCurve(Point2.Zero, OutsideRadius, false),
        ];

        List<(Point2 Point, double Bulge)>? Half(double tip)
        {
            var half = GrooveChain.Build(new Point2(bottom, 0), curves, [new GrooveChain.Joint(rr), new GrooveChain.Joint(-tip)]);
            half = half == null ? null : WithoutRepeats(half);
            // A round bottom that reaches up to where the tip rounding begins leaves no straight flank: the tip rounding
            // joins the bottom circle itself (HTD).
            if ((half == null || !Ordered(half)) && bw <= round + 1e-9 && rr > 0)
            {
                Curve[] direct = [new CircleCurve(new Point2(bottom + rr, 0), rr, true), curves[2]];
                half = GrooveChain.Build(new Point2(bottom, 0), direct, [new GrooveChain.Joint(-tip)]);
                half = half == null ? null : WithoutRepeats(half);
            }
            return half != null && Ordered(half) ? half : null;
        }

        bool Fits(List<(Point2 Point, double Bulge)> half) => half[^1].Point.Angle < Math.PI / _teeth * 0.98;

        var wanted = Half(rt);
        if (wanted == null)
        {
            _notes.Add("The groove does not fit: the roundings are too large for the flanks.");
            return;
        }
        if (Fits(wanted))
        {
            _half = wanted;
            return;
        }
        // Few teeth leave little room between the grooves: a smaller tip rounding still leaves a land.
        if (Half(0) is not { } sharp || !Fits(sharp))
        {
            _notes.Add("The grooves are wider than the pitch: there is no material left between them.");
            return;
        }
        double low = 0, high = rt;
        for (var i = 0; i < 40; i++)
        {
            var middle = (low + high) / 2;
            if (Half(middle) is { } h2 && Fits(h2)) low = middle;
            else high = middle;
        }
        _half = Half(low);
        _notes.Add($"Tip radius reduced to {low:0.###} to leave material between the grooves.");
    }

    private static double Finite(double value, double fallback) => double.IsFinite(value) ? value : fallback;

    private static List<(Point2 Point, double Bulge)> WithoutRepeats(List<(Point2 Point, double Bulge)> points)
    {
        var result = new List<(Point2, double)>();
        foreach (var p in points)
            if (result.Count > 0 && Point2.Distance(result[^1].Item1, p.Point) < 1e-9)
                result[^1] = (result[^1].Item1, p.Bulge);
            else
                result.Add(p);
        return result;
    }

    /// <summary>Each point further out than the one before, and the groove widening outwards: nothing turns back.</summary>
    private static bool Ordered(List<(Point2 Point, double Bulge)> half)
    {
        for (var i = 1; i < half.Count; i++)
            if (half[i].Point.X < half[i - 1].Point.X - 1e-9 || half[i].Point.Y < half[i - 1].Point.Y - 1e-9)
                return false;
        return true;
    }

    /// <summary>The closed outline, counter-clockwise, with a groove centred on the X axis; arcs are real arcs.</summary>
    public Path2 Outline()
    {
        if (_half is not { } half)
            return new Path2([new Vertex(new Point3(OutsideRadius, 0, 0), 1), new Vertex(new Point3(-OutsideRadius, 0, 0), 1)], true);
        var n = half.Count - 1;
        var land = 2 * Math.PI / _teeth - 2 * half[n].Point.Angle;
        var landBulge = Math.Tan(land / 4);
        var vertices = new List<Vertex>((2 * n + 1) * _teeth);
        for (var tooth = 0; tooth < _teeth; tooth++)
        {
            var angle = 2 * Math.PI * tooth / _teeth;
            Point3 Placed(Point2 p) => p.Rotate(angle, Point2.Zero).ToPoint3(0);
            // Mirrored and walked backwards: the bulges keep their sign.
            for (var i = n; i >= 1; i--) vertices.Add(new Vertex(Placed(new Point2(half[i].Point.X, -half[i].Point.Y)), half[i - 1].Bulge));
            for (var i = 0; i < n; i++) vertices.Add(new Vertex(Placed(half[i].Point), half[i].Bulge));
            vertices.Add(new Vertex(Placed(half[n].Point), landBulge));
        }
        return new Path2(vertices, true);
    }
}

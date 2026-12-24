using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Drawing;

/// <summary>
/// Edit ▸ Surface ▸ Turn Face Up: shows the flat face of a body under the mouse; a click reports the body and the
/// direction the face looks in.
/// </summary>
public sealed class TurnFaceUpTool(double unit, Action<SurfaceEntity, Point3> picked) : ViewTool
{
    private sealed record Body(SurfaceEntity Entity, Matrix4 Transform, List<int> Indices, Point3[] Points)
    {
        private FlatFaces? _faces;
        public FlatFaces Faces(double unit) => _faces ??= new FlatFaces(MeshOutlines.Triangles([Entity]), unit);
    }

    private static readonly IBrush Fill = new SolidColorBrush(Color.FromArgb(110, 255, 150, 0));
    private static readonly IPen Border = new Pen(new SolidColorBrush(Color.FromRgb(255, 170, 40)), 2);

    private readonly List<Body> _bodies = [];
    private (Body Body, HashSet<int> Triangles, Point3 Normal, List<List<Point3>> Outline)? _face;

    public override string Prompt => T("Click the flat face that is to look up. Alt + drag turns the view  [Esc = cancel]");

    /// <summary>The bodies as they are now (an undo meanwhile replaces them).</summary>
    private void Refresh()
    {
        var now = Host.Session.Document.Layers.Where(l => l is { Visible: true, Locked: false }).SelectMany(l => l.Entities)
            .OfType<SurfaceEntity>().Where(s => !s.Hidden).ToList();
        if (now.Count == _bodies.Count && now.Zip(_bodies).All(p => p.First == p.Second.Entity && p.First.Transform == p.Second.Transform && p.First.Faces == p.Second.Indices)) return;
        _bodies.Clear();
        _bodies.AddRange(now.Select(s => new Body(s, s.Transform, s.Faces, s.WorldVertices().ToArray())));
        _face = null;
    }

    private void Find(Point screen)
    {
        Refresh();
        (Body Body, int Triangle, double Depth)? best = null;
        foreach (var body in _bodies)
        {
            var at = new (double X, double Y, double Z)[body.Points.Length];
            for (var i = 0; i < at.Length; i++)
            {
                var s = Host.View.ToScreen(body.Points[i]);
                at[i] = (s.X - screen.X, s.Y - screen.Y, Host.View.Rotate(body.Points[i]).Z);
            }
            var faces = body.Indices;
            for (var i = 0; i + 2 < faces.Count; i += 3)
            {
                var (a, b, c) = (at[faces[i]], at[faces[i + 1]], at[faces[i + 2]]);
                // The mouse is at 0, 0: inside when it is on the same side of all three edges.
                double u = b.X * c.Y - b.Y * c.X, v = c.X * a.Y - c.Y * a.X, w = a.X * b.Y - a.Y * b.X;
                var sum = u + v + w;
                if (Math.Abs(sum) < 1e-9 || u * sum < 0 || v * sum < 0 || w * sum < 0) continue;
                var depth = (u * a.Z + v * b.Z + w * c.Z) / sum;
                if (best == null || depth > best.Value.Depth) best = (body, i / 3, depth);
            }
        }
        if (best is not var (found, triangle, _))
        {
            _face = null;
            return;
        }
        if (_face is { } f && f.Body == found && f.Triangles.Contains(triangle)) return;
        var mesh = found.Faces(unit);
        var face = mesh.FaceOf(triangle);
        var normal = mesh.NormalOf(face);
        if (face.Count == 0 || normal.Length < 0.5)
        {
            _face = null;
            return;
        }
        var outline = mesh.Boundary(face, normal);
        // What is seen is the outside, also of a mesh whose triangles face inwards.
        if (Host.View.Rotate(normal).Z < 0) normal *= -1;
        _face = (found, face.ToHashSet(), normal, outline);
    }

    public override void PointerMoved(Point screen, Point2 world, KeyModifiers mods)
    {
        Find(screen);
        Host.Invalidate();
    }

    public override void PointerPressed(Point screen, Point2 world, PointerPointProperties props, KeyModifiers mods)
    {
        if (!props.IsLeftButtonPressed) return;
        Find(screen);
        if (_face is not { } face) return;
        Host.EndTool();
        picked(face.Body.Entity, face.Normal);
    }

    public override bool KeyDown(Key key, KeyModifiers mods)
    {
        if (key != Key.Escape) return false;
        Host.EndTool();
        return true;
    }

    public override void RenderOverlay(DrawingContext dc, ViewTransform view)
    {
        if (_face is not { } face) return;
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.SetFillRule(FillRule.EvenOdd);
            foreach (var loop in face.Outline)
            {
                ctx.BeginFigure(view.ToScreen(loop[0]), true);
                foreach (var p in loop.Skip(1)) ctx.LineTo(view.ToScreen(p));
                ctx.EndFigure(true);
            }
        }
        dc.DrawGeometry(Fill, Border, geometry);
    }
}

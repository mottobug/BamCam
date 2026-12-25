using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using BamCam.Core.Cad;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Drawing;

/// <summary>Base for commands that transform the current selection with point picks.</summary>
public abstract class SelectionTransformTool : ViewTool
{
    public override bool PicksPoints => true;

    /// <summary>
    /// A move along the nearest direction in 15° steps (horizontal, vertical, 45°, ...), as far as the cursor goes
    /// along it.
    /// </summary>
    internal static Point2 SnapDirection(Point2 d)
    {
        if (d.Length < 1e-12) return d;
        var dir = Point2.FromAngle(Math.Round(d.Angle / (Math.PI / 12)) * (Math.PI / 12), 1);
        return dir * Math.Max(0, Point2.Dot(d, dir));
    }

    protected Point2 Cursor;
    protected readonly List<Point2> Picks = [];
    protected List<Entity> Targets = [];

    protected override void OnAttached()
    {
        Targets = Host.Session.Selection.ToList();
        if (Targets.Count == 0)
        {
            Host.SetPrompt(T("Select objects first"));
            Host.EndTool();
        }
    }

    protected abstract int PickCount { get; }
    protected abstract Matrix4 Build(IReadOnlyList<Point2> picks, Point2 cursor, KeyModifiers mods);
    protected virtual bool Copy => false;
    /// <summary>How many copies: each further one transformed once more.</summary>
    protected virtual int CopyCount => 1;
    protected abstract string Description { get; }

    private KeyModifiers _mods;

    public override void PointerMoved(Point screen, Point2 world, KeyModifiers mods)
    {
        Cursor = world;
        _mods = mods;
        if (Picks.Count > 0) Host.Invalidate();
    }

    public override void PointerPressed(Point screen, Point2 world, PointerPointProperties props, KeyModifiers mods)
    {
        if (!props.IsLeftButtonPressed) return;
        Picks.Add(world);
        if (Picks.Count < PickCount)
        {
            Host.SetPrompt(Prompt);
            Host.Invalidate();
            return;
        }
        Apply(Build(Picks.Take(PickCount - 1).ToList(), world, mods), Targets);
        Host.EndTool();
    }

    /// <summary>Transforms <paramref name="targets"/> (or copies of them) with <paramref name="m"/>, as one undo step.</summary>
    protected void Apply(Matrix4 m, IReadOnlyList<Entity> targets)
    {
        var session = Host.Session;
        session.Execute(Description, () =>
        {
            if (Copy)
            {
                foreach (var step in Steps(m))
                {
                    var copies = targets.Select(t => t.CloneEntity()).ToList();
                    for (var i = 0; i < copies.Count; i++)
                    {
                        copies[i].Id = 0;
                        session.Document.AddEntity(copies[i], targets[i].Layer);
                    }
                    CadOps.Transform(copies, step);
                }
            }
            else
            {
                CadOps.Transform(targets, m);
            }
        });
    }

    /// <summary>The transform of each copy: once, twice, three times ...</summary>
    private IEnumerable<Matrix4> Steps(Matrix4 m)
    {
        var step = m;
        for (var i = 0; i < CopyCount; i++, step *= m) yield return step;
    }

    public override bool KeyDown(Key key, KeyModifiers mods)
    {
        if (key != Key.Escape) return false;
        Host.EndTool();
        return true;
    }

    public override void RenderOverlay(DrawingContext dc, ViewTransform view)
    {
        if (Picks.Count == 0) return;
        foreach (var step in Steps(Build(Picks, Cursor, _mods))) DrawPreview(dc, view, step, Targets);
        dc.DrawLine(PreviewPen, view.ToScreen(Picks[0]), view.ToScreen(Cursor));
    }

    /// <summary>The outlines of <paramref name="targets"/> as <paramref name="m"/> would put them.</summary>
    protected static void DrawPreview(DrawingContext dc, ViewTransform view, Matrix4 m, IEnumerable<Entity> targets)
    {
        foreach (var t in targets)
        {
            // A large mesh follows the cursor as its outer box: every triangle would take seconds per mouse move.
            var paths = t is SurfaceEntity { IsLarge: true } ? [BoxOutline(t.Bounds())] : t.ToPaths();
            foreach (var p in paths) DrawPath(dc, view, p.Transformed(m), PreviewPen);
        }
    }

    private static Path2 BoxOutline(BoundingBox b) => Path2.FromPoints(
        [new(b.Min.X, b.Min.Y), new(b.Max.X, b.Min.Y), new(b.Max.X, b.Max.Y), new(b.Min.X, b.Max.Y)], closed: true, b.Max.Z);
}

/// <summary>
/// Move, or with a number typed that many copies in a row, each as far from the one before as the second click is from
/// the first (reported in the cnc-aus-holz.at forum).
/// </summary>
public sealed class MoveTool : SelectionTransformTool
{
    private string _typed = "";

    /// <summary>The digits reach the tool before BamCam's single-key shortcuts.</summary>
    public override bool WantsPlainKeys => true;

    protected override int CopyCount => Copy ? int.Parse(_typed, System.Globalization.CultureInfo.InvariantCulture) : 1;
    protected override bool Copy => _typed.Length > 0;

    public override string Prompt
    {
        get
        {
            var step = Picks.Count == 0 ? T("Move: select base point") : T("Select destination point (Shift = constrain angle)");
            return Copy ? F("{0} copies", _typed) + "   " + T("[Backspace = correct]") + "    " + step : step + "   " + T("[type a number = that many copies]");
        }
    }

    public override bool KeyDown(Key key, KeyModifiers mods)
    {
        if (mods == KeyModifiers.None)
        {
            var digit = key switch
            {
                >= Key.D0 and <= Key.D9 => key - Key.D0,
                >= Key.NumPad0 and <= Key.NumPad9 => key - Key.NumPad0,
                _ => -1,
            };
            // Up to 999, no leading zero.
            if (digit > 0 && _typed.Length < 3 || digit == 0 && _typed.Length is > 0 and < 3) _typed += digit;
            else if (key == Key.Back && _typed.Length > 0) _typed = _typed[..^1];
            else if (digit < 0) return base.KeyDown(key, mods);
            Host.SetPrompt(Prompt);
            Host.Invalidate();
            return true;
        }
        return base.KeyDown(key, mods);
    }

    protected override int PickCount => 2;
    protected override string Description => Copy ? T("Copy") : T("Move");

    protected override Matrix4 Build(IReadOnlyList<Point2> picks, Point2 cursor, KeyModifiers mods)
    {
        var d = cursor - picks[0];
        if (mods.HasFlag(KeyModifiers.Shift)) d = SnapDirection(d);
        return Matrix4.Translation(d.X, d.Y);
    }
}

/// <summary>
/// Rotate (reported in the cnc-aus-holz.at forum): about Z with three clicks (centre, reference, new angle) as before,
/// or with a typed angle and Enter; X, Y and Z choose the axis. About X or Y the angle is typed; a click sets the
/// centre, else it is the centre of the selection.
/// </summary>
public sealed class RotateTool : SelectionTransformTool
{
    private char _axis = 'Z';
    private string _typed = "";

    /// <summary>X, Y, Z and the digits of the angle reach the tool before BamCam's single-letter shortcuts.</summary>
    public override bool WantsPlainKeys => true;

    public override string Prompt
    {
        get
        {
            var typed = _typed.Length > 0
                ? F("Angle: {0}°", _typed.Replace(".", Culture.NumberFormat.NumberDecimalSeparator)) + "   " + T("[Enter = rotate, Backspace = correct]") + "    "
                : "";
            if (_axis != 'Z')
                return typed + F("Rotate about {0}: type the angle and press Enter; a click sets the centre (else the centre of the selection). X, Y, Z: axis", _axis);
            return typed + Picks.Count switch
            {
                0 => T("Rotate: select center of rotation, or type the angle and press Enter (X, Y, Z: axis)"),
                1 => T("Select reference angle point"),
                _ => T("Select new angle"),
            };
        }
    }

    protected override int PickCount => 3;
    protected override string Description => T("Rotate");

    /// <summary>The typed angle in degrees, or null.</summary>
    private double? TypedAngle =>
        double.TryParse(_typed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>The centre of rotation: the clicked point (at the height of the selection's middle), else the selection's centre.</summary>
    private Point3 Centre()
    {
        var c = Targets.Aggregate(BoundingBox.Empty, (b, e) => b.Union(e.Bounds())).Center;
        return Picks.Count > 0 ? new Point3(Picks[0].X, Picks[0].Y, c.Z) : c;
    }

    private void Refresh()
    {
        Host.SetPrompt(Prompt);
        Host.Invalidate();
    }

    public override void PointerPressed(Point screen, Point2 world, PointerPointProperties props, KeyModifiers mods)
    {
        if (_axis == 'Z')
        {
            base.PointerPressed(screen, world, props, mods);
            return;
        }
        if (!props.IsLeftButtonPressed) return;
        Picks.Clear();
        Picks.Add(world);
        Refresh();
    }

    public override bool KeyDown(Key key, KeyModifiers mods)
    {
        if (mods == KeyModifiers.None)
        {
            string? add = key switch
            {
                >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
                >= Key.NumPad0 and <= Key.NumPad9 => ((char)('0' + (key - Key.NumPad0))).ToString(),
                Key.OemMinus or Key.Subtract when _typed.Length == 0 => "-",
                Key.OemPeriod or Key.OemComma or Key.Decimal when !_typed.Contains('.') => ".",
                _ => null,
            };
            if (add != null)
            {
                _typed += add;
                Refresh();
                return true;
            }
            switch (key)
            {
                case Key.X or Key.Y or Key.Z:
                    _axis = key.ToString()[0];
                    // About X or Y only the centre is clicked.
                    if (_axis != 'Z' && Picks.Count > 1) Picks.RemoveRange(1, Picks.Count - 1);
                    Refresh();
                    return true;
                case Key.Back when _typed.Length > 0:
                    _typed = _typed[..^1];
                    Refresh();
                    return true;
                case Key.Enter:
                    if (TypedAngle is { } angle) Rotate(angle);
                    return true;
            }
        }
        return base.KeyDown(key, mods);
    }

    private void Rotate(double degrees)
    {
        var m = Matrix4.Rotation(_axis, degrees, Centre());
        Apply(m, Targets);
        Host.EndTool();
    }

    public override void RenderOverlay(DrawingContext dc, ViewTransform view)
    {
        if (TypedAngle is { } angle)
        {
            var m = Matrix4.Rotation(_axis, angle, Centre());
            DrawPreview(dc, view, m, Targets);
            var c = view.ToScreen(new Point2(Centre().X, Centre().Y));
            dc.DrawLine(PreviewPen, new Point(c.X - 5, c.Y - 5), new Point(c.X + 5, c.Y + 5));
            dc.DrawLine(PreviewPen, new Point(c.X - 5, c.Y + 5), new Point(c.X + 5, c.Y - 5));
            return;
        }
        if (_axis == 'Z') base.RenderOverlay(dc, view);
    }

    protected override Matrix4 Build(IReadOnlyList<Point2> picks, Point2 cursor, KeyModifiers mods)
    {
        var c = picks[0];
        var reference = picks.Count > 1 ? (picks[1] - c).Angle : 0;
        var angle = (cursor - c).Angle - reference;
        if (picks.Count < 2) angle = 0;
        // Snap to 15° steps while Ctrl is held.
        if (mods.HasFlag(KeyModifiers.Control)) angle = Math.Round(angle / (Math.PI / 12)) * (Math.PI / 12);
        return Matrix4.RotationZ(angle, c);
    }
}

public sealed class MirrorTool : SelectionTransformTool
{
    public override string Prompt => Picks.Count == 0 ? T("Mirror: select first point of mirror line") : T("Select second point (Shift = constrain angle)");
    protected override int PickCount => 2;
    protected override bool Copy => true;
    protected override string Description => T("Mirror");

    protected override Matrix4 Build(IReadOnlyList<Point2> picks, Point2 cursor, KeyModifiers mods)
    {
        var a = picks[0];
        var b = cursor;
        if (mods.HasFlag(KeyModifiers.Shift))
        {
            var ang = Math.Round((b - a).Angle / (Math.PI / 12)) * (Math.PI / 12);
            b = a + Point2.FromAngle(ang, Math.Max(Point2.Distance(a, b), 1));
        }
        if (a.AlmostEquals(b)) return Matrix4.Identity;
        return Matrix4.Mirror(a, b);
    }
}

/// <summary>Picks a single point and reports it (e.g. MOP start point, machining origin).</summary>
public sealed class PickPointTool(string prompt, Action<Point2> picked) : ViewTool
{
    public override bool PicksPoints => true;

    public override string Prompt => prompt;

    public override void PointerPressed(Point screen, Point2 world, PointerPointProperties props, KeyModifiers mods)
    {
        if (!props.IsLeftButtonPressed) return;
        picked(world);
        Host.EndTool();
    }

    public override bool KeyDown(Key key, KeyModifiers mods)
    {
        if (key != Key.Escape) return false;
        Host.EndTool();
        return true;
    }
}

using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace Threads;

/// <summary>What to add for a thread at its holes.</summary>
public sealed record ThreadOptions
{
    public bool CentrePoint { get; init; } = true;
    public bool TappingHole { get; init; } = true;
    public bool ThreadOutline { get; init; }
    public bool ClearanceHole { get; init; }
    public ClearanceFit Fit { get; init; } = ClearanceFit.Medium;
    /// <summary>A drilling operation for the tapping holes.</summary>
    public bool Drill { get; init; }
    /// <summary>A thread milling or tapping operation for the thread.</summary>
    public ThreadOperation Operation { get; init; }
    /// <summary>Depth of the thread (positive, drawing units); the drill goes a little deeper.</summary>
    public double Depth { get; init; } = 10;
}

public enum ThreadOperation { None, ThreadMilling, Tapping }

/// <summary>The work of the plugin, apart from its window: the holes, the objects and operations, setting values.</summary>
public static class ThreadActions
{
    /// <summary>Millimetres per drawing unit.</summary>
    public static double MmPerUnit(DrawingUnits units) => units switch
    {
        DrawingUnits.Inches => 25.4,
        DrawingUnits.Centimeters => 10,
        DrawingUnits.Meters => 1000,
        DrawingUnits.Thousandths => 0.0254,
        _ => 1,
    };

    /// <summary>The centres of the selected circles and the points of selected point lists.</summary>
    public static List<Point2> Holes(IEnumerable<Entity> selection)
    {
        var holes = new List<Point2>();
        foreach (var e in selection)
        {
            if (e is CircleEntity c) holes.Add(c.Transform.Transform(c.Center).XY);
            else if (e is PointListEntity list) holes.AddRange(list.WorldPoints().Select(p => p.XY));
        }
        return holes;
    }

    /// <summary>
    /// Adds the objects (to the active layer) and operations (to the active part) for <paramref name="size"/> at
    /// <paramref name="holes"/>; returns the objects. Call inside an undoable change.
    /// </summary>
    public static List<Entity> Add(CadDocument doc, ThreadSize size, IReadOnlyList<Point2> holes, ThreadOptions options, bool german)
    {
        var k = 1 / MmPerUnit(doc.Units);
        var created = new List<Entity>();
        if (holes.Count == 0) return created;
        // Operations need circles at the holes: the tapping holes, drawn when an operation is wanted.
        var tapping = options.TappingHole || options.Drill || options.Operation != ThreadOperation.None;
        var circles = new List<Entity>();
        Entity Circle(Point2 at, double diameterMm) => doc.AddEntity(new CircleEntity { Center = new Point3(at.X, at.Y, 0), Diameter = diameterMm * k }, doc.ActiveLayer);

        if (options.CentrePoint)
        {
            var points = new PointListEntity();
            points.Points.AddRange(holes.Select(h => new Point3(h.X, h.Y, 0)));
            created.Add(doc.AddEntity(points, doc.ActiveLayer));
        }
        foreach (var h in holes)
        {
            if (tapping)
            {
                var c = Circle(h, size.TapDrill);
                circles.Add(c);
                created.Add(c);
            }
            if (options.ThreadOutline) created.Add(Circle(h, size.Major));
            if (options.ClearanceHole) created.Add(Circle(h, size.Clearance(options.Fit)));
        }

        var depth = Math.Max(options.Depth, 0);
        if (options.Drill)
        {
            var drill = new DrillOp { Name = $"{size.Name} {(german ? "Kernloch" : "tapping hole")}" };
            foreach (var c in circles) drill.PrimitiveIds.Add(c.Id);
            drill.HoleDiameter.Set(size.TapDrill * k);
            drill.ToolDiameter.Set(size.TapDrill * k);
            drill.TargetDepth.Set(-(depth + size.TapDrill * k * 0.5));
            doc.ActivePart.Operations.Add(drill);
        }
        if (options.Operation == ThreadOperation.ThreadMilling)
        {
            var mill = new ThreadMillOp { Name = $"{size.Name} {(german ? "Gewinde" : "thread")}" };
            foreach (var c in circles) mill.PrimitiveIds.Add(c.Id);
            SetThread(mill, size, doc.Units);
            mill.TargetDepth.Set(-depth);
            doc.ActivePart.Operations.Add(mill);
        }
        else if (options.Operation == ThreadOperation.Tapping)
        {
            var tap = new TapOp { Name = $"{size.Name} {(german ? "Gewinde" : "thread")}" };
            foreach (var c in circles) tap.PrimitiveIds.Add(c.Id);
            SetThread(tap, size, doc.Units);
            tap.TargetDepth.Set(-depth);
            doc.ActivePart.Operations.Add(tap);
        }
        return created;
    }

    /// <summary>The operations whose values a thread size can set: thread milling, tapping and drilling.</summary>
    public static IEnumerable<MachineOp> Operations(CadDocument doc) =>
        doc.Parts.SelectMany(p => p.Operations).Where(op => op is ThreadMillOp or TapOp or DrillOp);

    /// <summary>
    /// Sets the values of <paramref name="size"/> in an operation: diameter, pitch and depth of the thread for thread
    /// milling, the pitch (and the tap as tool) for tapping, the tapping drill for drilling. False for other operations.
    /// </summary>
    public static bool SetThread(MachineOp op, ThreadSize size, DrawingUnits units)
    {
        var k = 1 / MmPerUnit(units);
        switch (op)
        {
            case ThreadMillOp mill:
                mill.ThreadType.Set(ThreadType.Internal);
                mill.ThreadDiameter.Set(size.Major * k);
                mill.Pitch.Set(size.Pitch * k);
                mill.ThreadDepth.Set(size.ThreadDepth * k);
                return true;
            case TapOp tap:
                tap.Pitch.Set(size.Pitch * k);
                tap.ToolDiameter.Set(size.Major * k);
                return true;
            case DrillOp drill:
                drill.HoleDiameter.Set(size.TapDrill * k);
                drill.ToolDiameter.Set(size.TapDrill * k);
                return true;
            default:
                return false;
        }
    }
}

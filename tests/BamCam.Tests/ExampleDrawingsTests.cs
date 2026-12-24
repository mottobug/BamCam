using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.IO.Cb;
using MatmillPlugin;

namespace BamCam.Tests;

/// <summary>
/// The example drawings in <c>examples/</c>, one per kind of operation, each showing as many of its options as fit in
/// one drawing. Everything in them is made here (shapes, texts, the G-code of the NC file), so they carry no
/// third-party content. Set BAMCAM_WRITE_EXAMPLES=1 to write them again; the test checks that every operation in
/// them makes its toolpath without a warning. The 3D profile example is <see cref="PebbleExampleTests"/>.
/// </summary>
[Collection(GlobalLibrariesCollection.Name)]
public class ExampleDrawingsTests
{
    private static readonly string Dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../examples"));

    private sealed class Host : BamCam.Plugins.IPluginHost
    {
        public Version HostVersion => new(1, 0);
        public string Language => "en";
        public void AddCommand(BamCam.Plugins.PluginCommand command) { }
        public void Log(string message) { }
        public void AddImporter(BamCam.Plugins.FileFormat format, Func<string, CadDocument> read) { }
        public void AddExporter(BamCam.Plugins.FileFormat format, Action<CadDocument, string> write) { }
        public void AddPostMacro(string name, Func<BamCam.Plugins.PostMacroContext, string> evaluate) { }
        public void AddEntityType<TEntity>() where TEntity : ParametricEntity, new() { }

        public void AddOperation<TOp>(Action<ToolpathContext, TOp, Toolpath> generator) where TOp : MachineOp, new()
        {
            MachineOpFactory.Register(new TOp().XmlName, () => new TOp());
            ToolpathGenerator.RegisterGenerator(generator);
        }
    }

    public ExampleDrawingsTests() => new Plugin().Initialize(new Host());

    // ---------------------------------------------------------------- helpers

    private static CadDocument New(string name, Point3 stockMin, Point3 stockMax, string material = "Aluminium")
    {
        var doc = CadDocument.CreateNew();
        doc.Name = name;
        doc.Machining.Stock = new Stock { PMin = stockMin, PMax = stockMax, Material = material };
        doc.ActivePart.Name = name;
        return doc;
    }

    private static int Add(CadDocument doc, Entity e) => doc.AddEntity(e).Id;

    private static int Poly(CadDocument doc, bool closed, params Point2[] points) => Add(doc, new PolylineEntity(Path2.FromPoints(points, closed)));

    private static int Circle(CadDocument doc, double x, double y, double diameter) =>
        Add(doc, new CircleEntity { Center = new Point3(x, y, 0), Diameter = diameter });

    private static int Rect(CadDocument doc, double x, double y, double w, double h, double corner = 0) =>
        Add(doc, new RectEntity { LowerLeft = new Point3(x, y, 0), Width = w, Height = h, CornerRadius = corner });

    private static int Text(CadDocument doc, string text, double x, double y, double height, bool bold = false) =>
        Add(doc, new TextEntity { Text = text, Position = new Point3(x, y, 0), Height = height, Bold = bold });

    /// <summary>A star with sharp inner corners.</summary>
    private static int Star(CadDocument doc, double cx, double cy, double outer, double inner, int points = 5) =>
        Poly(doc, true, Enumerable.Range(0, 2 * points).Select(k =>
        {
            var a = Math.PI / 2 + Math.PI * k / points;
            var r = k % 2 == 0 ? outer : inner;
            return new Point2(cx + r * Math.Cos(a), cy + r * Math.Sin(a));
        }).ToArray());

    private static T Op<T>(CadDocument doc, string name, double tool, IEnumerable<int> objects, Action<T>? set = null) where T : MachineOp, new()
    {
        var op = new T { Name = name };
        op.PrimitiveIds.AddRange(objects);
        op.ToolDiameter.Set(tool);
        op.ClearancePlane.Set(10);
        op.StockSurface.Set(0);
        op.SpindleSpeed.Set(18000);
        op.CutFeedrate.Set(800);
        op.PlungeFeedrate.Set(200);
        set?.Invoke(op);
        doc.ActivePart.Operations.Add(op);
        return op;
    }

    private static void Depth(DepthOp op, double target, double increment)
    {
        op.TargetDepth.Set(target);
        op.DepthIncrement.Set(increment);
    }

    // ---------------------------------------------------------------- the examples

    /// <summary>Profile: outside with holding tabs and a tangent lead-in, roughing and finishing, inside with corner overcut, a wide slot, a chamfer.</summary>
    private static CadDocument Profile()
    {
        var doc = New("Profile", new Point3(-5, -5, -6), new Point3(125, 85, 0), "Plywood");
        var plate = Rect(doc, 0, 0, 120, 80, 8);
        var star = Star(doc, 30, 40, 18, 8);
        var slot = Poly(doc, false, new(60, 15), new(75, 25), new(90, 20), new(105, 30));
        var hole = Circle(doc, 90, 58, 20);

        Op<ProfileOp>(doc, "Outline roughing (tabs, tangent lead-in)", 6, [plate], op =>
        {
            Depth(op, -6, 2);
            op.InsideOutside.Set(InsideOutside.Outside);
            op.RoughingClearance.Set(0.3);
            op.HoldingTabs.Set(new HoldingTabSettings(TabMethod.Automatic, 6, 1.5, 4, 4, 0, 0, false, TabStyle.Triangle));
            op.LeadInMove.Set(new LeadMove(LeadMoveType.Tangent, 0, 4));
        });
        Op<ProfileOp>(doc, "Outline finishing (climb, one pass)", 6, [plate], op =>
        {
            Depth(op, -6, 6);
            op.InsideOutside.Set(InsideOutside.Outside);
            op.MillingDirection.Set(MillingDirection.Climb);
            op.HoldingTabs.Set(new HoldingTabSettings(TabMethod.Automatic, 6, 1.5, 4, 4, 0, 0, false, TabStyle.Triangle));
            op.CutFeedrate.Set(1200);
        });
        Op<ProfileOp>(doc, "Star inside (corner overcut, spiral lead-in)", 3, [star], op =>
        {
            Depth(op, -6, 1.5);
            op.InsideOutside.Set(InsideOutside.Inside);
            op.CornerOvercut.Set(true);
            op.LeadInMove.Set(new LeadMove(LeadMoveType.Spiral, 5));
        });
        Op<ProfileOp>(doc, "Slot along an open line (cut width 10)", 6, [slot], op =>
        {
            Depth(op, -3, 1.5);
            op.CutWidth.Set(10);
            op.StepOver.Set(0.5);
        });
        Op<ProfileOp>(doc, "Hole with a 30 degree chamfer (side profile)", 6, [hole], op =>
        {
            Depth(op, -6, 1);
            op.InsideOutside.Set(InsideOutside.Inside);
            op.SideProfile.Set(new SideProfile(SideProfileMethod.Slope, 30));
        });
        return doc;
    }

    /// <summary>Pocket: islands with a spiral lead-in and finish stepover, hatching, several pockets from a start point, inside offsets.</summary>
    private static CadDocument Pocket()
    {
        var doc = New("Pocket", new Point3(-5, -5, -10), new Point3(165, 105, 0));
        var outer = Rect(doc, 0, 0, 90, 60, 6);
        var round = Circle(doc, 25, 30, 16);
        var block = Rect(doc, 55, 20, 20, 20, 3);
        var oval = Poly(doc, true, Enumerable.Range(0, 48).Select(k => new Point2(125 + 25 * Math.Cos(k * Math.PI / 24), 30 + 15 * Math.Sin(k * Math.PI / 24))).ToArray());
        var small = new[] { Circle(doc, 15, 85, 14), Circle(doc, 45, 85, 14), Circle(doc, 75, 85, 14) };
        var frame = Rect(doc, 100, 65, 50, 35, 4);
        var core = Rect(doc, 115, 75, 20, 15);

        Op<PocketOp>(doc, "Pocket round two islands (spiral lead-in, finish stepover)", 6, [outer, round, block], op =>
        {
            Depth(op, -8, 2);
            op.StepOver.Set(0.45);
            op.FinishStepover.Set(0.1);
            op.FinishStepoverAtTargetDepth.Set(true);
            op.MillingDirection.Set(MillingDirection.Climb);
            op.LeadInMove.Set(new LeadMove(LeadMoveType.Spiral, 3));
        });
        Op<PocketOp>(doc, "Oval, horizontal hatching", 6, [oval], op =>
        {
            Depth(op, -4, 2);
            op.RegionFillStyle.Set(RegionFillStyle.HorizontalHatch);
        });
        Op<PocketOp>(doc, "Three pockets, nearest to the start point first", 6, small, op =>
        {
            Depth(op, -5, 2.5);
            op.StartPoint.Set(new OptionalPoint(new Point3(90, 85, 0)));
        });
        Op<PocketOp>(doc, "Frame round a core, inside offsets", 4, [frame, core], op =>
        {
            Depth(op, -3, 1.5);
            op.RegionFillStyle.Set(RegionFillStyle.InsideOffsets);
            op.StepOver.Set(0.5);
        });
        return doc;
    }

    /// <summary>Engrave: text and an open decorative curve.</summary>
    private static CadDocument Engrave()
    {
        var doc = New("Engrave", new Point3(-5, -5, -5), new Point3(125, 55, 0), "Brass");
        var text = Text(doc, "BamCam", 10, 25, 18);
        var wave = Poly(doc, false, Enumerable.Range(0, 61).Select(k => new Point2(5 + 110.0 * k / 60, 10 + 3 * Math.Sin(k * Math.PI / 6))).ToArray());
        Op<EngraveOp>(doc, "Text", 1, [text], op => Depth(op, -0.3, 0.3));
        Op<EngraveOp>(doc, "Wave line, two passes", 1, [wave], op => Depth(op, -0.6, 0.3));
        return doc;
    }

    /// <summary>V-engrave: lettering and a star with a flat bottom, cleared with the flat stepover.</summary>
    private static CadDocument VEngrave()
    {
        var doc = New("V-Engrave", new Point3(-5, -5, -10), new Point3(165, 65, 0), "Oak");
        var text = Text(doc, "BamCam", 5, 15, 20, bold: true);
        var star = Star(doc, 140, 30, 22, 9);
        Op<VEngraveOp>(doc, "Lettering, 60 degree bit", 6, [text], op =>
        {
            op.TargetDepth.Set(-3);
            op.VAngle.Set(60);
            op.Resolution.Set(0.1);
        });
        Op<VEngraveOp>(doc, "Star, flat bottom at 2 mm cleared", 6, [star], op =>
        {
            op.TargetDepth.Set(-2);
            op.VAngle.Set(90);
            op.TipDiameter.Set(0.2);
            op.ClearFlatAreas.Set(true);
            op.FlatStepover.Set(0.3);
        });
        return doc;
    }

    /// <summary>Drilling: canned cycle with pecking, a dwell at the bottom, spiral milled holes both ways.</summary>
    private static CadDocument Drilling()
    {
        var doc = New("Drilling", new Point3(-10, -10, -15), new Point3(110, 60, 0));
        var points = new PointListEntity();
        for (var k = 0; k < 5; k++) points.Points.Add(new Point3(10 + 20 * k, 10, 0));
        var row = Add(doc, points);
        var spots = new PointListEntity();
        for (var k = 0; k < 5; k++) spots.Points.Add(new Point3(10 + 20 * k, 25, 0));
        var spotRow = Add(doc, spots);
        var big = new[] { Circle(doc, 20, 45, 12), Circle(doc, 50, 45, 12) };
        var counterbore = new[] { Circle(doc, 80, 45, 16) };

        Op<DrillOp>(doc, "Peck drilling 5 mm (G83)", 5, [row], op =>
        {
            Depth(op, -12, 12);
            op.PeckDistance.Set(3);
            op.RetractHeight.Set(2);
            op.CutFeedrate.Set(150);
        });
        Op<DrillOp>(doc, "Spot drilling with a dwell (G82)", 6, [spotRow], op =>
        {
            Depth(op, -1.5, 1.5);
            op.Dwell.Set(0.5);
            op.CutFeedrate.Set(150);
        });
        Op<DrillOp>(doc, "12 mm holes, spiral milled clockwise, flat base", 6, big, op =>
        {
            Depth(op, -10, 10);
            op.DrillingMethod.Set(DrillingMethod.SpiralMill_CW);
            op.HoleDiameter.Set(12);
            op.SpiralFlatBase.Set(true);
            op.DrillLeadOut.Set(true);
            op.LeadOutLength.Set(1);
        });
        Op<DrillOp>(doc, "16 mm counterbore, spiral milled counter-clockwise", 6, counterbore, op =>
        {
            Depth(op, -4, 4);
            op.DrillingMethod.Set(DrillingMethod.SpiralMill_CCW);
            op.HoleDiameter.Set(16);
        });
        return doc;
    }

    /// <summary>Thread milling inside and outside, right and left hand, and tapping.</summary>
    private static CadDocument Threads()
    {
        var doc = New("Thread milling and tapping", new Point3(-10, -10, -20), new Point3(110, 40, 0));
        var core = Circle(doc, 15, 15, 8.5);
        var leftCore = Circle(doc, 40, 15, 10.2);
        var boss = Circle(doc, 70, 15, 16);
        var tapHoles = new PointListEntity();
        tapHoles.Points.Add(new Point3(95, 8, 0));
        tapHoles.Points.Add(new Point3(95, 22, 0));
        var taps = Add(doc, tapHoles);

        Op<ThreadMillOp>(doc, "M10 internal, bottom up", 6, [core], op =>
        {
            op.TargetDepth.Set(-12);
            op.ThreadType.Set(ThreadType.Internal);
            op.ThreadDiameter.Set(10);
            op.Pitch.Set(1.5);
            op.CutDirection.Set(ThreadMillDirection.BottomUp);
            op.SpindleSpeed.Set(8000);
        });
        Op<ThreadMillOp>(doc, "M12 left hand, top down, two radial passes", 8, [leftCore], op =>
        {
            op.TargetDepth.Set(-10);
            op.ThreadType.Set(ThreadType.Internal);
            op.ThreadDiameter.Set(12);
            op.Pitch.Set(1.75);
            op.ThreadHand.Set(ThreadHand.Left);
            op.CutDirection.Set(ThreadMillDirection.TopDown);
            op.RadialPasses.Set(2);
            op.SpindleSpeed.Set(8000);
        });
        Op<ThreadMillOp>(doc, "M16 external thread on a boss", 8, [boss], op =>
        {
            op.TargetDepth.Set(-8);
            op.ThreadType.Set(ThreadType.External);
            op.ThreadDiameter.Set(16);
            op.Pitch.Set(2);
            op.SpindleSpeed.Set(8000);
        });
        Op<TapOp>(doc, "M6 tapping (rigid, G84)", 6, [taps], op =>
        {
            op.TargetDepth.Set(-10);
            op.Pitch.Set(1);
            op.RetractHeight.Set(3);
            op.SpindleSpeed.Set(300);
        });
        return doc;
    }

    /// <summary>Drag knife: lettering, a star with sharp corners and a circle, with knife offset, swivel and overcut.</summary>
    private static CadDocument DragKnife()
    {
        var doc = New("Drag knife", new Point3(-5, -5, -0.5), new Point3(165, 55, 0), "Vinyl");
        var text = Text(doc, "BamCam", 5, 10, 30, bold: true);
        var star = Star(doc, 130, 25, 20, 8);
        var ring = Circle(doc, 130, 25, 50);
        Op<DragKnifeOp>(doc, "Lettering", 0, [text], op => SetKnife(op));
        Op<DragKnifeOp>(doc, "Star and ring", 0, [star, ring], op =>
        {
            SetKnife(op);
            op.SwivelAngle.Set(5);
            op.Overcut.Set(1);
        });
        return doc;

        static void SetKnife(DragKnifeOp op)
        {
            op.TargetDepth.Set(-0.1);
            op.DepthIncrement.Set(0.1);
            op.KnifeOffset.Set(0.25);
            op.SpindleSpeed.Set(0);
            op.SpindleDirection.Set(SpindleDirection.Off);
            op.CutFeedrate.Set(1500);
        }
    }

    /// <summary>Plasma: a bracket with holes, slots and a small hole, arc and line leads, a start point per shape.</summary>
    private static CadDocument Plasma()
    {
        var doc = New("Plasma", new Point3(-10, -10, -3), new Point3(170, 90, 0), "Mild steel");
        doc.Machining.PostProcessor = "GRBL Plasma";
        var outline = Poly(doc, true, new(0, 0), new(160, 0), new(160, 30), new(60, 80), new(0, 80));
        var holes = new[] { Circle(doc, 20, 20, 16), Circle(doc, 20, 60, 16), Circle(doc, 130, 15, 10) };
        var slot = Rect(doc, 60, 10, 40, 10, 5);
        var tiny = Circle(doc, 45, 40, 5);
        var plasma = Op<PlasmaOp>(doc, "Bracket (arc leads, probing, THC)", 0, [outline, .. holes, slot, tiny], op =>
        {
            op.SpindleSpeed.Set(0);
            op.SpindleDirection.Set(SpindleDirection.Off);
            // Entered for 3 mm mild steel at 45 A, as no cut data is chosen.
            op.KerfWidth.Set(1.5);
            op.CutFeedrate.Set(2200);
            op.PierceHeight.Set(3.8);
            op.PierceDelay.Set(0.4);
            op.CutHeight.Set(1.5);
            op.HeightControl.Set(TorchHeightControl.Probe);
            op.UseThc.Set(true);
            op.LeadIn.Set(PlasmaLead.Arc);
            op.LeadInLength.Set(5);
            op.LeadOut.Set(PlasmaLead.Line);
            op.LeadOutLength.Set(2);
            op.Overcut.Set(1);
            op.SmallHoleSize.Set(8);
            op.SmallHoleFeedrate.Set(1200);
        });
        // The outline starts at the bottom edge, the slot at its left end.
        plasma.WriteShapeStarts([(outline, new Point2(100, 0)), (slot, new Point2(60, 15))]);
        return doc;
    }

    /// <summary>Turning: facing, roughing with constant surface speed, a relief groove, a thread, a centre hole and boring.</summary>
    /// <summary>
    /// Helix profile: a bowl with an S-shaped wall in a plate, roughed level by level with a 6 mm ball nose and finished
    /// in one helix with a 4 mm one. The profile is drawn from the origin: X the radius, Y the height.
    /// </summary>
    private static CadDocument HelixProfile()
    {
        var doc = New("Helix profile", new Point3(0, 0, -20), new Point3(110, 110, 0), "Hardwood");
        doc.ActivePart.Name = "Bowl";
        // From the bottom (radius 0, 15 deep) to the rim (radius 40): two arcs that start and end level.
        var bulge = Math.Tan(Math.Atan2(7.5, 20) / 2);
        var profile = Add(doc, new PolylineEntity(new Path2([
            new Vertex(new Point3(0, -15, 0), bulge), new Vertex(new Point3(20, -7.5, 0), -bulge), new Vertex(new Point3(40, 0, 0))], false)));
        Op<HelixProfileOp>(doc, "Bowl roughing", 6, [profile], op =>
        {
            op.Center.Set(new Point2(55, 55));
            op.RoughingFinishing.Set(RoughingFinishing.Roughing);
            op.RoughingClearance.Set(0.5);
            op.DepthIncrement.Set(3);
            op.StepOver.Set(0.4);
            op.TargetDepth.Set(-15);
        });
        Op<HelixProfileOp>(doc, "Bowl finishing, one helix", 4, [profile], op =>
        {
            op.Center.Set(new Point2(55, 55));
            op.StepOver.Set(0.08);
            op.TargetDepth.Set(-15);
            op.CutFeedrate.Set(1500);
        });
        return doc;
    }

    private static CadDocument Turning()
    {
        // Lathe drawings: X along the spindle axis (Z of the lathe, 0 at the face), Y = minus the radius.
        var doc = New("Turning", new Point3(-62, -15, -15), new Point3(2, 15, 15), "Steel");
        doc.Machining.PostProcessor = "LinuxCNC Turn";
        doc.Machining.FastPlungeHeight = 0.2;
        var face = Poly(doc, false, new(0, 0), new(0, -15));
        var outline = Poly(doc, false, new(0, -7), new(-1, -8), new(-22, -8), new(-22, -11), new(-34, -11), new(-37, -14), new(-56, -14), new(-56, -15));
        var groove = Poly(doc, false, new(-22, -8), new(-22, -6.5), new(-18, -6.5), new(-18, -8));
        var thread = Poly(doc, false, new(-1, -8), new(-18, -8));
        var axis = Poly(doc, false, new(0, 0), new(-20, 0));
        var bore = Poly(doc, false, new(0, -6.5), new(-12, -6.5), new(-12, -5.5), new(-18, -5.5));

        TurningOp Lathe<T>(string name, double tool, int obj, Action<T> set) where T : TurningOp, new()
        {
            var op = Op<T>(doc, name, tool, [obj], o =>
            {
                // The radius of the stock, following it when the stock changes.
                o.StockSurface.Value = 15;
                o.StockSurface.State = ParamState.Auto;
                o.ClearancePlane.Set(2);
                o.SpindleSpeed.Set(1200);
                o.CutFeedrate.Set(0.15 * 1200);
                o.PlungeFeedrate.Set(0.05 * 1200);
            });
            set(op);
            return op;
        }
        Lathe<LatheFacingOp>("Facing", 0.8, face, op =>
        {
            op.DepthIncrement.Set(0.5);
            op.SurfaceSpeed.Set(180);
            op.MaxSpindleSpeed.Set(3000);
        });
        Lathe<LatheOp>("Roughing at 180 m/min (G96)", 0.8, outline, op =>
        {
            op.DepthIncrement.Set(1);
            op.RoughingClearance.Set(0.2);
            op.SurfaceSpeed.Set(180);
            op.MaxSpindleSpeed.Set(3000);
            op.LatheLeadInLength.Set(1);
        });
        Lathe<LatheOp>("Finishing", 0.4, outline, op =>
        {
            op.DepthIncrement.Set(2);
            op.SurfaceSpeed.Set(220);
            op.MaxSpindleSpeed.Set(3500);
            op.NoseCompensation.Set(NoseCompensation.Computed);
        });
        Lathe<LatheGrooveOp>("Relief groove, 3 mm blade", 3, groove, op =>
        {
            op.DepthIncrement.Set(1);
            op.PeckRetract.Set(0.3);
            op.StepOver.Set(0.8);
            op.FinishPass.Set(true);
            op.SurfaceSpeed.Set(80);
            op.MaxSpindleSpeed.Set(1500);
        });
        Lathe<LatheThreadOp>("Thread M16 x 2", 0.2, thread, op =>
        {
            op.Pitch.Set(2);
            op.ThreadType.Set(ThreadType.External);
            op.FirstCutDepth.Set(0.3);
            op.SpringPasses.Set(2);
            op.SpindleSpeed.Set(400);
        });
        Lathe<LatheDrillOp>("Drilling 10 mm, pecking", 10, axis, op =>
        {
            op.PeckDistance.Set(4);
            op.SpindleSpeed.Set(800);
            op.CutFeedrate.Set(0.1 * 800);
        });
        Lathe<LatheOp>("Boring to 13 mm diameter (internal)", 0.4, bore, op =>
        {
            op.TurningSide.Set(TurningSide.Internal);
            op.StockSurface.Set(5); // the radius of the drilled hole
            op.ClearancePlane.Set(4);
            op.DepthIncrement.Set(0.5);
            op.SpindleSpeed.Set(1500);
        });
        return doc;
    }

    /// <summary>
    /// Turning from one sketch: the part of Turning.cb as a fully dimensioned sketch (the outside with the relief groove,
    /// the face, the bore and the drilling axis), sized by variables, with a collar of 26 instead of 22 and a V groove in
    /// the face of the collar, turned with Turning Direction Face (issue 63). Each operation takes the edges it needs
    /// (Alt + click in BamCam), facing the whole sketch.
    /// </summary>
    private static CadDocument TurningSketch()
    {
        // Lathe drawings: X along the spindle axis (Z of the lathe, 0 at the face), Y = minus the radius.
        var doc = New("Turning (sketch)", new Point3(-62, -15, -15), new Point3(2, 15, 15), "Steel");
        doc.Machining.PostProcessor = "LinuxCNC Turn";
        doc.Machining.FastPlungeHeight = 0.2;
        var s = BamCam.Core.Sketching.Sketch.CreateNew();
        s.Variables =
        [
            new() { Name = "Thread", Expression = "16" }, new() { Name = "ThreadLength", Expression = "18" },
            new() { Name = "Chamfer", Expression = "1" }, new() { Name = "Groove", Expression = "4" },
            new() { Name = "Neck", Expression = "13" }, new() { Name = "Collar", Expression = "26" },
            new() { Name = "CollarLength", Expression = "12" }, new() { Name = "Body", Expression = "28" },
            new() { Name = "Length", Expression = "56" }, new() { Name = "Stock", Expression = "30" },
            new() { Name = "Bore", Expression = "13" }, new() { Name = "BoreDepth", Expression = "12" },
            new() { Name = "Pilot", Expression = "11" }, new() { Name = "PilotDepth", Expression = "18" },
            new() { Name = "DrillDepth", Expression = "20" },
            new() { Name = "FaceGroove", Expression = "21" }, new() { Name = "FaceGrooveWidth", Expression = "2" },
            new() { Name = "FaceGrooveDepth", Expression = "1" },
        ];
        // The vertices: position, and the expressions of their distance from the face (X) and from the axis (Y).
        (Point2 P, string X, string Y)[] v =
        [
            (new(0, -6.5), "0", "Bore / 2"),                                                       // 0 face, at the bore
            (new(0, -7), "0", "Thread / 2 - Chamfer"),                                             // 1 face, outside
            (new(-1, -8), "Chamfer", "Thread / 2"),                                                // 2
            (new(-18, -8), "ThreadLength", "Thread / 2"),                                          // 3 end of the thread
            (new(-18, -6.5), "ThreadLength", "Neck / 2"),                                          // 4 groove
            (new(-22, -6.5), "ThreadLength + Groove", "Neck / 2"),                                 // 5
            (new(-22, -13), "ThreadLength + Groove", "Collar / 2"),                                // 6 collar
            (new(-34, -13), "ThreadLength + Groove + CollarLength", "Collar / 2"),                 // 7
            (new(-35, -14), "ThreadLength + Groove + CollarLength + Body / 2 - Collar / 2", "Body / 2"), // 8 chamfer 45°
            (new(-56, -14), "Length", "Body / 2"),                                                 // 9
            (new(-56, -15), "Length", "Stock / 2"),                                                // 10
            (new(-12, -6.5), "BoreDepth", "Bore / 2"),                                             // 11 bore
            (new(-12, -5.5), "BoreDepth", "Pilot / 2"),                                            // 12
            (new(-18, -5.5), "PilotDepth", "Pilot / 2"),                                           // 13
            (new(0, 0), "0", "0"),                                                                 // 14 axis, at the origin
            (new(-20, 0), "DrillDepth", "0"),                                                      // 15
            // The V groove in the face of the collar: 90°, from the shoulder (where the outside crosses it) into the collar.
            (new(-22, -9.5), "ThreadLength + Groove", "FaceGroove / 2 - FaceGrooveWidth / 2"),     // 16
            (new(-23, -10.5), "ThreadLength + Groove + FaceGrooveDepth", "FaceGroove / 2"),        // 17
            (new(-22, -11.5), "ThreadLength + Groove", "FaceGroove / 2 + FaceGrooveWidth / 2"),    // 18
        ];
        // The edges: the face, the outside (with the groove 3-4-5-6), the bore, the drilling axis, the face groove. The
        // outside keeps the shoulder of the collar straight (turned first); the face groove is cut into it afterwards.
        int[][] chains = [[0, 1], [1, 2, 3, 4, 5, 6, 7, 8, 9, 10], [0, 11, 12, 13], [14, 15], [16, 17, 18]];
        var points = new Dictionary<int, int>(); // vertex -> one sketch point at it
        var edges = new Dictionary<(int, int), BamCam.Core.Sketching.SketchGeometry>();
        // Points that keep the same X (vertical edges) or Y (horizontal edges): one dimension for each such class.
        var sameX = Enumerable.Range(0, v.Length).ToArray();
        var sameY = Enumerable.Range(0, v.Length).ToArray();
        static int Root(int[] u, int i) => u[i] == i ? i : u[i] = Root(u, u[i]);
        foreach (var chain in chains)
            for (var k = 1; k < chain.Length; k++)
            {
                var (a, b) = (chain[k - 1], chain[k]);
                var line = s.AddLine(v[a].P, v[b].P);
                edges[(a, b)] = line;
                foreach (var (vertex, point) in new[] { (a, line.Points[0]), (b, line.Points[1]) })
                {
                    if (points.TryGetValue(vertex, out var at)) s.AddConstraint(BamCam.Core.Sketching.ConstraintKind.Coincident, [at, point]);
                    else points[vertex] = point;
                }
                if (Math.Abs(v[a].P.Y - v[b].P.Y) < 1e-9)
                {
                    s.AddConstraint(BamCam.Core.Sketching.ConstraintKind.Horizontal, [line.Id]);
                    sameY[Root(sameY, a)] = Root(sameY, b);
                }
                else if (Math.Abs(v[a].P.X - v[b].P.X) < 1e-9)
                {
                    s.AddConstraint(BamCam.Core.Sketching.ConstraintKind.Vertical, [line.Id]);
                    sameX[Root(sameX, a)] = Root(sameX, b);
                }
            }
        // The drilling axis starts at the origin: its X and Y need no dimension.
        s.AddConstraint(BamCam.Core.Sketching.ConstraintKind.Coincident, [points[14], BamCam.Core.Sketching.Sketch.OriginId]);
        var fixedX = Root(sameX, 14);
        var fixedY = Root(sameY, 14);
        // Lengths below the part, radii right of the face, each a step further out.
        var row = 0;
        foreach (var group in Enumerable.Range(0, v.Length).GroupBy(i => Root(sameX, i)).Where(g => g.Key != fixedX).OrderBy(g => -v[g.Key].P.X))
        {
            var i = group.OrderBy(j => v[j].P.Y).First();
            var d = s.AddConstraint(BamCam.Core.Sketching.ConstraintKind.HorizontalDistance, [BamCam.Core.Sketching.Sketch.OriginId, points[i]], [-1], v[i].X);
            (d.LabelX, d.LabelY) = (0, -20 - 3 * row++ - v[i].P.Y / 2);
        }
        var column = 0;
        foreach (var group in Enumerable.Range(0, v.Length).GroupBy(i => Root(sameY, i)).Where(g => g.Key != fixedY).OrderBy(g => -v[g.Key].P.Y))
        {
            var i = group.OrderBy(j => -v[j].P.X).First();
            var d = s.AddConstraint(BamCam.Core.Sketching.ConstraintKind.VerticalDistance, [BamCam.Core.Sketching.Sketch.OriginId, points[i]], [-1], v[i].Y);
            (d.LabelX, d.LabelY) = (6 + 4 * column++ - v[i].P.X / 2, 0);
        }
        BamCam.Core.Sketching.SketchSolver.Solve(s);
        var sketch = new SketchEntity();
        sketch.SetSketch(s);
        var id = Add(doc, sketch);
        IEnumerable<ContourRef> Edges(params (int, int)[] which) => which.Select(e => new ContourRef(id, edges[e].Id, Edge: true));
        var outside = Edges((1, 2), (2, 3), (3, 4), (4, 5), (5, 6), (6, 7), (7, 8), (8, 9), (9, 10)).ToList();

        TurningOp Lathe<T>(string name, double tool, IEnumerable<ContourRef> contours, Action<T> set) where T : TurningOp, new()
        {
            var op = Op<T>(doc, name, tool, [id], o =>
            {
                // The radius of the stock, following it when the stock changes.
                o.StockSurface.Value = 15;
                o.StockSurface.State = ParamState.Auto;
                o.ClearancePlane.Set(2);
                o.SpindleSpeed.Set(1200);
                o.CutFeedrate.Set(0.15 * 1200);
                o.PlungeFeedrate.Set(0.05 * 1200);
            });
            op.Contours.AddRange(contours);
            set(op);
            return op;
        }
        Lathe<LatheFacingOp>("Facing (the whole sketch)", 0.8, [], op =>
        {
            op.DepthIncrement.Set(0.5);
            op.SurfaceSpeed.Set(180);
            op.MaxSpindleSpeed.Set(3000);
        });
        Lathe<LatheOp>("Roughing the outside at 180 m/min (G96)", 0.8, outside, op =>
        {
            op.DepthIncrement.Set(1);
            op.RoughingClearance.Set(0.2);
            op.SurfaceSpeed.Set(180);
            op.MaxSpindleSpeed.Set(3000);
            op.LatheLeadInLength.Set(1);
        });
        Lathe<LatheOp>("Finishing the outside", 0.4, outside, op =>
        {
            op.DepthIncrement.Set(2);
            op.SurfaceSpeed.Set(220);
            op.MaxSpindleSpeed.Set(3500);
            op.NoseCompensation.Set(NoseCompensation.Computed);
        });
        // Turning Direction Face: the tool comes in along Z beside the thread and follows the groove across the face of
        // the collar. Finishing only: the groove is 1 deep, and roughing would cut from the front of the stock.
        Lathe<LatheOp>("Face groove in the collar (Turning Direction Face, its two edges)", 0.4, Edges((16, 17), (17, 18)), op =>
        {
            op.TurningDirection.Set(TurningDirection.Face);
            op.RoughingFinishing.Set(RoughingFinishing.Finishing);
            op.SpindleSpeed.Set(1500);
            op.CutFeedrate.Set(0.08 * 1500);
            op.PlungeFeedrate.Set(0.04 * 1500);
        });
        Lathe<LatheGrooveOp>("Relief groove, 3 mm blade (its three edges)", 3, Edges((3, 4), (4, 5), (5, 6)), op =>
        {
            op.DepthIncrement.Set(1);
            op.PeckRetract.Set(0.3);
            op.StepOver.Set(0.8);
            op.FinishPass.Set(true);
            op.SurfaceSpeed.Set(80);
            op.MaxSpindleSpeed.Set(1500);
        });
        Lathe<LatheThreadOp>("Thread M16 x 2 (its edge)", 0.2, Edges((2, 3)), op =>
        {
            op.Pitch.Set(2);
            op.ThreadType.Set(ThreadType.External);
            op.FirstCutDepth.Set(0.3);
            op.SpringPasses.Set(2);
            op.SpindleSpeed.Set(400);
        });
        Lathe<LatheDrillOp>("Drilling 10 mm, pecking (the axis)", 10, Edges((14, 15)), op =>
        {
            op.PeckDistance.Set(4);
            op.SpindleSpeed.Set(800);
            op.CutFeedrate.Set(0.1 * 800);
        });
        Lathe<LatheOp>("Boring to 13 mm diameter (the bore)", 0.4, Edges((0, 11), (11, 12), (12, 13)), op =>
        {
            op.TurningSide.Set(TurningSide.Internal);
            op.StockSurface.Set(5); // the radius of the drilled hole
            op.ClearancePlane.Set(4);
            op.DepthIncrement.Set(0.5);
            op.SpindleSpeed.Set(1500);
        });
        return doc;
    }

    [Fact]
    public void Turning_sketch_example_is_fully_constrained_and_follows_its_variables()
    {
        var doc = TurningSketch();
        var sketch = doc.AllEntities().OfType<SketchEntity>().Single();
        var s = sketch.GetSketch();
        Assert.Equal(BamCam.Core.Sketching.SketchStatus.FullyConstrained, BamCam.Core.Sketching.SketchSolver.Solve(s).Status);
        // The dimensions give the part of Turning.cb with a collar of 26: its end at 34 from the face, the bottom of the
        // face groove 1 into it at radius 10.5.
        bool Has(BamCam.Core.Sketching.Sketch k, double x, double y) => k.Points.Any(p => Math.Abs(p.X - x) < 1e-6 && Math.Abs(p.Y - y) < 1e-6);
        Assert.True(Has(s, -34, -13) && Has(s, -56, -15) && Has(s, -18, -5.5) && Has(s, -23, -10.5));
        // A longer thread moves the groove, the collar and the face groove with it; the overall length stays.
        s.Variables.Single(x => x.Name == "ThreadLength").Expression = "24";
        Assert.True(BamCam.Core.Sketching.SketchSolver.Solve(s).Solved);
        Assert.True(Has(s, -24, -6.5) && Has(s, -40, -13) && Has(s, -56, -15) && !Has(s, -34, -13) && Has(s, -29, -10.5));
    }

    [Fact]
    public void Turning_sketch_example_revolves_into_a_closed_body()
    {
        // Draw ▸ Surface ▸ Revolve Solid on the sketch, round the spindle axis: the turned part for a 3D print.
        var doc = TurningSketch();
        var sketch = doc.AllEntities().OfType<SketchEntity>().Single();
        var body = BamCam.Core.Cad.SurfaceBuilder.RevolveSolid(sketch.ToPaths(), Point2.Zero, new Point2(1, 0), out var notes);
        // The profile is drawn open (face, outside, bore): closed down to the axis, which is said. The face groove closes
        // along the shoulder and is taken out of the collar.
        Assert.NotEmpty(notes);
        Assert.NotEmpty(body.Faces);
        var v = body.Vertices;
        double volume = 0;
        for (var i = 0; i + 2 < body.Faces.Count; i += 3)
            volume += Point3.Dot(v[body.Faces[i]], Point3.Cross(v[body.Faces[i + 1]], v[body.Faces[i + 2]])) / 6;
        // Less than the bar of radius 15 and 56 long it is turned from, more than the core of radius 5.5 in it.
        Assert.InRange(volume, Math.PI * 5.5 * 5.5 * 56, Math.PI * 15 * 15 * 56);
        // Its length and its largest radius (the body, 28 across) as drawn.
        Assert.Equal(-56, v.Min(p => p.X), 6);
        Assert.Equal(14, v.Max(p => p.Z), 3);
    }

    [Fact]
    public void Turning_sketch_example_turns_the_groove_in_the_face_of_the_collar()
    {
        var doc = TurningSketch();
        var op = doc.ActivePart.Operations.OfType<LatheOp>().Single(o => o.TurningDirection.Value == TurningDirection.Face);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.True(tp.Warnings.Count == 0, string.Join(" | ", tp.Warnings));
        // Along Z down beside the thread (radius 8) and the collar (13), into the groove: 1 deep at radius 10.5.
        var path = tp.DisplaySegments(0.005).Select(s => s.To).ToList();
        Assert.All(path.Where(p => p.X > -21.5), p => Assert.InRange(-p.Y, 8.5, 13));
        // The virtual tip down to just above the bottom: the nose (radius 0.4) touches both flanks of the 90° groove.
        Assert.InRange(path.Min(p => p.X), -23, -22.85);

        // The simulation leaves the V groove in the collar.
        var paths = doc.ActivePart.Operations.Where(o => o.Enabled).ToDictionary(o => o, o => ToolpathGenerator.Generate(doc, o));
        var remaining = TurningSimulation.Remaining(doc, paths);
        bool Material(double x, double y) => remaining.Any(p => p.Contains(new Point2(x, y), 1e-6));
        Assert.False(Material(-22.4, -10.5));
        Assert.True(Material(-22.4, -12.5));
        Assert.True(Material(-23.5, -10.5));
    }

    [Fact]
    public void Turning_sketch_example_roughs_a_thicker_bar_from_its_diameter()
    {
        // The turning operations take the radius of the stock: a bar of 40 instead of 30 is faced and roughed from 20.
        var doc = TurningSketch();
        doc.Machining.Stock.Diameter = 40;
        double Outermost(string name)
        {
            var op = doc.ActivePart.Operations.Single(o => o.Name.StartsWith(name, StringComparison.Ordinal));
            var tp = ToolpathGenerator.Generate(doc, op);
            Assert.True(tp.Warnings.Count == 0, string.Join(" | ", tp.Warnings));
            // Where each cut starts and ends.
            var motions = tp.Moves.Where(m => m.IsMotion).ToList();
            return Enumerable.Range(1, motions.Count - 1).Where(i => motions[i].Kind == MoveKind.Feed)
                .Max(i => Math.Max(Math.Abs(motions[i - 1].To.Y), Math.Abs(motions[i].To.Y)));
        }
        // The first roughing level is one depth increment (1) below the radius, at 19; its cut starts depth increment
        // + 0.1 above it, at 20.1. Facing starts outside the bar.
        Assert.Equal(20.1, Outermost("Roughing"), 6);
        Assert.True(Outermost("Facing") > 20);
    }

    /// <summary>Trochoidal pocket and profile (matmill plugin): a pocket with an island, slots outside and inside, inside corners cleared.</summary>
    private static CadDocument Trochoidal()
    {
        var doc = New("Trochoidal milling", new Point3(-25, -25, -12), new Point3(165, 85, 0));
        var pocket = Rect(doc, 0, 0, 70, 60, 4);
        var island = Circle(doc, 35, 30, 20);
        var part = Rect(doc, 95, 5, 50, 50, 0);
        var window = Rect(doc, 110, 20, 20, 20, 0);

        Op<TrochoPocketOp>(doc, "Pocket round an island (mixed direction, spiral lead-in)", 6, [pocket, island], op =>
        {
            Depth(op, -10, 5);
            op.StepOver.Set(0.15);
            op.MillingDirection.Set(MillingDirection.Mixed);
            op.LeadInMove.Set(new LeadMove(LeadMoveType.Spiral, 3));
            op.ChordFeedrate.Set(2000);
            op.SpiralFeedrate.Set(500);
        });
        Op<TrochoProfileOp>(doc, "Outside slot, smooth chords", 6, [part], op =>
        {
            Depth(op, -10, 10);
            op.InsideOutside.Set(InsideOutside.Outside);
            op.CutWidth.Set(12);
            op.StepOver.Set(0.2);
            op.MillingDirection.Set(MillingDirection.Climb);
            op.SmoothChords.Set(true);
        });
        Op<TrochoProfileOp>(doc, "Inside, inside corners cleared", 6, [window], op =>
        {
            Depth(op, -10, 10);
            op.InsideOutside.Set(InsideOutside.Inside);
            op.CutWidth.Set(8);
            op.StepOver.Set(0.2);
            op.ClearInsideCorners.Set(true);
        });
        return doc;
    }

    /// <summary>The G-code of the NC file example: a spiral, written here.</summary>
    private static string SpiralGCode()
    {
        var lines = new List<string> { "(Spiral, made by BamCam's tests)", "G21 G90", "G0 Z5", "G0 X0 Y0", "G1 Z-0.5 F200" };
        for (var k = 1; k <= 120; k++)
        {
            var a = k * Math.PI / 12;
            var r = 0.25 * k;
            lines.Add(FormattableString.Invariant($"G1 X{r * Math.Cos(a):0.###} Y{r * Math.Sin(a):0.###} F800"));
        }
        lines.Add("G0 Z5");
        return string.Join("\n", lines) + "\n";
    }

    /// <summary>NC file: G-code from elsewhere put into the job between BamCam's own operations.</summary>
    private static CadDocument NcFile()
    {
        var doc = New("NC file", new Point3(-40, -40, -5), new Point3(40, 40, 0), "MDF");
        var border = Rect(doc, -35, -35, 70, 70, 5);
        Op<NcFileOp>(doc, "Spiral from a G-code file", 3, [], op => op.SourceFile.Set("NC file (spiral).nc"));
        Op<ProfileOp>(doc, "Border, cut out afterwards", 3, [border], op =>
        {
            Depth(op, -5, 2.5);
            op.InsideOutside.Set(InsideOutside.Outside);
        });
        return doc;
    }

    /// <summary>
    /// Sketches: a mounting plate whose size, corner radius and holes are driving dimensions of variables. The outline
    /// and the holes are two sketches, as an outside and an inside profile cut them.
    /// </summary>
    /// <summary>The radius of the shaft of the rotary axis example, and its length.</summary>
    private const double ShaftRadius = 20, ShaftLength = 140;

    /// <summary>
    /// The rotary (4th) axis (issue 54): one shaft, Ø 40 × 140, turning about Y. The part "Wrapped" is drawn as its surface
    /// unrolled (X 0 to π × 40 all round, Z the radius, the axis at Z 0) and wraps X onto A: a helical groove, an
    /// engraved wave, a waist as a 3D profile, a pocket, a star and four radial holes. The part "Indexed" is drawn in the
    /// machine's own coordinates (the axis along Y at X -40, which its machining origin makes X 0) and turns the shaft
    /// between operations: four flats at 0, 90, 180 and 270°, a cross hole at 0 and 90° and a keyway at 180°.
    /// </summary>
    private static CadDocument Rotary()
    {
        var round = 2 * Math.PI * ShaftRadius;
        var doc = New("Rotary axis", new Point3(0, 0, 0), new Point3(round, ShaftLength, ShaftRadius), "Aluminium");
        var wrapped = doc.ActivePart;
        wrapped.Name = "Wrapped";
        wrapped.Stock = new Stock { PMin = new Point3(0, 0, 0), PMax = new Point3(round, ShaftLength, ShaftRadius), Material = "Aluminium" };
        wrapped.Rotary.Wrap = true; // X onto A, true to size on the stock (Ø 40)
        var unrolled = new Layer("Wrapped (unrolled surface)");
        var machine = new Layer("Indexed (machine coordinates)");
        doc.Layers.Add(unrolled);
        doc.Layers.Add(machine);

        T On<T>(T op) where T : MachineOp
        {
            op.StockSurface.Set(ShaftRadius);
            op.ClearancePlane.Set(ShaftRadius + 5);
            return op;
        }
        int At(Layer layer, Entity e) => doc.AddEntity(e, layer).Id;
        int Line(Layer layer, params Point2[] points) => At(layer, new PolylineEntity(Path2.FromPoints(points, false)));

        // ---- wrapped: the unrolled surface
        var helix = Line(unrolled, new(0, 26), new(round, 36));
        var wave = Line(unrolled, Enumerable.Range(0, 49).Select(k => new Point2(round * k / 48, 42 + 1.5 * Math.Sin(4 * Math.PI * k / 48))).ToArray());
        var waist = At(unrolled, Waist(round));
        var pocket = At(unrolled, new RectEntity { LowerLeft = new Point3(15, 92, 0), Width = 30, Height = 12, CornerRadius = 3 });
        var star = At(unrolled, new PolylineEntity(Path2.FromPoints(Enumerable.Range(0, 10).Select(k =>
        {
            var a = Math.PI / 2 + Math.PI * k / 5;
            var r = k % 2 == 0 ? 7 : 3;
            return new Point2(90 + r * Math.Cos(a), 98 + r * Math.Sin(a));
        }).ToArray(), true)));
        var radial = new PointListEntity();
        for (var k = 0; k < 4; k++) radial.Points.Add(new Point3(round * k / 4, 114, 0));
        var holes = At(unrolled, radial);

        On(Op<ProfileOp>(doc, "Helical groove (one turn, 10 pitch)", 4, [helix], op =>
        {
            Depth(op, ShaftRadius - 2, 1);
            op.InsideOutside.Set(InsideOutside.Inside);
        }));
        On(Op<EngraveOp>(doc, "Engraved wave all round", 2, [wave], op => Depth(op, ShaftRadius - 0.5, 0.5)));
        On(Op<Profile3DOp>(doc, "Waist roughing (waterline)", 6, [waist], op =>
        {
            Depth(op, ShaftRadius - 6, 1.5);
            op.Profile3DMethod.Set(Profile3DMethod.WaterlineRough);
            op.RoughingClearance.Set(0.3);
            op.StepOver.Set(0.4);
            op.BoundaryMethod.Set(BoundaryMethod.BoundingBox);
        }));
        On(Op<Profile3DOp>(doc, "Waist finishing (lines round the shaft)", 4, [waist], op =>
        {
            Depth(op, ShaftRadius - 6, 6);
            op.ToolProfile.Set(ToolProfile.BallNose);
            op.Profile3DMethod.Set(Profile3DMethod.Horizontal);
            op.RoughingFinishing.Set(RoughingFinishing.Finishing);
            op.StepOver.Set(0.15);
            op.Resolution.Set(0.2);
            op.BoundaryMethod.Set(BoundaryMethod.BoundingBox);
        }));
        On(Op<PocketOp>(doc, "Pocket on the surface", 4, [pocket], op => Depth(op, ShaftRadius - 3, 1.5)));
        On(Op<ProfileOp>(doc, "Star outline", 2, [star], op =>
        {
            Depth(op, ShaftRadius - 1, 0.5);
            op.InsideOutside.Set(InsideOutside.Outside);
        }));
        On(Op<DrillOp>(doc, "Four radial holes (the axis turns to each)", 5, [holes], op =>
        {
            Depth(op, ShaftRadius - 10, 10);
            op.PeckDistance.Set(3);
            op.RetractHeight.Set(ShaftRadius + 2);
            op.CutFeedrate.Set(150);
        }));

        // ---- indexed: the machine's coordinates, the axis along Y at X -40
        var indexed = new Part { Name = "Indexed", MachiningOrigin = new OptionalPoint(new Point3(-40, 0, 0)) };
        indexed.Stock = new Stock
        {
            PMin = new Point3(-40 - ShaftRadius, 0, -ShaftRadius), PMax = new Point3(-40 + ShaftRadius, ShaftLength, ShaftRadius), Material = "Aluminium",
        };
        doc.Parts.Add(indexed);
        doc.ActivePartName = indexed.Name;
        // A flat 4 below the top is 2 × √(20² − 16²) = 24 wide; the area goes off the end of the shaft.
        var flat = At(machine, new RectEntity { LowerLeft = new Point3(-52, -10, 0), Width = 24, Height = 26 });
        var cross = new PointListEntity();
        cross.Points.Add(new Point3(-40, 8, 0));
        var crossHole = At(machine, cross);
        var keyway = Line(machine, new(-40, 122), new(-40, 134));
        foreach (var angle in new[] { 0, 90, 180, 270 })
            On(Op<FaceMillingOp>(doc, $"Flat at {angle}°", 6, [flat], op =>
            {
                Depth(op, ShaftRadius - 4, 2);
                op.RotaryIndex.Set(true);
                op.IndexAngle.Set(angle);
            }));
        foreach (var angle in new[] { 0, 90 })
            On(Op<DrillOp>(doc, $"Cross hole at {angle}°", 5, [crossHole], op =>
            {
                Depth(op, -ShaftRadius - 1, ShaftRadius + 1);
                op.PeckDistance.Set(4);
                op.RetractHeight.Set(ShaftRadius + 2);
                op.CutFeedrate.Set(150);
                op.RotaryIndex.Set(true);
                op.IndexAngle.Set(angle);
            }));
        On(Op<ProfileOp>(doc, "Keyway at 180°", 6, [keyway], op =>
        {
            Depth(op, ShaftRadius - 3, 1);
            op.InsideOutside.Set(InsideOutside.Inside);
            op.CutWidth.Set(6);
            op.RotaryIndex.Set(true);
            op.IndexAngle.Set(180);
        }));
        doc.ActivePartName = wrapped.Name;
        return doc;
    }

    /// <summary>
    /// The waist of the shaft, unrolled: the radius goes down from 20 to 14 and back between Y 50 and 86, all round
    /// (X 0 to <paramref name="round"/>); a mesh of the surface, Z the radius.
    /// </summary>
    private static SurfaceEntity Waist(double round)
    {
        var s = new SurfaceEntity();
        const int Nx = 64, Ny = 72;
        for (var j = 0; j <= Ny; j++)
        for (var i = 0; i <= Nx; i++)
        {
            var y = 50 + 36.0 * j / Ny;
            var dip = Math.Sin(Math.PI * (y - 50) / 36);
            s.Vertices.Add(new Point3(round * i / Nx, y, ShaftRadius - 6 * dip * dip));
        }
        for (var j = 0; j < Ny; j++)
        for (var i = 0; i < Nx; i++)
        {
            var a = j * (Nx + 1) + i;
            var c = a + Nx + 1;
            s.Faces.AddRange([a, a + 1, c + 1]);
            s.Faces.AddRange([a, c + 1, c]);
        }
        return s;
    }

    private static CadDocument Sketches()
    {
        var doc = New("Sketch (mounting plate)", new Point3(-5, -5, -6), new Point3(105, 65, 0), "Aluminium");
        List<BamCam.Core.Sketching.SketchVariable> Vars() =>
        [
            new() { Name = "Width", Expression = "100" }, new() { Name = "Height", Expression = "60" },
            new() { Name = "Corner", Expression = "8" }, new() { Name = "Edge", Expression = "10" },
            new() { Name = "Hole", Expression = "6.5" }, new() { Name = "Bore", Expression = "Height / 2" },
        ];

        // The outline: a rectangle on the origin with rounded corners.
        var plate = BamCam.Core.Sketching.Sketch.CreateNew();
        plate.Variables = Vars();
        Point2[] c = [new(0, 0), new(100, 0), new(100, 60), new(0, 60)];
        var l = new BamCam.Core.Sketching.SketchGeometry[4];
        for (var i = 0; i < 4; i++) l[i] = plate.AddLine(c[i], c[(i + 1) % 4]);
        for (var i = 0; i < 4; i++) plate.AddConstraint(BamCam.Core.Sketching.ConstraintKind.Coincident, [l[i].Points[1], l[(i + 1) % 4].Points[0]]);
        plate.AddConstraint(BamCam.Core.Sketching.ConstraintKind.Horizontal, [l[0].Id]);
        plate.AddConstraint(BamCam.Core.Sketching.ConstraintKind.Horizontal, [l[2].Id]);
        plate.AddConstraint(BamCam.Core.Sketching.ConstraintKind.Vertical, [l[1].Id]);
        plate.AddConstraint(BamCam.Core.Sketching.ConstraintKind.Vertical, [l[3].Id]);
        plate.AddConstraint(BamCam.Core.Sketching.ConstraintKind.Coincident, [l[0].Points[0], BamCam.Core.Sketching.Sketch.OriginId]);
        var w = plate.AddConstraint(BamCam.Core.Sketching.ConstraintKind.Distance, [l[0].Id], expression: "Width");
        (w.LabelX, w.LabelY) = (0, -9);
        var h = plate.AddConstraint(BamCam.Core.Sketching.ConstraintKind.Distance, [l[1].Id], expression: "Height");
        (h.LabelX, h.LabelY) = (10, 0);
        BamCam.Core.Sketching.SketchSolver.Solve(plate);
        var round = BamCam.Core.Sketching.SketchCommands.RoundCorners(plate, l.Select(x => x.Points[0]).ToList(), "Corner", chamfer: false, out _);
        BamCam.Core.Sketching.SketchCommands.Settle(plate, round, out _);
        var plateSketch = new SketchEntity();
        plateSketch.SetSketch(plate);
        var plateId = Add(doc, plateSketch);

        // The holes: four in the corners, Edge from the sides, and a bore in the middle.
        var holes = BamCam.Core.Sketching.Sketch.CreateNew();
        holes.Variables = Vars();
        var first = (BamCam.Core.Sketching.SketchGeometry?)null;
        foreach (var (x, y, ex, ey) in new[] { (10.0, 10.0, "Edge", "Edge"), (90.0, 10.0, "Width - Edge", "Edge"), (90.0, 50.0, "Width - Edge", "Height - Edge"), (10.0, 50.0, "Edge", "Height - Edge") })
        {
            var hole = holes.AddCircle(new(x, y), 3.25);
            var dx = holes.AddConstraint(BamCam.Core.Sketching.ConstraintKind.HorizontalDistance, [BamCam.Core.Sketching.Sketch.OriginId, hole.Points[0]], [1], ex);
            var dy = holes.AddConstraint(BamCam.Core.Sketching.ConstraintKind.VerticalDistance, [BamCam.Core.Sketching.Sketch.OriginId, hole.Points[0]], [1], ey);
            (dx.LabelX, dx.LabelY) = (0, y < 30 ? -y / 2 - 6 : 66 - y / 2);
            (dy.LabelX, dy.LabelY) = (x < 50 ? -x / 2 - 6 : 106 - x / 2, 0);
            if (first == null)
            {
                var d = holes.AddConstraint(BamCam.Core.Sketching.ConstraintKind.Diameter, [hole.Id], expression: "Hole");
                (d.LabelX, d.LabelY) = (16, 8);
                first = hole;
            }
            else
            {
                holes.AddConstraint(BamCam.Core.Sketching.ConstraintKind.Equal, [first.Id, hole.Id]);
            }
        }
        var bore = holes.AddCircle(new(50, 30), 15);
        var bx = holes.AddConstraint(BamCam.Core.Sketching.ConstraintKind.HorizontalDistance, [BamCam.Core.Sketching.Sketch.OriginId, bore.Points[0]], [1], "Width / 2");
        var by = holes.AddConstraint(BamCam.Core.Sketching.ConstraintKind.VerticalDistance, [BamCam.Core.Sketching.Sketch.OriginId, bore.Points[0]], [1], "Height / 2");
        // The bore's dimensions a step further out than the holes'.
        (bx.LabelX, bx.LabelY) = (0, -31);
        (by.LabelX, by.LabelY) = (-45, 0);
        var bd = holes.AddConstraint(BamCam.Core.Sketching.ConstraintKind.Diameter, [bore.Id], expression: "Bore");
        (bd.LabelX, bd.LabelY) = (18, 14);
        BamCam.Core.Sketching.SketchSolver.Solve(holes);
        var holesSketch = new SketchEntity();
        holesSketch.SetSketch(holes);
        var holesId = Add(doc, holesSketch);

        Op<ProfileOp>(doc, "Holes and bore (inside)", 3, [holesId], op =>
        {
            Depth(op, -6, 2);
            op.InsideOutside.Set(InsideOutside.Inside);
            op.LeadInMove.Set(new LeadMove(LeadMoveType.Spiral, 5));
        });
        Op<ProfileOp>(doc, "Outline (outside, tabs)", 6, [plateId], op =>
        {
            Depth(op, -6, 2);
            op.InsideOutside.Set(InsideOutside.Outside);
            op.HoldingTabs.Set(new HoldingTabSettings(TabMethod.Automatic, 6, 1.5, 4, 4, 0, 0, false, TabStyle.Triangle));
        });
        return doc;
    }

    [Fact]
    public void Sketch_example_is_fully_constrained_and_follows_its_variables()
    {
        var doc = Sketches();
        var sketches = doc.AllEntities().OfType<SketchEntity>().ToList();
        Assert.Equal(2, sketches.Count);
        foreach (var s in sketches)
            Assert.Equal(BamCam.Core.Sketching.SketchStatus.FullyConstrained, BamCam.Core.Sketching.SketchSolver.Solve(s.GetSketch()).Status);
        var holes = sketches[1].GetSketch();
        holes.Variables.Single(v => v.Name == "Width").Expression = "120";
        Assert.True(BamCam.Core.Sketching.SketchSolver.Solve(holes).Solved);
        Assert.Equal(110, holes.Geometry.Where(g => g.Kind == BamCam.Core.Sketching.SketchGeometryKind.Circle).Max(g => holes.P(g.Points[0]).X), 6);
    }

    // From STEP files, saved by the recordings of docs/tutorials/step-to-part.demo and two-sided-part.demo: only checked
    // here, not written.
    private const string StepPart = "STEP part (measuring adapter)", TwoSidedPart = "STEP part (exhaust adapter, two sides)";

    public static IEnumerable<object[]> Examples() =>
    [
        ["Profile"], ["Pocket"], ["Engrave"], ["V-Engrave"], ["Drilling"], ["Thread milling and tapping"], ["Drag knife"], ["Plasma"],
        ["Turning"], ["Turning (sketch)"], ["Trochoidal milling"], ["NC file"], ["Sketch (mounting plate)"], ["Helix profile"], ["Rotary axis"],
        [StepPart], [TwoSidedPart],
    ];

    private static CadDocument Build(string name) => name switch
    {
        "Profile" => Profile(),
        "Pocket" => Pocket(),
        "Engrave" => Engrave(),
        "V-Engrave" => VEngrave(),
        "Drilling" => Drilling(),
        "Thread milling and tapping" => Threads(),
        "Drag knife" => DragKnife(),
        "Plasma" => Plasma(),
        "Turning" => Turning(),
        "Turning (sketch)" => TurningSketch(),
        "Trochoidal milling" => Trochoidal(),
        "NC file" => NcFile(),
        "Sketch (mounting plate)" => Sketches(),
        "Helix profile" => HelixProfile(),
        "Rotary axis" => Rotary(),
        _ => throw new ArgumentException(name),
    };

    [Theory]
    [MemberData(nameof(Examples))]
    public void The_example_cuts_with_every_operation(string name)
    {
        var file = Path.Combine(Dir, name + ".cb");
        if (name is not (StepPart or TwoSidedPart) && Environment.GetEnvironmentVariable("BAMCAM_WRITE_EXAMPLES") == "1")
        {
            Directory.CreateDirectory(Dir);
            CbWriter.Save(Build(name), file);
            if (name == "NC file") File.WriteAllText(Path.Combine(Dir, "NC file (spiral).nc"), SpiralGCode());
        }
        Assert.True(File.Exists(file), file);
        var doc = CbReader.Load(file);
        var ops = doc.Parts.SelectMany(p => p.Operations).ToList();
        Assert.NotEmpty(ops);
        foreach (var op in ops)
        {
            // Text outlines come from the fonts of the system, which only the user interface reads: operations on text
            // alone are checked in BamCam itself (--generate), not here.
            if (TextEntity.OutlineProvider == null && op.PrimitiveIds.Count > 0 && op.PrimitiveIds.All(id => doc.FindEntity(id) is TextEntity)) continue;
            var tp = ToolpathGenerator.Generate(doc, op);
            Assert.True(tp.Warnings.Count == 0, $"{name} / {op.Name}: {string.Join(" | ", tp.Warnings)}");
            // Thread turning and tapping are single cycles: a few moves.
            Assert.True(tp.Moves.Count > 1, $"{name} / {op.Name}: {tp.Moves.Count} moves");
        }
    }
}

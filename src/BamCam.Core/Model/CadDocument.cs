using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Xml.Linq;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;

namespace BamCam.Core.Model;

public enum DrawingUnits { Millimeters, Inches, Centimeters, Meters, Thousandths, Unspecified }

public enum ToolpathVisibility { All, SelectedOnly }

public sealed class Layer
{
    private readonly ObservableCollection<Entity> _entities = [];

    public Layer(string name) => Name = name;

    [Category("Layer")]
    public string Name { get; set; }

    [Category("Layer")]
    public RgbColor Color { get; set; } = RgbColor.DefaultLayer;

    [Category("Layer"), Description("Display transparency, 0 = transparent, 1 = opaque.")]
    public double Alpha { get; set; } = 1;

    [Category("Layer")]
    public bool Visible { get; set; } = true;

    [Category("Layer"), Description("Locked layers cannot be selected or edited.")]
    public bool Locked { get; set; }

    [Category("Layer"), Description("Pen width used for display.")]
    public double PenWidth { get; set; } = 1;

    [Category("Layer"), Description(TagText.Note)]
    public string? Tag { get; set; }

    [Category("Clamps"), DisplayName("Clamps"),
     Description("The closed outlines on this layer are clamps that hold the stock: rapid moves over them go up above the clamp height, and cuts into them are reported.")]
    public bool IsClamp { get; set; }

    [Category("Clamps"), DisplayName("Clamp Height"),
     Description("Z of the top of the clamps. Rapid moves pass over them at this height plus the clearance of the operation (its clearance plane above the stock surface).")]
    public double ClampHeight { get; set; } = 20;

    /// <summary>Layer script source (kept verbatim).</summary>
    [Browsable(false)]
    public string? Script { get; set; }

    [Browsable(false)]
    public int ModificationCount { get; set; }

    [Category("Layer"), DisplayName("Number of Entities")]
    public int EntityCount => _entities.Count;

    [Browsable(false)]
    public ReadOnlyObservableCollection<Entity> Entities => new(_entities);

    [Browsable(false)]
    public List<XElement> Extensions { get; } = [];

    internal ObservableCollection<Entity> MutableEntities => _entities;

    public override string ToString() => Name;
}

/// <summary>The project: drawing (layers and entities) plus machining (parts and operations).</summary>
public sealed class CadDocument
{
    private int _nextId = 1;

    [Category("Drawing")]
    public string Name { get; set; } = "Untitled";

    [Category("Drawing")]
    public DrawingUnits Units { get; set; } = DrawingUnits.Millimeters;

    [Browsable(false)]
    public string? FilePath { get; set; }

    [Browsable(false)]
    public string FormatVersion { get; set; } = "0.9.8.0";

    [Browsable(false)]
    public ObservableCollection<Layer> Layers { get; } = [];

    [Browsable(false)]
    public ObservableCollection<Part> Parts { get; } = [];

    [Browsable(false)]
    public MachiningOptions Machining { get; } = new();

    [Browsable(false)]
    public string? ActiveLayerName { get; set; }

    [Browsable(false)]
    public string? ActivePartName { get; set; }

    [Category("Display"), DisplayName("Show Cut Widths")]
    public bool ShowCutWidths { get; set; }

    [Category("Display"), DisplayName("Show Direction Vector")]
    public bool ShowDirectionVector { get; set; } = true;

    [Category("Display"), DisplayName("Show Rapids")]
    public bool ShowRapids { get; set; } = true;

    [Category("Display"), DisplayName("Show Stock")]
    public bool ShowStock { get; set; } = true;

    [Category("Display"), DisplayName("Toolpath Visibility")]
    public ToolpathVisibility ToolpathVisibility { get; set; } = ToolpathVisibility.All;

    /// <summary>Drawing-level script source (kept verbatim).</summary>
    [Browsable(false)]
    public string? Script { get; set; }

    /// <summary>Unknown root-level XML children, preserved on save.</summary>
    [Browsable(false)]
    public List<XElement> Extensions { get; } = [];

    /// <summary>Dimensions placed in the drawing; they follow the objects they hold on to (<see cref="UpdateDimensions"/>).</summary>
    [Browsable(false)]
    public List<DrawingDimension> Dimensions { get; } = [];

    /// <summary>Lets the dimensions follow their objects, after a change.</summary>
    public void UpdateDimensions()
    {
        if (Dimensions.Count == 0) return;
        var cache = new Dictionary<Entity, List<AnchorPoint>>();
        foreach (var a in Dimensions.SelectMany(d => d.Anchors)) a.Follow(this, cache);
    }

    /// <summary>
    /// Deletes objects by <paramref name="delete"/>, and with them the dimensions that lose what they measure (issue 70).
    /// Those that find the same point on another object hold on to it, and those marked as lost before stay. Not for
    /// objects that are replaced (converted, trimmed): there the mark shows which dimension has to be placed again.
    /// </summary>
    public void DeleteWithDimensions(Action delete)
    {
        var lostBefore = Dimensions.Where(d => d.Lost).ToHashSet();
        delete();
        UpdateDimensions();
        Dimensions.RemoveAll(d => d.Lost && !lostBefore.Contains(d));
    }

    /// <summary>Raised after any structural or geometric modification.</summary>
    public event EventHandler? Changed;

    [Browsable(false)]
    public bool IsModified { get; set; }

    public void NotifyChanged()
    {
        IsModified = true;
        UpdateDimensions();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public static CadDocument CreateNew()
    {
        var doc = new CadDocument();
        doc.Layers.Add(new Layer("Default"));
        doc.ActiveLayerName = "Default";
        var part = new Part { Name = "Part1" };
        doc.Parts.Add(part);
        doc.ActivePartName = part.Name;
        doc.IsModified = false;
        return doc;
    }

    public Layer ActiveLayer
    {
        get
        {
            var layer = Layers.FirstOrDefault(l => l.Name == ActiveLayerName) ?? Layers.FirstOrDefault();
            if (layer == null)
            {
                layer = new Layer("Default");
                Layers.Add(layer);
            }
            ActiveLayerName = layer.Name;
            return layer;
        }
    }

    public Part ActivePart
    {
        get
        {
            var part = Parts.FirstOrDefault(p => p.Name == ActivePartName) ?? Parts.FirstOrDefault();
            if (part == null)
            {
                part = new Part { Name = "Part1" };
                Parts.Add(part);
            }
            ActivePartName = part.Name;
            return part;
        }
    }

    /// <summary>Whether a layer or part is the active one: ask before its name changes, as the active one is known by its name.</summary>
    public bool IsActive(object? layerOrPart) =>
        layerOrPart is Layer l ? ActiveLayer == l : layerOrPart is Part p && ActivePart == p;

    /// <summary>Makes a layer or part the active one, by the name it has now.</summary>
    public void SetActive(object? layerOrPart)
    {
        if (layerOrPart is Layer l) ActiveLayerName = l.Name;
        if (layerOrPart is Part p) ActivePartName = p.Name;
    }

    public IEnumerable<Entity> AllEntities() => Layers.SelectMany(l => l.Entities);

    public Entity? FindEntity(int id) => AllEntities().FirstOrDefault(e => e.Id == id);

    public int AllocateId() => _nextId++;

    /// <summary>Adds an entity to a layer, assigning a fresh id when it has none or a clashing one.</summary>
    public T AddEntity<T>(T entity, Layer? layer = null) where T : Entity
    {
        layer ??= ActiveLayer;
        if (entity.Id <= 0 || FindEntity(entity.Id) != null) entity.Id = AllocateId();
        else _nextId = Math.Max(_nextId, entity.Id + 1);
        entity.Layer = layer;
        layer.MutableEntities.Add(entity);
        return entity;
    }

    /// <summary>Adds an entity keeping its id as read from a file.</summary>
    public void AddLoadedEntity(Entity entity, Layer layer)
    {
        _nextId = Math.Max(_nextId, entity.Id + 1);
        entity.Layer = layer;
        layer.MutableEntities.Add(entity);
    }

    public bool RemoveEntity(Entity entity)
    {
        var layer = entity.Layer;
        if (layer == null || !layer.MutableEntities.Remove(entity)) return false;
        entity.Layer = null;
        return true;
    }

    public void MoveEntity(Entity entity, Layer target)
    {
        if (entity.Layer != target) MoveEntities([entity], target, target.Entities.Count);
    }

    /// <summary>
    /// Moves objects to <paramref name="target"/> at <paramref name="index"/>, counted in the layer as it is before the
    /// move; they may come from any layers, also from the target itself, and keep their order among each other.
    /// </summary>
    public void MoveEntities(IReadOnlyCollection<Entity> entities, Layer target, int index)
    {
        var chosen = entities.ToHashSet();
        var moving = Layers.SelectMany(l => l.Entities).Where(chosen.Contains).ToList();
        index -= target.Entities.Take(index).Count(chosen.Contains);
        foreach (var entity in moving)
        {
            entity.Layer?.MutableEntities.Remove(entity);
            entity.Layer = target;
        }
        foreach (var entity in moving) target.MutableEntities.Insert(Math.Clamp(index++, 0, target.MutableEntities.Count), entity);
    }

    /// <summary>
    /// Moves operations (in the given order) to <paramref name="target"/> at <paramref name="index"/>, counted in the
    /// target part as it is before the move; they may come from any parts, also from the target itself.
    /// </summary>
    public void MoveOperations(IReadOnlyList<MachineOp> ops, Part target, int index)
    {
        foreach (var op in ops)
        {
            var from = Parts.FirstOrDefault(p => p.Operations.Contains(op));
            if (from == null) continue;
            var i = from.Operations.IndexOf(op);
            // Removing an operation before the insertion point of the same part moves that point up.
            if (from == target && i < index) index--;
            from.Operations.RemoveAt(i);
        }
        foreach (var op in ops) target.Operations.Insert(Math.Clamp(index++, 0, target.Operations.Count), op);
    }

    /// <summary>
    /// Moves layers to <paramref name="index"/> in the drawing, counted in the list as it is before the move; several keep
    /// their order among each other (issue 64).
    /// </summary>
    public void MoveLayers(IReadOnlyList<Layer> layers, int index) => Reorder(Layers, layers, index);

    /// <summary>
    /// Moves parts to <paramref name="index"/> under Machining (the order their G-code is written in), counted in the list
    /// as it is before the move; several keep their order among each other (issue 64).
    /// </summary>
    public void MoveParts(IReadOnlyList<Part> parts, int index) => Reorder(Parts, parts, index);

    private static void Reorder<T>(ObservableCollection<T> list, IReadOnlyList<T> items, int index)
    {
        var moving = items.Distinct().Where(list.Contains).OrderBy(list.IndexOf).ToList();
        foreach (var item in moving)
        {
            var i = list.IndexOf(item);
            // Taking out an item before the insertion point moves that point up.
            if (i < index) index--;
            list.RemoveAt(i);
        }
        foreach (var item in moving) list.Insert(Math.Clamp(index++, 0, list.Count), item);
    }

    /// <summary>
    /// Copies of <paramref name="ops"/> inserted into <paramref name="target"/> at <paramref name="index"/>, in their order,
    /// with the same drawing objects and values. Each keeps its name while no operation of the drawing has it, else
    /// gets "name (2)", "name (3)", ...
    /// </summary>
    public List<MachineOp> CopyOperations(IReadOnlyList<MachineOp> ops, Part target, int index)
    {
        var taken = Parts.SelectMany(p => p.Operations).Select(o => o.Name).ToHashSet(StringComparer.Ordinal);
        var copies = new List<MachineOp>();
        foreach (var op in ops)
        {
            var copy = op.CloneOp();
            var name = op.Name;
            for (var n = 2; taken.Contains(name); n++) name = $"{op.Name} ({n})";
            copy.Name = name;
            taken.Add(name);
            target.Operations.Insert(Math.Clamp(index++, 0, target.Operations.Count), copy);
            copies.Add(copy);
        }
        return copies;
    }

    public BoundingBox Bounds(bool visibleOnly = true)
    {
        var b = BoundingBox.Empty;
        foreach (var l in Layers)
        {
            if (visibleOnly && !l.Visible) continue;
            foreach (var e in l.Entities)
                if (!visibleOnly || !e.Hidden) b = b.Union(e.Bounds());
        }
        return b;
    }

    public string UniqueLayerName(string prefix = "Layer")
    {
        for (var i = 1; ; i++)
        {
            var name = $"{prefix}{i}";
            if (Layers.All(l => l.Name != name)) return name;
        }
    }

    public string UniquePartName(string prefix = "Part")
    {
        for (var i = 1; ; i++)
        {
            var name = $"{prefix}{i}";
            if (Parts.All(p => p.Name != name)) return name;
        }
    }
}

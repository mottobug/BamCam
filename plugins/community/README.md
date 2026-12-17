# Community plugins

Plugins written by BamCam users, shared here so that others can find and use them.

**Use at your own risk.** They are checked to build and to do what they say, but they are not tested like BamCam
itself. A plugin runs with the same rights as BamCam, and BamCam asks once before it loads one. Please report problems
as an [issue](https://github.com/mottobug/BamCam/issues) with the plugin's name in the title.

## Using a plugin

Every [BamCam release](https://github.com/mottobug/BamCam/releases) has a ZIP file per community plugin, named
`community-<Author>.<Name>-<version>.zip`. Install it with **Tools ▸ Plugins ▸ Install from ZIP...** and restart
BamCam.

## The plugins

| Plugin | Author | What it does |
|---|---|---|
| [Plugin Demos (Example)](BamCam.Example) | BamCam project | For plugin authors: one menu entry per way of writing a plugin (simple command, many values with AskValues, own window, mouse tool, changing the selection, parametric object, machining operation, file format, G-code), each in its own file. |
| [Wrap G-Code](GeoffRoy.WrapGCode) | Geoffrey G Roy | Plugins ▸ Wrap G-Code (X to A): turns a G-code file for a 4th axis by replacing the X values with A angles between a start and an end angle. |
| [Revolve XY](GeoffRoy.RevolveXY) | Geoffrey G Roy | Plugins ▸ Revolve XY...: revolves a shape drawn in X,Y about the Z axis (X is the radius, Y the height) through an angle up to 360° and makes a surface of it. |
| [Remove Arcs](GeoffRoy.RemoveArcs) | Geoffrey G Roy | Edit ▸ Remove Arcs: replaces arcs, circles and splines by polylines of straight lines within a chord tolerance. |
| [Voronoi Pattern](GeoffRoy.Voronoi) | Geoffrey G Roy | Plugins ▸ Voronoi Pattern...: fills a closed shape with a Voronoi pattern from a grid or a point list, as cells or as pockets with walls of a border thickness between them. |
| [DSMExport](GeoffRoy.DSMExport) | Geoffrey G Roy | Plugins ▸ DSMExport...: exports the selected 2D shapes as a text file for import into DesignSpark Mechanical, as straight lines or splines. |
| [Combine Surfaces](GeoffRoy.SurfaceCombine) | Geoffrey G Roy | Plugins ▸ Combine Surfaces...: makes a new surface from two selected surfaces on a square grid, with Z = primary + , − or × secondary. |
| [Hatch](GeoffRoy.Hatch) | Geoffrey G Roy | Draw ▸ Hatch...: fills closed shapes with a hatch pattern (ANSI31 to ANSI38 and AutoCAD-style `.pat` files) as a hatch object that can be changed later. |
| [Shape Surface](GeoffRoy.ShapeSurface) | Geoffrey G Roy | Plugins ▸ Shape Surface...: makes a 3D surface inside closed shapes whose depth depends on the distance from the edge. |
| [Slotter](GeoffRoy.Slotter) | Geoffrey G Roy | Machining ▸ Slotter: a machining operation that cuts a horizontal slot into a vertical edge of the stock with a slot cutter. |
| [Inlay Path](GeoffRoy.InlayPath) | Geoffrey G Roy | Plugins ▸ Inlay Path...: rounds every corner of closed shapes with the cutter radius, so that the pocket and the plug of an inlay can be cut exactly with that cutter and fit. |

## Adding or changing a plugin

See [Sharing a plugin](../../docs/plugins.md#sharing-a-plugin) for the steps, done entirely on the GitHub website.

The rules in short:

- **One folder per plugin**, named `<Author>.<Name>`, for example `GeoffRoy.Revolve`. Start from a copy of
  [`_Template`](_Template).
- **Source code only.** No DLLs or other built files: the build makes the plugin from the source, so everyone can see
  what it does.
- **A `README.md`** in the folder: what the plugin does, how to use it, the author, the version and the licence. Add a
  line for it to the table above.
- **A licence that lets others use and change it**, MIT like BamCam if you have no other wish.
- **Changes** come as a pull request, like the first version. Raise `<Version>` in the `.csproj` with each change.

A plugin that many people use and that has proved itself can later come with BamCam itself, with its author's consent.

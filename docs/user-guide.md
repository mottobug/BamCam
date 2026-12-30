# BamCam user guide

This guide walks through BamCam from the first start to G-code. BamCam works like CamBam: you draw (or import)
geometry, add machining operations to it, generate toolpaths and let a post processor write the G-code.

**Video tutorials** (English and German, spoken and with subtitles) are on the [website](https://mottobug.github.io/BamCam/#tutorials) (Help ▸ Video Tutorials opens them in the language of BamCam).

## 1. Install and first start

Download the package for your system from the [releases](https://github.com/mottobug/BamCam/releases):

- **Windows** (10 version 1607 or later, or 11; 64 bit; not Windows 7 or 8): `BamCam-x.y.z-win-x64-setup.exe`
  (installer) or the `.zip` (unpack and run `BamCam.exe`).
- **macOS:** in Terminal
  `curl -fsSL https://raw.githubusercontent.com/mottobug/BamCam/main/install-macos.sh | bash` installs the latest
  release for Apple Silicon or Intel into `/Applications` and starts without a warning (run it again to update;
  `| bash -s -- --beta` for the newest beta). Or the `.zip` for Apple Silicon (`osx-arm64`) or Intel (`osx-x64`) from
  the browser: the app is not notarised, so macOS asks first. Try to open it once, then choose "Open Anyway" in System
  Settings ▸ Privacy & Security (before macOS 15: right click ▸ Open), or run
  `xattr -dr com.apple.quarantine /Applications/BamCam.app` in Terminal.
- **Linux:** in a terminal
  `curl -fsSL https://raw.githubusercontent.com/mottobug/BamCam/main/install-linux.sh | bash` installs the latest
  release with the package manager (the `.deb` with apt, the `.rpm` with dnf, zypper or rpm; run it again to update;
  `| bash -s -- --beta` for the newest beta, `--user` without root into `~/.local`). Or by hand: the `.deb` (Debian,
  Ubuntu, Linux Mint, LinuxCNC) or `.rpm` (Fedora, openSUSE) for x64 or arm64,
  installed with the package manager: `sudo apt install ./BamCam-x.y.z-linux-x64.deb` or
  `sudo dnf install ./BamCam-x.y.z-linux-x64.rpm`. That gives the command `bamcam`, a menu entry and the file type; a
  newer package is installed the same way over it, and `sudo apt remove bamcam` / `sudo dnf remove bamcam` removes it.
  Or the `.AppImage` for x86_64 or aarch64: make it executable (`chmod +x`) and start it, nothing to install. Or the
  `.tar.gz` for x64 or arm64: unpack and run `BamCam`, or `install.sh` for a menu entry and the file type.
  If the window flickers when the mouse moves or shows what is behind it (some graphics drivers, often without a
  compositor, e.g. on LinuxCNC machines), start BamCam with software drawing: `BAMCAM_RENDERING=software ./BamCam`
  (or `./BamCam-...AppImage --rendering software`). The message window then shows the mode.

At the first start BamCam asks whether it may check for new versions once a day (only the version list is
requested from GitHub). The interface follows the system language (English or German); Tools ▸ Options changes it.
To change single texts, choose Tools ▸ Edit Language File: search for the text, double-click its cell in the
column *Own text*, type your wording and save. Own texts apply at once and stay after updates; an empty cell
uses the built-in text again.

**Bringing your settings along:** Tools ▸ Import from CamBam copies the CAM styles, tool libraries and post processors
of a CamBam data folder (also from another computer or a copied folder) into BamCam, where they can be edited. Files
that exist already are kept, and so are post processors named like a built-in one. Tools ▸ Export Configuration saves settings, libraries, post processors, cut data, translations and
plugins in one `.zip` file, for a backup or a new computer; drawings are not part of it. Tools ▸ Import Configuration
restores such a file: files with the same name are overwritten, and the previous state is saved first in the folder
`backups` of the system folder. Permissions do not come along: BamCam asks again before it runs scripts, post-build
commands and plugins.

## 2. The window

| Area | What it is for |
|---|---|
| Menu and toolbar | All commands; the toolbar has the common ones (drawing tools, snapping, align, operations, generate, G-code, the sketch mode). |
| **Drawing** tab (left) | Layers with their objects, parts with their machining operations. Right-click for more. Several operations or parts selected with Ctrl or Shift are enabled or disabled together: Space, right-click ▸ Disable, or *Enabled* in the properties. Disabled ones and hidden layers are light grey and in italics. Drag objects onto another layer, and operations onto another operation (before or after it) or a part to reorder or move them (with `Ctrl` held, `Option` on a Mac, operations are copied). Drag a layer onto another layer, or a part onto another part, to put it before or after it (upper or lower half of the row): the order of the parts is the order their G-code is written in. Double-click an object to edit it as in the drawing: a sketch in the sketch mode, a text in its dialog, a script object in the script editor, other objects by their points. |
| **System** tab (left) | Configuration, post processors, CAM styles and tool libraries. Changes to a post processor are saved at once to its `.cbpp` file in the `post` folder of the system folder; a built-in post or one of a CamBam installation is saved there as a copy of the same name, which takes its place from then on (CamBam's file stays unchanged). Right-click *CAM Styles* or *Tools* for a new library; a library of a CamBam installation is read-only until you copy it to BamCam (right-click it). Branches stay open or closed as you leave them. In own style libraries right-click for new, duplicate or delete style, or to delete the whole library (its file, after a question); click a style to edit its name, parent style and values (D = inherited) below the tree, double-click it for a window of its own. A new name goes to the open drawing too; other drawings keep the old one. A style holds values for every kind of operation; *Show values for* only chooses which are shown, and the next style opens with the same kind. Each style opens in one window. Double-click a tool (or right-click ▸ Edit Tool) to edit it in a window that draws it to scale beside its values: a turning insert in its holder angle with its nose, the part and the feed direction, a grooving blade, a drill, a thread tool or a milling cutter, so that a wrong value (an approach angle, a corner radius) shows at once. |
| Properties (left, below) | Settings of whatever is selected: object, operation, part, layer, drawing. `?` shows the help text. |
| Drawing view | Left button selects (click, window from left to right, crossing window from right to left); Shift + left drag on a selected object moves the whole selection (Esc cancels; Ctrl as well keeps the move horizontal, vertical or in 15° steps), as in CamBam; middle button or wheel pans and zooms (without a middle button, as on a notebook: hold Space and drag with the left button, or use the arrow keys); Alt (or AltGr) + left drag rotates (Tools ▸ Options ▸ Rotation Mode also allows holding the middle or right button and dragging with the left one, as in CamBam, or rotating with the middle or the right button alone: *Middle Drag* rotates with the middle button and pans with Ctrl or Shift + middle button, *Right Drag* rotates with the right button and opens the context menu on a right click without moving); the axis indicator in the lower left corner shows the direction of view, a click on an arrow tip looks along that axis (Z: XY plane, Y: XZ, X: YZ) and a click on its centre gives the isometric view (View ▸ Show Axis Indicator hides it); a double-click into empty space goes back to the view from above onto the XY plane. The drawing tools draw in the XY plane: in a view that sees it edge-on (XZ, YZ) they take no points, and the status bar says to switch to a view onto the XY plane; right button opens the context menu. 3D meshes appear as shaded surfaces; View ▸ Shade Surfaces switches to wireframes. Lines and toolpaths always lie over a surface, even when they run behind it. |
| Messages (bottom) | What BamCam did, warnings and errors. |
| Prompt bar (above the drawing) | What the active command expects next. |

## 3. Drawing

**Tools** (Draw menu, toolbar, keys): line, polyline (`P`), arc (`A`), spline, circle (`C`), rectangle (`R`),
point list (`D`), text (`T`). Left click sets points, Enter or a middle click finishes, Esc cancels.
The active tool is highlighted in the toolbar. While a tool takes points (drawing, move, rotate, picking a point) the cursor
is a cross with a small white square on the snapped point the next click gives: with snapping it moves in grid steps or
jumps to the object point. Selecting has the normal arrow.

**Exact sizes:** after the first point, simply type a value; the label at the cursor shows it:

- polyline / line: `25` = segment length towards the cursor, `25<30` = 25 at 30° (counter-clockwise from +X),
  `<90` = direction only; Enter places the point, so you can draw by keyboard;
- circle and flat spiral: the diameter; rectangle and ellipse: `40x20`;
- hold **Shift** to snap the direction to 15° steps; Backspace corrects the value.

**More shapes** (Draw ▸ More):

- **Ellipse:** two corners of the rectangle round it, like the rectangle. It becomes a closed polyline of arcs
  (within 0.005 mm of the true ellipse), with points at the ends of both axes.
- **Tangent:** select two circles, arcs or single points (a point list with one point), then choose Tangent. The
  lines touching both are shown; the one nearest to the cursor is highlighted, a click draws it. On an arc only the
  lines touching the arc itself are offered.
- **Flat Spiral:** asks for the stepover and the direction, then the centre and the radius are clicked like a
  circle (or the diameter is typed). The spiral is made of half circles from the centre out to the radius, so its
  turns are at most a stepover apart (slightly less so that it ends exactly on the radius), and ends with one full
  circle there, for example to engrave or to clear a round pocket with an engrave operation.
- **Spiral Path / Trochoidal Path:** select the lines, arcs or polylines to follow first. Both ask for the stepover,
  the radius and the direction. The spiral path is a circle going round while it moves along the line by a stepover
  per turn (a looped line). The trochoidal path puts a full circle every stepover along the line (and one at its
  end), joined by short straight lines, a chain of arcs to cut a slot wider than the tool with an engrave operation.

**Point patterns** (Draw ▸ Point List), for drilling or as markers; the point list goes to the active layer:

- *Divide Geometry*: a number of points evenly along the selected shapes, e.g. a bolt circle;
- *Step Around Geometry*: a point every step along each shape from its start (an open shape also gets its end);
- *Fill Geometry*: a grid of points a step apart inside the selected closed shapes, centred on them; holes (shapes
  inside shapes) stay empty. *Offset Fill Geometry* moves every other row by half a step;
- *Centers*: one point in the centre of each object; *Extents*: the four corners and the centre of each object's
  bounding box.

Edit ▸ Transform ▸ **Center (Of Points)** moves the selection so that the average of its points lies on the origin;
*Center (Extents)* uses the middle of its bounding box.

**Snapping:** the toolbar buttons with the red dot switch snap to grid (`Ctrl+G`) and snap to objects. View ▸ Object
Snap Modes chooses the points: end points (square marker), mid points (triangle), circle centres (circle),
quadrants (diamond) and intersections (cross).

**Changing objects** (Edit menu, right-click menu):

- double-click an object (in the drawing or in the Drawing tab) to drag its points; Edit ▸ Polyline ▸ Edit Points for a table;
- move (`Ctrl+M`; Shift keeps it horizontal, vertical or in 15° steps; type a number, e.g. `3`, for that many copies in a
  row instead, each as far from the one before), rotate (`Ctrl+R`: click the centre, a
  reference point and the new angle, Ctrl in 15° steps; or type the angle and press Enter. `X`, `Y` and `Z` choose the
  axis, e.g. `Ctrl+R`, `Y`, `90`, Enter stands a 3D object up. About X or Y the angle is typed, a click sets the
  centre, else it is the centre of the selection; positive angles turn counter-clockwise looking at the axis from its
  positive end. Circles and arcs turned out of the XY plane keep their values, see *Numeric transform*), resize (`Ctrl+E`),
  mirror, array copies, align (Edit ▸ Transform ▸ Align..., `Ctrl+L`, or the align button of the toolbar): X, Y and Z
  in one step, as CamBam's align dialog, to the last or first selected object, the selection, the drawing, the origin
  or the stock: for example left and bottom to the origin, or the top of a model onto the top of the stock; it keeps
  the last choice. Each object is aligned on
  its own; with *As One Block* the box round all of them is aligned instead and they keep their places to each other,
  e.g. a whole drawing with its lower left corner to the origin. *Distance X*, *Y* and *Z*
  move the objects that much further: away from the edge or centre lined up, or, on an axis set to None, from where
  they are, e.g. centred on Y and 30 along X in one step;
- **resize** (`Ctrl+E`): per axis X, Y, Z the current size, the new size and the percentage; with *Preserve Aspect
  Ratio* the switched-on axes scale alike. *mm → inch* and *inch → mm* scale by 1 / 25.4 or 25.4 in one click, for
  drawings in the other units. It scales about the centre of the selection or the drawing origin;
- **join** (`Ctrl+J`): lines, arcs, splines and open polylines whose ends meet within the tolerance become one outline;
  without a selection all visible objects are taken. Only ends on the same layer and at the same height are joined, and
  where more than two ends meet the outlines end, unless one goes straight on and a third piece only abuts. Circles and closed outlines stay as they are;
- offset, union / subtract / intersection, explode, convert to polyline (`Ctrl+P`) or region;
- **fillet / chamfer** (Edit ▸ Polyline): select a polyline or rectangle, type the radius, click corners;
  Space switches fillet / chamfer / corner overcut, `-` gives an inverted fillet, Esc ends;
- **break at intersections** (Edit menu): select objects that cross; each line, arc, circle, rectangle, polyline or
  spline is split into separate polylines where it crosses another selected object (or itself);
- **intersection points** (Edit menu): a point list with the places where the selected objects cross or touch each
  other (or themselves), to snap to or to drill;
- **polyline tools** (Edit ▸ Polyline), for imported drawings in particular:
  - *Set Start Point*: select one closed polyline, then click where it should start. A point near a corner takes the
    corner, anywhere else on the outline a new point is added.
  - *Break at Points*: select shapes and one or more point lists (for example from Draw ▸ Point List ▸ Divide
    Geometry or Intersection Points); the shapes are split at the points that lie on them. A closed shape with one
    point on it is opened there.
  - *Arc Fit*: asks for a tolerance (default 0.01 mm) and turns runs of short straight segments that lie on a circle
    within it into arcs, as from DXF, SVG or STL slices. Arcs already in the polyline stay. Fewer segments give
    smoother toolpaths with G2 / G3 instead of many short G1 moves.
  - *Remove Overlaps*: removes the places where a polyline runs back over itself (a spike or a "Z" step along a
    line), which some exports produce. The cleaned polylines are copies on the active layer; the originals stay
    unchanged for comparison.
  - *Repair*: mends the selected objects themselves (one undo step), for broken outlines of an import. It asks for the
    largest gap or deviation (0.1 mm). Repeated points and pieces drawn twice are taken out, also along curves and at the
    ends of a polyline, and a polyline whose ends are then within the tolerance is closed. Open leftovers, shorter than
    five times the tolerance or lying wholly on another selected object of the layer, are deleted and leave the
    operations; one that is all an operation has stays. The messages say what was done, and which polylines are still
    open or cross themselves: those need a hand (*Join*, *Edit Points*). Too large a tolerance rounds off fine details;
- **trim / extend** (`Ctrl` + `+`): click the boundaries (or just press Enter for all objects), then click a line
  near its end to extend it, Shift+click a piece to trim it;
- **hide** single objects (right-click > Hide): they are no longer drawn, picked, snapped to or selected, but
  operations still cut them. In the drawing tree they are grey with *(hidden)*; select one there and right-click >
  Show, or use View > Show All Objects. In the tree `Space` hides and shows the selected objects (and layers) as in
  CamBam. Hidden is saved in the drawing (CamBam shows such objects). Whole layers are hidden with right-click on the
  layer in the tree. Right-click > *Properties* shows the object in the properties, whose heading lights up for a
  moment (and opens them again if they were pushed out of sight).

**Meshes and fills from outlines** (Draw menu). Select the shapes first; the results go to the active layer and are
selected.

- **Surface ▸ Extrude:** the walls the outlines sweep when moved up (+) or down (−) by a height, as an open mesh
  without top and bottom, in a number of rows of triangles. Open outlines give a single wall.
- **Surface ▸ Extrude Solid:** closed outlines (with their holes, such as letters) as a closed body with walls, top
  and bottom, facing outwards, ready for STL export or as a model for the 3D profile. *Edge radius at the top* and *at the
  bottom* (0 = sharp, the last values are offered again) round those edges with a quarter circle: towards the face the
  outline goes in, holes go out, in steps within 0.01. The radii together must not be more than the height, and an
  outline narrower than twice the radius cannot be rounded (the message window says so). Open outlines are left out, and
  the message window says how many and where their ends are (Solid, Fill and Fill Region): an outer outline left out
  turns the holes inside it into bodies of their own. In a sketch, *Check Sketch* finds open ends and lines lying twice.
- **Surface ▸ Revolve Solid:** the outlines turned once round an axis as a closed body, e.g. a turned part for 3D
  printing. In a drawing with turning operations the axis is the spindle axis (along X through the machining origin);
  otherwise click two points of the axis. A profile drawn open, as turned parts are (face, outside, bore), is closed
  down to the axis square from both its ends, so that the body is the material the turning operations see; closed
  outlines keep their holes. Outlines drawn on both sides of the axis are turned from one side. The body does not
  follow later changes of the outlines. In the turning simulation, *Add to Drawing* and *Save STL* give the turned
  part as it is at the move shown.
- **Surface ▸ Fill:** closed outlines as a flat mesh without thickness.
- **Fill Region:** closed outlines filled with polylines, a margin inside the outlines and a step over apart: Inside
  Offsets (growing from the holes), Outside Offsets (from the outer wall inwards), Inside + Outside Offsets, or
  horizontal or vertical hatch lines, with the outline pass. The same patterns as the pocket's *Region Fill Style*,
  as drawing objects, for example to engrave, plot or laser an area.

**Outlines of 3D models** (Edit ▸ Surface), for example the outline of a mould cavity as the boundary of a pocket
or a profile. Select one or more surfaces (meshes) first; the polylines go to the active layer and are selected.

- **Turn Face Up:** click a flat face of a body (it lights up under the mouse; Alt + drag turns the view to reach the
  others) and the body is turned so that this face looks straight up. Its middle seen from above and its lowest point
  stay where they are. With the body selected everything selected turns with it. BamCam then asks whether to find the
  outlines as well.
- **Find Outlines:** the outlines of all flat faces that look straight up, each at its height, with real arcs and
  circles: what the STEP import does when it reads a file, for a body as it lies now, and also for STL files. It takes
  the selected meshes, or without a selection all visible ones. The outlines go to the layer *Outlines*, or when that
  is in use to a new one (*Outlines 2*), so that those of an earlier position can be deleted or hidden with their
  layer. Arcs are found again from the corners of the mesh; in a coarse mesh (steps of more than about 30°) they stay
  lines.
- **Plane Slice X / Y / Z:** the model cut by planes across the axis, a distance apart from its highest point down,
  as 3D polylines: closed where the cut goes all round, open at the open borders of a mesh. Useful for 2D pockets
  and profiles and for the boundary of a 3D profile, without drawing the model again. A face that lies exactly in a
  plane gives no line there.
- **Silhouette:** the outline of the model seen from above. With a height interval of 0 one outline of the whole
  model, at its top. With an interval, one outline for each level from the top down to the bottom, each at its
  height: what lies above the level is projected down onto it, so overhangs are included (the area a tool from above
  can reach around the model at that height). A level at exactly the height of a flat face already includes it.
- **Edge Detect:** the edges of the mesh as 3D polylines: open borders (such as the rim of an open cavity) and edges
  where two faces meet at more than the angle you give (30° by default; 0 also gives the edges between the
  triangles of curved faces). Corners that lie closer together than a millionth count as one, as in STL files.
- **Project Lines to Surface:** select lines or texts and the surfaces: the lines are laid onto the surfaces from
  above, with a point every *resolution* along them at the height of the highest face below. Where no face is, the
  points get the lowest height of the surfaces. An Engrave operation follows the heights of these 3D lines (its
  depth is added to them), for example to engrave text into a relief.
- **Invert Faces:** turns the normals of the selected meshes round (the order of the corners of each triangle), for
  meshes whose faces point inwards; saved in STL files.
- **Parting Line:** the parting line of a closed body for a two-part mold, as a closed 3D polyline: where its faces
  looking up meet those looking down, the widest outline seen from above at its own heights. It need not be flat; for
  an organic shape it runs up and down. Lines inside it (overhangs, holes) are left out. Change it with its points if
  you want the parting elsewhere.
- **Parting Surface:** select closed parting lines (3D polylines), or just the body, and give a width: a surface from
  the line outwards, each point at the height of the nearest point of the line, so it continues the line straight out
  to the sides; it ends in the rectangle that far around the line, the mold block, so it covers the whole block. It is
  marked as a parting surface (property *Parting Surface*). Machine the mold with two 3D profiles on the body and the
  parting surface, with *Mold Half* (3D): **Lower Half** cuts the underside of the body as the cavity and the parting
  surface around it; **Upper Half** cuts the top side, turned over about the *Flip Axis* with *Back Face Zero Z*
  becoming Z 0 as with *Back Face*, so the two blocks close on the same parting surface. A body needs no undercuts
  above or below its parting line; a part that bends (a soft lure) may have small ones.

**Text:** Draw ▸ Text uses the installed fonts. The text is set as in a word processor: with the kerning of the
font, its ligatures and the joined letters of script fonts. Font, height, *Font Style* (the faces the font has:
Regular, Italic, Bold, Bold Italic, Light, Black ...; CamBam knows bold and italic of them) and the horizontal and
vertical alignment are in the properties of the text, as is *Letter Spacing*: extra space between the letters in %
of the text height (negative values move them closer together; CamBam opens such a text with normal spacing).
Draw ▸ Text on Polyline bends a selected text along a selected
polyline, line, arc or circle: click the start point; `U` reverses the direction, `S` puts the text on the other
side.

**Images** (File ▸ Import Image): *Trace Outlines* turns the dark (or light) areas into polylines or splines,
*As Height Map* turns brightness into a surface for the 3D profile (reliefs). *As Photo* puts the picture into the
drawing as an image object (lower left corner at the origin, the width asked for), for the photo engraving below; it
moves, turns and scales like other objects and is kept in the drawing (as PNG, up to 1500 pixels across). The dialog previews the result while
you set threshold, smoothing and size.

**Script objects** (Draw ▸ Script Object): shapes generated by a small C# script, e.g. a flange with a hole circle;
see [scripts.md](scripts.md).

**Numeric transform** (Edit ▸ Transform ▸ Numeric): scale, rotate about X, Y and Z, and move the selection by numbers, for
example a large 3D model that has nothing to pick with the mouse. The order is scale, rotate about X, then Y, then Z, then
move, around the origin, the centre of the selection or a point you give. A box in the drawing previews the result, the
window stays open for the next step, and it can transform a copy, or several: each is moved and turned once more than the
one before. It can stay open all the time, e.g. on a second screen:
it opens where it was last, and again at the next start when it was open at the end. *Matrix* unfolds the same transform
as a matrix, to read or to type in. Each Apply is one undo step.
Circles, arcs and polylines with arcs can be turned out of the XY plane or scaled unevenly too. As in CamBam they keep
their values (a circle its diameter) and the turn beside them; the properties show it as *Turned in Space*. The drawing,
toolpaths and DXF files get them as short straight segments, at most 0.001 off. Their points cannot be dragged while they
are turned; turned back they are plain circles and arcs again.

**Dashed lines** (Edit ▸ Convert To ▸ Dashed Line, also in the right-click menu): turns the selected lines, polylines,
rectangles, circles, arcs and other outlines into dashes, dots, dash-dot, long and short dashes or dash-dot-dot, with a
preview. The dashes are real pieces: an engraving, laser or profile operation cuts them and lifts over the gaps, e.g. for
a perforation or a fold line, and operations that used the object go on with the dashes. A wide tool makes the gaps
shorter by its diameter. Style, dash length and gap stay in the properties, a double-click opens the window again, and
the style *Continuous* brings the line back. *Fit To Length* stretches the pattern a little, so that a line begins and
ends with a whole dash and a closed one meets evenly. In a .cb file each dash is a polyline, so CamBam opens it as well.

**Dimensions** (Draw ▸ Dimension, also in the toolbar): click what is to be measured, then where the number goes.

- A circle gives its diameter, an arc its radius, an edge its length.
- Two points (corners, ends, middles, centres) give their distance: along X with the number above or below them, along Y
  with it beside them, straight otherwise.
- After an edge a second edge gives the angle, or the distance of parallel ones; a point gives its distance from the edge.

The dimensions follow their objects when these are moved or changed. When an object is deleted, its dimensions go with it;
one that lies on the same point of another object holds on to that. When an object is replaced (converted, trimmed) and a
dimension no longer finds its point, it stays where it was, turns red with a question mark and is not printed. With the tool active a number can be dragged, and `Del` removes the one under the cursor. View ▸ Show
Dimensions hides them. They are saved in the .cb file, but are no drawing objects: operations never cut them, and CamBam
does not know them.

**Centre lines** (Draw ▸ Centre Lines): a horizontal and a vertical centre line for the selected circle or rectangle.
This is a plugin that comes with BamCam; Tools ▸ Plugins switches it off.

**Squircle** (Draw ▸ Squircle): a window with the values on the left and a preview on the right; *Make Squircle*
adds one (the window stays open for more), and the window starts with the values of the last one. A double-click on a
squircle opens the window again with its values; they can also be changed in the properties. *Simple* goes from
circle over rounded rectangle to diamond with the exponent n1: 2 gives a circle or ellipse, more a rounded rectangle, 1 to 2 a rounded
diamond, and below 1 a concave diamond. *Complex* gives a wide variety of shapes from m, n1, n2, n3, a and b. The
accuracy is set by the angle or the length of the segments. Also a plugin that comes with BamCam. The idea, formulas and
parameters come from GeoffreyGRoy, author of the
[Squircle Pro plugin](http://www.atelier-des-fougeres.fr/Cambam/Aide/Plugins/SquirclePlugin.html) for CamBam. The
example script **Scripts ▸ Examples ▸ Squircle** draws the same shapes, as a plain polyline; see
[Script or plugin?](scripts.md#script-or-plugin).

**Involute Gear** (Draw ▸ Involute Gear): a spur gear with involute flanks whose values you change in the properties: teeth,
module, pressure angle, profile shift, backlash and bore, and under *Tooth Form* the height of the tooth and the rounding at
its root. The outline is what a rack cutter leaves, including the undercut of gears with few teeth, which a note mentions
with the profile shift that avoids it. Two gears run together at the sum of their pitch radii when they have the same module
and pressure angle and their profile shifts add up to 0. *Dimensions* shows the diameters and the *Largest Tool Diameter*: a
larger end mill leaves material in the gaps or at the root, and profiles and pockets do not warn about that by themselves.
Keep in mind that a milled gear is only as accurate as the machine, and check it before relying on it. Also a plugin that
comes with BamCam.

**Timing Pulley** (Draw ▸ Timing Pulley): a toothed belt pulley whose values you change in the properties: the belt
*Profile* (MXL, XL, L, T2.5, T5, T10, AT5, HTD 3M/5M/8M, GT2 2/3/5 mm, STD S3M/S5M/S8M), the number of teeth, the bore
and a *Diameter Adjust* for a pulley that comes out too large or too small. The outside diameter is teeth x pitch / π
minus twice the pitch line differential. Choosing a profile fills in its groove under *Groove*: depth, bottom width (0
for a round bottom), flank angle and the roundings at the bottom and at the outside circle; all of them can be changed.
*Groove Data* says where the values come from. Only the MXL, XL and L grooves follow published rack forms; the grooves
of the other profiles are only published in paid standards or by licensed manufacturers, so they are approximations
built from the belt tooth and the published groove depths. Check the fit with a piece of belt and adjust the groove if
needed. With few teeth the rounding at the outside circle is made smaller where it would leave no material between the
grooves, which a note mentions. *Dimensions* shows the diameters and the *Largest Tool Diameter* for the groove bottom.
Also a plugin that comes with BamCam.

**Box with Finger Joints** (Draw ▸ Box with Finger Joints…, also a toolbar button): a box of flat panels joined by finger
joints, laid out flat for cutting from a sheet, inside face up. A window with a preview asks for:
- the shape: 4 sides (a rectangle of *Width* x *Depth*) or a regular polygon of 3 to 20 sides (*Radius* from the centre to
  a corner), the *Height*, whether the sizes are outside or inside, and the *Kind*: closed (walls, bottom and lid), open
  (walls and bottom) or a frame (walls only);
- the joints: *Thickness* of the material, *Finger Width* (each edge gets an odd number of equal fingers of about that
  width), *Clearance* (the gap on each side of a finger), *Overlength* (fingers stand out of the face to be sanded flush),
  and, if wanted, *Dogbones*: round cut-outs drawn into the inside corners (usually not needed, see below);
- dividers (4 sides): how many across X and Y. Their tabs go through short slots in the walls and the bottom, cut
  through, with full material between them, so that the walls stay whole; where dividers cross they are halved into each
  other;
- *Create Machining*: a profile inside over the whole width of the slots and a profile outside with holding tabs that
  cuts the panels out, both cut through, with the tool diameter, depth increment and how far to cut through into the
  spoil board. Both clear the inside corners (*Corner Overcut*): a round tool cannot cut the square inside corners of
  the fingers and slots, so it runs into each corner once, and the joints close without changing the outline.

In a polygon box the fingers between the walls are cut square: a finger reaches the outer face of the other wall with its
inner edge and stands out a little at the outer edge, to be sanded flush. The box is two objects, *Box* (the panels) and
*Box Slots* (the slots for the tabs of the dividers, which need a profile inside); a double-click on either opens the
window again and changes both, and the operations follow. Also a plugin that comes with BamCam.

**Thread data** (Machining ▸ Thread Data): a table of common threads, a tab per standard: metric coarse and fine (ISO
261), UNC and UNF, BSW and BSF (Whitworth), BA and pipe threads G (ISO 228). For each size it shows the pitch (and the
threads per inch), the major and minor diameter, the tapping drill and the clearance holes fine, medium and coarse (ISO
273; for inch threads in proportion), in the units of the drawing; below the table how the tapping drill is chosen.
On the right: where (at the selected circles and points, or at X, Y), what to draw (centre point, tapping hole, the
major diameter, the clearance hole) and which operations to add (drilling of the tapping holes, thread milling or
tapping, to the depth given). *Set Values* puts the thread into an existing thread milling (diameter, pitch, thread
depth), tapping (pitch, tap diameter) or drilling operation (tapping drill). Also a plugin that comes with BamCam.

**Measuring** (Tools ▸ Measure, `M`), as in SolidWorks; the results go to the message window, the tool stays on until
`Esc`:
- a point (an end, a centre, ... caught with the object snaps, or a free point) and a second one: distance, dX, dY and
  the angle;
- an object, clicked on its line: the line or arc clicked (length and angle; radius, diameter, arc length and centre),
  a circle (diameter, radius, circumference, area) and the whole polyline (length, area when closed); a polyline also
  shows its *Length* in the properties;
- then a second object or a point: the shortest distance (drawn in the drawing), centre to centre for circles and arcs,
  the angle between two lines or the distance of two parallel ones;
- `Ctrl` + click: an angle from three points, the vertex first, then a point on each leg (e.g. the angle between two
  holes about a centre), and the other way round;
- in space: in a turned view (and in the top view on a point caught by the object snaps) a click takes the point of an
  object nearest it, with its height (corners and ends of outlines, centres of arcs and circles, corners of meshes; a
  small square shows it): a single point gives X, Y and Z, two points the distance in space with dX, dY and dZ, and
  the distance in the XY plane. This also works in the side views (XZ, YZ): away from object points a click there takes
  the point under the cursor in the plane of the view, through the first point, so that dY and dZ (or dX and dZ) can be
  measured freely.
**Mass properties** (Tools ▸ Mass Properties), as in SolidWorks, of the selected objects:
- closed outlines (nested ones are holes, as pockets see them): area, perimeter, centroid, the second moments of area
  at the centroid (Ix = ∫y² dA, Iy = ∫x² dA, Ixy, the polar moment) and the principal moments with the angles of
  their axes; open outlines: their length;
- with a *plate thickness* (it starts as the thickness of the stock) the outlines are a plate cut out of a sheet, from
  their Z downwards: volume, surface, mass, centre of mass and moments of inertia at the centre of mass;
- closed 3D meshes (STL, Extrude, Revolve): the same for the solid they enclose; a mesh that is not closed has only a
  surface area.

The mass comes from the material (steel, aluminium, brass, plastics, wood, ...) or a density of your own in g/cm³.
*Copy* puts the values on the clipboard, *Insert Centre of Mass* adds it as a point to the drawing.

**Sketches** (Draw ▸ Sketch, double-click a sketch to edit it): lines, rectangles, circles, arcs and points held in place
by constraints and dimensions, so that changing a dimension or a variable reshapes the part. A sketch is one drawing
object; its outlines (lines and arcs that meet are joined, circles closed) are what profiles, pockets and the other
operations machine, and drawings also store them as plain polylines, so CamBam shows them.

- **The sketch mode** shows a bar above the drawing. Draw with *Line* (`L`, a chain: Enter or Esc ends it, clicking an
  existing point closes it), *Rectangle* (`R`), *Circle* (`C`: centre, then a point on it), *Arc* (`A`: start, end,
  then a point on the arc, as Draw ▸ Arc), *Arc (Centre)* (`Shift+A`: centre, start, end, counter-clockwise) and *Point*
  (`P`). A click on an existing point of the sketch joins the new point to it, a click
  on a line or circle puts it on that, a click near the 0°, 90°, 180° or 270° point of a circle or arc puts it there
  (quadrant snap, a diamond marker); lines drawn within 2° of horizontal or vertical get that constraint. The first
  side of a slot or a 3-point rectangle is straightened the same way, the preview shows it with H or V.
  *Construction* (`X`) makes the selected or the next geometry construction geometry (dashed): it helps with constraints
  but is not part of the outlines. The cross is the sketch origin, fixed at 0, 0.
- **Select** (`S`): click points, lines, circles, constraint symbols or dimensions (Ctrl or Shift adds), or drag a box.
  Where lines, arcs or circles lie on top of each other (one drawn twice), another click at the same place takes the
  next of them, so that the one below can be selected and deleted too; the message window says how many lie there.
  Dragging a point or a line moves it and everything that depends on it (with grid and object snap: a dragged point goes
  to the snapped position, a line moves by snapped steps); dragging a circle changes its radius; dragging
  a dimension moves its label. `Del` deletes the selection, `Ctrl+Z` / `Ctrl+Y` undo and redo the steps of the sketch.
- **Quick menu** (`Space`, as the S key of SolidWorks): a short press of the space bar opens the common tools as icons
  at the pointer: select, line, rectangles, slot, circle, arcs, point, construction, trim, extend, fillet, offset,
  mirror, patterns, move, dimension and delete. With something selected, a row below offers the constraints that fit
  it. A click runs one and closes the menu, Esc or a click beside it closes it; holding Space and dragging still pans.
- **Keys:** `?` (or Help ▸ Keyboard Shortcuts) shows all keys of the sketch mode over the window.
- **Constraints** for the selection: *Coincident* (`K`; two points on one place, or points on a line, circle or arc),
  *Horizontal* (`H`), *Vertical* (`V`), *Parallel*, *Perpendicular*, *Tangent* (`T`), *Equal* (`E`, lengths or radii),
  *Midpoint* (`M`), *Symmetric* (two points and the line of symmetry) and *Fix* (`F`). A constraint that contradicts
  others or that they already give is not added; the message window says why. A midpoint, or a coincidence with an end of a
  line or arc, replaces a point-on-object it includes.
  **Two ways:** select first, then click the constraint (only those that fit the selection can be clicked, the others
  are greyed out); or click the constraint first, then the points and lines it applies to: it is added as soon as they
  fit, and stays chosen for the next ones (the prompt line says what to click) until `Esc` or *Select*.
- **Fillet** (`G`) and **Chamfer** (`N`): select corners (points where two lines or arcs meet, or two lines or arcs
  that meet) and give the radius or the length cut off each line, a number or a formula. The lines and arcs are
  shortened and joined by a tangent arc or a straight chamfer; the radius or chamfer length becomes a dimension you can
  change later. On an arc the chamfer length is the straight distance from the corner; a round between a line and an
  arc, or between two arcs, touches both and keeps their centres and radii. The old corner
  stays as a construction point on both lines, and what held it (dimensions, a corner on the origin, the length of
  a side) holds it still, so the size of the part does not change.
- **Dimensions** (`D`), one tool as Smart Dimension in SolidWorks: click (or select before) what to measure, then the
  dimension follows the mouse and a click places it; then give its value. One line → its length, two points → their
  distance, a point and a line → the distance between them, two lines → the angle between them (or their distance
  when they are parallel), a circle → its diameter or radius, an arc → its radius. Until it is placed, a further line or
  point can be clicked (the second line of an angle). Where it is placed decides what a length or distance measures:
  above or below → along X (label `X 60`), left or right → along Y (`Y 30`), between → the direct distance (no mark);
  in a circle → the radius, outside → the diameter. `Enter` places it beside what it measures. To dimension from the
  origin, click the cross together with a point or line. The value may be
  a formula of the sketch's **variables** (*Variables...*, one per line: `Width = 60`, `Height = Width / 3 + 5`;
  `+ - * / ^`, parentheses, `sqrt`, `abs`, `min`, `max`, `round`, `sin`, `cos`, `tan` and their inverses in degrees,
  `pi`). Double-click a dimension to change it; an empty value makes it a reference dimension, shown in parentheses,
  which only measures. A dimension that would over-constrain the sketch becomes a reference dimension by itself.
  Every dimension has a **name** shown in front of its label (`d1`, `d2`, ...): a formula can use it: `d1` alone takes its value (as `=` in SolidWorks), `d1 / 3`
  keeps one line a third of the length of the line dimensioned `d1`, also when `d1` changes (a reference dimension
  gives its measured value). Variables can use dimension names too.
- **More shapes** (the arrows beside *Rectangle* and *Circle*): *Centre Rectangle* (centre, then a corner), *3-Point
  Rectangle* (two corners give the first side, a third click the width; a turned rectangle keeps its right angles),
  *3-Point Centre Rectangle* (centre, the middle of a side, the width) and *Circle (3 Points)* (points of the sketch
  clicked stay on it). Centre rectangles get a construction diagonal with the centre point in its middle.
- **Move, Copy, Rotate** (the arrow beside *Mirror*): select geometry, then click a base point and where it goes, or
  for *Rotate* the centre and the angle. The constraints and dimensions among the geometry go with it (copied with new
  names); those to the rest of the sketch are removed when it moves. A turn by 90° swaps horizontal and vertical, another
  angle drops them.
- **Scale** (also beside *Mirror*): select geometry, click the centre and give the factor; its dimensions are scaled
  with it (a number times the factor, a formula `(W) * 2`).
- **Inference lines while drawing:** a point lined up within 6 pixels with another point of the sketch (straight above,
  below or beside it) snaps to it, shown by a dotted line, and stays lined up (vertical or horizontal between the two
  points). A line going on from the end of a line within 2° of a right angle becomes perpendicular to it, from the end
  of an arc within 2° of its direction tangent to it (⊥ and T beside the line).
- **Split** and **Segment** (beside *Trim*): *Split* divides the clicked line, arc or circle there (the parts stay
  joined and in line); *Segment* puts points dividing the selected line or arc into equal parts, which stay so when it
  changes.
- **Check Sketch** (beside *Variables*): looks for open ends, more than two lines meeting at a point, crossings,
  duplicates, overlaps and pieces without length, which spoil pockets and profiles; they are listed in the messages
  and marked in red until the sketch changes.
- **Sketch Picture** (beside *Variables*): an image (PNG, JPG, BMP, GIF; large ones are scaled down to 2000 pixels)
  in the background of the sketch to draw over, with its place, width (the height follows), angle and opacity; again to
  change or remove it. It is saved in the sketch and shown while the sketch is edited.
  *Scale Picture* sets its size from a known distance: click two points on it (for example the ends of a ruler in the
  photo), give their real distance, and the picture is scaled about the first point.
  A click on the picture (where there is no geometry) selects it: drag it to move it, drag a corner to scale it (the
  opposite corner stays), `Del` removes it, a double-click opens its values.
- **Convert Entities:** click objects of the drawing to take their lines, arcs and circles into the sketch. They are
  fixed where the objects are (marked ⇩), so the sketch can be dimensioned to them, and when the sketch is opened again
  they follow the objects if these were moved or changed.
- **Arc length:** with *Dimension* click an arc and its two ends. **Ordinate dimensions** (*Horizontal / Vertical
  Ordinate*): click the zero point, then the points; each gets its distance along X or Y from it, the values in a row.
- **Relations...** lists the constraints and dimensions: what they apply to and whether they contradict or repeat
  others (all, those of the selected elements, or only those with problems). Rows chosen are selected in the sketch
  together with what they apply to; *Delete* removes them.
- **Colours:** green = fully determined, blue = can still move, red = constraints that contradict or repeat each other;
  the bar and the property *Constraint Status* say how many degrees of freedom are left.
- **Operations on single outlines** (as the contour selection of SolidWorks): outside the sketch mode, a click on a
  sketch in the drawing selects the outline under the cursor (a slot of lines and arcs is one outline), `Ctrl`+click
  adds or removes one, `Shift`+click adds; the drawing tree, a selection box and Select All take the whole sketch. A
  new operation then machines only the selected outlines, so the outside and the holes of one sketch can get different
  operations. `Alt`+click picks a single line, arc or circle of an outline instead (`Alt`+`Ctrl`+click switches one,
  `Alt`+`Shift`+click adds one; `Alt`+drag still rotates the view): edges picked next to each other are machined as one
  path, for example only the groove or one step of a lathe profile. An operation shown in the properties highlights its
  outlines and edges; *Primitive IDs* [...] shows and changes them. They stay chosen when the sketch is changed.
- **Finish** (Enter, or Esc with nothing selected) keeps the sketch as one undo step; **Cancel** drops the changes of this
  session. Move, rotate and copy a sketch like any other object.
- **From existing objects:** Edit ▸ Convert To ▸ **Sketch** turns the selected polylines, lines, arcs, circles and
  rectangles into one sketch in their place. Ends that meet stay joined (also with the origin), horizontal and vertical
  lines keep their direction and smooth joins of arcs stay tangent; there are no dimensions yet, so double-click the
  sketch and add them. Operations that used the objects use the sketch; when one used only some of them, BamCam says
  so, because it now machines the whole sketch. The objects must lie at one height (Z); at most 1500 segments at once.
- **Profiles on a sketch:** outlines inside other outlines of the same sketch are holes. An outside profile cuts the
  plate outside and its holes inside, an inside profile the other way round, so one profile is enough for a part with
  holes. The same holds for the objects of plugins and scripts, such as a gear or a pulley with its bore.

**Scripts menu:** your own C# scripts as `.csx` files, run with a click. They can read and change the whole drawing.
New, edit, check and run them in the script editor, or copy files into the script folder. Before a file runs for the
first time BamCam shows its text; see [scripts.md](scripts.md#scripts-of-the-scripts-menu).

Everything can be undone with `Ctrl+Z`.

## 4. Machining

1. **Select** the objects to machine.
2. **Add an operation** (Machining menu or toolbar): profile, pocket, drill, engrave, 3D profile, drag knife, plasma, or a
   lathe operation (Machining ▸ Lathe). A new **profile** takes its side from the drawing: closed outlines that lie
   inside other outlines (holes, cut-outs) are cut *Inside*, the others *Outside* (an island in a hole counts as an
   outline again; hidden objects and layers do not count). With holes and outlines selected together BamCam adds two
   profiles, the holes first, while the part is still held by its outline; then only the selection counts, so a sheet
   or stock outline drawn round the part does not matter. A side set in the CAM style wins. A new **plasma** operation
   does the same with its *Kerf Side*: holes alone get *Inside* (direction and lead-in inside the hole), holes and
   outlines together give two operations (holes *Inside* first, then the outlines *Outside*), outlines alone keep
   *Automatic*. Only closed shapes have an inside and an outside: an open line is cut on the line, and the messages
   name open lines with *Inside* or *Outside* (often an outline with a gap) and very short leftovers of an import.
3. **Set it up** in the properties: tool diameter (or a tool number from the library), depths, feeds, spindle
   speed. Tools ▸ Speeds and Feeds suggests spindle speed and feeds and applies them to the selected operation. The cutting
   speed is in m/min, in inch drawings in ft/min (SFM).
   The ▾ button beside *Tool Number* lists the tools of the library that applies (typing a number works too), and
   *Style*, *Style Library* and *Tool Library* are drop-down lists. A tool number brings the tool's diameter and
   profile, also in place of ones typed in before; a diameter typed in afterwards counts instead of the tool's. The
   messages say what is used, and Undo takes it back. A style brings its values and its tool. Only where the operation
   has other values typed in than a style chosen for it (or for its part), BamCam asks which to use. Drawings opened as they are use the operation's own number, else its style's, else the
   part's, else the machining options'. Without any tool library (Default-mm or Default-in, as on a computer without
   CamBam) BamCam offers to create one. The small button beside a parameter (D = Default, V = typed value,
   A = calculated) sets it back to Default.
   **Fewer values at a time:** a click on the heading of a group in the properties (*Lead Moves*, *G-Code*, ...) folds
   it up, another click opens it. A group closed for one operation is closed for all, and BamCam remembers it. The *?*
   shows or hides a search field together with the description of the values at the bottom: the search finds a value by
   words of its name or group, also in a closed group; `Esc` clears it.
   **Same settings for another operation:** right-click the operation ▸ *Copy*, then right-click the other one ▸
   *Paste Format* (or select it and press `Ctrl+Shift+V`). It takes all values with their state (default or typed),
   but keeps its name, its objects and, for plasma, its start points of the shapes. Both must be of the same type;
   otherwise the message window says so.
   **Keeping settings that work as a CAM style:** right-click the operation ▸ *Save As CAM Style...* and type a name; an
   existing style is replaced after a question. Or copy the operation, then right-click a style in the System tab ▸
   *Paste Format*. The style gets the values of the operation, its target depth and its tool (number, diameter and
   profile) included, but not its start point or other things that belong to the objects. An operation with this style
   then works the same way. The style keeps what it holds for other kinds of operations.
   **Copying operations** (also into another part or another drawing): select them in the Drawing tab (Ctrl or Shift
   + click), `Ctrl+C` or right-click ▸ *Copy*; then `Ctrl+V` or right-click a part or an operation ▸ *Paste*. The
   copies go after the operation, at the end of the part, or else into the active part, with the same objects and
   values; a name that is taken gets "(2)", "(3)", ... Dragging operations with `Ctrl` held (`Option` on a Mac)
   copies them there instead of moving them. In another drawing the copies take the objects with the same IDs; IDs
   that are not there are reported.
   **Changing several operations at once:** select them in the Drawing tab (Ctrl or Shift + click). The properties
   show the values all of them have (empty where they differ, the name not); a value typed in, a state chosen with the
   small button, or objects chosen with *Primitive IDs* [...] go to all of them. Of a lead move or the holding tab
   settings only the part that is changed is taken over.
   **Holding tabs by hand:** with a profile selected in the drawing tree, right-click its outline ▸ *Holding Tabs* ▸
   *Add Tab* / *Remove Tab*; the profile stays the selected operation. Tabs can also be dragged.
   **Start Point** by a click: [...] beside the value, or right-click the operation ▸ *Set Start Point*. Closed shapes of
   a profile each start as near to it as they can.
   **Start Point** (Options) of a pocket with several shapes: the pocket nearest to it is cut first, then always the
   nearest next one; its first ring starts at the point nearest to the start point. Without a start point the
   pockets are cut from left to right.
   **Mirrored and moved copies of an operation:** copy and paste it, then set its *Transform* (Options, button [...]):
   scale X/Y/Z and rotate about Z around the drawing origin, then move. *Mirror Y* (scale Y -1) gives the other half
   of a mold. BamCam transforms the drawing objects before it computes the toolpath, so the milling direction stays
   as set. Boundary shapes and the clip area of a 3D profile and the start point move with them; the 3D simulation
   compares the cut with the transformed surface. The properties show the transform in words, e.g. "Mirror Y".
4. **Generate toolpaths** (`Ctrl+T`) and check them in the drawing; View ▸ Toolpath View Filter (`Ctrl+F`) steps
   through them. View ▸ Show Cut Widths fills the area the tool sweeps, in every view: a band as wide as the tool at
   the depth of the pass, of a hole the disc at the bottom. If that hides too much of deep contours with many
   passes, set *Cut Widths In* (Tools ▸ Options, Display) to *Top View Only*: they then show from above only, turned about
   Z in any way and tilted a little too. The message window gives the estimated time of each operation, of each part when there are several
   (nested copies included), and of all together. Tool changes are not in it, and rapids count with 5000 units/min.
5. **Choose the post processor** (Machining ▸ Post Processor, or the list *Post Processor* of the machining options
   in the drawing tree; it is saved in the drawing, so each file can have its own machine. Without a choice the default
   from the options applies) and **produce G-code** (`Ctrl+W`). A lathe post processor writes no Y: BamCam warns when
   an operation that moves in Y is posted with one. This posts the whole drawing, as in CamBam; the
   right-click menu of a part or operation posts just that one. With *G-code Follows Selection* (Tools ▸ Options,
   CAM) `Ctrl+W` and the toolbar button post the part or operation selected in the drawing tree instead. The title
   of the save dialog always says what is being posted. The file chosen there is remembered: for the whole drawing in
   the *Out File* of the machining options, for a part in its *Out File* (both saved with the drawing), for an
   operation while BamCam runs. If it has the suggested name, that follows when the part or operation is renamed (a file
   already written stays); a name of your own is kept. The next time BamCam writes it again; *Out File Prompt* (Tools ▸ Options, CAM) says
   whether it asks first: *If Exists* (the default) asks before it overwrites the file, *Never* writes it without a
   question, *Always* shows the save dialog. With comments in round brackets (the default), brackets
   inside a comment, for example from an operation name or a tool comment, are written as square ones: many
   controls do not take nested comments. New and duplicated operations get names without brackets.

**Loading the G-code into the control automatically:** a post processor can run a program on the file it has
just written (*Post Build Command* and *Post Build Command Args* in the System tab; `{$outfile}` stands for the
G-code file). BamCam asks once before it runs a command.

- **LinuxCNC and the tool length:** the posts *LinuxCNC* and *LinuxCNC Turn* write `G43` after `M6`, so that the length
  offset of the new tool counts (for turning its X and Z offsets). It comes from the **tool table of LinuxCNC**: enter the
  lengths there, or 0 where you touch off every tool in the work coordinates. Old values left in the table shift Z.
- **LinuxCNC with the AXIS screen**, BamCam on the same computer: *Post Build Command* `axis-remote`, *Post Build
  Command Args* `"{$outfile}"`. Each time G-code is produced, the running AXIS loads it (no second LinuxCNC is
  started). `axis-remote --ping` in a terminal tells whether AXIS is running. With BamCam on another computer, save
  the G-code into a folder shared with the LinuxCNC computer, always under the same name, and load it over the
  network, e.g. *Post Build Command* `ssh`, *Post Build Command Args* `cnc@machine axis-remote /home/cnc/shared/part.ngc`
  (the path as the LinuxCNC computer sees it; with a key for `ssh`, so that it asks for no password). Other LinuxCNC
  screens (Gmoccapy, QtDragon, ...) have no `axis-remote`.
- **Beamicon2**: its manuals describe loading a file only through the menu (File ▸ Open NC file). Whether
  `Beamicon2.exe` takes a file at its start is not documented; try it once with Beamicon2 closed and the machine
  switched off before using it as the post build command, and check that it does not start a second Beamicon2 when
  one is running (two programs would talk to the same controller).

**Machining origin:** the point of the drawing that becomes X0 Y0 in the G-code, so that the part sits where it was
drawn when the machine uses the matching zero point (e.g. the centre of the sheet or a corner). Right-click
*Machining* in the drawing tree ▸ *Set Machining Origin* and click the point (snapping works); a part can have its own
(*Machining Origin* in its properties). The drawing shows it as the usual datum symbol, a part's with its name.

**Clamps:** draw the clamps that hold the stock as closed outlines on a layer of their own, and in its properties set
*Clamps* and their *Clamp Height* (the Z of their top). Rapid moves that would pass over a clamp then go up to that height
plus the clearance of the operation first, across, and down again: in the toolpaths of every operation and in the
G-code, also from one operation to the next. A toolpath that cuts into a clamp is reported in the messages. Generate the
toolpaths again after moving a clamp.
**Cutting around the clamps:** *Go Around Clamps* of a profile leads its closed outlines round them, with 1 mm of room:
outside the path goes out round a clamp, inside it leaves the clamp out, so that a frame stays whole. Choose only the
outlines of the part in the operation, not the clamps. The material under a clamp stays: run the program, move
the clamps on the machine and in the drawing, generate the toolpaths again and run it once more. Clamps whose top is below the target depth are
not in the way.

**3D simulation** (Machining ▸ 3D Simulation, `Ctrl+Shift+T`, toolbar button next to *Generate*): a separate
window shows the stock after the milling operations as a shaded 3D model, cut with the real tool shape (end mill,
ball nose, bull nose, V-bit; a laser as a beam) and diameter. Material left above what an operation is meant to reach is coloured:
yellow to red for rest material (corners the round tool cannot reach, holding tabs, roughing clearance), magenta
where the tool cut below the target. Targets are the area of pockets, the cut band of profiles, drill holes and the
surface of 3D profiles, each at its target depth. It shows what is selected in the drawing tree: one operation, all operations of a part, or (Machining, the drawing) all of them, and follows the tree while it is open; the check boxes on the left change the choice. With *Previous operations as cut* (on by default) a later operation starts on the material as the operations before it in the same part left it; these are cut first and not stepped through, so the counter and the start (Home) belong to the chosen operations. Without it the chosen ones start on the whole stock. The buttons below step through the moves one by one (◀ / ▶, or the
arrow keys), jump to the start or end (Home / End) or play them (Space) at the speed chosen next to the buttons (1 to 1000 moves per second or as fast as possible); the counter shows the move and the total,
with the operation and the G-code of the move, and the tool is drawn at its position with the shape it cuts with.
*Resolution* sets how fine the simulated material is, a grid with one height per cell: *Normal* has about 600 cells
along the longer side of the stock (on a rotary axis round it), *Coarse* half as many, *Fine* and *Very fine* two and
four times as many; finer shows small details such as an engraving but takes longer. *Own size* takes the edge length of
a cell typed in. At most 4000 cells fit along a side; a smaller size is enlarged to fit, and the window says so.
Material more than half a cell above the target is shown as rest material (yellow to red), more than half a cell below
it as cut too deep (magenta); the text under the legend gives the area and how far the rest material is from the target
surface at most, by the shortest way: a thin rest on a steep wall counts with its thickness, not with the height of the wall. **Add to Drawing** puts the material as it is at the move shown on a
new layer as a surface (a closed mesh through the centres of the cells, with sides and bottom), for example for a 3D
profile; **Save STL...** writes the same mesh as a binary STL file. Clamps (closed outlines on layers marked as clamps) are shown see-through in the
colour of their layer, up to their clamp height; *Show clamps* hides them. They are neither cut nor exported. Fields with more than a million triangles are
thinned to every second or third cell. While the view moves it is drawn quickly, coarser and with fewer pixels; a moment
after it rests, it is drawn again with up to 1500 cells along a side, so a smaller cell size shows finer detail. The
axes in the lower left corner turn with the view. Left drag rotates, right drag moves, the wheel zooms; dragged down past the
side view, it looks at the stock from below. The simulation is 3-axis (no undercuts). Plasma cuts through the stock
as wide as its kerf (without stock the sheet is as thick as in the cut data, else 1); the drag knife is not shown.
**Both sides:** 3D profiles with *Back Face* are cut with the part turned over. The simulation turns their moves back
and cuts the stock from below, so front and back operations simulated together show the part as it comes off the
machine, cut free where both sides meet; the tool of a back face move is drawn pointing up. Rest material on the
underside is coloured like on top. The stock has one height for the top and one for the underside per cell.
Make each setup a part of its own: when all 3D profiles of a part are turned over in the same way, its other operations
(drills, pockets) are simulated from below too. Their objects are not turned: draw them where they lie with the part
turned over, e.g. for *Flip Axis* X at -Y, and enter their heights from the turned zero point. On *Auto* the heights
(stock surface, target depth) are those of the stock turned over with the part.
Example: `examples/3D profile (pebble).cb`, a pebble roughed trochoidally and finished on both sides, with a
waterline rough to compare (off) and the mould of it as a part of its own (off: select the part to simulate it alone).
The pebble is computed by BamCam's tests, so the file has no third-party content.

**Other simulators** (Machining ▸ Open in CutViewer / NC Viewer / CAMotics, or the eye in the toolbar, from the G-Code
Viewer plugin that comes with BamCam): they simulate the G-code the post processor writes, an independent check. CutViewer and NC Viewer run in
the browser; drag the file shown in the file manager into the browser window. CAMotics ([camotics.org](https://camotics.org),
install it first) opens directly with the tools of the operations and the stock; if it is not in its usual place,
BamCam asks once for the program.

Turning operations are simulated in the same window: the stock section is cut move by move by the tool (the nose
radius of turning and facing tools, the grooving blade, the drill, 60° thread grooves) and shown turned about the
spindle axis, with the tool at its position and the same buttons to step and play. It needs a stock in the machining
options. Milling and turning are simulated apart: checking a turning operation unchecks the milling ones and the other
way round; with both selected in the tree, the milling ones are shown. Rest material colours, cell size and the export
buttons belong to milling only.

Operations refer to their objects by ID (*Primitive IDs* in the properties; `[...]` picks them in the drawing).
Parts group operations; each part can have its own stock, origin and nesting. CAM styles provide default values;
values you type override them.

**Stock** (the properties of Machining, or of a part for a stock of its own): *Lower Left Corner* (X and Y of the left
front corner, the smallest X and Y), *Width (X)*, *Length (Y)*, *Thickness* (from the surface down) and *Surface (Z)*
(the top). For example a plate of 150 × 150 × 20 to the left of the origin: corner `-150, 0`, width 150, length 150,
thickness 20, surface 0. Moving the corner or the surface keeps the size. The file stores the two corners *PMin* and
*PMax* as CamBam does (and scripts use them). The stock gives the automatic depths (stock surface, target depth),
face milling, the simulation and aligning to the stock.

**Stock for turning.** A turned part is made from a bar along X, the spindle axis. The drawing has X 0 at the face of
the part, at the machining origin, and the part lies towards negative X. As soon as the drawing has a turning
operation, the stock shows the bar instead of corner and sizes:

- *Diameter*: the diameter of the bar. It lies round the axis, from minus to plus the radius in Y and Z.
- *Bar Length*: from the end of the bar at the face to its end in the chuck.
- *Face Allowance*: how far the bar stands out beyond the face (X 0), the material facing takes off. Changing it keeps
  the bar length.

For example a bar of 30 mm, 64 long, standing out 2 mm: diameter 30, bar length 64, face allowance 2 (the
corners -62, -15, -15 and 2, 15, 15 in the file). A new turning operation has its *Stock Surface* on *Auto*: it starts
at the radius of the bar and follows it when the bar changes. A value of its own (for boring the radius of the drilled
hole) is used instead. A part with its own stock and turning operations shows its stock the same way.

Special operations:

- **Lathe:** draw only the profile on one side of the spindle axis (through the machining origin); drawn as a sketch,
  `Alt`+click picks the edges an operation should take (a groove, one step), the whole sketch suits facing. Turning
  (external or internal, nose radius compensation computed or by the machine), facing, grooving / parting,
  threading and drilling; the remaining stock is shown in the drawing and, move by move, in the 3D simulation.
  Turning tools in the tool library can have an *Insert Shape* (C80, D55, V35, T60, W80, S90, K55, Round) and the
  *Approach Angle* κr of their holder: the toolpath then keeps the whole insert out of the part, not only its nose. Typing the ISO designation of the holder into *Holder (ISO)*, e.g. SDJCR, sets both (D: D55 insert, J: 93°); the tool window says what it read and when the values differ from it. A
  contour falling steeper than the insert allows (about 180° − κr − corner angle, e.g. 52° for a VBMT in a 93° holder)
  is followed at the steepest angle the insert can take; the material left there is reported with its Z range and
  shown in the simulation. Grooving blades can have a *Corner Radius* (0 = square corners); BamCam warns when the
  plunges are further apart than the flat of the blade and would leave ridges. Without an insert shape the tool is
  its nose radius, as before.
  Turning operations and the values of a CAM style for them show only what has an effect in turning: no work plane (always XZ),
  rotary index, start point and the like. Such a value set in a file is kept; one that would show in the G-code (another
  work plane, *Rotary Index*) stays visible. The *Tool Diameter* (twice the nose radius, for grooving the blade width) comes
  with the tool number; without a tool library it can be typed in the operation. A contour drawn as single lines and arcs
  is turned as one when their ends meet (within 0.001).
  Before a **tool change** the tool retracts in X to the clearance; after it the G-code names X and Z again, as the change may
  have moved the machine: outside the part first X, then Z, into a bore first Z, then X. Before the first tool nothing moves.
  When the next tool works on the other side of the centre (*Side of the Centre* X+ and X−), the tool first goes in front of the part
  and the stock along Z (2 mm), is changed there, crosses the centre there, and only then goes to its place.
  After a **facing** operation in the same part (switched on, above the Lathe operation, up to the end of the profile)
  roughing leaves out the passes below the radius of the profile at its end: the material in front of the face is gone.
  They stay when facing leaves more material than the *Roughing Clearance* of the Lathe operation, or inside its *Inner
  Radius*. When the facing is switched off, moved or changed, the toolpath of the Lathe operation is removed and made anew
  with the next *Generate Toolpaths* or G-code.
  **Feed per turn:** *Feed per Revolution* (0.2 for 0.2 mm per turn, as in the catalogue of the insert) takes the place of
  the feeds per minute in turning, facing, grooving and drilling; *Plunge Feed per Revolution* is for plunging, 0 takes
  the same. The G-code then has G95 at the start of the operation and G94 after it (*Feed per Revolution* and *Feed per
  Minute* of the post processor, group Lathe; G99 and G98 on some Fanuc controls). The machine needs a spindle encoder.
  With the post line empty, as for GRBL, the feeds are converted to feeds per minute at the spindle speed of each move.
  **Speeds and Feeds for turning:** with a turning operation selected, Tools ▸ Speeds and Feeds calculates from the
  diameter of the workpiece (of a drill its own) and suggests cutting speed and feed from the material, carbide or HSS, the
  nose radius and roughing or finishing. *Constant Surface Speed* applies the cutting speed with a spindle speed limit (G96)
  instead of one spindle speed. The values are starting points; best keep the ones that work in a CAM style per material
  and kind of cut. In `cutting-materials.json` a material can have *TurningSpeed* (m/min) and *TurningFeed* (mm per turn).
  **Contours in the front face** (an O-ring or V groove, a step, a profile that ends at a bore): set *Turning
  Direction* of the Lathe operation to *Face*. Draw the face profile from its inner end (the bore, or the axis) to the
  outside of the stock. Roughing then cuts passes across the face, stepping into the part along Z by *Depth Increment*
  from the front of the stock, plunging axially into grooves, down to the deepest point of the profile; then one pass
  along the contour, with the nose radius allowed for as in longitudinal turning. Right hand cuts towards the axis,
  left hand away from it, and the *Approach Angle* of an insert counts from that radial feed: a neutral V35 insert
  pointing at the face has 72.5°. Where the insert cannot follow the profile (the upright walls at the rim of a half
  round groove for a V35) the warning names the radii. *Clearance Plane* lies as far in front of the face as it is
  outside the *Stock Surface* (at least 1). Face turning is for the outside only (*Turning Side* External).
  **Which side of the centre:** the profile may be drawn above or below the axis, it makes no difference; the G-code
  has X positive, for a tool on the side the X axis of the machine points to. Whether that is in front of or behind
  the centre depends on the machine: on a slant-bed lathe with the turret behind the centre X+ points away from you,
  on most manual and converted lathes it points to you and the tools work in front. The G-code is the same for both.
  A tool on the other side (gang tooling on both sides of the centre) gets *Side of the Centre* X− in the tool
  library: operations with it write negative X words, and G2/G3 and G41/G42 turn round with it. The tool window draws
  the lathe as you see it from above, with X+ down towards you (*Lathe: X+ Towards the Operator* in the configuration,
  on by default); switch it off for a lathe whose X+ points away from you, and it draws X+ up.
  Use a lathe post processor such as *LinuxCNC Turn*.
- **Drag knife** for vinyl and foil: set the blade offset; corners get swivel arcs.
- **Thread milling** (Machining ▸ Thread Milling): select circles (or points with a *Thread Diameter*). Internal or
  external, pitch, right- or left-hand, bottom up or top down, radial passes; the thread depth is the ISO depth unless
  you set one. The helix turns so that it cuts the chosen hand (right-hand with a clockwise spindle: bottom up is climb
  milling in a hole, top down conventional), from the target depth to the stock surface in whole turns. The tool comes
  in on a half circle from the centre of the hole (from outside a stud) and leaves the same way. With *Cutter Length*
  set, a cutter with several teeth turns once per cutter length instead of running one helix over the whole thread.
  The tool diameter is the cutting diameter of the thread mill.
- **Tapping (G84)** (Machining ▸ Tapping): select the holes and set the pitch; the feed is pitch × spindle speed, for
  a tapping head or rigid tapping. *Feed Factor* (percent, default 100) lowers it for a tension-compression tapping
  head, e.g. to 95 %, so the head takes up the difference when the spindle does not follow exactly; the right value
  depends on the machine. The post processor writes its *Tap* cycle; posts without one (LinuxCNC, GRBL)
  leave these holes out with a warning. Thread milling and tapping are BamCam operations: CamBam opens a drawing
  without them. Save an operation per thread as a style to reuse it.
- **Helix profile** (Machining ▸ Helix Profile) for bowls, domes and other bodies of revolution, with a ball nose
  tool: draw the profile from the origin, X as the radius and Y as the height (e.g. from the bottom of a bowl at
  X 0 out to its rim), select it, and set the *Center* where the body is to be. *Profile Height* puts the highest
  point of the profile at the stock surface (or the lowest at the target depth, or takes Y as it is). *Finishing*
  is one continuous helix along the profile, without steps between the passes: its turns are *Step Over* × tool
  diameter apart measured along the surface, so steep walls get as fine a finish as flat parts; *Start* Auto begins
  at the higher end and goes downhill. *Roughing* clears level by level (*Depth Increment*) in flat spirals and
  keeps *Roughing Clearance* off the surface; rough with a larger tool, then finish. The profile only says what is
  machined: to leave a dome standing free, draw the profile on out level to where it should end. Example:
  `examples/Helix profile.cb`. CamBam opens a drawing without this operation.
- **3D engraving with a lollipop cutter** (Machining ▸ 3D Engrave (Lollipop)): a ball on a thin neck engraves lines
  into a 3D model with the side of the ball, the *Engrave Depth* measured square to the surface, so steep and
  vertical faces and small undercuts can be engraved on a 3-axis machine. Select the surfaces (meshes) and the lines
  or texts together. *Direction* says from where the lines are laid onto the model: *From Above* takes their X and
  Y; *From the Front*, *Back*, *Left* or *Right* takes the drawing as the view from that side, the X of the lines
  across and their Y as the height, for vertical faces. The tool diameter is the ball; *Neck Diameter* (thinner than
  the ball), *Neck Length* and *Shank Diameter* describe the rest of the cutter. Each point of the lines is checked:
  where the ball would cut into the model elsewhere (a hollow narrower than the ball) or the neck or shank would
  touch it, the point is left out and the message window says how many. To get in and out under an overhang the
  tool first moves square off the surface and then sideways until it can go straight up. *Depth Increment* cuts
  the depth in several passes; *Resolution* is the distance between the points along the lines. The engraving can
  only reach as deep beside the neck as the ball is wider than the neck (radius of the ball less radius of the
  neck). The simulation shows the ball only. CamBam opens a drawing without this operation.
- **Photo Engrave (V-Bit)** (Machining ▸ Photo Engrave; only in BamCam): engraves a photo with a V-bit in grooves side by
  side across an image object (File ▸ Import Image ▸ As Photo), each one deeper, and so wider, where the picture is
  darker: from a distance the grooves make the picture, e.g. on a light board with the grooves filled dark. *Pattern*:
  straight *Lines* at an *Angle*, *Circles* round a *Centre* (none = the middle of the picture), one *Spiral* from the
  centre outwards, or *Waves* (*Wave Length*, *Wave Height*); lines and waves go one way and back with *Zigzag*.
  *Maximum Depth* is the depth at black, *Minimum Depth* at white (0: the tool runs just above the surface there, so
  white stays uncut), *Gamma* shapes the step between them and *Invert* makes light deep. *Line Spacing* is the
  distance between the grooves: the widest groove (shown as *Widest Groove*, from the maximum depth and the *V-Bit
  Angle*) should not be wider, or the grooves run into each other (the message window says so). The maximum depth is
  *Auto* at first: just so deep that the widest groove fills the line spacing, so that black becomes fully dark; a value
  typed in replaces it. *Tone Correction* (on at first) makes the grooves as wide as the eye needs them: from a distance
  it averages the light, so a mid grey needs about four fifths of the area dark, not half; off, the depth follows the
  grey value directly and the mid tones come out much lighter. Details much smaller than twice the line spacing get
  lost: a smaller spacing shows finer ones. *Resolution* is the distance between the points along a groove. The simulation shows the grooves with the V-bit. CamBam opens a drawing
  without this operation.
- **Face Milling** (Machining ▸ Face Milling) levels a face: in zigzag lines at an *Angle* (0 along X, 90 along Y)
  or in one spiral path from the outside inwards (*Pattern* Spiral; where the area narrows into parts, rings one after
  another), a *Step Over* apart. The cut goes beyond the edge of the area by *Overhang* (a part of the tool diameter),
  all around: along the lines and for the spiral the tool centre goes that far beyond the edge (from 0.5 on it plunges
  and turns beside the material), across the lines the edge of the tool of the outer lines does. So the edge gets no
  ridge, which a pocket would leave since it keeps the tool inside its outline. A negative *Overhang* keeps the cut that
  far inside the edge, for narrow places. The *Start Point* (Options) chooses where it begins: the zigzag at the corner
  nearest to it, the spiral at the point nearest to it. The area is the selected closed shapes (holes in them are faced
  too); with nothing selected it is the stock, and it follows the stock when that changes. CamBam opens a drawing
  without this operation.
- **Profile on the line** (*On The Line*, Cutting; only in BamCam): the tool centre runs on the drawn line, as in an
  engraving, one pass per depth: a slot as wide as the tool. Inside/Outside, Cut Width, Roughing Clearance, the side
  profile and rest machining do not apply; holding tabs, lead moves and the extensions below do. CamBam ignores the
  switch and cuts beside the line.
- **Overcut in the inside corners** (*Corner Overcut* and *Overcut Direction*, Cutting): a round tool leaves the inside
  corners round, so a profile can run into each of them once. *Diagonal* takes the least material. *Along Longer Side*
  and *Along Shorter Side* go straight on along one of the two sides that meet in the corner and cut only into the
  other, e.g. so that the joint hides the overcut. Which side is the longer one is looked up for each corner in the
  drawn shape; of two sides of the same length it is the one nearer to the X direction. The direction is only in BamCam;
  CamBam cuts diagonally.
- **Sharp inside corners with a V-cutter**: when the *Tool Profile* is V-cutter, *Corner Overcut* goes into the corner
  itself and rises to the stock surface on the way, so that the corner gets sharp. The *Tool Diameter* must be the width
  of the cut at the stock surface: twice the depth with a 90° cutter, 1.155 times the depth with 60°. When the angle is
  in the tool library, BamCam says if the two do not fit. A pocket gets sharp corners with a profile (*Inside*) along its
  outline after the pocket, or with a profile alone whose *Cut Width* reaches the middle.
- **Joining shapes for an operation** (*Join Shapes*, Options; only in BamCam; off by default): open drawing objects of
  the operation whose ends meet (within 0.001) are machined as one shape, without *Edit ▸ Join* in the drawing, so
  that they are still there on their own for other operations: a line, an arc and a spline in a row are cut in one go.
  A row that closes is a closed outline, with inside/outside, pocket and holding tabs as for a polyline. The row runs
  in the direction of its first object in the list of the operation; where more than two ends meet, it goes on with
  the first object in the list. CamBam ignores the switch and machines each object on its own.
- **Going down beside the material** (profile, Lead Moves; only in BamCam): *Extend Start* starts each pass that far
  before its start point and *Extend End* ends it that far beyond its end, straight along the direction of the path,
  e.g. for slots in the end of a tube. They work with the lead-in *None* and *Arc* (the quarter circle that CamBam
  calls Tangent; the arc then leads onto the extension), not with *Spiral*. Negative values do the opposite (reported
  in the cnc-aus-holz.at forum): each pass starts that much later and ends that much earlier along its path, e.g. to
  cut a relief along only part of a pocket wall without drawing it; a closed path is opened at its start (the start
  point decides where), and holding tabs are not cut on it. The length is measured along the path of the tool centre.
- **Lead arcs have room**: a lead-in or lead-out of the type *Arc* never cuts into the wall. When the start lies in an
  inside corner, the path starts at the nearest place where the arcs fit. Where they fit nowhere, e.g. at the ends of the
  lines of a hatched pocket, the tool goes straight down or up, and the messages say so.
- **Rest machining for pockets and profiles** (*Previous Tool Diameter*, Rest Machining): after a pocket or profile
  with a larger tool, a copy with a smaller tool and the larger one's diameter here cuts only what the larger tool
  could not reach: the corners it left round, narrow places, the inner corners of an outside profile, also beside open
  shapes. Each place is cut to the full depth, one after the other; a pocket goes down where the larger tool cleared
  already and works from there into the rest; a ring that lies wholly in the rest is reached along the ring cut before it, at depth. *Rest Overlap* (a part of the tool diameter, 0.25 by default) cuts that
  much further into what the larger tool cleared, so that the cuts of both tools overlap. A profile with a *Cut Width*
  wider than the tool adds passes beside the wall where one pass does not take all that is left. The larger operation is assumed to have cut the same outlines with the
  same *Roughing Clearance*; 0 switches it off. Right-click ▸ *Duplicate* an operation and give the copy a smaller
  tool, typed in or from a style: the diameter of the original is filled in by itself (the message window says so; also for the trochoidal
  pocket and profile), so that steps from 6 to 2
  to 1 mm are quick. Holding tabs, lead moves and the side profile are not used for the rest. CamBam ignores the value
  and cuts the whole outline.
- **Rotary axis (4th axis)** (reported in issue 54; part properties ▸ *Rotary Axis*, and *Rotary Index* of each
  operation). The drawing is made flat, as the surface of the part unrolled, with Z the height above the axis of
  rotation plus *Axis Height* (0 when the surfaces are drawn at their radius; minus the radius when the outside of the
  stock is drawn at Z 0).
  - *Wrap* wraps all toolpaths of the part round the axis when the G-code is written: moves along the *Wrapped Axis*
    (X: the rotary axis lies along Y; Y: it lies along X) become turns of the *Rotary Axis* (A, B or C), Z becomes the
    distance from the axis, and arcs are written as lines (an arc on a cylinder is no arc). The wrapped axis itself is
    not written: set it to the axis of rotation on the machine. *Mapping* Diameter keeps lengths true to size on a
    cylinder of *Wrap Diameter* (0: the stock, twice the height of its surface above the axis), so one turn is π ×
    diameter long and *From* turns to *Start Angle*; Range stretches *From*..*To* onto *Start Angle*..*End Angle*
    (From and To both 0: the extent of the toolpaths), as the community plugin WrapGCode does. When with Diameter the
    toolpaths cover most of a turn but not all (270° to 350°), the G-code and the simulation say so: the drawing is
    then likely the whole surface, but shorter than a turn, and Range onto 0..360 is meant. *Reverse* turns the
    other way round. Drilling cycles know no rotary axis: the axis turns to each hole first. The feed rate stays as
    set (in mm/min for moves that only turn, the machine may read it as degrees/min).
  - *Rotary Index* of an operation turns the rotary axis to its *Index Angle* before the operation, with the tool at
    the clearance plane; the operation then machines in X, Y and Z as usual, so that one drawing can machine several
    sides of a part (indexing). The axis stays at the angle until another operation turns it. With *Wrap* the index
    angle turns the wrapped toolpath instead.
  - The 3D simulation shows a part on the rotary axis as a cylinder round it, as large as the largest stock round the
    axis, turned to the angle of the move with the tool upright above it. Wrapped operations cut it in angle and length,
    operations with an index angle cut it with the part turned. All parts that use the rotary axis are one workpiece:
    with *Previous operations as cut* a later operation starts on what the operations of all of them before it left.
    Operations with an index angle are cut as on a 3-axis machine with the part turned, with the shape of the tool:
    slots and holes keep their upright walls. Rest material is not coloured. The cylinder tilts all round, without a
    stop, and is shown in the machine frame (X, Y, Z as on the machine). *Add to Drawing* and *Save STL* give the
    cylinder in the frame of the first chosen part; with indexed cuts the mesh is put together from the cylinder and
    the cut surfaces and may have fine gaps along the edges where they meet. CamBam keeps the settings in the file
    but does not use them. Example:
    `examples/Rotary axis.cb` (a shaft with both: wrapped features and indexed flats, holes and a keyway).
- **Drilling with a custom script**: with *Drilling Method* Custom Script the drill operation writes the text of
  *Custom Script* at every hole instead of a canned cycle, as in CamBam, e.g. `G84 X$x Y$y Z$z R$r F$f P$p` for
  a tapping cycle with your own numbers. `|` starts a new line. Macros: `$x` `$y` position of the hole, `$z` target
  depth, `$h` Z of the drill point, `$r` retract height, `$c` clearance plane, `$s` stock surface, `$f` plunge
  feedrate, `$p` dwell, `$q` peck distance, `$d` hole diameter, `$t` tool diameter, `$n` tool number. After the
  script BamCam moves the tool up to the clearance plane before it goes to the next hole.
- **Drilling with pecks** (*Peck Distance* above 0): turned out of the view from above, the drawing shows a ring as wide
  as the drill at each depth it stops at, counted from the *Retract Height* as the control does it.
- **Trochoidal pocket and profile** (Machining ▸ Trochoidal Pocket / Trochoidal Profile;
  the toolbar button with the loops inserts the pocket) for high speed clearing: a port of the CamBam plugin
  [matmill](https://github.com/jkmnt/matmill) by jkmnt (MIT License), which comes with BamCam.
  The pocket opens with a spiral at the widest place and clears the shape with slices along its centre lines; each slice
  takes at most *Step Over* of the tool diameter and at least *Minimum Stepover* of that. With *Milling Direction*
  Mixed the direction changes from slice to slice, so that most chords between them fall away (in a test pocket the
  way was 30 % shorter). *Smooth Chords* joins slices with arcs instead of straight chords (not with Mixed), *Chord
  Feedrate* and *Spiral Feedrate* set their own feed rates, and a *Lead In Move* of type Spiral goes down on a helix.
  Islands stay, there is no final pass along the walls. The profile cuts a slot of *Cut Width* (default twice the tool
  diameter) beside the shapes, on the side of *Inside Outside*; open shapes are cut to the right of their point order
  for Outside. *Centre On Line* (only in BamCam) cuts the slot centred on the shapes instead, as wide as *Cut Width*,
  for example a deep groove along a line; *Roughing Clearance* then leaves that much on both walls, and Inside Outside,
  Clear Inside Corners and Previous Tool Diameter do not apply. *Extend Start* and *Extend End* (only in BamCam) run
  the slot on straight beyond its ends, as for the profile; on a closed shape the ends then overlap (not with Clear
  Inside Corners on closed shapes, nor with rest machining); negative values shorten the slot at its start or end instead. *Clear Inside Corners* cuts it like a pocket between the shape and an offset of it, which reaches into
  inside corners (closed shapes only); *Corner Overcut* is not supported yet. *Previous Tool Diameter* (Rest Machining,
  0 = off; only in BamCam) makes both a rest machining after a larger tool, as for the pocket and the profile: the
  pocket clears only the places that tool left, the profile only the inner corners on its side (also beside open shapes, on the side of their point order), each
  with slices as a small pocket; *Rest Overlap* reaches that much further into what the larger tool cleared, and *Duplicate* with a smaller tool fills it in. The operations and their parameters have
  matmill's names, so CamBam drawings with matmill operations open in BamCam, and drawings from BamCam open in CamBam
  with matmill installed. Example: `examples_to_test/Trochoidal pocket.cb`. BamCam's own earlier trochoidal pocket
  is gone; drawings with it keep it unchanged in the file, but it is no longer cut.
  **Trochoidal 3D Rough** (Machining menu; only in BamCam, neither matmill nor CamBam have it) roughs a 3D
  model like the 3D profile *Waterline Rough*, but clears each level with matmill's slices instead of offset rings:
  a large *Depth Increment* with a small *Step Over* (default 0.2), e.g. for the cavity of a mould. Select the surfaces
  as for a 3D profile; it is one, so boundary method, margin and taper, clip area, back face, *Mold*, *Roughing
  Clearance* and the 3D simulation work as there (the scanline settings are hidden). Level by level from the top, each
  free area is opened with a spiral and cleared to the model; between areas and levels the tool goes up to the
  clearance plane, since a straight link could run into the model. An area too narrow for the tool plus a little (a
  strip along the model) is left out, and the message window counts these: a finishing pass or *Waterline Rough* with
  a smaller tool clears them. It takes longer to calculate than *Waterline Rough* (a few seconds for a large model).
- **V-engrave** (Machining ▸ V-Engrave, toolbar button with the V) for signs and lettering: select text, regions or
  closed polylines, set the *V Angle* of the bit (and its *Tip Diameter* if it has a flat tip) and the *Target
  Depth*. The bit follows the centre lines of each shape and goes exactly as deep as the shape is wide, so the cone
  touches both sides and corners end sharp. Where a shape is wider than the cone at the target depth, the bottom
  is flat: its outline is cut at target depth and, with *Clear Flat Areas*, cleared in passes of *Flat Stepover*
  (switch it off to clear these areas with a pocket and a flat end mill). *Depth Increment* splits deep cuts into
  passes. Example: `examples_to_test/V-Engrave (sign).cb`.
- **Plasma** (Machining ▸ Plasma) for plasma, laser and oxy-fuel cutters: select all outlines and holes of the parts
  in one operation and set the *Kerf Width*. BamCam cuts holes before the outline around them, outlines outside
  and holes inside the line, and enters through the scrap with a lead-in arc. Per cut the torch moves to *Pierce
  Height*, is switched on, waits *Pierce Delay*, moves down to *Cut Height* and cuts. *Height Control*:
  - *Fixed Heights*: the heights are above the stock surface (Z 0 on the material).
  - *Probe*: before every pierce the torch moves down with G38.2 until its switch triggers, Z is set to the
    surface (minus the *Switch Offset* of a floating head) and the heights count from there.

  *Cut Data* picks a row of the plasma cut data tables (System tab ▸ Plasma Cut Data, files in the `plasma`
  folder of the system folder): material, thickness, current, nozzle, kerf width, feedrate, pierce height, pierce
  delay and cut height. The operation takes these values wherever it keeps the default (italic) value, also after
  the table changes; a value typed into the operation wins. A table in other units than the drawing is converted
  (kerf width, feedrate and heights; the pierce delay is in seconds). Without Cut Data (or with Cut Data no table has),
  no toolpath is made until kerf width, feedrate, pierce height, pierce delay and cut height are typed in; the
  message window names the values still missing. The tables start with a few rough values for 30 to 45
  A cutters: replace them with the cut chart of your plasma cutter (right-click an entry: duplicate, delete; a table: new
  entry, duplicate, rename, delete table; Plasma Cut Data: new table). Each table is one file; the two starting tables
  are written again when missing, so they cannot be renamed or deleted (duplicate them instead). Operations remember
  the entry by its name only: give entries names that are unique across tables, otherwise the first one found is used
  (tables in the drawing's units first).
  The toolbar button with the torch inserts a plasma operation.

  **Where each cut starts:** by default in the middle of the longest edge of the shape (or, with a *Start Point* of the
  operation, at the corner nearest to it). To choose it per shape, right-click the operation ▸ *Set Start Points of the
  Shapes* and click each outline where its cut (with the lead-in) should start, anywhere on the outline; the toolpath is
  generated again after each click. Del over an outline gives it the automatic start again, Esc ends. The points are
  saved with the drawing (CamBam ignores them); a point no longer on its outline, after the object was changed, is
  ignored. *Clear Start Points of the Shapes* removes them all.

  In a hole the lead-in and lead-out must stay inside it, or they would cut into the part: where one does not fit, it
  is shortened (halved until it fits) and the message window names the object; if none fits, the hole is cut without
  one. A start point at a straight, roomy place of the hole avoids that.

  *THC* sends the THC on / off codes of the post processor around each cut (left out in holes up to *Small Hole
  Size*, which are also cut slower). Use the post processor *GRBL Plasma* (torch `M3 S1000` / `M5`, pierce delay
  `G4 P…`, probing `G38.2` and `G92`) or set the *Plasma* templates of your own post: Torch On, Torch Off, Pierce
  Delay, Torch Probe, Torch Probe Set Z, THC on / off. Pierce height and cut height are Z moves of the toolpath; a
  post that needs the values elsewhere can use `{$mop.pierceheight}`, `{$mop.piercedelay}` (seconds) and
  `{$mop.cutheight}` (all templates and the order: [spec-formats.md](spec-formats.md#bamcam-plasma-templates)). On GRBL switch laser mode off (`$32=0`), otherwise `M3`
  only switches the torch while the machine moves. Try a new setup in the air first (torch off or without
  material). Example: `examples_to_test/Plasma (bracket).cb`.

  The post processor *RedGear Plasma* is for the RedGear hand controller Plasma_8060_MPG with the Z-Probe extension
  (firmware 1.05 or later, `$6=1`): it probes with `G38.3` and `G92` as in the instructions of the extension, and
  after writing the G-code it uploads the file to the SD card of the controller with `curl`. Connect the computer to
  the WLAN `RG-CNC` first; if the controller cannot be reached, the message window says so and the file stays on the
  computer. Load the file at the controller under *Load File*; it takes up to 32,000 lines, BamCam warns about longer
  programs (*Maximum Lines* of the post processor). `G38.3` raises no alarm
  without contact, so set *Probe Depth* large enough to reach the material (the instructions use 100 mm at
  *Probe Feedrate* 150).
- **Laser** (diode and CO2 lasers on GRBL): machine with the usual operations (Engrave along lines, Profile for
  cutting out, Pocket or Fill Region for areas) with a tool of the *Tool Profile* *Laser* whose diameter is the
  spot size (for example 0.1 mm; set it in the tool library or in the operation). The 3D simulation shows it as a
  beam and cuts a groove as wide as the spot down to the depth of the operation. CamBam knows no laser: the drawing
  stores it as an end mill with a mark only BamCam reads, so CamBam still opens the file and sees an end mill.
  Choose one of the post processors *GRBL Laser* or *GRBL Laser M3* (Machining ▸ Post Processor). Both write no Z moves: plunges and retracts
  are left out, and every depth pass becomes one more pass along the shape (for example *Target Depth* -1 with
  *Depth Increment* 0.5 gives two passes). The laser power is the *Spindle Speed* of the operation, written as S
  (1000 is full power with the GRBL default `$30=1000`).
  - *GRBL Laser* switches the laser on once per operation with `M4 S…` and needs laser mode (`$32=1`): then G0 moves
    switch the laser off by themselves and the power follows the speed, so corners do not burn darker.
  - *GRBL Laser M3* switches the laser on with `M3 S…` where a cut goes below the stock surface and off with `M5` at
    its end. It also works without laser mode, but GRBL stops briefly at each switch, which can leave dots. Give the
    operations a *Target Depth* below the *Stock Surface* (e.g. -0.1), otherwise the laser is never switched on.

  An operation with a laser tool and a post processor that writes Z moves (a milling post) gives a warning when the
  G-code is written: such a post would plunge and retract the laser and leave it on during rapid moves.
  Drilling operations write nothing with these posts. Wear laser safety glasses and try new settings on scrap first.

## 5. Printing and export

File ▸ Print writes a true-to-scale PDF and opens it in your PDF viewer (choose "actual size" there for 1:1);
large drawings at 1:1 are split over several pages. File ▸ Export writes DXF (R2000 or R12) or PDF.

The window shows the pages as they will come out, with the scale and the number of pages, and follows every change of the
options. They are kept for the next time.

*Print What* prints all visible objects, only the selected ones, or those the operations of the active part use, with the
toolpaths and the machining origin of that part. It starts with everything each time.

**Several pages** (*Scale* true size or a custom factor, when the drawing is larger than the paper): neighbouring pages
both show a strip (*Overlap*). *Marks For Gluing* prints crosses there, with the same letter on both pages, and a dashed
line: cut one page along it and lay it on the other, cross on cross. *Check Ruler* prints 100 mm (4 inches in an inch
drawing) below the drawing: measure it before you use the print as a template. When it is off, choose "actual size" in
the PDF viewer.

**With dimensions**, to take the drawing to the workshop:

- *Placed Dimensions* prints the dimensions you placed with Draw ▸ Dimension (see section 3).
- *Sketch Dimensions* prints the dimensions of sketches where you placed them, and their construction lines: only the
  values, without names and formulas.
- *Automatic Dimensions* dimensions all other objects by itself: the overall size, the positions of edges, corners and
  holes from the machining origin (marked with a circle) along the lower and left side, and diameters and radii, equal
  ones once with their number (4× Ø 6). Of texts, splines and outlines with more than 40 segments only the size is given.
  Sketches that have dimensions keep theirs; hide layers that need none. What you dimensioned yourself is
  not repeated: a diameter, a radius, the overall size, or a position measured from the zero point.
- *Depths* writes how deep the operations go: behind diameters (4× Ø 6, 10 deep) and to pockets and other outlines, from
  the top of the stock, or *through* where they reach its bottom. The deepest operation counts, and drilled points get the
  diameter of the drill. An outline cut through is the edge of the part and gets no text. 3D profiles, V-engraving,
  engravings and turning are left out.
- *Text Height* and *Decimal Places* set the numbers. The edges of the part are drawn thicker than the dimension lines.

## 6. Plugins and settings

Plugins from other vendors go into the `plugins` folder of the system folder (`%APPDATA%\BamCam\plugins`,
`~/.config/BamCam/plugins`); BamCam asks once before loading one, Tools ▸ Plugins lists them, and its
*Install from ZIP...* puts a plugin ZIP (e.g. a community plugin from a release) into the plugin folder. Tools ▸ Options holds
display, drawing, files, post processor and update settings.

## 7. Keyboard shortcuts

| Key | Command | Key | Command |
|---|---|---|---|
| `Ctrl+N` / `O` / `S` | New / open / save | `Ctrl+Shift+S` | Save as |
| `Ctrl+Z` / `Ctrl+Y` | Undo / redo | `Ctrl+X` / `C` / `V` | Cut / copy / paste |
| `Delete` | Delete | `Ctrl+A` | Select all |
| `P` `A` `C` `R` `D` `T` | Polyline, arc, circle, rectangle, points, text | `M` | Measure |
| `Ctrl+M` / `Ctrl+R` / `Ctrl+E` | Move / rotate / resize | `Ctrl+J` | Join |
| `Ctrl+P` / `Ctrl+I` | Convert to polyline / region | `Ctrl` + `+` | Trim / extend |
| `Ctrl+G` | Snap to grid | `Ctrl+F` | Toolpath view filter |
| `Ctrl+T` | Generate toolpaths | `Ctrl+W` | Produce G-code |
| `Ctrl+Shift+P` | Print | `F2` | Rename |
| `Ctrl+B` | Break at intersections | `Ctrl+L` | Align |
| `Ctrl+1` / `2` / `3` / `4` | View XY / XZ / YZ / isometric | `Home` | Reset view (XY, zoom to fit) |
| `Ctrl+Shift+T` | 3D simulation | `F5` | Run script objects again |
| `F1` | User guide | `Space` + left drag | Pan the view |
| `?` | This list over the window (Help ▸ Keyboard Shortcuts) | `Space` (sketch mode) | Quick menu at the pointer |

`?` or Help ▸ Keyboard Shortcuts shows the keys over the window, half transparent: those of the menus (read from them,
so the entries of plugins are included) and of the drawing view, or in the sketch mode those of the sketch. Esc, `?` or
a click closes it.

## 8. Files

BamCam reads and writes CamBam drawings (`.cb`) and post processors (`.cbpp`), imports DXF, SVG, STL, G-code and images.
Values and objects BamCam does not know are kept when a file is saved again. Objects of plugins and script objects
are also saved as plain polylines, so CamBam (and BamCam without the plugin) can still open and machine them.

**Templates:** any drawing can serve as a template, for example one with your post processor, stock, machining
origin, layers, a frame or standard operations. *File ▸ New from Template* chooses one (it starts in the `templates`
folder of the system folder) and opens an untitled copy; the template itself is never changed, and the G-code file
name of its Machining stays. Tools ▸ Options ▸ Files ▸ *Drawing Template* makes File ▸ New always start from one.

**Backups when saving:** before a drawing is overwritten, its previous version is kept beside it as `name.cb.b1`; the
older ones move on to `name.cb.b2`, `name.cb.b3` and so on, so `.b1` is always the state before the last save. Tools ▸
Options ▸ Files ▸ *File Backups* sets how many are kept (3 by default, 0 to 20; 0 keeps none), the oldest is then
overwritten. The first save of a new drawing makes no backup. To go back to one, copy or rename it to a name ending in
`.cb` (for example `name-old.cb`) and open that. Lowering the number does not delete backups that exist already.
The new file is first written as `name.cb.tmp` and then renamed, so a save that fails halfway leaves the drawing as it was.

**Opening `.cb` files by double-click:** the Windows installer offers it as an option (off by default, since CamBam may
already open them). The Linux package registers the file type when installed (`install.sh`), and on macOS BamCam is
offered under *Open With* for `.cb` files.

**More in the menus:** View ▸ *Zoom Actual Size* shows the drawing at about its real size on the screen (1 mm as
1 mm, taking the screen at the 96 units per inch the system scales to). View ▸ *Window Opacity* makes the main window
see-through (10 to 100 %), for example to trace a picture shown by another program behind it; it is not stored.
Machining ▸ *Browse Gcode Folder* (also in the right-click menu of Machining) opens the folder of the G-code file in
the file manager.

**DXF** (File ▸ Open, File ▸ Insert File or drag and drop): when the file gives its units (`$INSUNITS` in the
header), BamCam uses them: File ▸ Open makes a drawing in inches or millimetres (feet and mils become inches,
centimetres and metres millimetres), and File ▸ Insert File scales the objects into the units of the open drawing. The
message window says which units the file gives. A file without units is taken in the units of the drawing.

Most DXF files hold outlines as single lines and arcs. BamCam joins those whose ends meet as it reads the file, and the
message window says how many outlines came of it and how many of them are open: an open one where you expect a closed one
has a gap. Undo (`Ctrl+Z`) brings the single objects back. *Join DXF Outlines* and *DXF Join Tolerance* (Tools ▸ Options,
Files) switch this off or join over larger gaps.

**SVG** (from Inkscape, Illustrator, Affinity and others; File ▸ Open, File ▸ Insert File or drag and drop): the drawing
keeps its real size (plain numbers are pixels at 96 per inch) and its place on the page, whose lower left corner
becomes the origin. Inkscape layers become layers (in files of other programs the named top-level groups); objects
outside a layer go to a layer named after the file. Circles stay circles and rectangles stay rectangles where the
transform allows; every other path becomes a polyline per subpath, with Bézier curves and elliptical arcs fitted with
arcs to 0.005 mm. Hidden objects and layers are left out. Text and embedded images are skipped with a message:
convert text to paths first (Inkscape: Path ▸ Object to Path), import images with File ▸ Import Image. Strokes and
fills do not matter: the outline of each path is imported, not the width of its line.

**STEP and IGES** (`.step`, `.stp`, `.iges`, `.igs`, from Fusion, SolidWorks, FreeCAD, Onshape and other 3D CAD
programs) are read by the plugin *STEP/IGES Import*, which comes as a ZIP of its own for each system
(`BamCam.StepImport-<version>-<platform>.zip` in the release; install it with Tools ▸ Plugins ▸ Install from ZIP). Then
File ▸ Open, File ▸ Insert File or drag and drop add them to the open drawing, so several parts one after the other
end up together (each insertion one undo step):

- each solid as a mesh on the layer *Bodies*, at most 0.02 mm off the exact surfaces, for 3D profiles and the
  simulation (faces that belong to no solid come as one more mesh);
- the planar faces that look straight up, the top of the part and the floors of pockets, as closed polylines at their
  height on the layer *Outlines*, for pockets and profiles; arcs of circles stay arcs;
- in millimetres (a drawing in inches gets them converted when inserted), the parts of an assembly at their place.

When the part lies wrong in the file, turn it after the import with Edit ▸ Surface ▸ Turn Face Up and let BamCam find
the outlines again (Edit ▸ Surface ▸ Find Outlines); the layer *Outlines* of the import still shows the old position
and can be deleted.

The plugin reads the files with [Open CASCADE](https://dev.opencascade.org) in a helper program of its own, so a file it
cannot read does not take BamCam down; it checks the helper's files against the checksums of its build before it runs
it. The ZIP is 20 to 60 MB, depending on the system, because of the Open CASCADE libraries.

**Operations only BamCam has:** Face Milling, Plasma, V-Engrave, Drag Knife and the lathe operations Facing,
Grooving, Threading and Lathe Drilling are saved in the `.cb` file, but CamBam does not know them. It opens such a
drawing without them and without a message, and if you save it in CamBam they are gone. When you save such a drawing,
BamCam says so in the message window. Keep a copy, or generate the G-code in BamCam.

**Values BamCam does not know:** a drawing or style from CamBam can hold an option BamCam does not have (for example
an option of a newer CamBam). BamCam keeps it in the file, shows it in red in the properties with
*(unknown to BamCam)* and reports it when the drawing is opened. The operation gets no toolpath until you choose a
value BamCam knows, so that it never cuts with a stand-in value.

**Start Corner of the 3D profile:** BamCam has CamBam's ten values and starts like CamBam: *Horizontal* starts at the top
for every value with *Top* (its first row from right to left), else at the bottom (left to right); *Vertical* starts at
the right for every value with *Right* (its first column upwards), else at the left (downwards). The other half of the
value does not count, as in CamBam. Compared with CamBam in `examples_to_test/Vergleich Startecke.cb`.

**Milling Direction of the scanline 3D profile:** as in CamBam, *Conventional* (the default) cuts every row the same
way and goes up to the clearance plane between rows; *Climb* cuts every row the other way. *Mixed* goes back and forth
(Horizontal starting left to right, Vertical downwards); it goes over to the next row at the plunge feed when that
starts within *Max Crossover Distance* × tool diameter, otherwise it goes up. Compared with CamBam in
`examples_to_test/Vergleich Zickzack.cb`.

**Boundary Method** of a 3D profile (and of the trochoidal roughing) limits where the centre of the tool may go: the
outline of the surfaces, the rectangle round them, selected shapes, or the **Stock**. With *Stock* the
tool goes a radius beyond the edge of the stock, so that all of it is cleared, and follows it when you change its size;
*Boundary Margin* is added to that. CamBam has no such value: it opens the drawing with *Bounding Box* and a margin that covers the same area.

**Waterline Rough** and **Waterline Finish** stay in the cut on the way to the next level when it starts within *Max
Crossover Distance* × tool diameter and the way there is free; otherwise, and always with a tangent lead-in, they go up
first.

**Waterline Finish** follows the model at each level with the shape of the tool: a ball or bull nose comes as close to a
slope as it can without cutting into it. It goes down along one wall as far as possible.
The levels are a *Depth Increment* apart, so shallow slopes keep wider steps and flat tops are not faced: finish those with *Horizontal* or *Vertical*, or with a smaller increment.

**Scan Angle** (only in BamCam, issue 15) turns the rows of *Horizontal* and *Vertical* by an angle (degrees,
counter-clockwise about the origin), for example to cut along a slanted part without turning the drawing. Start Corner
and Milling Direction apply to the turned rows: *Top* is then the side the turned grid calls top. CamBam does not know
the parameter and cuts such a drawing with unturned rows.

**Rest From Operation** (only in BamCam, Waterline Rough and Trochoidal 3D Rough): rest machining. Choose the roughing
operation done before with a larger tool (the list offers the other Waterline Roughs); this operation then cuts only
the material it left at each level: corners, gaps and narrow places the larger tool could not reach, also the strips a
trochoidal roughing left out. BamCam takes this from the toolpath of the earlier operation, so it works for any tool
shape (a ball nose reaches less wide just above its tip). Its *Roughing Clearance* counts as cut: that skin is for the
finishing. Both operations must cut the same side (Back Face, Mold and Transform alike). The steps the larger tool
leaves on slopes between its levels are not rest machined; the finishing takes them. When nothing is left, the message
window says so; with a name no operation has, everything is cut, with a warning. CamBam does not know the parameter and
cuts everything. Example: *Front rest rough, 3 mm* in `examples/3D profile (pebble).cb`.

File ▸ Insert File adds a file to the open drawing; undo removes the whole insertion again.

- **`.cb`, `.dxf` and `.svg`:** the objects stay at their original position and are selected afterwards, so they can be moved
  at once. They go to the layer of the same name, other layers are added. If you also insert the machining operations
  of a `.cb` file, each part with operations becomes a new part; its output file is cleared, and the post processor of
  the open drawing applies. A `.cb` drawing in other units is scaled, without its operations. The numbers of a `.dxf`
  file are taken in the units of the open drawing; an `.svg` file is converted to them.
- **`.stl`:** becomes a surface on the active layer.
- **Formats of plugins** (STEP and IGES with the plugin *STEP/IGES Import*, ...): inserted like a `.cb` drawing, on
  their own layers, converted when the units differ.
- **G-code** (`.nc`, `.tap`, `.gcode`, `.ngc`, `.cnc` and any other file): becomes an NC File operation of the active
  part and is shown as a toolpath.

File ▸ Export ▸ To STL writes the selected surfaces (meshes), or all visible ones when none is selected, as one binary
STL file in drawing units, moved, rotated or scaled as they are in the drawing. Outlines are not exported: make a
surface of them first (Draw ▸ Surface).

## 9. Not implemented yet

These CamBam functions are not in BamCam yet. If one of them matters to you, say so in
[issue 12](https://github.com/mottobug/BamCam/issues/12) or open a new issue; that decides what comes next.

- **Import of 3DS and Gerber files.** STL, DXF, SVG, G-code, images and (with the plugin STEP/IGES Import) STEP and
  IGES can be imported.
- **Corner Overcut of the trochoidal profile (matmill).** The profile is cut without it, with a warning.
- **Drawing on other planes than XY.** Shapes are drawn at Z = 0; they can be moved and rotated in 3D afterwards.

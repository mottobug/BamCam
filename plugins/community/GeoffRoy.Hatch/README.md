# Hatch

Fills closed shapes with a hatch pattern: closed polylines, circles, closed splines, rectangles, text and regions with holes. The standard ANSI patterns ANSI31 to ANSI38 are built in. Additional patterns are read from AutoCAD-style `.pat` files: those that come with the plugin and your own ones in the folder `HatchPatterns` in BamCam's folder of the user.

The hatch creates a Hatch object: pattern, scale, angle and origin can be changed later in the properties or with a double-click.

- **Author:** Geoffrey Roy
- **Version:** 1.0.0
- **Licence:** MIT
- **Needs BamCam:** 0.9.7 or later (written against the 0.9.7-beta.4 source: AskValues with preview, object types with an editor, `[Choices]` lists)

## How to use it

1. Select one or more closed shapes.
2. **Draw ▸ Hatch...** (or the toolbar button with the hatched square).
3. In the window choose:
   - **Pattern** from the list (ANSI31 ... ANSI38, then the patterns of your `.pat` files). The picture beside the fields shows the pattern.
   - **Scale**: 1 = as defined; 2 doubles the spacing, 0.5 halves it.
   - **Angle**: rotation in degrees, counter-clockwise (ANSI31 already runs at 45°, so 0 keeps it there).
   - **Origin X / Y**: where the pattern starts; change it to shift the lines.
   - **Islands**: *Nested* makes one hatch of everything selected, a shape inside another one is a hole (and a shape inside the hole is hatched again). *Separate* fills each selected shape on its own, with a hatch each; holes of a region stay holes either way.
   - **Show**: *Pattern sample* (a square with a round hole) or *Selected shapes* (the hatch as it will be made).
4. **OK** adds the hatch to the active layer as one undo step.

Double-click a hatch (in the drawing or the Drawing tab) to change it with the same window, or change its values in the property grid. Moving, rotating and scaling the hatch moves its pattern.

**Plugins ▸ Hatch Patterns** lists every pattern with the file it comes from and writes the full path of your `HatchPatterns` folder to the message window (and creates the folder if it is missing).

### Own patterns

Put `.pat` files (AutoCAD format) into your `HatchPatterns` folder: on Windows `%APPDATA%\BamCam\HatchPatterns`, on Linux `~/.config/BamCam/HatchPatterns`, on macOS `~/Library/Application Support/BamCam/HatchPatterns` (**Plugins ▸ Hatch Patterns** shows it). It stays when the plugin is updated, unlike the plugin's own folder. The files are read again each time Hatch is used, so there is no need to restart BamCam. Values are millimetres; for a file in inches (such as AutoCAD's `acad.pat`) add the line `;%UNITS=INCH` at its top. A pattern with the name of a built-in one replaces it. The plugin's `HatchPatterns/Samples.pat` has a few examples (GRID, CROSS45, BRICKS, TRIANGLES, DASHED, DOTS, HLINES).

```
*NAME, description
angle, x-origin, y-origin, delta-x, delta-y [, dash, -gap, 0 (dot), ...]
```

The patterns are converted to the units of the drawing (mm, inch, cm, m, thou).

## Limits

- The hatch lines are straight lines; curved boundaries are followed with short line segments (BamCam's chord tolerance).
- Dots of a pattern (dash length 0) become very short dashes (2 % of the line spacing), so that they can be engraved.
- One hatch has at most 200 000 lines; with more the rest is left out and the message window says so (use a larger scale).
- Lines that lie exactly on a boundary edge are kept (as AutoCAD does).
- The boundary is stored in the hatch when it is made; changing the original shapes afterwards does not change the hatch. Delete it and hatch again.
- Drawings store the hatch lines as ordinary polylines too, so CamBam and BamCam without this plugin still show and machine them (as one polyline per line). If a pattern's `.pat` file is removed, the Hatch keeps its saved lines.

## Changes

- 1.0.0: first version.

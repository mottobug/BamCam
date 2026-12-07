# Shape Surface

Creates surfaces from closed shapes drawn in the X,Y plane at Z = 0. Inside a shape the depth (or height) of the surface depends on the distance from the point to the nearest border of the shape, so the shape's outline becomes a pocket or a boss with a linear, circular or exponential edge profile.

- **Author:** Geoffrey G Roy
- **Version:** 1.0.0
- **Licence:** MIT
- **Needs BamCam:** 0.9.2 or later (uses `AskValues`)

## How to use it

1. Draw one or more closed shapes in the X,Y plane: polylines, rectangles, circles, regions or text. A region (or a shape inside another one in the same object) is a hole.
2. Optional: draw a **border** shape around all of them and enter **B** (Border) or **G** (Grenze) in its **Tag** field (German user interface: *Notiz*).
3. Select the shapes (and the border) and choose **Plugins ▸ Shape Surface...** (German: **Formfläche...**), or the toolbar button.
4. Enter the values:

| Value                   | Meaning                                                                                    |
| ----------------------- | ------------------------------------------------------------------------------------------ |
| Profile                 | **Linear**, **Circular** or **Exponential** (see below)                                    |
| Direction               | **Negative**: below Z = 0. **Positive**: above Z = 0. The same for selected every surface. |
| Initial Slope (degrees) | Slope S at the border, 0 < S < 90. Not used by Circular.                                   |
| Max Depth               | Maximum depth or height M, > 0                                                             |
| Grid Spacing            | Spacing  of the square grid of points, default 0.1                                         |

The window shows the cross-section of the profile (distance from the border to the right, Z up) while you change the values. The values are kept for the session.

**Without a border** each selected shape gets a surface of its own. **With a border** one surface covers the whole border shape: inside a shape the depth is computed from that shape's own border, everywhere else inside the border Z = 0. Where shapes overlap the deeper value wins.

New surfaces go on the active layer as one undo step. Their Tag records the values used, e.g. ShapeSurface Linear Negative S=45 M=3 h=0.1`.

## Profiles

Inside each shape, x is the distance from the nearest border, M the maximum depth, S the initial slope; depth is measured from Z = 0 (negative surfaces get Z = -depth, positive ones Z = +depth).

- **Linear:** depth = min(x tan S, M). Constant slope down to M, then flat.
- **Circular:** depth = sqrt(M² - (M - x)²) for x < M, else M. Vertical at the border, a quarter circle of radius M, flat beyond x = M.
- **Exponential:** depth = M (1 - e^(-(tan S / M) x)). Slope tan S at the border, approaching M.  For a negative surface Z = M (e^(-(tan S / M) x) - 1).

## How the surface is built

Every node of a square grid (spacing h, aligned to multiples of h) is tested to be inside the shape (even-odd rule), and its distance to the nearest border segment is found exactly (arcs are flattened to 0.005). Each grid cell with a node inside becomes two triangles. Nodes just outside the shape are moved onto the nearest point of the border at
Z = 0, so the edge of the surface follows the shape instead of stepping along the grid.

## Limits

- The number of points grows with 1/h²: a 100 × 100 shape at h = 0.1 has about a million points. More than 25 million points in one run are refused; above 3 million the message window says it may take a while.
- Only the X and Y of the shapes are used; draw them at Z = 0.
- With a border, parts of shapes outside the border are left out.
- Check the surface (and the toolpaths made from it) before cutting.

## Changes

- 1.0.0: first version.

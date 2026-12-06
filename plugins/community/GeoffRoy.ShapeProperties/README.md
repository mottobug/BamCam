# ShapeProperties

Computes the section properties of closed plane shapes and writes them to the log window. The properties computeted are: area, perimeter, centroid location, second moments of area about the X and Y axes through the centroid, and optionally the second moment of area about any line.

- **Author:** Geoffrey G Roy
- **Version:** 1.1.0
- **Licence:** MIT
- **Languages:** English, German (Deutsch)

## How to use it

1. Select one or more closed shapes in the X,Y plane: closed polylines, rectangles, circles, closed splines or regions. The holes of a region are taken as cut-outs: their area is taken off.
2. Optionally also select a line. The second moment of area about that line is then computed for every shape. The line can lie anywhere and in any direction. If you select several lines, each one is used.
3. **Plugins ▸ Shape Properties...**

Each shape is measured on its own. For each shape the log window shows:

| Value           | Meaning                                                                                                                                                       |
| --------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Area A          | Area of the shape, holes taken off.                                                                                                                           |
| Perimeter P     | Length of the outline plus the edges of any holes. For a region with holes, the outline and hole lengths are also shown separately.                           |
| Centroid Xc, Yc | Centre of the area.                                                                                                                                           |
| Ixc             | Second moment of area about the axis parallel to X through the centroid, ∫(y − Yc)² dA.                                                                       |
| Iyc             | Second moment of area about the axis parallel to Y through the centroid, ∫(x − Xc)² dA.                                                                       |
| Ixyc            | Product moment of area about these two axes, ∫(x − Xc)(y − Yc) dA <br/>(0 for a shape symmetric about either axis).                                           |
| IL              | For each selected line: second moment of area about that line, ∫d² dA with d the distance from the line, together with the centroid's distance from the line. |

When more than one shape is selected, the log window also shows the total perimeter of all of them.

Lengths are in the drawing's units (mm, cm, m, in or thou), areas in units², second moments in units⁴. Numbers are shown with about 7 significant digits (with a decimal comma in German).

A new layer **ShapeProperties1**, **ShapeProperties2**, ... (the next free number) is added each time. For each shape it holds a point at the centroid, plus a horizontal and a vertical line through the centroid. Those lines are the axes of Ixc and Iyc and reach across the full width and height of the shape (its bounding box). Adding the layer is one undo step.

## How it is computed

The area integrals are turned into integrals along the outline (Green's theorem). Straight segments and arcs are integrated exactly, without breaking arcs into short straight lines. Circles, rounded rectangles and arcs in polylines therefore give exact results (to about 15 digits). The perimeter is measured the same way: straight segments by their length, arcs as radius × sweep angle. A spline is measured along BamCam's approximation of it by lines and arcs (within 0.001). Moments about the centroid follow from the parallel axis theorem, and the moment about a line from the moments about the centroid:

IL = n<sup>2</sup><sub>x</sub>·Iyc + 2·nₓ·n<sub>y</sub>·Ixyc + n²<sub>y</sub>·Ixc + A·d², 

with n the unit normal of the line and d the distance of the centroid from it.

## Limits

- A shape that is not at Z = 0 is measured as projected onto the X,Y plane, with a note in the log window.
- A line with more than two points is used as the axis through its first and last point.
- The holes of a region must lie inside its outline and not overlap one another, as in BamCam regions.
- A closed polyline that crosses itself has no single well-defined area; its loops count with opposite signs.

## Changes

- 1.1.0: perimeter of each shape (outline plus holes), and the total perimeter when several shapes are selected.
- 1.0.0: first version.

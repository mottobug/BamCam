# Voronoi Pattern

Fills a closed shape with a Voronoi pattern: cells grown around a grid of points that are moved a little at random.
With a border thickness the cells come out as separate pockets with walls of that thickness between them, ready to machine (for example as a pocket operation).

- **Author:** Geoffrey G Roy
- **Version:** 1.0.3
- **Licence:** MIT
- **Needs BamCam:** 0.9.2 or later (uses `AskValues`)
- **Languages:** English, German (Deutsch)

## How to use it

1. Select **one** closed shape: a rectangle, a circle, a closed polyline, a closed spline or a region. The holes of a region count as outside the shape: no cells are made in them, and the cells around them follow their outlines (as with a border thickness, they are not inset there either). To use your own seed points, select a point list as well (several point lists are combined).
2. **Plugins ▸ Voronoi Pattern...** (also a toolbar button).
3. Fill in the window. The picture beside the fields shows the result for the current values.

| Field&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp; | Meaning                                                                                                                                                                                                                                                                                                                                             |
| ----------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Grid Type                                                         | Where the seed points are on a *Square*, *Triangular*, *Hexagonal* or *Diamond* grid (named after the shape of the cells), or *User Defined Points* (the selected point list).                                                                                                                                                                      |
| Spacing                                                           | Distance between neighbouring seed points.                                                                                                                                                                                                                                                                                                          |
| Perturbation                                                      | 0 to 1. Each point is moved at random in X and in Y by up to ± Perturbation × Spacing / 2.  A value of 0 leaves the points unchanged.                                                                                                                                                                                                               |
| Random Seed                                                       | 0: a different pattern each time (the seed used is written to the message window). Any other number repeats the same pattern for the same values.                                                                                                                                                                                                   |
| Border Thickness                                                  | 0: the Voronoi cells themselves, as closed polylines on a new layer **Voronoi1**, **Voronoi2**, .... More than 0: each cell is inset by half the thickness, so that neighbouring cells are the thickness apart; along the outline of the shape the cells still follow the outline. They go on a new layer **VoronoiThick1**, **VoronoiThick2**, ... |
| Minimum Size                                                      | Only with a border thickness: a cell whose smallest width is less than this is left out. 0 keeps all.                                                                                                                                                                                                                                               |

The grid is laid over the extent of the shape (and two spacings beyond, so the cells at the edge are complete) and is centred on the middle of the shape's bounding box: a cell is centred there for the square, hexagonal and diamond grid; for the triangular grid six cells meet there. The grids are named after the cells they give (before the perturbation):

- **Square:** square cells (points on a square lattice).
- **Triangular:** equilateral triangle cells (points on the corners of a honeycomb).
- **Hexagonal:** regular hexagon cells, a honeycomb (points on the corners of equilateral triangles).
- **Diamond:** diamond cells, i.e. squares turned by 45° (points on a square lattice turned by 45°).

With a perturbation above 0 the cells become irregular.

If a cell (with its border inset) encloses a whole hole of a region, the outline of the hole is added as a second closed polyline inside the cell, so that a pocket operation treats it as an island.

Each run makes a new layer with the next free number (blue for Voronoi, orange for VoronoiThick), so earlier patterns are never changed. The whole pattern is one
undo step, and the new cells are selected afterwards.

## Limits

- *Smallest width* is measured across the cell's convex hull (the least distance between two parallel lines that enclose it). For a cell cut into a concave shape it can be larger than the narrowest neck of the cell.
- Arcs of the shape (circles, rounded corners, splines) become short straight segments in the cells.
- At most 200,000 seed points; a smaller spacing is refused with a message. The preview shows the cells for up to 4,000 points and only the outline beyond that.
- Points of a user point list that lie on top of each other count once.

## Changes

- 1.0.0: first version.
- 1.0.1: each run puts its cells on a new layer with a number (Voronoi1, Voronoi2, ... / VoronoiThick1, ...) instead of adding them to an existing layer.
- 1.0.2: regions can be selected; their holes are left out of the pattern.
- 1.0.3: the grid types are named after the shape of the cells (Triangular and Hexagonal were the other way round); the octagon grid is removed.

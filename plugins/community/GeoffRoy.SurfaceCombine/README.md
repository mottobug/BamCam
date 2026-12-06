# SurfaceCombine:

A Plugin to create a new Surface from two defined surfaces.  The plugin provides three operators to create a new surface based on the Z-heights of the two surfaces.  The operators at **add, subtract and multiply.**



- **Author:** Geoffrey Rot)
- **Version:** 1.0.0
- **Licence:** MIT
- **Needs BamCam:** 0.9.2 or later

## How to use it

1. Select two Surface objects.

2. Select the plugin from the Plugins menu

3. A dialog is displayed

   1. Select the primary surface from  **Primary Suface**.  The primary surface defines the extent (in X,Y) of the new surface.  An outline of the primary surface is shown in the graphics panel. The detailed grid structure is shown when there are less than 80 (X and Y) grid cells across the surface, otherwise a simple outline view is provided.

   2. Select the required **Grid Size**, this is 0.1 units by default.  The new surface will be constructed on a grid of this size.

   3. Select the required **operator** (+, -, *)

   4. Select **Ouside Secondary**: If the secondary surface lies outside the projection of the primary surface then: **Skip Point** ignores that point, **Use Zero** creates a point with Z=0

   5. If a surface has several Z values at a grid point, then: **Highest** takes the one with the maximum Z value, **Lowest** takes the one with the minimum Z value.

4. A new **Surface** is created.





## Limits

The aacuracy of the new surface will depend on the nominated grid size.  The default value of 0.1 mostly provides a reasonable first try, but finer grids may be required.  There is a limit on the on the grid size.  A maximum number of grid point is limited to 25,000, 000 points.

## Changes

- 1.0.0: first version.

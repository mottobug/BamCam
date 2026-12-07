# SurfaceCombine:

A Plugin to create a new Surface from two defined surfaces.  The plugin provides three operators to create a new surface based on the Z-heights of the two surfaces.  The operators at **add, subtract and multiply.**

- **Author:** Geoffrey Roy
- **Version:** 1.0.0
- **Licence:** MIT
- **Needs BamCam:** 0.9.2 or later

## How to use it

1. Select two Surface objects.

2. Select the plugin from the Plugins menu

3. A dialog is displayed

   1. Select the primary surface from **Primary Surface**. The primary surface defines the extent (in X,Y) of the new surface.  An outline of the primary surface is shown in the graphics panel. The detailed grid structure is shown when there are less than 80 (X and Y) grid cells across the surface, otherwise a simple outline view is provided.

   2. Select the required **Grid Size**. The first time it is about 1/1000 of the larger surface (rounded to 1, 2 or 5 x 10^n), after that the last value. The new surface will be constructed on a grid of this size.

   3. Select the required **operator** (+, -, *)

   4. Select **Ouside Secondary**: If the secondary surface lies outside the projection of the primary surface then: **Skip Point** ignores that point, **Use Zero** creates a point with Z=0

   5. If a surface has several Z values at a grid point, then: **Highest** takes the one with the maximum Z value, **Lowest** takes the one with the minimum Z value.

4. A new **Surface** is created.

## Limits

The accuracy of the new surface depends on the grid size. The first value (about 1/1000 of the surface) is mostly a reasonable first try, but finer grids may be required. A grid has at most 4,000,000 points; for a finer one, combine smaller parts. The calculation runs in the background, so BamCam stays responsive meanwhile.

## Changes

- 1.0.0: first version.

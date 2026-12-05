**DSMExport: a plugin for BamCam to export shapes for import into DesignSpark Mechanical (DSM)**

- **Author:** Geoffrey G Roy (geoff@cadplan.com.au)
- **Version:** 1.0.0
- **Licence:** MIT
- **Needs BamCam:** 0.9.7-beta.2 or later (uses `AskSaveFile`)
- **Languages:** English, German (Deutsch)

**Purpose**:

DSM is a 3D modelling package, but its free version has limited capabilities to input CAD files. This plugin provides a tool to create geometry in BamCam, then import it into DSM to provide the basis for further 3D modelling. Typically this geometry defines 2D shapes on the X,Y plane in BamCam that can then be used as the foundations to build 3D models in DSM.

The plugin creates a .txt file that can be imported into the free version of DSM.

**Assumptions**:

1. The geometry is created in BamCam as shapes on the X,Y plane (Z is not exported).

2. The shapes can be: PointList, Line, Rectangle, Polyline, Arc, Circle or Spline. Other selected objects are left out.

**Operation:**

1. Create the required shapes in BamCam on the X,Y plane.

2. Select one or more shapes.

3. Open the plugin from the Plugins Menu: **Plugins ▸ DSMExport...**

4. A dialog is displayed to enter the required parameters:

   1. **Line Type**: select **Straight Lines** or **Splines**. Straight Lines converts all entities into straight line segments with the specified Tolerance (see below). Splines exports arcs, circles and splines as splines, and straight lines as lines. DSM likes splines. Some experimentation might be required to get the best result in DSM.

   2. **Fit**: This is used by DSM to exactly fit Splines to control points. It is usually not selected but the effect might be tried out.

   3. **Tolerance**: The chord tolerance used when converting curved segments into a set of straight lines. For splines the points are taken ten times as far apart.

5. The file name (and path) for the output file is entered in BamCam's save dialog. The default name extension is .txt (as required by DSM).

6. The file can be loaded into DSM from the **+File** Menu button to import the shapes placed on the Z=0 plane from where they can be manipulated as required in DSM.

**Notes**

1. The shapes are exported where they are drawn: moved, rotated or scaled objects and rounded corners of rectangles come out as in BamCam. Numbers always have a decimal point, whatever the language of the computer.

2. If Line Type = Splines: arcs, circles and splines are exported as splines through points on them. In rectangles and polylines each straight segment is exported as a line and each curved segment (rounded corner, bulge) as a spline.

3. The Spline created in DSM from the exported file may not match exactly the Spline created in BamCam. The differences will be small.

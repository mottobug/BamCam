**DSMExport: a plugin for BamCam to export shapes for import into DesignSpark Mechanical (DSM)**

**Purpose**:

DSM is a 3D modelling package, but its free version has limited capabilitieis to input CAD files.  This plugin provides a tool to create geometry in BamCam, then import it into DSM to provide the basis for further 3D modelling.  Typically this geometry defines 2D shapes on the X,Y plane in BamCam that can then be used as the foundations to build 3D models in DSM.

The plugin creates a .txt file that can be imported into the free version of DSM.

**Copyright**:

MIT LIcence, developed by Geoffrey G Roy (geoff@cadplan.com.au)

**Assumptions**:

1. The geometry is created in BamCam as shapes on the X,Y plane.

2. The shapes can be: PointList, Line, Rectangle, Polyline, Arc, Circle or Spline.

**Operation:**

1. Create the required shapes in BamCam on the X,Y plane.

2. Select one or more shapes.

3. Open the plugin from the Plugins Menu

4. A dialog is displayed to enter the required parameters:

   1. **Line Type**: select **StraightLines** or **Splines**.  StraightLines converts all entities into straight line segments with the specified Chord Tolerance (see below).  Splines converts all entities into Splines.  DSM likes splines.  It is OK to take straight lines created in BamCam and export them as splines for DSM.  Some experimentation might be required to get the best result in DSM.

   2. **Fit**: This is  used by DSM to exactly fit Splines to control points.  It is usually not selected but the effect might be tried out.

   3. **Tolerance**: The chord tolerance used when converting curved segments into a set of straight lines.

5. The file name (and path) for the output file is entered in a file save dialog.  The default name extension is .txt (as required by DSM)

6. The file can be loaded into DSM from the **+File** Menu button to import the shapes placed on the Z=0 plane from where they can be manipulated as required in DSM.

**Notes**

1. If Line Type = Spline: Arc, Circle and Spline the shapes are exported  as Splines, otherwise they are exported as flattened Polylines.  

2. Polylines are always flattened to remove bulges then exported.

3. If you have a Polyline that has curved segments, and you want these curved segments to be exported as Splines, then the Polyline must be divided into parts, or created in parts, so that the parts are either LInes or Polylines with straight lines; or Arcs or Splines.

4. The Spline created in DSM from the exported file may not match exactly the Spline created in BamCam.  The differences will be small.

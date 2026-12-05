# STEP/IGES Import

Opens STEP (`.step`, `.stp`) and IGES (`.iges`, `.igs`) files from 3D CAD programs (Fusion, SolidWorks, FreeCAD,
Onshape, ...) in BamCam: **File ▸ Open**, **File ▸ Insert File** or drag and drop add them to the open drawing.

- **Bodies** (layer *Bodies*): each solid as a triangle mesh, at most 0.02 mm off the exact surfaces, for 3D profiles
  and the simulation. Faces that belong to no solid come as one more mesh.
- **Outlines** (layer *Outlines*): the planar faces that look straight up, the top of the part and the floors of
  pockets, as closed polylines at their height, for pockets and profiles. Arcs of circles stay arcs.
- Units are converted to millimetres; the parts of an assembly are at their place.

The files are read by the helper program `bamcam-occt` in the folder `occt`, made with
[Open CASCADE Technology](https://dev.opencascade.org) (LGPL 2.1 with an exception; the libraries come from
conda-forge). It runs as a program of its own, so that a file it cannot read does not take BamCam down. Before it
runs, the plugin checks its files against the checksums of the build.

**Install:** the ZIP for your system from the release (`BamCam.StepImport-<version>-<platform>.zip`: `win-x64`,
`linux-x64`, `linux-arm64`, `osx-x64` or `osx-arm64`), in BamCam with **Tools ▸ Plugins... ▸ Install from ZIP...**.

- **Version:** 1.0.0
- **Needs BamCam:** 0.9.7-beta.5 or later
- **Licence:** MIT (the plugin); Open CASCADE: LGPL 2.1 with the OCCT exception

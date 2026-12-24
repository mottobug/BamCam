# Examples

One drawing per kind of operation, each with as many of its options as fit. Open one, press `Ctrl+T` to generate
the toolpaths and look at them in the drawing or in the 3D simulation (`Ctrl+Shift+T`). The names of the operations
say what each one shows.

Everything in these files is made by BamCam's tests (`tests/BamCam.Tests/ExampleDrawingsTests.cs` and
`PebbleExampleTests.cs`): shapes, texts, the 3D model and the G-code of the NC file. They contain nothing from
third parties. The tests check that every operation in them makes its toolpath without a warning; with
`BAMCAM_WRITE_EXAMPLES=1` they write the files again. The exceptions are the two `STEP part` files: parts from
STEP files (`docs/tutorials/Messadapter.STEP` and `Auspuffadapter.STEP`), saved while their video tutorials were recorded.

| File | Operations and options |
|---|---|
| `Profile.cb` | Outline roughing with holding tabs and a tangent lead-in, finishing in one climb pass; a star inside with corner overcut and spiral lead-in; a slot along an open line with a cut width; a hole with a chamfer (side profile) |
| `Pocket.cb` | Pocket round two islands with spiral lead-in and finish stepover at the bottom; horizontal hatching; three pockets cut from the start point, nearest first; inside offsets round a core |
| `Engrave.cb` | Engraving a text and an open wave line in two passes |
| `V-Engrave.cb` | Lettering with a 60° bit; a star with a flat bottom cleared with the flat stepover |
| `Drilling.cb` | Peck drilling (G83), spot drilling with a dwell (G82), holes spiral milled clockwise with a flat base and lead-out, a counterbore milled counter-clockwise |
| `Thread milling and tapping.cb` | Internal thread bottom up, a left-hand thread top down in two radial passes, an external thread on a boss, tapping (G84) |
| `Drag knife.cb` | Lettering, a star and a ring with knife offset, swivel angle and overcut |
| `Plasma.cb` | A bracket with holes, a slot and a small hole: arc lead-in, line lead-out, overcut, probing, THC, slower small holes, a start point per shape, values entered without cut data |
| `Turning.cb` | Facing, roughing and finishing with constant surface speed (G96), a relief groove, a thread M16 x 2, drilling with pecks and boring (internal turning). The stock is a bar of 30 mm (Machining ▸ Stock: diameter, bar length, face allowance); the operations start at its radius, so a thicker bar is roughed from its diameter |
| `Turning (sketch).cb` | The part of `Turning.cb` as one parametric sketch (double-click to edit), sized by variables such as `Thread`, `ThreadLength`, `Groove`, `Collar` and `Length`. Each operation takes the edges it needs (`Alt`+click): roughing and finishing the outside, the groove its three edges, the thread its edge, drilling the axis, boring the bore; facing takes the whole sketch |
| `Trochoidal milling.cb` | Trochoidal pocket round an island (mixed direction), an outside slot with smooth chords, inside with the inside corners cleared |
| `NC file.cb` | A G-code file (`NC file (spiral).nc`) put into the job before a profile |
| `Sketch (mounting plate).cb` | Two parametric sketches (double-click to edit): a plate with rounded corners and its holes, sized by the variables `Width`, `Height`, `Corner`, `Edge`, `Hole` and `Bore`; an inside profile for the holes, an outside profile with tabs for the outline |
| `Helix profile.cb` | A bowl with an S-shaped wall from a profile drawn at the origin (X the radius, Y the height): roughing level by level with a 6 mm ball nose and 0.5 clearance, finishing in one helix with a 4 mm one |
| `3D profile (pebble).cb` | Trochoidal and waterline roughing, rest roughing, waterline and scanline finishing, the back face with the part turned over, and the mould of it |
| `Rotary axis.cb` | A shaft Ø 40 × 140 on a 4th axis turning about Y. Part *Wrapped*: the surface drawn unrolled (X 0 to π × 40 all round, Z the radius), X wrapped onto A: a helical groove, an engraved wave, a waist roughed and finished as a 3D profile, a pocket, a star outline and four radial holes. Part *Indexed*: drawn in the machine's coordinates, the axis turned by the index angle of each operation: four flats (face milling at 0, 90, 180, 270°), a cross hole at 0 and 90° and a keyway at 180° |
| `STEP part (measuring adapter).cb` | A body from a STEP file, turned face up and machined from one side out of a block 10 mm larger all round and 1 mm at the top; all the material around the part is removed, so it is held from below (no tabs). Trochoidal 3D roughing down to Z 0 (a plug in the hole, a small solid, keeps it out of there), rest roughing of the radius, the hole milled in a spiral, the wall with a waterline finish in its clip area, the outline with arcs in and out, the radius with a 6 mm ball nose in one pass. The tutorial *From a STEP model to the milled part* shows every step. Feedrates and spindle speed are BamCam's defaults: set your own |
| `STEP part (exhaust adapter, two sides).cb` | A body from a STEP file with an undercut, machined in two setups, each a part of its own, out of a block 2 mm larger all round. *Top side* (5 mm at the bottom in the vise): face milling, trochoidal 3D roughing limited by the stock, drilling and milling the channel, waterline finishing to 3 mm below the part. *Underside (turned over)* (held at the finished tube): 3D profiles with *Back Face* turned about X, their stock surface on *Auto*, and the two holes. The tutorial *Milling a part from two sides* shows every step. Feedrates and spindle speed are BamCam's defaults: set your own |

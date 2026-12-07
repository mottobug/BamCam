# Slotter:

A machining operation that cuts a horizontal slot into a vertical edge of the stock with a slot cutting bit (a disc cutter on a vertical arbor), following a line, polyline, arc, circle or spline.

- **Author:** Geoffrey Roy
- **Version:** 1.0.0
- **Licence:** MIT
- **Needs BamCam:** 0.9.6 or later

## How to use it

1. Select the shapes that describe the edge(s) of the stock.
2. Choose **Machining ▸ Slotter**, or click the **Slotter** button in the toolbar beside the other operations (a slot cutter going into the edge of a block). Both add a Slotter operation for the selected shapes to the active part.
3. Set the **Tool Diameter** (the cutter diameter) and the values under **Slot**, then generate toolpaths.

### Parameters

The parameters as for a profile (tool, feed rates, spindle, clearance plane, stock surface, Inside/Outside, Start Point, ...) plus:

| Parameter           | Meaning                                                                                                                                                                |
| ------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Cutter Thickness    | Thickness (height) of the cutter's disc.                                                                                                                               |
| Top Of Slot         | Z of the top of the slot.                                                                                                                                              |
| Bottom Of Slot      | Z of the bottom of the slot.                                                                                                                                           |
| Width Of Slot       | How far the slot goes into the material, from the edge. Must be less than the cutter radius minus half the Arbor Diameter.                                             |
| Arbor Diameter      | Diameter of the arbor (shank) that holds the disc; 0 = not checked.                                                                                                    |
| Cutter Clearance    | Gap between the cutter and the edge while it goes down and up beside the stock.                                                                                        |
| Cut Width Increment | Width added by each round of passes; 0 = the full width at once.                                                                                                       |
| Cut Depth Increment | Step down between passes: more than 0, at most the Cutter Thickness.                                                                                                   |
| Inside / Outside    | The side of the shape on which the cutter runs; the slot is cut into the material on the other side. For open shapes Outside is to the right of the drawing direction. |

Target Depth, Depth Increment, Final Depth Increment, Step Over, Cut Ordering, Milling Direction, Lead Moves, Collision Detection and Roughing Clearance are hidden: the slot values replace them, or they mean nothing here.

All Z values are those of the **underside of the cutter**: at a pass at Z the cutter fills Z … Z + Cutter Thickness.

### The toolpath

For every cut width (Cut Width Increment, Cut Width Increment × 2, … up to Width Of Slot) and, at each width, for every depth (Top Of Slot − Cutter Thickness, then down by Cut Depth Increment, the last pass at Bottom Of Slot):

1. Rapid at the clearance plane to a point normal to the edge at its start, Tool Diameter / 2 + Cutter Clearance away from it on the chosen side.
2. Down to the depth (rapid to just above the stock surface, then plunge feed).
3. In, normal to the edge, by Cutter Clearance + cut width.
4. Along the edge, parallel to it, to its end (a closed shape: all the way round, back to the start).
5. Out, normal to the edge, by Cutter Clearance + cut width, and up to the clearance plane.

A **Start Point** (Options) moves the start of a closed shape to its nearest point, and starts an open shape at its nearer end.

### Errors

No toolpath is made, and the message window says why, when

- a value is out of range (e.g. Cut Depth Increment larger than the Cutter Thickness, a slot thinner than the cutter, Width Of Slot not less than the cutter radius, the clearance plane below Top Of Slot);
- the cutter would reach another part of the edge further along it (more than two cutter diameters along the edge away): a gap too narrow for the cutter, the far side of a notch, …;
- the cutter would cut deeper than the slot width somewhere, e.g. going in at an inside corner of a closed shape (set a Start Point on a straight side);
- the cutter does not fit inside a closed shape at all.

## Limits

- The edge is followed with straight moves (arcs and splines are flattened to 0.005 drawing units).
- Holding tabs, lead moves and milling direction are not used; the cutter goes from the start of each shape to its end, as drawn.
- Check the toolpath in the simulation before cutting: the arbor is not checked against the stock above the slot.  The clearance plane must be set sufficiently high.
- A slot cutter cannot be specified, so the Tool Profile should be left as unspecified.
- The cut Simulator in BamCam will not display this MOP correctly.
- For an open edge, the cutter will cut the slot to the full depth to the very end of the edge.  This is considered to be required normal result. If there is stock past the end of the edge the cutter may cut into this part of the stock.  If this is not required, or desirable, then the length of the edge may need to be adjusted to limit any overcuts, but at the expense of not achieving the full width of cut.

## Changes

- 1.0.0: first version.

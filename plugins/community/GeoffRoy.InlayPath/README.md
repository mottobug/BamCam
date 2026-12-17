# Inlay Path

Makes inlay paths from closed shapes: the outline closest to the shape that an end mill of a given diameter can cut **exactly**, both on the inside (the pocket) and on the outside (the plug), so that the two parts of an inlay fit.

An end mill cannot cut a sharp corner. Cut on the inside, convex corners come out rounded with the cutter radius; cut on the outside, concave corners do also. Pockets and plugs cut from the same sharp-cornered shape therefore do not fit. The inlay path inserts an arc of the cutter radius at every corner of both kinds. A profile along it, inside or outside, with that cutter follows it exactly: no material is left standing and nothing is cut past it.

Works on closed polylines, rectangles, circles, closed splines, regions with holes and text.

- **Author:** Geoffrey Roy
- **Version:** 1.0.0
- **Licence:** MIT
- **Needs BamCam:** 0.9.7 or later

## How to use it

1. Select one or more closed shapes.
2. **Plugins ▸ Inlay Path...** (or the toolbar button with the rounded square in a square).
3. Enter the **cutter diameter** in drawing units. 3.0 is offered by default.
4. The inlay paths are added as closed polylines to a new layer **`InlayPath-<diameter>-<n>`**, for example `InlayPath-3.0-1`. `n` counts up with each run. The whole step is one undo step, and the new polylines are selected.
5. Machine the paths with a **Profile** using an end mill of the **same diameter**: *Inside* for the pocket, *Outside* for the plug.

The message window reports how many polylines were made. It warns about shapes that were too small for the cutter and about shapes where the path differs from the original by more than rounded corners.

### What the path looks like

- **Convex corners** (pointing out of the shape) are rounded inwards with the cutter radius.
- **Concave corners** (pointing into the shape, such as the inside corner of an L) are rounded outwards, filling the corner, with the cutter radius.
- Straight edges and arcs that are already larger than the cutter radius are kept exactly where they are. The corner arcs have exactly the cutter radius and are true arcs (G2/G3), not short lines.
- A region with holes, or text with letters such as O, A or B, gives an outer outline and its holes. Shapes selected inside other selected shapes are holes, and shapes inside those holes are new shapes, as in a pocket.

## Limits

- **Parts narrower than the cutter** (thin strokes, narrow points) cannot be cut on the inside and are removed. **Gaps and slots narrower than the cutter** cannot be cut on the outside and are filled. A shape that is entirely narrower than the cutter gives nothing. In each case the message window provides a message: check the result before cutting, or use a smaller cutter.
- **Very sharp points** (such as the tips of a star) are cut off noticeably, as any cutter of that size must. These shapes are also reported.
- Each selected shape is treated on its own (apart from holes). Two separate shapes closer together than the cutter diameter each get a correct path, but a single outside cut around both cannot fit between them.
- Outlines that cross each other (rather than one lying inside the other) are not supported.
- Splines and text are followed with short line segments (BamCam's chord tolerance), and the corner arcs are inserted between them.
- The paths do not change when the original shapes are changed. Delete the layer and run the command again.
- This is geometry only: the plugin creates no machining operations and no G-code. Depth, feeds, tool and the V-carving or flat-bottom inlay method are set in the operations you add.

## Changes

- 1.0.0: first version.

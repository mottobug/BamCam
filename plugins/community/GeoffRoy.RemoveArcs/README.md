**Remove Arcs**: replaces arcs, circles and splines by polylines of straight lines only.

- **Author:** Geoffrey Roy
- **Version:** 1.0.0
- **Licence:** MIT
- **Needs BamCam:** 0.9.2 or later

## How to use it

1. Select one or more objects (polylines, arcs, circles or splines).
2. Choose **Edit ▸ Remove Arcs**.
3. Enter the chord tolerance: the largest distance of a straight piece from the arc it replaces (0.005 the first
   time, then the last value entered).
4. Each selected object is replaced by a polyline without arcs (bulges). The first one keeps the id of the object,
   so machining operations that use it still find it; the command can be undone.

## Limits

- The polylines have many more points than the arcs they replace: a smaller tolerance gives more points, and a very
  small one gives very long polylines.
- Splines are first approximated within 0.0005, so their error is at most that much above the chord tolerance.
- Other objects in the selection (text, surfaces, ...) are left as they are; the message says how many.

## Changes

- 1.0.0: first version.

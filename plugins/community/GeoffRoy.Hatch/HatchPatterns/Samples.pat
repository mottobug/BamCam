; Sample hatch patterns for the BamCam Hatch plugin (values in millimetres).
; Beispiel-Schraffurmuster für das BamCam-Schraffur-Plugin (Werte in Millimetern).
;
; angle, x-origin, y-origin, delta-x, delta-y [, dash, gap (negative), dot (0), ...]
; Winkel, x-Ursprung, y-Ursprung, Delta-x, Delta-y [, Strich, Lücke (negativ), Punkt (0), ...]
;
*GRID, Square grid 5 mm
0, 0,0, 0,5
90, 0,0, 0,5
*CROSS45, Diagonal cross-hatch 4 mm
45, 0,0, 0,4
135, 0,0, 0,4
*BRICKS, Running bond brickwork 12 x 6 mm
0, 0,0, 0,6
90, 0,0, 6,12, 6,-6
*TRIANGLES, Triangular grid 5 mm
0, 0,0, 0,4.330127
60, 0,0, 0,4.330127
120, 0,0, 0,4.330127
*DASHED, Staggered dashes
0, 0,0, 2,4, 6,-2
*DOTS, Dot grid 4 mm
0, 0,0, 0,4, 0,-4
*HLINES, Horizontal lines 2 mm (e.g. for engraving a filled area)
0, 0,0, 0,2

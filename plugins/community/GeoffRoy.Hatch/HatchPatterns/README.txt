Hatch patterns / Schraffurmuster
================================

The patterns in this folder come with the plugin; it is replaced when the plugin is updated. Put your own
AutoCAD-style .pat files into the folder HatchPatterns in BamCam's folder of the user instead (Plugins > Hatch
Patterns shows where it is, and creates it). The Hatch command reads them again every time it is used, so no restart
is needed. A file may hold any number of patterns; a pattern with the name of a built-in one (ANSI31 to ANSI38) or of
one of this folder replaces it.

Values are millimetres. For a file in inches (such as AutoCAD's acad.pat) add this line at its top:
    ;%UNITS=INCH

Die Muster in diesem Ordner gehören zum Plugin; er wird bei einem Update des Plugins ersetzt. Eigene .pat-Dateien im
AutoCAD-Format stattdessen in den Ordner HatchPatterns im Benutzerordner von BamCam legen (Plugins > Schraffurmuster
zeigt, wo er liegt, und legt ihn an). Der Befehl Schraffur liest sie bei jeder Verwendung neu ein, ein Neustart ist
nicht nötig. Eine Datei kann beliebig viele Muster enthalten; ein Muster mit dem Namen eines eingebauten (ANSI31 bis
ANSI38) oder eines aus diesem Ordner ersetzt dieses.

Die Werte sind Millimeter. Für eine Datei in Zoll (wie AutoCADs acad.pat) diese Zeile an den Anfang setzen:
    ;%UNITS=INCH

Format:
    *NAME, description / Beschreibung
    angle, x-origin, y-origin, delta-x, delta-y [, dash-1, dash-2, ...]
    (dash > 0 drawn / gezeichnet, < 0 gap / Lücke, 0 dot / Punkt)

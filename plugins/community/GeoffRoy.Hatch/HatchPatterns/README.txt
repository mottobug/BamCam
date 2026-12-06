Hatch patterns / Schraffurmuster
================================

Put your own AutoCAD-style .pat files into this folder. The Hatch command reads them again every time it is used,
so no restart is needed. A file may hold any number of patterns; a pattern with the name of a built-in one (ANSI31 to
ANSI38) replaces it.

Values are millimetres. For a file in inches (such as AutoCAD's acad.pat) add this line at its top:
    ;%UNITS=INCH

Eigene .pat-Dateien im AutoCAD-Format in diesen Ordner legen. Der Befehl Schraffur liest sie bei jeder Verwendung neu
ein, ein Neustart ist nicht nötig. Eine Datei kann beliebig viele Muster enthalten; ein Muster mit dem Namen eines
eingebauten (ANSI31 bis ANSI38) ersetzt dieses.

Die Werte sind Millimeter. Für eine Datei in Zoll (wie AutoCADs acad.pat) diese Zeile an den Anfang setzen:
    ;%UNITS=INCH

Format:
    *NAME, description / Beschreibung
    angle, x-origin, y-origin, delta-x, delta-y [, dash-1, dash-2, ...]
    (dash > 0 drawn / gezeichnet, < 0 gap / Lücke, 0 dot / Punkt)

BamCam for the browser (test version)
=====================================

This folder is the complete web version of BamCam. It only has to be served by a web server: nothing runs on the
server, all calculations are done in the browser, and drawings are not uploaded.

On your own computer
--------------------
Opening index.html with a double click does not work, browsers do not load programs from plain files. Any small web
server does, for example the one of Python, started in this folder:

    python -m http.server 8000

Then open http://localhost:8000 (Chrome or Edge recommended).

On a web server
---------------
1. Copy the content of this folder to the server, also into a subfolder. For an update delete the old files first.
2. Use HTTPS. Without it browsers do not offer their file dialogs and the installed fonts (only localhost is exempt).
3. The server must send .wasm files as "application/wasm".
4. The files are there compressed as well (.br and .gz). A server that sends them makes the first start much faster;
   for nginx: "gzip_static on;". A server that does not use them does not need them: they can be deleted.

Address options: index.html?lang=de starts in German (also en, fr).

What differs from the desktop program
-------------------------------------
- No STEP/IGES import, no external programs.
- The page does not react while toolpaths are calculated, and that takes longer than on the desktop.
- Ctrl+W, Ctrl+T and Ctrl+N belong to the browser (Ctrl+W closes the tab).
- Settings and drawings are kept in the browser until its data is deleted. Save what you need as a file.

License
-------
BamCam is released under the MIT License (LICENSE.txt).

Third-party components keep their own licenses: Avalonia, AvaloniaEdit, SkiaSharp, HarfBuzzSharp, CommunityToolkit.Mvvm,
Roslyn scripting and Delaunator (DelaunatorSharp) (MIT), matmill by jkmnt (MIT, LICENSE-matmill.txt), Clipper2 (Boost
Software License 1.0) and the Inter font (SIL Open Font License 1.1).

BamCam is an independent program and not affiliated with CamBam or its owner. "CamBam" is a trademark of its owner.

https://github.com/mottobug/BamCam

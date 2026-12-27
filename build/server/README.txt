BamCam-Server
=============

BamCam in the browser, with the drawings in a folder of the computer this server runs on: every computer in your network
works on the same files. The calculations are done in the browser.

Start
-----
1. Set a password, in a terminal in this folder:

       Windows:       .\BamCam-Server.exe password
       Linux, macOS:  ./BamCam-Server password

   Without a password the server answers only the computer it runs on.
2. Start BamCam-Server (without "password"). Ctrl+C stops it.
3. Open http://<name of the computer>:8080 in the browser of any computer in your network. The firewall of the server
   has to allow it: Windows asks at the first start.

The drawings are in the folder "data" beside the program; --data <folder> takes another one. All options:
BamCam-Server --help

macOS refuses a program that a browser has downloaded. In a terminal in this folder:

    xattr -dr com.apple.quarantine .

Update
------
Stop the server, delete the folder "web" and copy the new files over the old ones. "data" and the password stay.

Security
--------
The connection is not encrypted. Use the server only in your own network, or behind a web server with HTTPS. Do not open
its port to the internet.

Start with the computer, Docker, HTTPS: https://github.com/mottobug/BamCam/blob/main/docs/server.md

License
-------
BamCam is released under the MIT License (LICENSE.txt). The licenses of the components are named in web/README.txt;
the server contains the .NET runtime and ASP.NET Core by Microsoft and contributors (MIT).

# BamCam-Server as a container image. The context is made by build/package-server.ps1: "app" (the server, the same files
# for every processor), "web" (the page) and "empty" (an empty folder). Without RUN, so the image for arm64 needs no
# arm64 machine.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine
COPY app /app
COPY web /app/web
# The folders for the volumes belong to the user the server runs as.
COPY --chown=1654:1654 empty /data
COPY --chown=1654:1654 empty /config
# The base image sets this one; the server takes its own port.
ENV ASPNETCORE_HTTP_PORTS=
ENV BAMCAM_SERVER_DATA=/data BAMCAM_SERVER_CONFIG=/config/login.json BAMCAM_SERVER_PORT=8080
EXPOSE 8080
VOLUME ["/data", "/config"]
USER 1654
ENTRYPOINT ["dotnet", "/app/BamCam-Server.dll"]

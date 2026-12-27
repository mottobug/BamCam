# BamCam on your own server

BamCam-Server delivers [BamCam for the browser](../build/web/README.txt) and keeps the drawings: every computer in your
network opens and saves the same files, without installing anything. The calculations are done in the browser, so a small
computer (a NAS, a Raspberry Pi with a 64-bit system) is enough as the server.

- The drawings and the G-code are ordinary files in one folder. You can back it up, share it or synchronize it.
- One password for everybody. Without a password the server answers only the computer it runs on.
- When somebody else has changed a drawing since you opened it, BamCam asks before it overwrites anything. The last 20
  contents of each file are kept in the folder `.bamcam/versions`.
- When the server cannot be reached, a saved drawing stays in the browser and is sent later.
- Tools, styles, post processors and settings are still kept in each browser.

## Windows, Linux, macOS

Take the file for your system from the [releases](https://github.com/mottobug/BamCam/releases) and unpack it:

| System | File |
|---|---|
| Windows | `BamCam-Server-<version>-win-x64.zip` |
| Linux | `BamCam-Server-<version>-linux-x64.tar.gz`, for ARM (Raspberry Pi) `-linux-arm64.tar.gz` |
| macOS | `BamCam-Server-<version>-osx-arm64.tar.gz` (Apple Silicon), `-osx-x64.tar.gz` (Intel) |

In a terminal in the unpacked folder, set a password and start the server (Windows: `.\BamCam-Server.exe`):

```bash
./BamCam-Server password
./BamCam-Server
```

Then open `http://<name of the computer>:8080` on any computer in your network. Windows asks at the first start whether
the program may be reached: allow it for private networks.

macOS refuses a program that a browser has downloaded; `xattr -dr com.apple.quarantine .` in the unpacked folder permits it.

| Option | Variable | Meaning |
|---|---|---|
| `--data <folder>` | `BAMCAM_SERVER_DATA` | the drawings; otherwise `data` beside the program |
| `--port <number>` | `BAMCAM_SERVER_PORT` | otherwise 8080 |
| `--web <folder>` | `BAMCAM_SERVER_WEB` | the page; otherwise `web` beside the program |
| `--config <file>` | `BAMCAM_SERVER_CONFIG` | where the password is kept (as a hash); otherwise in the settings of the user |

**Update:** stop the server, delete the folder `web` and copy the new files over the old ones. The drawings and the
password stay.

### Start with the computer

**Linux** (systemd). With the program in `/opt/bamcam-server`, create a user, its folder and the password:

```bash
sudo useradd --system --home-dir /var/lib/bamcam-server --create-home bamcam
sudo -u bamcam /opt/bamcam-server/BamCam-Server password --config /var/lib/bamcam-server/login.json
```

Write this into `/etc/systemd/system/bamcam-server.service`:

```ini
[Unit]
Description=BamCam-Server
After=network.target

[Service]
User=bamcam
ExecStart=/opt/bamcam-server/BamCam-Server --data /var/lib/bamcam-server/drawings --config /var/lib/bamcam-server/login.json
# Where the program unpacks its own libraries.
Environment=DOTNET_BUNDLE_EXTRACT_BASE_DIR=/var/lib/bamcam-server/.net
Restart=on-failure

[Install]
WantedBy=multi-user.target
```

and start it with `sudo systemctl enable --now bamcam-server`.

**Windows:** in the Task Scheduler create a task with the trigger "At log on" that starts `BamCam-Server.exe`.

**macOS:** System Settings ▸ General ▸ Login Items: add `BamCam-Server`.

## Docker

The image `ghcr.io/mottobug/bamcam-server` runs on Linux with x64 and ARM64 processors. Its tags: `latest` for the newest
release, `beta` for the newest beta, and each version by its number.

Take [compose.yaml](../build/server/compose.yaml) into an empty folder. The server runs as an ordinary user, who has to
own the two folders: put the output of `id -u` and `id -g` into the line `user:`. Then:

```bash
mkdir drawings config
docker compose run --rm bamcam password
docker compose up -d
```

BamCam is now at `http://<name of the computer>:8080`, the drawings are in `drawings`. For an update:

```bash
docker compose pull
docker compose up -d
```

The password can come from a file as well, instead of the command `password`. With `compose.yaml` in `/opt/bamcam`, write
it into `/opt/bamcam/password.txt` (one line, at least 8 characters), before the first start: Docker would make a folder
of that name otherwise. The file must be readable for the user in the line `user:`; `chmod 600 password.txt` keeps it from
others. Then remove the `#` in these lines of `compose.yaml`:

```yaml
    volumes:
      - ./drawings:/data
      - ./config:/config
      - ./password.txt:/run/secrets/bamcam:ro
    environment:
      BAMCAM_SERVER_PASSWORD_FILE: /run/secrets/bamcam
```

`/run/secrets/bamcam` is the place of the file inside the container and stays as it is. After changing the password in the
file: `docker compose up -d --force-recreate`.

## HTTPS

The connection of the server is not encrypted: password and drawings can be read along the way. In your own network that
may be acceptable; **do not open the port to the internet.** From outside, use a VPN to your network, or put a web server
with HTTPS in front. With [Caddy](https://caddyserver.com), which gets the certificate by itself, this is the whole
configuration:

```
bamcam.example.org {
    reverse_proxy localhost:8080
}
```

Another web server must pass on the host name and `X-Forwarded-Proto`, and accept files of the size of your drawings
(nginx: `proxy_set_header Host $http_host;`, `proxy_set_header X-Forwarded-Proto $scheme;`, `client_max_body_size 512m;`).

Browsers offer the installed fonts for texts only over HTTPS or on `localhost`; over plain HTTP BamCam works with the
fonts it brings along.

## Building it

```bash
pwsh build/package-web.ps1 -Version 1.0.0
pwsh build/package-server.ps1 -Version 1.0.0 -WebZip artifacts/BamCam-1.0.0-web.zip
docker build -t bamcam-server artifacts/publish/server-docker
```

The first command needs the workload `wasm-tools`. `build/server/check.sh <address> <password>` tests a running server.

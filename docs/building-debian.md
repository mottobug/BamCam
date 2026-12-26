# Building BamCam on Debian

How to build BamCam from its source code on Debian 13 (trixie) or 12 (bookworm), on a PC (`x64`) or an ARM computer
(`arm64`). To only use BamCam you need none of this: the [README](../README.md#packages-and-releases) shows how to
install the finished package.

What it takes:

| For | Needed |
|---|---|
| Getting the source code | `git` |
| Building, running, testing | .NET SDK 10 |
| Showing the window | a desktop with X11 (or Wayland with XWayland) and four small libraries |
| Making a `.deb` or `.tar.gz` | PowerShell 7, in addition |
| Making an `.rpm` as well | the package `rpm`, in addition |

No C++ compiler is needed. The build downloads the other libraries (Avalonia and more) from nuget.org by itself, so the
first build needs an internet connection.

## 1. Tools and libraries

```bash
sudo apt-get update
sudo apt-get install -y git wget ca-certificates libfontconfig1 libx11-6 libice6 libsm6
```

On an installed desktop most of these are there already.

## 2. .NET SDK 10

It comes from Microsoft's package source. These lines take the one for your Debian version:

```bash
. /etc/os-release
wget "https://packages.microsoft.com/config/debian/$VERSION_ID/packages-microsoft-prod.deb" -O packages-microsoft-prod.deb
sudo dpkg -i packages-microsoft-prod.deb
rm packages-microsoft-prod.deb
sudo apt-get update
sudo apt-get install -y dotnet-sdk-10.0
```

Check it; a line starting with `10.0` must appear:

```bash
dotnet --list-sdks
```

More about it, also for other systems: [Install .NET on Debian](https://learn.microsoft.com/dotnet/core/install/linux-debian).

## 3. Source code

```bash
git clone https://github.com/mottobug/BamCam.git
cd BamCam
```

This is the current development state. For the state of a release, list the versions with `git tag` and choose one with
`git checkout <tag>`; `git checkout main` goes back.

All commands below are run in this folder.

## 4. Build and start

```bash
dotnet build -c Release
```

```bash
dotnet run --project src/BamCam.App -c Release
```

The program is then in `src/BamCam.App/bin/Release/net10.0` and also starts directly:

```bash
./src/BamCam.App/bin/Release/net10.0/BamCam
```

Settings and libraries are in `~/.config/BamCam`, shared with an installed BamCam.

The plugins that come with BamCam (gears, trochoidal milling, boxes and others) are built too, but not put next to the
program. The package from step 6 contains them.

## 5. Tests (optional)

```bash
dotnet test -c Release
```

They need no desktop. Tests that compare with an installed CamBam check nothing when there is none.

## 6. Make a package (optional)

The packaging script needs PowerShell 7, which can be installed with the .NET SDK:

```bash
dotnet tool install --global PowerShell
export PATH="$PATH:$HOME/.dotnet/tools"
```

The second line is for the open terminal only; after the next login the command `pwsh` should be found without it.

For an `.rpm` as well: `sudo apt-get install -y rpm`.

On a PC:

```bash
pwsh build/package.ps1 -Rid linux-x64
```

On an ARM computer:

```bash
pwsh build/package.ps1 -Rid linux-arm64
```

The results are in `artifacts`. They contain .NET and the plugins, so the target computer needs no .NET:

- `BamCam-<version>-linux-x64.deb`, for Debian, Ubuntu and Mint
- `BamCam-<version>-linux-x64.tar.gz`, with an `install.sh`
- `BamCam-<version>-linux-x64.rpm`, when `rpm` is installed

Install the `.deb` (put in your version), then start BamCam from the menu or with `bamcam`:

```bash
sudo apt-get install ./artifacts/BamCam-<version>-linux-x64.deb
```

`sudo apt-get remove bamcam` removes it. The version comes from `src/BamCam.App/BamCam.App.csproj`; `-Version 1.2.3`
sets another one. The AppImage needs two more tools, see the step *AppImage tools* in
[build.yml](../.github/workflows/build.yml).

## Update to the newest state

```bash
git pull
dotnet build -c Release
```

## STEP and IGES import

This plugin has a part in C++ that uses Open CASCADE and is not built here. The easy way is the finished
`BamCam.StepImport-…-linux-x64.zip` (or `linux-arm64`) from a [release](https://github.com/mottobug/BamCam/releases),
installed in BamCam with **Tools ▸ Plugins ▸ Install from ZIP...**. To build it yourself, follow the steps in
[step-import.yml](../.github/workflows/step-import.yml).

## When something does not work

| Message | Remedy |
|---|---|
| `dotnet: command not found`, or no package `dotnet-sdk-10.0` | Repeat step 2 and look for errors of `wget` and `apt-get update`. |
| `NETSDK1045` (the SDK does not support .NET 10.0) | An older SDK is used: `dotnet --list-sdks` must show 10.0. |
| `NU1301` (unable to load the service index) | nuget.org cannot be reached: check the internet connection or proxy. |
| `Couldn't find a valid ICU package` | `sudo apt-get install libicu76` on Debian 13, `libicu72` on Debian 12. |
| `XOpenDisplay failed` | There is no desktop, for example over plain SSH: start BamCam in a desktop session. |
| `pwsh: command not found` | Run the `export PATH` line of step 6 or log in again. |

<#
.SYNOPSIS
  Publishes BamCam self-contained for one runtime and packages it for that platform.

.DESCRIPTION
  win-*   : BamCam-<version>-<rid>.zip, plus a setup .exe when Inno Setup (iscc) is available
  linux-* : BamCam-<version>-<rid>.tar.gz with a .desktop entry, icon and install.sh
            and, with -AppImageTool and -AppImageRuntime, BamCam-<version>-<arch>.AppImage;
            BamCam-<version>-<rid>.deb when dpkg-deb is available, BamCam-<version>-<rid>.rpm when rpmbuild is
  osx-*   : BamCam-<version>-<rid>.zip containing a BamCam.app bundle (ad-hoc signed when built on macOS)

  Works with Windows PowerShell 5.1 and PowerShell 7 (pwsh) on Windows, Linux and macOS.
  The .app bundle and the Linux archive keep executable permissions only when built on macOS/Linux.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File build/package.ps1 -Rid win-x64
  pwsh build/package.ps1 -Rid linux-x64 -Version 1.0.0
#>
param(
    [Parameter(Mandatory = $true)][string]$Rid,
    [string]$Version = "",
    [string]$Configuration = "Release",
    [string]$OutDir = "",
    # Linux only: appimagetool and the AppImage runtime for the architecture of -Rid; without them no AppImage is built.
    [string]$AppImageTool = "",
    [string]$AppImageRuntime = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if ($OutDir -eq "") { $OutDir = Join-Path $root "artifacts" }
$project = Join-Path $root "src/BamCam.App/BamCam.App.csproj"
$assets = Join-Path $root "src/BamCam.App/Assets"

if ($Version -eq "") {
    $xml = [xml](Get-Content $project -Raw)
    $Version = ($xml.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
    if (-not $Version) { $Version = "0.0.0" }
}
# Tags like "v1.2.3" are accepted.
$Version = $Version.TrimStart("v")

$onWindows = [System.IO.Path]::DirectorySeparatorChar -eq '\'
$name = "BamCam-$Version-$Rid"
$publishDir = Join-Path $OutDir "publish/$Rid"
New-Item -ItemType Directory -Force $OutDir | Out-Null
if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }

# Plugins that come with BamCam: built first, because the program contains their hashes and runs exactly these files
# without asking. Only their own files are shipped, BamCam provides the rest at run time.
$bundledPlugins = @(
    @{ Folder = "CentreLines"; Name = "BamCam.CentreLinesPlugin" },
    @{ Folder = "Squircle"; Name = "BamCam.SquirclePlugin" },
    @{ Folder = "InvoluteGear"; Name = "BamCam.GearPlugin" },
    @{ Folder = "Matmill"; Name = "BamCam.MatmillPlugin" },
    @{ Folder = "GCodeViewer"; Name = "BamCam.GCodeViewerPlugin" },
    @{ Folder = "Boxes"; Name = "BamCam.BoxesPlugin" },
    @{ Folder = "Threads"; Name = "BamCam.ThreadsPlugin" },
    @{ Folder = "TimingPulley"; Name = "BamCam.PulleyPlugin" }
)
$pluginHashes = @()
foreach ($plugin in $bundledPlugins) {
    $plugin.Build = Join-Path $OutDir "plugin-build/$($plugin.Folder)"
    & dotnet build (Join-Path $root "plugins/$($plugin.Name)") -c $Configuration -o $plugin.Build -nologo
    if ($LASTEXITCODE -ne 0) { throw "building $($plugin.Name) failed" }
    $pluginHashes += (Get-FileHash (Join-Path $plugin.Build "$($plugin.Name).dll") -Algorithm SHA256).Hash
}

Write-Host "==> Publishing $Rid ($Version)"
# %2C is a comma for MSBuild: a plain one would separate properties on the command line.
& dotnet publish $project -c $Configuration -r $Rid --self-contained true -p:Version=$Version "-p:BundledPluginHashes=$($pluginHashes -join '%2C')" -o $publishDir -nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

foreach ($plugin in $bundledPlugins) {
    $pluginTarget = Join-Path $publishDir "plugins/$($plugin.Folder)"
    New-Item -ItemType Directory -Force $pluginTarget | Out-Null
    Copy-Item (Join-Path $plugin.Build "$($plugin.Name).dll"), (Join-Path $plugin.Build "$($plugin.Name).deps.json") $pluginTarget
    # Licenses of code a plugin took over from others (matmill: MIT) go with it.
    Get-ChildItem (Join-Path $plugin.Build "LICENSE-*.txt") -ErrorAction SilentlyContinue | Copy-Item -Destination $pluginTarget
    # A plugin's own language files (lang/de.json next to the DLL).
    $lang = Join-Path $plugin.Build "lang"
    if (Test-Path $lang) { Copy-Item -Recurse $lang $pluginTarget }
}

function Write-TextLf([string]$path, [string[]]$lines) {
    # LF line endings and no BOM: required for shell scripts, .desktop files and plists.
    [System.IO.File]::WriteAllText($path, (($lines -join "`n") + "`n"), (New-Object System.Text.UTF8Encoding $false))
}

function Set-Executable([string]$path) {
    if (-not $onWindows) { & chmod +x $path }
}

$results = @()

if ($Rid -like "win-*") {
    $zip = Join-Path $OutDir "$name.zip"
    if (Test-Path $zip) { Remove-Item $zip }
    Compress-Archive -Path (Join-Path $publishDir "*") -DestinationPath $zip
    $results += $zip

    $iscc = Get-Command iscc -ErrorAction SilentlyContinue
    if (-not $iscc) {
        $candidate = Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe"
        if ($env:ProgramFiles -and (Test-Path $candidate)) { $iscc = Get-Item $candidate }
    }
    if ($iscc) {
        $arch = if ($Rid -like "*arm64") { "arm64" } else { "x64compatible" }
        $iss = Join-Path $PSScriptRoot "windows/bamcam.iss"
        & $iscc.Source "/DAppVersion=$Version" "/DSourceDir=$publishDir" "/DOutputDir=$OutDir" "/DOutputName=$name-setup" "/DArch=$arch" "/DIconFile=$assets\bamcam.ico" $iss
        if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed" }
        $results += (Join-Path $OutDir "$name-setup.exe")
    }
    else {
        Write-Host "Inno Setup (iscc) not found: skipping the installer, the zip is complete."
    }
}
elseif ($Rid -like "linux-*") {
    $stage = Join-Path $OutDir "stage/$name"
    if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
    $appDir = Join-Path $stage "bamcam"
    New-Item -ItemType Directory -Force $appDir | Out-Null
    Copy-Item -Recurse (Join-Path $publishDir "*") $appDir
    Copy-Item (Join-Path $assets "bamcam.png") (Join-Path $stage "bamcam.png")
    Set-Executable (Join-Path $appDir "BamCam")

    Write-TextLf (Join-Path $stage "bamcam.desktop") @(
        "[Desktop Entry]",
        "Type=Application",
        "Name=BamCam",
        "Comment=2.5D/3D CAD/CAM",
        "Exec=@EXEC@ %f",
        "Icon=bamcam",
        "Terminal=false",
        "Categories=Graphics;Engineering;",
        "MimeType=application/x-bamcam-drawing;"
    )
    # The file type behind the MimeType above: *.cb drawings open with BamCam (double-click, "Open with").
    Write-TextLf (Join-Path $stage "bamcam-mime.xml") @(
        '<?xml version="1.0" encoding="UTF-8"?>',
        '<mime-info xmlns="http://www.freedesktop.org/standards/shared-mime-info">',
        '  <mime-type type="application/x-bamcam-drawing">',
        '    <comment>BamCam / CamBam drawing</comment>',
        '    <glob pattern="*.cb"/>',
        '    <icon name="bamcam"/>',
        '  </mime-type>',
        '</mime-info>'
    )
    # AppStream metainfo (software centres, the AppImage catalog): description and screenshots, with this release.
    $metainfoName = "io.github.mottobug.BamCam.metainfo.xml"
    $releaseType = if ($Version -like "*-*") { "development" } else { "stable" }
    $metainfo = (Get-Content (Join-Path $PSScriptRoot "linux/$metainfoName") -Raw).Replace("@VERSION@", $Version)
    $metainfo = $metainfo.Replace("@DATE@", [DateTime]::UtcNow.ToString("yyyy-MM-dd")).Replace("@TYPE@", $releaseType)
    [System.IO.File]::WriteAllText((Join-Path $stage $metainfoName), $metainfo.Replace("`r`n", "`n"), (New-Object System.Text.UTF8Encoding $false))
    Write-TextLf (Join-Path $stage "install.sh") @(
        "#!/bin/sh",
        "# Installs BamCam for the current user (~/.local), or system-wide with: sudo ./install.sh --system",
        "set -e",
        "SRC=`$(cd `"`$(dirname `"`$0`")`" && pwd)",
        "if [ `"`$1`" = `"--system`" ]; then PREFIX=/opt/bamcam; SHARE=/usr/share; BIN=/usr/local/bin;",
        "else PREFIX=`"`$HOME/.local/opt/bamcam`"; SHARE=`"`$HOME/.local/share`"; BIN=`"`$HOME/.local/bin`"; fi",
        "mkdir -p `"`$PREFIX`" `"`$SHARE/applications`" `"`$SHARE/icons/hicolor/256x256/apps`" `"`$SHARE/mime/packages`" `"`$BIN`"",
        "cp `"`$SRC/bamcam-mime.xml`" `"`$SHARE/mime/packages/bamcam.xml`"",
        "command -v update-mime-database >/dev/null 2>&1 && update-mime-database `"`$SHARE/mime`" || true",
        "cp -R `"`$SRC/bamcam`" `"`$PREFIX/`"",
        "chmod +x `"`$PREFIX/bamcam/BamCam`"",
        "cp `"`$SRC/bamcam.png`" `"`$SHARE/icons/hicolor/256x256/apps/bamcam.png`"",
        "sed `"s|@EXEC@|`$PREFIX/bamcam/BamCam|`" `"`$SRC/bamcam.desktop`" > `"`$SHARE/applications/bamcam.desktop`"",
        "ln -sf `"`$PREFIX/bamcam/BamCam`" `"`$BIN/bamcam`"",
        "command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database `"`$SHARE/applications`" || true",
        "echo `"BamCam installed to `$PREFIX (start with: bamcam)`""
    )
    Set-Executable (Join-Path $stage "install.sh")

    $tgz = Join-Path $OutDir "$name.tar.gz"
    if (Test-Path $tgz) { Remove-Item $tgz }
    & tar -czf $tgz -C (Join-Path $OutDir "stage") $name
    if ($LASTEXITCODE -ne 0) { throw "tar failed" }
    $results += $tgz

    # AppImage: one file that runs without installing. The AppDir holds the program in usr/lib/bamcam, the .desktop
    # entry and the icon at its top, and AppRun, which starts the program with the arguments (a drawing to open).
    if ($AppImageTool -ne "" -and $AppImageRuntime -ne "") {
        $arch = if ($Rid -like "*arm64") { "aarch64" } else { "x86_64" }
        $appDirImage = Join-Path $OutDir "stage/$name.AppDir"
        if (Test-Path $appDirImage) { Remove-Item -Recurse -Force $appDirImage }
        $libDir = Join-Path $appDirImage "usr/lib/bamcam"
        New-Item -ItemType Directory -Force $libDir | Out-Null
        Copy-Item -Recurse (Join-Path $publishDir "*") $libDir
        Set-Executable (Join-Path $libDir "BamCam")
        $mimeDir = Join-Path $appDirImage "usr/share/mime/packages"
        New-Item -ItemType Directory -Force $mimeDir | Out-Null
        Copy-Item (Join-Path $stage "bamcam-mime.xml") (Join-Path $mimeDir "bamcam.xml")
        $metainfoDir = Join-Path $appDirImage "usr/share/metainfo"
        New-Item -ItemType Directory -Force $metainfoDir | Out-Null
        Copy-Item (Join-Path $stage $metainfoName) $metainfoDir
        Copy-Item (Join-Path $assets "bamcam.png") (Join-Path $appDirImage "bamcam.png")
        Copy-Item (Join-Path $assets "bamcam.png") (Join-Path $appDirImage ".DirIcon")
        $desktopLines = @((Get-Content (Join-Path $stage "bamcam.desktop")) -replace "@EXEC@", "BamCam")
        Write-TextLf (Join-Path $appDirImage "bamcam.desktop") $desktopLines
        Write-TextLf (Join-Path $appDirImage "AppRun") @(
            "#!/bin/sh",
            "HERE=`"`$(dirname `"`$(readlink -f `"`$0`")`")`"",
            "exec `"`$HERE/usr/lib/bamcam/BamCam`" `"`$@`""
        )
        Set-Executable (Join-Path $appDirImage "AppRun")

        $appImage = Join-Path $OutDir "BamCam-$Version-$arch.AppImage"
        if (Test-Path $appImage) { Remove-Item $appImage }
        Write-Host "==> AppImage $arch"
        # appimagetool is itself an AppImage: extracted instead of mounted, since build machines often have no FUSE.
        $env:APPIMAGE_EXTRACT_AND_RUN = "1"
        $env:ARCH = $arch
        & $AppImageTool --no-appstream --runtime-file $AppImageRuntime $appDirImage $appImage
        if ($LASTEXITCODE -ne 0) { throw "appimagetool failed" }
        $results += $appImage
    }

    # .deb and .rpm, installed with the package manager: the program in /usr/lib/bamcam, the command bamcam, the menu
    # entry, the icon and the file type. Built when dpkg-deb or rpmbuild is there. A beta "0.9.5-beta.1" becomes the
    # package version "0.9.5~beta.1", which both package managers sort before 0.9.5.
    $dpkgDeb = Get-Command dpkg-deb -ErrorAction SilentlyContinue
    $rpmbuild = Get-Command rpmbuild -ErrorAction SilentlyContinue
    if (-not $onWindows -and ($dpkgDeb -or $rpmbuild)) {
        $pkgVersion = $Version -replace "-", "~"
        $pkgRoot = Join-Path $OutDir "stage/$name.pkgroot"
        if (Test-Path $pkgRoot) { Remove-Item -Recurse -Force $pkgRoot }
        $pkgLib = Join-Path $pkgRoot "usr/lib/bamcam"
        $pkgDirs = "usr/bin", "usr/share/applications", "usr/share/icons/hicolor/256x256/apps", "usr/share/mime/packages", "usr/share/metainfo"
        New-Item -ItemType Directory -Force (@($pkgLib) + ($pkgDirs | ForEach-Object { Join-Path $pkgRoot $_ })) | Out-Null
        Copy-Item -Recurse (Join-Path $publishDir "*") $pkgLib
        Copy-Item (Join-Path $stage "bamcam-mime.xml") (Join-Path $pkgRoot "usr/share/mime/packages/bamcam.xml")
        Copy-Item (Join-Path $stage $metainfoName) (Join-Path $pkgRoot "usr/share/metainfo")
        Copy-Item (Join-Path $assets "bamcam.png") (Join-Path $pkgRoot "usr/share/icons/hicolor/256x256/apps/bamcam.png")
        Write-TextLf (Join-Path $pkgRoot "usr/share/applications/bamcam.desktop") @((Get-Content (Join-Path $stage "bamcam.desktop")) -replace "@EXEC@", "bamcam")
        # Files readable by all, only the programs executable.
        & chmod -R "u=rwX,go=rX" $pkgRoot
        foreach ($exe in "BamCam", "createdump") {
            if (Test-Path (Join-Path $pkgLib $exe)) { & chmod 755 (Join-Path $pkgLib $exe) }
        }
        & ln -s ../lib/bamcam/BamCam (Join-Path $pkgRoot "usr/bin/bamcam")
        $summary = "2.5D/3D CAD/CAM, compatible with CamBam drawings"
        $about = "BamCam draws 2D and 3D geometry, generates toolpaths and G-code for milling, engraving and cutting, and reads and writes CamBam drawings (.cb)."

        if ($dpkgDeb) {
            $debArch = if ($Rid -like "*arm64") { "arm64" } else { "amd64" }
            $sizeKb = [long][Math]::Ceiling(((Get-ChildItem -Recurse -File $pkgRoot | Measure-Object Length -Sum).Sum) / 1024)
            $control = Join-Path $pkgRoot "DEBIAN"
            New-Item -ItemType Directory -Force $control | Out-Null
            & chmod 755 $control
            # ICU (needed by .NET) and OpenSSL (for the update check) have the version in the package name: recommended
            # with alternatives, so that the package still installs on a distribution whose version is not listed.
            Write-TextLf (Join-Path $control "control") @(
                "Package: bamcam",
                "Version: $pkgVersion",
                "Architecture: $debArch",
                "Maintainer: BamCam project <5029928+mottobug@users.noreply.github.com>",
                "Installed-Size: $sizeKb",
                "Depends: libc6, libgcc-s1 | libgcc1, libstdc++6, libfontconfig1, libx11-6, libice6, libsm6",
                "Recommends: libicu78 | libicu76 | libicu74 | libicu72 | libicu71 | libicu70 | libicu67 | libicu66 | libicu63, libssl3t64 | libssl3 | libssl1.1",
                "Section: graphics",
                "Priority: optional",
                "Homepage: https://github.com/mottobug/BamCam",
                "Description: $summary",
                " $about"
            )
            $deb = Join-Path $OutDir "$name.deb"
            if (Test-Path $deb) { Remove-Item $deb }
            Write-Host "==> .deb $debArch"
            & dpkg-deb --root-owner-group --build $pkgRoot $deb
            if ($LASTEXITCODE -ne 0) { throw "dpkg-deb failed" }
            Remove-Item -Recurse -Force $control
            $results += $deb
        }

        if ($rpmbuild) {
            $rpmArch = if ($Rid -like "*arm64") { "aarch64" } else { "x86_64" }
            $top = Join-Path $OutDir "stage/$name.rpmbuild"
            if (Test-Path $top) { Remove-Item -Recurse -Force $top }
            New-Item -ItemType Directory -Force (Join-Path $top "SPECS") | Out-Null
            $spec = Join-Path $top "SPECS/bamcam.spec"
            # The files are built already: no automatic dependencies from the bundled libraries, no stripping or debug
            # packages (they would break the .NET program). Dependencies by library name work on Fedora and openSUSE alike.
            Write-TextLf $spec @(
                "%global debug_package %{nil}",
                "%global __os_install_post %{nil}",
                "%global __arch_install_post %{nil}",
                "%global _build_id_links none",
                "Name: bamcam",
                "Version: $pkgVersion",
                "Release: 1",
                "Summary: $summary",
                "License: MIT",
                "URL: https://github.com/mottobug/BamCam",
                "AutoReqProv: no",
                "Requires: libX11.so.6()(64bit), libICE.so.6()(64bit), libSM.so.6()(64bit), libfontconfig.so.1()(64bit), libstdc++.so.6()(64bit)",
                "Recommends: libicu",
                "Recommends: openssl-libs",
                "",
                "%description",
                $about,
                "",
                "%install",
                "cp -a '$pkgRoot/.' %{buildroot}/",
                "",
                "%files",
                "/usr/lib/bamcam",
                "/usr/bin/bamcam",
                "/usr/share/applications/bamcam.desktop",
                "/usr/share/icons/hicolor/256x256/apps/bamcam.png",
                "/usr/share/mime/packages/bamcam.xml",
                "/usr/share/metainfo/$metainfoName"
            )
            Write-Host "==> .rpm $rpmArch"
            & rpmbuild -bb --target $rpmArch --define "_topdir $top" $spec
            if ($LASTEXITCODE -ne 0) { throw "rpmbuild failed" }
            $built = Get-ChildItem (Join-Path $top "RPMS") -Recurse -Filter *.rpm | Select-Object -First 1
            if (-not $built) { throw "rpmbuild made no package" }
            $rpm = Join-Path $OutDir "$name.rpm"
            Move-Item -Force $built.FullName $rpm
            $results += $rpm
        }
    }
}
elseif ($Rid -like "osx-*") {
    $stage = Join-Path $OutDir "stage/$name"
    if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
    $app = Join-Path $stage "BamCam.app"
    $macos = Join-Path $app "Contents/MacOS"
    $res = Join-Path $app "Contents/Resources"
    New-Item -ItemType Directory -Force $macos, $res | Out-Null
    Copy-Item -Recurse (Join-Path $publishDir "*") $macos
    Set-Executable (Join-Path $macos "BamCam")

    $iconEntry = @()
    if (Get-Command iconutil -ErrorAction SilentlyContinue) {
        # Build an .icns from the PNG (macOS only).
        $iconset = Join-Path $OutDir "stage/bamcam.iconset"
        New-Item -ItemType Directory -Force $iconset | Out-Null
        foreach ($s in 16, 32, 128, 256) {
            & sips -z $s $s (Join-Path $assets "bamcam.png") --out (Join-Path $iconset "icon_${s}x${s}.png") | Out-Null
            $d = $s * 2
            & sips -z $d $d (Join-Path $assets "bamcam.png") --out (Join-Path $iconset "icon_${s}x${s}@2x.png") | Out-Null
        }
        & iconutil -c icns $iconset -o (Join-Path $res "bamcam.icns")
        $iconEntry = @("  <key>CFBundleIconFile</key>", "  <string>bamcam</string>")
    }
    else {
        Write-Host "iconutil not found (not on macOS): the bundle has no Finder icon."
    }

    Write-TextLf (Join-Path $app "Contents/Info.plist") (@(
        '<?xml version="1.0" encoding="UTF-8"?>',
        '<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">',
        '<plist version="1.0">',
        '<dict>',
        '  <key>CFBundleName</key>', '  <string>BamCam</string>',
        '  <key>CFBundleDisplayName</key>', '  <string>BamCam</string>',
        '  <key>CFBundleIdentifier</key>', '  <string>org.bamcam.BamCam</string>',
        '  <key>CFBundleExecutable</key>', '  <string>BamCam</string>',
        '  <key>CFBundlePackageType</key>', '  <string>APPL</string>',
        '  <key>CFBundleInfoDictionaryVersion</key>', '  <string>6.0</string>',
        '  <key>CFBundleSignature</key>', '  <string>????</string>',
        '  <key>NSPrincipalClass</key>', '  <string>NSApplication</string>',
        "  <key>CFBundleVersion</key>", "  <string>$Version</string>",
        "  <key>CFBundleShortVersionString</key>", "  <string>$Version</string>",
        '  <key>LSMinimumSystemVersion</key>', '  <string>12.0</string>',
        '  <key>NSHighResolutionCapable</key>', '  <true/>',
        # .cb drawings: BamCam is offered in "Open With" without taking them from another program (rank Alternate).
        '  <key>CFBundleDocumentTypes</key>', '  <array>', '    <dict>',
        '      <key>CFBundleTypeName</key>', '      <string>BamCam drawing</string>',
        '      <key>CFBundleTypeExtensions</key>', '      <array><string>cb</string></array>',
        '      <key>CFBundleTypeRole</key>', '      <string>Editor</string>',
        '      <key>LSHandlerRank</key>', '      <string>Alternate</string>',
        '    </dict>', '  </array>'
    ) + $iconEntry + @('</dict>', '</plist>'))

    if (Get-Command codesign -ErrorAction SilentlyContinue) {
        # Ad-hoc signature of the whole bundle (macOS only). Without it Finder refuses to start the app on
        # Apple Silicon ("damaged" / nothing happens) although the executable runs from a terminal.
        & codesign --force --deep --sign - $app
        if ($LASTEXITCODE -ne 0) { throw "codesign failed" }
        & codesign --verify --deep --strict $app
        if ($LASTEXITCODE -ne 0) { throw "codesign verification failed" }
    }
    else {
        Write-Host "codesign not found (not on macOS): the bundle is not signed and will not start from Finder on Apple Silicon."
    }

    $zip = Join-Path $OutDir "$name.zip"
    if (Test-Path $zip) { Remove-Item $zip }
    if (Get-Command ditto -ErrorAction SilentlyContinue) {
        & ditto -c -k --keepParent $app $zip   # keeps permissions and bundle structure
    }
    else {
        Compress-Archive -Path $app -DestinationPath $zip
    }
    $results += $zip
}
else {
    throw "Unsupported runtime identifier '$Rid'."
}

Write-Host "==> Done:"
$results | ForEach-Object { Write-Host "    $_" }

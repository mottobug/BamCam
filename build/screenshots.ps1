<#
.SYNOPSIS
Takes the screenshots of the drawing area in docs/screenshots again (README and website).

.DESCRIPTION
Runs a packaged BamCam (build/package.ps1, so that the plugins that come with it are loaded) in its screenshot mode,
in English, with settings and system folder of its own and without CamBam's folders. The grid is off in the screenshot
mode. The windows alone (plugins.png, speeds-feeds.png, script-editor.png, image-trace.png) are not taken here.

.EXAMPLE
./build/package.ps1 -Rid win-x64 -OutDir $env:TEMP/bamcam-shots-pkg
./build/screenshots.ps1 -Exe $env:TEMP/bamcam-shots-pkg/publish/win-x64/BamCam.exe
#>
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [string]$OutDir = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if ($OutDir -eq "") { $OutDir = Join-Path $root "docs/screenshots" }
$work = Join-Path ([IO.Path]::GetTempPath()) "bamcam-screenshots"
New-Item -ItemType Directory -Force (Join-Path $work "system") | Out-Null
[IO.File]::WriteAllText((Join-Path $work "settings.json"), '{"Language": "en"}', (New-Object System.Text.UTF8Encoding($false)))
$env:BAMCAM_SETTINGS = Join-Path $work "settings.json"
$env:BAMCAM_SYSTEM = Join-Path $work "system"
$env:BAMCAM_IGNORE_CAMBAM = "1"

# Relative paths: the messages in the pictures show "examples_to_test\...".
Push-Location $root
try {
    $ex = "examples_to_test"
    $sketch = Join-Path $root "examples/Sketch (mounting plate).cb"
    $shots = @(
        @("t-bar-toolpaths", @("`"$ex\T-Bar F102.cb`"", "--generate", "--inspect", "Profil2")),
        @("battery-bridge-toolpaths", @("`"$ex\Akkubr$([char]0xFC)cke 2.cb`"", "--generate", "--inspect", "Profil1")),
        @("polyline-points", @("`"$ex\Akkubr$([char]0xFC)cke 2.cb`"", "--click", "8,30")),
        @("configuration", @("--config", "1")),
        @("lathe-shaft", @("`"$ex\Shaft (turning).cb`"", "--generate")),
        @("splines", @("`"$ex\spline.cb`"")),
        @("script-object", @("`"$ex\Script (flange).cb`"", "--click", "40,0")),
        @("text-on-polyline", @("`"$ex\Text on polyline.cb`"", "--tool", "textpath", "--move", "-28,28")),
        @("thread-milling", @("`"$ex\Thread milling.cb`"", "--generate", "--view", "ISO")),
        @("trochoidal-pocket", @("`"$ex\Trochoidal pocket.cb`"", "--generate")),
        @("sketch-dimensions", @("`"$sketch`"", "--tool", "sketch:2")),
        @("sketch-fillets", @("`"$sketch`"", "--tool", "sketch:1")),
        @("sketch-toolpaths", @("`"$sketch`"", "--generate")),
        # The 3D simulation window; --sim-at: after that share of the moves, in percent.
        @("simulation-3d", @("`"examples/3D profile (pebble).cb`"", "--generate", "--inspect", "Front", "--window", "simulation", "--sim-at", "75")),
        @("simulation-rotary", @("`"examples/Rotary axis.cb`"", "--generate", "--window", "simulation", "--sim-at", "100"))
    )
    foreach ($shot in $shots) {
        $png = Join-Path $OutDir "$($shot[0]).png"
        $p = Start-Process -FilePath $Exe -ArgumentList (@("--screenshot", "`"$png`"") + $shot[1]) -PassThru
        if (-not $p.WaitForExit(120000)) { $p.Kill(); Write-Warning "timeout: $($shot[0])" }
        # An extra window has a picture of its own beside that of the main window: it is the one wanted.
        $window = Join-Path $OutDir "$($shot[0])-simulation.png"
        if (Test-Path $window) { Move-Item -Force $window $png }
        # The screenshot mode writes a log next to the picture, the sketch mode the sketch as well.
        Remove-Item ([IO.Path]::ChangeExtension($png, ".log")), "$png.sketch.json" -ErrorAction SilentlyContinue
        Write-Host "$($shot[0]).png"
    }
}
finally {
    Pop-Location
}

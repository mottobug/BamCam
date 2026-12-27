<#
.SYNOPSIS
  Builds BamCam for the browser and packages it as BamCam-<version>-web.zip: the files for a web server.

.DESCRIPTION
  Needs the workload "wasm-tools" (dotnet workload install wasm-tools). The calculations are precompiled, which takes
  some 10 minutes; -Fast leaves that out (smaller download, slower calculations).
  Works with Windows PowerShell 5.1 and PowerShell 7 (pwsh) on Windows, Linux and macOS.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File build/package-web.ps1
  pwsh build/package-web.ps1 -Version 1.0.0
#>
param(
    [string]$Version = "",
    [string]$OutDir = "",
    [switch]$Fast
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if ($OutDir -eq "") { $OutDir = Join-Path $root "artifacts" }
if ($Version -eq "") {
    $xml = [xml](Get-Content (Join-Path $root "src/BamCam.App/BamCam.App.csproj") -Raw)
    $Version = ($xml.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
}
$Version = $Version.TrimStart("v")

$publishDir = Join-Path $OutDir "publish/web"
New-Item -ItemType Directory -Force $OutDir | Out-Null
if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }

$aot = if ($Fast) { "false" } else { "true" }
Write-Host "==> Publishing web ($Version)"
& dotnet publish (Join-Path $root "src/BamCam.Browser/BamCam.Browser.csproj") -c Release -p:Version=$Version -p:RunAOTCompilation=$aot -o $publishDir -nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

# The folder in the ZIP: the web root with the licenses and how to use it.
$folder = Join-Path $publishDir "BamCam-web"
Move-Item (Join-Path $publishDir "wwwroot") $folder
Copy-Item (Join-Path $root "LICENSE") (Join-Path $folder "LICENSE.txt")
Copy-Item (Join-Path $root "plugins/BamCam.MatmillPlugin/LICENSE-matmill.txt") $folder
Copy-Item (Join-Path $root "build/web/README.txt") $folder

$zip = Join-Path $OutDir "BamCam-$Version-web.zip"
if (Test-Path $zip) { Remove-Item -Force $zip }
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
# Entry by entry: Windows PowerShell 5.1 would write backslashes into the names, which other systems do not take as folders.
$archive = [System.IO.Compression.ZipFile]::Open($zip, "Create")
try {
    $base = (Resolve-Path $publishDir).ProviderPath.Length + 1
    foreach ($file in Get-ChildItem $folder -Recurse -File) {
        $entry = $file.FullName.Substring($base).Replace("\", "/")
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entry, "Optimal") | Out-Null
    }
}
finally { $archive.Dispose() }
Write-Host "==> Done: $zip"

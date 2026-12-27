<#
.SYNOPSIS
  Packages BamCam-Server, the server for the browser version, for each platform, and the files for its Docker image.

.DESCRIPTION
  win-*   : BamCam-Server-<version>-<rid>.zip
  linux-* : BamCam-Server-<version>-<rid>.tar.gz
  osx-*   : BamCam-Server-<version>-<rid>.tar.gz
  docker  : publish/server-docker, the context for "docker build"

  Needs BamCam-<version>-web.zip (build/package-web.ps1) for the page. One system builds all of them, but only Linux and
  macOS keep the executable permission in the .tar.gz.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File build/package-server.ps1 -WebZip artifacts/BamCam-1.0.0-web.zip -Rids win-x64
  pwsh build/package-server.ps1 -WebZip artifacts/BamCam-1.0.0-web.zip -Version 1.0.0
#>
param(
    [Parameter(Mandatory = $true)][string]$WebZip,
    [string]$Version = "",
    [string]$OutDir = "",
    [string]$Rids = "win-x64 linux-x64 linux-arm64 osx-x64 osx-arm64 docker"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if ($OutDir -eq "") { $OutDir = Join-Path $root "artifacts" }
if ($Version -eq "") {
    $xml = [xml](Get-Content (Join-Path $root "src/BamCam.App/BamCam.App.csproj") -Raw)
    $Version = ($xml.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
}
$Version = $Version.TrimStart("v")
$project = Join-Path $root "src/BamCam.Server/BamCam.Server.csproj"
$onWindows = [System.IO.Path]::DirectorySeparatorChar -eq '\'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

function New-EmptyFolder([string]$path) {
    if (Test-Path $path) { Remove-Item -Recurse -Force $path }
    New-Item -ItemType Directory -Force $path | Out-Null
}

New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).ProviderPath
$page = Join-Path $OutDir "publish/server-web"
New-EmptyFolder $page
[System.IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path $WebZip).ProviderPath, $page)
$page = Join-Path $page "BamCam-web"
if (-not (Test-Path (Join-Path $page "index.html"))) { throw "$WebZip has no BamCam-web/index.html" }

foreach ($rid in $Rids.Split(" ", [StringSplitOptions]::RemoveEmptyEntries)) {
    Write-Host "==> BamCam-Server $rid ($Version)"
    if ($rid -eq "docker") {
        $context = Join-Path $OutDir "publish/server-docker"
        New-EmptyFolder $context
        New-Item -ItemType Directory -Force (Join-Path $context "empty") | Out-Null
        & dotnet publish $project -c Release -p:Version=$Version -p:UseAppHost=false -o (Join-Path $context "app") -nologo
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
        Copy-Item -Recurse $page (Join-Path $context "web")
        Copy-Item (Join-Path $root "LICENSE") (Join-Path $context "app/LICENSE.txt")
        Copy-Item (Join-Path $root "build/server/Dockerfile") $context
        continue
    }

    $name = "BamCam-Server-$Version-$rid"
    $stage = Join-Path $OutDir "stage/$rid-server"
    New-EmptyFolder $stage
    $folder = Join-Path $stage $name
    # One program file with everything in it.
    & dotnet publish $project -c Release -r $rid --self-contained true -p:Version=$Version -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $folder -nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
    # Only for the web server of Windows (IIS).
    Remove-Item (Join-Path $folder "web.config"), (Join-Path $folder "aspnetcorev2_inprocess.dll") -ErrorAction SilentlyContinue
    Copy-Item -Recurse $page (Join-Path $folder "web")
    Copy-Item (Join-Path $root "LICENSE") (Join-Path $folder "LICENSE.txt")
    Copy-Item (Join-Path $root "build/server/README.txt") $folder

    if ($rid -like "win-*") {
        $file = Join-Path $OutDir "$name.zip"
        if (Test-Path $file) { Remove-Item -Force $file }
        # Entry by entry: Windows PowerShell 5.1 would write backslashes into the names.
        $archive = [System.IO.Compression.ZipFile]::Open($file, "Create")
        try {
            foreach ($item in Get-ChildItem $folder -Recurse -File) {
                $entry = $item.FullName.Substring($stage.Length + 1).Replace("\", "/")
                [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $item.FullName, $entry, "Optimal") | Out-Null
            }
        }
        finally { $archive.Dispose() }
    }
    else {
        if (-not $onWindows) { & chmod +x (Join-Path $folder "BamCam-Server") }
        $file = Join-Path $OutDir "$name.tar.gz"
        if (Test-Path $file) { Remove-Item -Force $file }
        # In the folder, with names only: some versions of tar take "C:" for another computer.
        Push-Location $stage
        try { & tar -czf "$name.tar.gz" $name }
        finally { Pop-Location }
        if ($LASTEXITCODE -ne 0) { throw "tar failed" }
        Move-Item (Join-Path $stage "$name.tar.gz") $file
    }
    Write-Host "==> Done: $file"
}

<#
.SYNOPSIS
  Builds the Windows download: a zip of windows\dist, and the manifest the site and install.ps1 read.

.DESCRIPTION
  windows\release.ps1            build, then write release\BetterPalette-<version>-win-x64.zip and release\latest.json
  windows\release.ps1 -SkipBuild package the windows\dist that's already there

  The version is the repo's VERSION file (the Mac reads the same one). latest.json is
  { version, file, size, sha256, published }. Nothing is uploaded here: scripts/publish-release.sh windows does that.
  A version once published is never replaced (a cached copy, or a download checked against the old sha256,
  wouldn't match), so this refuses a version the site already has; bump VERSION first.

  The build is framework-dependent: install.ps1 installs the .NET 10 Desktop Runtime when a PC lacks it.
#>
param(
    [switch]$SkipBuild,
    [string]$Site = 'https://betterpalette.kobeerose.workers.dev'
)
$ErrorActionPreference = 'Stop'
$Root = Split-Path $PSScriptRoot -Parent
$Dist = Join-Path $PSScriptRoot 'dist'
$Out = Join-Path $Root 'release'
$version = (Get-Content (Join-Path $Root 'VERSION') -Raw).Trim()
$file = "BetterPalette-$version-win-x64.zip"

try {
    $status = (Invoke-WebRequest "$Site/download/$version" -Method Head -UseBasicParsing -ErrorAction Stop).StatusCode
} catch { $status = 0 }
if ($status -eq 200) { throw "Version $version is already published at $Site. Bump VERSION first." }

if (-not $SkipBuild) {
    $icons = Join-Path $Root '.examples\simple-icons'
    & (Join-Path $PSScriptRoot 'build.ps1') -SimpleIcons $icons
    if (-not $?) { throw 'build.ps1 failed' }
}
if (-not (Test-Path (Join-Path $Dist 'BetterPalette.exe'))) { throw "No build in $Dist (run without -SkipBuild)." }

New-Item -ItemType Directory -Force $Out | Out-Null
$zip = Join-Path $Out $file
if (Test-Path $zip) { Remove-Item $zip -Force }
# The zip holds dist's contents at its root, so install.ps1 extracts it straight into the install folder.
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($Dist, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)

$size = (Get-Item $zip).Length
$sha = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
$manifest = [ordered]@{ version = $version; file = $file; size = $size; sha256 = $sha; published = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ') }
$json = $manifest | ConvertTo-Json
[IO.File]::WriteAllText((Join-Path $Out 'latest.json'), $json + "`n", (New-Object Text.UTF8Encoding $false))

Write-Host ("{0}  {1:N1} MB  sha256 {2}" -f $file, ($size / 1MB), $sha)
Write-Host "Publish it:  bash scripts/publish-release.sh windows"

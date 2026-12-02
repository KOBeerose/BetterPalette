<#
.SYNOPSIS
  Builds BetterPalette for Windows into windows\dist (and optionally installs it).

.DESCRIPTION
  1. The Rust core as bp_core.dll (cargo rustc --crate-type cdylib, Rust MSVC toolchain).
  2. The WPF shell (dotnet publish, .NET 10, win-x64, framework-dependent).
  3. Bundled data: WindowsSettings.json + strings, emoji.tsv (already in windows\data), the
     bang list (shared\bangs.json, Kagi's bangs, or -Bangs) and the simple-icons brand logos
     (packed from -SimpleIcons into logos.json + logos.svgpack, as scripts/build-macos.sh does).

  Run from PowerShell:
      .\windows\build.ps1 -Install
  or from the MSYS2 / Git Bash shell used by wintools:
      powershell.exe -NoProfile -ExecutionPolicy Bypass -File windows/build.ps1 -Install

.PARAMETER Bangs
  A bangs JSON file, or a folder holding bangs*.json (the newest is used). Default: shared\bangs.json.
.PARAMETER SimpleIcons
  A simple-icons checkout (default .examples\simple-icons, from scripts/fetch-examples.sh).
.PARAMETER Install
  Copy dist\ to %LOCALAPPDATA%\Programs\BetterPalette (stopping a running copy first), add a Start menu
  shortcut, and start it.
.PARAMETER SkipCore
  Reuse an existing core\target\release\bp_core.dll.
.PARAMETER NoReadyToRun
  Skip ReadyToRun precompilation (faster build, slower first launch).
#>
[CmdletBinding()]
param(
    [string]$Bangs = '',
    [string]$SimpleIcons = '',
    [switch]$Install,
    [switch]$SkipCore,
    [switch]$NoReadyToRun
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'   # no SDK telemetry
$env:DOTNET_NOLOGO = '1'

$Windows = $PSScriptRoot
$Root = Split-Path -Parent $Windows
$Project = Join-Path $Windows 'BetterPalette.Windows\BetterPalette.Windows.csproj'
$Dist = Join-Path $Windows 'dist'

function Need($cmd, $hint) {
    if (-not (Get-Command $cmd -ErrorAction SilentlyContinue)) { throw "$cmd not found. $hint" }
}

# ---- 1. Rust core -> bp_core.dll ----------------------------------------------------------------
$Dll = Join-Path $Root 'core\target\release\bp_core.dll'
if (-not $SkipCore) {
    Need cargo 'Install Rust (MSVC toolchain): https://rustup.rs'
    $hostTriple = (& rustc -vV | Select-String '^host: (.+)$').Matches[0].Groups[1].Value
    if ($hostTriple -ne 'x86_64-pc-windows-msvc') {
        Write-Warning "Rust host is $hostTriple; BetterPalette is built and tested with x86_64-pc-windows-msvc (rustup default stable-x86_64-pc-windows-msvc)."
    }
    Write-Host "Building the core (bp_core.dll)..."
    Push-Location (Join-Path $Root 'core')
    try {
        # The crate type is chosen here, not in Cargo.toml: a cdylib there would also put a
        # libbp_core.dylib next to the .a on macOS, and the Mac build (-lbp_core) would link it.
        & cargo rustc --release --locked --lib --crate-type cdylib
        if ($LASTEXITCODE -ne 0) { throw "cargo failed ($LASTEXITCODE)" }
    } finally { Pop-Location }
}
if (-not (Test-Path $Dll)) { throw "Missing $Dll" }

# ---- 2. WPF shell ---------------------------------------------------------------------------------
Need dotnet 'Install the .NET 10 SDK: winget install Microsoft.DotNet.SDK.10'
$sdks = & dotnet --list-sdks
if (-not ($sdks | Where-Object { $_ -match '^(1[0-9])\.' })) { throw ".NET 10 SDK not found (have: $($sdks -join ', ')). winget install Microsoft.DotNet.SDK.10" }

# A copy running from dist\ (a test run, --settings) holds its DLLs: stop it first.
Get-Process BetterPalette -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($Dist, [StringComparison]::OrdinalIgnoreCase) } |
    ForEach-Object { $_.Kill(); $_.WaitForExit(5000) | Out-Null }
if (Test-Path $Dist) { Remove-Item $Dist -Recurse -Force }
Write-Host "Publishing the shell..."
$r2r = if ($NoReadyToRun) { 'false' } else { 'true' }
& dotnet publish $Project -c Release -r win-x64 --self-contained false -o $Dist "-p:PublishReadyToRun=$r2r" -p:DebugType=embedded
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

# ---- 3. Native core and data ----------------------------------------------------------------------
Copy-Item $Dll (Join-Path $Dist 'bp_core.dll') -Force
$data = Join-Path $Dist 'data'
New-Item -ItemType Directory -Force $data | Out-Null

$bangFile = $null
# Personal branch: the owner's ReBang list when it is checked out, else the shared one.
if (-not $Bangs -and (Test-Path (Join-Path $HOME 'Coding\bang\public'))) { $Bangs = Join-Path $HOME 'Coding\bang\public' }
if (-not $Bangs) { $Bangs = Join-Path $Root 'shared\bangs.json' }
if (Test-Path $Bangs -PathType Leaf) { $bangFile = Get-Item $Bangs }
elseif (Test-Path $Bangs -PathType Container) {
    $bangFile = Get-ChildItem $Bangs -Filter 'bangs*.json' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
}
if ($bangFile) {
    Copy-Item $bangFile.FullName (Join-Path $data 'bangs.json') -Force
    Write-Host "Bangs: $($bangFile.FullName)"
} else {
    Write-Warning "No bangs JSON at '$Bangs': !bangs will be empty. Run scripts/update-bangs.sh, or pass -Bangs <file>."
}

# Brand logos: every simple-icons SVG back to back in one file (memory-mapped at run time), and an index of
# slug, title, hex, aliases, offset and length (the same files the Mac build makes).
if (-not $SimpleIcons) { $SimpleIcons = Join-Path $Root '.examples\simple-icons' }
$iconsDir = Join-Path $SimpleIcons 'icons'
$metaFile = Join-Path $SimpleIcons 'data\simple-icons.json'
if ((Test-Path $iconsDir) -and (Test-Path $metaFile)) {
    $meta = @{}
    foreach ($i in (Get-Content $metaFile -Raw -Encoding UTF8 | ConvertFrom-Json)) { $meta[$i.title] = $i }
    $pack = [IO.File]::Create((Join-Path $data 'logos.svgpack'))
    $logos = New-Object System.Collections.Generic.List[object]
    try {
        foreach ($svg in (Get-ChildItem $iconsDir -Filter '*.svg' | Sort-Object Name)) {
            $raw = [IO.File]::ReadAllBytes($svg.FullName)
            $m = [regex]::Match([Text.Encoding]::UTF8.GetString($raw), '<title>(.*?)</title>')
            if (-not $m.Success) { continue }
            $title = [Net.WebUtility]::HtmlDecode($m.Groups[1].Value)
            $info = $meta[$title]
            $aliases = @()
            if ($info -and $info.PSObject.Properties['aliases']) {
                if ($info.aliases.PSObject.Properties['aka']) { $aliases += $info.aliases.aka }
                if ($info.aliases.PSObject.Properties['dup']) { $aliases += @($info.aliases.dup | ForEach-Object { $_.title }) }
            }
            $hex = if ($info -and $info.PSObject.Properties['hex']) { $info.hex } else { '888888' }
            $logos.Add([ordered]@{ slug = $svg.BaseName; title = $title; hex = $hex; aliases = @($aliases | Where-Object { $_ }); o = $pack.Position; n = $raw.Length })
            $pack.Write($raw, 0, $raw.Length)
        }
    } finally { $pack.Dispose() }
    [IO.File]::WriteAllText((Join-Path $data 'logos.json'), (ConvertTo-Json -InputObject $logos.ToArray() -Compress -Depth 4), (New-Object Text.UTF8Encoding $false))
    Write-Host "Logos: $($logos.Count) from $SimpleIcons"
} else {
    Write-Warning "No simple-icons at '$SimpleIcons' (run scripts/fetch-examples.sh): Brand Icons will be empty."
}

# The user manual (docs/manual through scripts/build-docs.sh) as dist\manual, opened from disk by F1 or Ctrl+Shift+/ in
# the palette. Optional: it needs Git for Windows' bash and a real Python (python3 is often only the Store's stub, so a
# python3 that runs python.exe is put first on the PATH for the script).
$gitBash = @((Join-Path $env:ProgramFiles 'Git\bin\bash.exe'), (Join-Path ${env:ProgramFiles(x86)} 'Git\bin\bash.exe')) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
$python = Get-Command python.exe -ErrorAction SilentlyContinue | Where-Object { $_.Source -notlike '*\WindowsApps\*' } | Select-Object -First 1
$manual = Join-Path $Dist 'manual'
if ($gitBash -and $python) {
    $shim = Join-Path ([IO.Path]::GetTempPath()) "bp-docs-$PID"
    New-Item -ItemType Directory -Force $shim | Out-Null
    $lf = "`n"
    [IO.File]::WriteAllText((Join-Path $shim 'python3'), "#!/bin/sh$($lf)exec `"$($python.Source -replace '\\', '/')`" `"`$@`"$lf")
    [IO.File]::WriteAllText((Join-Path $shim 'run.sh'), "#!/bin/sh$($lf)PATH=`"`$(cygpath -u `"`$(dirname `"`$0`")`"):`$PATH`" PYTHONIOENCODING=utf-8 exec bash `"`$1`"$lf")
    & $gitBash (Join-Path $shim 'run.sh').Replace('\', '/') (Join-Path $Root 'scripts\build-docs.sh').Replace('\', '/') | Select-Object -Last 1 | ForEach-Object { Write-Host $_ }
    $site = Join-Path $Root 'docs\site'
    if ($LASTEXITCODE -eq 0 -and (Test-Path (Join-Path $site 'index.html'))) {
        if (Test-Path $manual) { Remove-Item $manual -Recurse -Force }
        Copy-Item $site $manual -Recurse
        Write-Host "Manual: $manual"
    } else { Write-Warning 'The manual didn''t build (scripts/build-docs.sh): F1 will say so.' }
    Remove-Item $shim -Recurse -Force -ErrorAction SilentlyContinue
} else {
    Write-Warning 'No Git Bash or Python: the manual (F1) is left out of this build.'
}

$exe = Join-Path $Dist 'BetterPalette.exe'

# Colour emoji, drawn once here from this PC's Segoe UI Emoji (EmojiArt.cs) into data\emoji.pngpack: at run time
# the palette only decodes the few PNGs on screen and never loads the colour font (about 11 MB less while hidden).
$p = Start-Process $exe -ArgumentList '--render-emoji-pack', "`"$data`"" -PassThru -Wait
if ((Test-Path (Join-Path $data 'emoji.pngpack')) -and $p.ExitCode -eq 0) {
    Write-Host ("Emoji: {0:N1} MB pack" -f ((Get-Item (Join-Path $data 'emoji.pngpack')).Length / 1MB))
} else {
    Write-Warning "The emoji pack wasn't made: emoji are drawn from the font at run time instead."
}
Write-Host ""
Write-Host "Built $exe"
Get-ChildItem $Dist -File | Where-Object { $_.Extension -in '.exe', '.dll' } |
    ForEach-Object { '{0,-28} {1,8:N0} KB  {2}' -f $_.Name, ($_.Length / 1KB), (Get-FileHash $_.FullName -Algorithm SHA256).Hash.Substring(0, 16) }

# ---- 4. Optional install --------------------------------------------------------------------------
if ($Install) {
    $dest = Join-Path $env:LOCALAPPDATA 'Programs\BetterPalette'
    Get-Process BetterPalette -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 300
    if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
    Copy-Item $Dist $dest -Recurse
    # A Start menu shortcut, as the download's installer makes (site/landing/install.ps1): a build from source
    # installs like the download does. Start with Windows is the app's own setting (App.xaml.cs, RunKey).
    $installed = Join-Path $dest 'BetterPalette.exe'
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Programs')) 'BetterPalette.lnk'))
    $link.TargetPath = $installed
    $link.WorkingDirectory = $dest
    $link.Description = 'BetterPalette'
    $link.Save()
    Write-Host "Installed to $dest, with a Start menu shortcut (unsigned: SmartScreen may ask on first run)."
    Start-Process $installed
} else {
    Write-Host "Run it:      $exe"
    Write-Host "Self-test:   $exe --selftest selftest.json"
}

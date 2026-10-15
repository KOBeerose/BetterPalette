<#
.SYNOPSIS
  Builds a Raycast extension from pinned source and installs it for BetterPalette on Windows: the PowerShell port of
  scripts/install-extension.sh (same steps, same pins, same extensions.lock.json shape).

.DESCRIPTION
  Source: <From>\<Name> (default .examples\raycast-extensions\extensions, the sparse checkout of raycast/extensions pinned
  in .examples\INDEX.md). Never Raycast's prebuilt bundles, never its store backend.

  1. Pinned toolchain, the first time: Node v22.23.1 for win-x64 from nodejs.org, checked against the sha256 Vicinae pins
     (.examples\vicinae\CMakeLists.txt:241-242; the app's Extensions\NodeRuntime.cs carries the same), and esbuild from
     scripts\esbuild-pin\package-lock.json (npm ci --ignore-scripts). Your own node and npm (PATH, nvm, fnm) are never used.
  2. Copies the source to a temp folder (files a sparse checkout leaves out are read from the pinned commit), then
     npm ci --ignore-scripts --no-audit --no-fund from its lockfile, with a scrubbed environment (no tokens, no user PATH).
  3. esbuild bundles each command (src\<cmd>.tsx|ts|jsx|js) to <cmd>.js, @raycast/api and react external, as on the Mac.
     Raycast's swift:/rust: imports stay external and go to bp-overlay.js at run time.
  4. Installs package.json, the bundles and assets\ into %LOCALAPPDATA%\BetterPalette\extensions\<name>\ (storage,
     state and preferences are kept), records the commit, bundle sha256s and the capability scan in
     extensions.lock.json, and prints the capability summary (scripts\extension-scan.py, needs Python 3) so you can
     review what it does before running it. The scan decides the sandbox: network on or off, and whether it may run
     programs (then it runs at low integrity instead of in an AppContainer: see windows\README.md, Extensions).

  -Plan resolves and checks everything that needs no network (source, commit, commands, entry points, the capability
  scan) and prints what it would download and run, without downloading or running anything.

  -Commit, -Tree and -Store are what BetterPalette's Store passes for source it downloaded and hash-checked itself
  (Extensions\ExtensionStore.cs): the commit and git tree it came from and its store page, recorded in the lock entry
  (update checks compare the tree).

.EXAMPLE
  .\windows\install-extension.ps1 svgl
  .\windows\install-extension.ps1 svgl -Plan
  .\windows\install-extension.ps1 my-ext -From C:\src\raycast-extensions-fork\extensions
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)][string]$Name,
    [string]$From = '',
    [string]$Commit = '',
    [Alias('Tree')][string]$SourceTree = '',
    [string]$Store = '',
    [switch]$Plan
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$Root = Split-Path -Parent $PSScriptRoot
if (-not $From) { $From = Join-Path $Root '.examples\raycast-extensions\extensions' }
if ($Name -notmatch '^[A-Za-z0-9._-]+$') { throw "bad extension name: $Name" }
$Src = Join-Path $From $Name
if (-not (Test-Path (Join-Path $Src 'package.json'))) { throw "no extension at $Src (needs a package.json)" }
$Src = (Resolve-Path $Src).Path

# The same pins as the Mac script and the app (Extensions\NodeRuntime.cs).
$NodeVersion = 'v22.23.1'
$NodeSha256 = '7df0bc9375723f4a86b3aa1b7cc73342423d9677a8df4538aca31a049e309c29'   # vicinae CMakeLists.txt:242 (win-x64)
$NodeUrl = "https://nodejs.org/dist/$NodeVersion/node-$NodeVersion-win-x64.zip"
$Support = if ($env:BP_HOME) { $env:BP_HOME } else { Join-Path $env:LOCALAPPDATA 'BetterPalette' }
$ExtRoot = Join-Path $Support 'extensions'
# BP_TOOLCHAIN: where the pinned Node and esbuild live (tests can point it at existing ones).
$Tools = if ($env:BP_TOOLCHAIN) { $env:BP_TOOLCHAIN } else { $Support }
$NodeDir = Join-Path $Tools "runtime\node-$NodeVersion"
$Node = Join-Path $NodeDir 'node.exe'
$NpmCli = Join-Path $NodeDir 'node_modules\npm\bin\npm-cli.js'
$PinDir = Join-Path $Root 'scripts\esbuild-pin'
$EsbuildVersion = (Get-Content (Join-Path $PinDir 'package.json') -Raw | ConvertFrom-Json).dependencies.esbuild
$EsbuildDir = Join-Path $Tools "tools\esbuild-$EsbuildVersion"
$Esbuild = Join-Path $EsbuildDir 'node_modules\@esbuild\win32-x64\esbuild.exe'
if ($env:PROCESSOR_ARCHITECTURE -ne 'AMD64') { throw "only x64 Windows is supported (pinned win-x64 runtime)" }

$Python = $null
foreach ($candidate in @('py', 'python', 'python3')) {
    $cmd = Get-Command $candidate -ErrorAction SilentlyContinue
    if ($cmd) { $Python = $cmd.Source; break }
}
if (-not $Python) { throw "Python 3 is needed for the capability scan (scripts\extension-scan.py)" }
[string[]]$PythonArgs = @()
if ((Split-Path $Python -Leaf) -eq 'py.exe') { $PythonArgs = @('-3') }

# Runs a program with a scrubbed environment (no tokens, no user PATH, no NODE_OPTIONS); throws on a non-zero exit.
# npm still finds its cache under LOCALAPPDATA; the lockfile's integrity hashes pin the bytes either way.
function Invoke-Scrubbed([string]$Exe, [string[]]$Arguments, [string]$WorkingDirectory, [switch]$Quiet) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $Exe
    $psi.Arguments = ($Arguments | ForEach-Object { if ($_ -match '[\s"]') { '"' + ($_ -replace '(\\*)"', '$1$1\"' -replace '(\\+)$', '$1$1') + '"' } else { $_ } }) -join ' '
    $psi.WorkingDirectory = $WorkingDirectory
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.EnvironmentVariables.Clear()
    foreach ($k in 'SystemRoot', 'SystemDrive', 'windir', 'ComSpec', 'PATHEXT', 'USERPROFILE', 'HOMEDRIVE', 'HOMEPATH', 'APPDATA', 'LOCALAPPDATA', 'TEMP', 'TMP', 'USERNAME', 'NUMBER_OF_PROCESSORS', 'PROCESSOR_ARCHITECTURE') {
        $v = [Environment]::GetEnvironmentVariable($k)
        if ($v) { $psi.EnvironmentVariables[$k] = $v }
    }
    $psi.EnvironmentVariables['PATH'] = "$NodeDir;$env:SystemRoot\system32;$env:SystemRoot"
    $p = [System.Diagnostics.Process]::Start($psi)
    $errTask = $p.StandardError.ReadToEndAsync()
    $out = $p.StandardOutput.ReadToEnd()
    $p.WaitForExit()
    $err = $errTask.Result
    if (-not $Quiet -and $out.Trim()) { Write-Host $out.TrimEnd() }
    if ($err.Trim()) { Write-Host $err.TrimEnd() -ForegroundColor DarkYellow }
    if ($p.ExitCode -ne 0) { throw "$(Split-Path $Exe -Leaf) $($Arguments -join ' ') exited $($p.ExitCode)" }
    return $out
}

# Git with its own config switched off for maintenance (the .examples checkouts are blobless and sparse).
function Invoke-Git([string[]]$Arguments) {
    # Windows PowerShell turns a native program's stderr into an error record, which 'Stop' makes fatal: source the
    # Store downloaded isn't a git checkout, and git says so on stderr.
    $ErrorActionPreference = 'Continue'
    $out = & git -C $Src -c maintenance.auto=false -c gc.auto=0 @Arguments 2>$null
    if ($LASTEXITCODE -ne 0) { return $null }
    return $out
}

# A blob's bytes into a file, byte for byte (PowerShell's own redirection would re-encode them).
function Save-Blob([string]$Blob, [string]$Path) {
    New-Item -ItemType Directory -Force (Split-Path $Path) | Out-Null
    $psi = New-Object System.Diagnostics.ProcessStartInfo 'git', "-C `"$Src`" cat-file blob $Blob"
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    $file = [IO.File]::Create($Path)
    try { $p.StandardOutput.BaseStream.CopyTo($file) } finally { $file.Dispose() }
    $p.WaitForExit()
    if ($p.ExitCode -ne 0) { throw "git cat-file $Blob failed" }
}

function Get-Sha256([string]$Path) { (Get-FileHash $Path -Algorithm SHA256).Hash.ToLowerInvariant() }

$Work = Join-Path ([IO.Path]::GetTempPath()) ("bp-ext-$Name-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force $Work | Out-Null
try {
    # ---- 1. Toolchain ----------------------------------------------------------------------------------------------
    Write-Host '==> toolchain'
    $needNode = -not ((Test-Path $Node) -and (Test-Path $NpmCli))
    $needEsbuild = -not (Test-Path $Esbuild) -or -not (Test-Path (Join-Path $EsbuildDir 'package-lock.json')) -or
                   ((Get-Sha256 (Join-Path $PinDir 'package-lock.json')) -ne (Get-Sha256 (Join-Path $EsbuildDir 'package-lock.json')))
    if ($Plan) {
        if ($needNode) { Write-Host "  would download $NodeUrl, check sha256 $NodeSha256, keep node.exe and npm in $NodeDir" }
        else { Write-Host "  node $NodeVersion at $Node" }
        if ($needEsbuild) { Write-Host "  would run npm ci --ignore-scripts in $EsbuildDir for esbuild $EsbuildVersion (scripts\esbuild-pin\package-lock.json)" }
        else { Write-Host "  esbuild $EsbuildVersion at $Esbuild" }
    } else {
        if ($needNode) {
            Write-Host "  downloading node $NodeVersion (win-x64)"
            [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
            $zip = Join-Path $Work 'node.zip'
            Invoke-WebRequest -Uri $NodeUrl -OutFile $zip -UseBasicParsing
            $got = Get-Sha256 $zip
            if ($got -ne $NodeSha256) { throw "node sha256 mismatch: $got" }
            Expand-Archive $zip -DestinationPath (Join-Path $Work 'node') -Force
            $unpacked = Join-Path $Work "node\node-$NodeVersion-win-x64"
            New-Item -ItemType Directory -Force $NodeDir | Out-Null
            if (Test-Path (Join-Path $NodeDir 'node_modules\npm')) { Remove-Item (Join-Path $NodeDir 'node_modules\npm') -Recurse -Force }
            New-Item -ItemType Directory -Force (Join-Path $NodeDir 'node_modules') | Out-Null
            Move-Item (Join-Path $unpacked 'node_modules\npm') (Join-Path $NodeDir 'node_modules\npm')
            Copy-Item (Join-Path $unpacked 'node.exe') "$Node.partial" -Force
            Move-Item "$Node.partial" $Node -Force
        }
        Write-Host "  node $((Invoke-Scrubbed $Node @('--version') $Work -Quiet).Trim()), npm $((Invoke-Scrubbed $Node @($NpmCli, '--version') $Work -Quiet).Trim())"
        if ($needEsbuild) {
            Write-Host "  installing esbuild $EsbuildVersion (npm ci --ignore-scripts)"
            if (Test-Path $EsbuildDir) { Remove-Item $EsbuildDir -Recurse -Force }
            New-Item -ItemType Directory -Force $EsbuildDir | Out-Null
            Copy-Item (Join-Path $PinDir 'package.json'), (Join-Path $PinDir 'package-lock.json') $EsbuildDir
            Invoke-Scrubbed $Node @($NpmCli, 'ci', '--ignore-scripts', '--no-audit', '--no-fund', '--loglevel=error') $EsbuildDir -Quiet | Out-Null
        }
        Write-Host "  esbuild $((Invoke-Scrubbed $Esbuild @('--version') $Work -Quiet).Trim())"
    }

    # ---- 2. Source -------------------------------------------------------------------------------------------------
    Write-Host "==> source $Src"
    $sourceCommit = 'none'; $dirty = $false; $repoRel = ''; $tree = ''; $fromGit = $false
    if (Invoke-Git @('rev-parse', '--git-dir')) {
        $fromGit = $true
        $sourceCommit = (Invoke-Git @('rev-parse', 'HEAD'))
        $repoRel = (Invoke-Git @('rev-parse', '--show-prefix'))
        & git -C $Src diff --quiet HEAD -- . 2>$null
        $dirty = $LASTEXITCODE -ne 0
        $tree = (Invoke-Git @('rev-parse', 'HEAD:./'))
        Write-Host "  commit $sourceCommit$(if ($dirty) { ' (local changes!)' })"
    } elseif ($Commit) {
        if ($Commit -notmatch '^[0-9a-f]{40}$') { throw "bad commit: $Commit" }
        $sourceCommit = $Commit; $repoRel = "extensions/$Name/"
        if ($SourceTree) {
            if ($SourceTree -notmatch '^[0-9a-f]{40}$') { throw "bad tree: $SourceTree" }
            $tree = $SourceTree
        }
        Write-Host "  commit $sourceCommit (given)$(if ($tree) { ", tree $tree" })"
    }
    $work = Join-Path $Work 'src'
    New-Item -ItemType Directory -Force $work | Out-Null
    # Everything but node_modules, .git and dist.
    & robocopy $Src $work /E /XD node_modules .git dist /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "copying the source failed (robocopy $LASTEXITCODE)" }
    # Sparse checkouts leave files out of the worktree (package-lock.json, assets\, data): read them from the commit.
    if ($fromGit) {
        $missing = @()
        foreach ($line in @(Invoke-Git @('ls-tree', '-r', 'HEAD', '--', '.'))) {
            if (-not $line) { continue }
            $meta, $path = $line -split "`t", 2
            $parts = $meta -split ' '
            if ($parts[1] -ne 'blob' -or $path -match '^(metadata|media|node_modules|\.github)/') { continue }
            if (-not (Test-Path (Join-Path $work $path))) { $missing += , @($parts[2], $path) }
        }
        if ($missing.Count -gt 0) {
            Write-Host "  $($missing.Count) file(s) not checked out: reading them from $sourceCommit"
            if ($Plan) { Write-Host "  would fetch their blobs (one git fetch) and write them to the temp copy" }
            else {
                # Blobless clone: fetch the missing blobs in one round trip (best effort; cat-file fetches lazily otherwise).
                $ids = $missing | ForEach-Object { $_[0] }
                & git -C $Src -c maintenance.auto=false -c gc.auto=0 -c fetch.negotiationAlgorithm=noop fetch -q --no-tags --no-write-fetch-head --recurse-submodules=no --filter=blob:none origin @ids 2>$null
                foreach ($m in $missing) { Save-Blob $m[0] (Join-Path $work ($m[1] -replace '/', '\')) }
            }
        }
    }
    if (-not $Plan -and -not (Test-Path (Join-Path $work 'package-lock.json'))) { throw "no package-lock.json for $Name (in the worktree or the commit)" }

    # ---- 3. npm ci and build ---------------------------------------------------------------------------------------
    $pkg = Get-Content (Join-Path $work 'package.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($Plan) { Write-Host "==> would run npm ci --ignore-scripts --no-audit --no-fund in the temp copy" }
    else {
        Write-Host '==> npm ci'
        Invoke-Scrubbed $Node @($NpmCli, 'ci', '--ignore-scripts', '--no-audit', '--no-fund', '--loglevel=error') $work -Quiet | Out-Null
    }
    Write-Host '==> build'
    $out = Join-Path $Work 'out'
    New-Item -ItemType Directory -Force $out | Out-Null
    Copy-Item (Join-Path $work 'package.json') (Join-Path $out 'package.json')
    $built = @()
    foreach ($c in @($pkg.commands)) {
        $cmd = $c.name
        $mode = if ($c.PSObject.Properties['mode']) { $c.mode } else { 'view' }
        $entry = $null
        foreach ($ext in 'tsx', 'ts', 'jsx', 'js') { if (Test-Path (Join-Path $work "src\$cmd.$ext")) { $entry = "src/$cmd.$ext"; break } }
        if (-not $entry) { Write-Host "  $cmd`: no src\$cmd.* (skipped)"; continue }
        if ($Plan) { Write-Host "  $cmd ($mode): would bundle $entry → $cmd.js"; $built += $cmd; continue }
        $bundle = Join-Path $out "$cmd.js"
        Invoke-Scrubbed $Esbuild @($entry, '--bundle', '--platform=node', '--format=cjs', '--target=node22', '--jsx=automatic',
            '--external:@raycast/api', '--external:react', '--external:react/jsx-runtime', '--external:react-reconciler',
            '--external:swift:*', '--external:rust:*', '--log-level=warning', "--outfile=$bundle") $work | Out-Null
        # Raycast's native modules (`import("swift:…")`) can't load in Node: route them to BetterPalette's overlay.
        $text = [IO.File]::ReadAllText($bundle)
        $rewritten = [regex]::Replace($text, '\bimport\("((?:swift|rust):[^"]*)"\)', 'globalThis.__bpNative("$1")')
        if ($rewritten -ne $text) { [IO.File]::WriteAllText($bundle, $rewritten, (New-Object Text.UTF8Encoding $false)) }
        Write-Host ("  {0} ({1}) → {0}.js {2:N0} KB" -f $cmd, $mode, ((Get-Item $bundle).Length / 1KB))
        $built += $cmd
    }
    if ($built.Count -eq 0) { throw 'nothing built' }
    # AI tools (the manifest's `tools`, ROADMAP 6.15): src\tools\<name>.* → tools\<name>.js, bundled like a command,
    # and their `Input` types → tools.json (scripts\extension-tools.py reads the source; nothing in it is run).
    $builtTools = @()
    $toolNames = @(if ($pkg.PSObject.Properties['tools']) { @($pkg.tools) | Where-Object { $_.PSObject.Properties['name'] } | ForEach-Object { $_.name } })
    foreach ($tool in $toolNames) {
        if ($tool -notmatch '^[\w-]+$') { continue }
        $entry = $null
        foreach ($ext in 'tsx', 'ts', 'jsx', 'js') { if (Test-Path (Join-Path $work "src\tools\$tool.$ext")) { $entry = "src/tools/$tool.$ext"; break } }
        if (-not $entry) { Write-Host "  tool $tool`: no src\tools\$tool.* (skipped)"; continue }
        if ($Plan) { Write-Host "  tool $tool`: would bundle $entry → tools\$tool.js"; continue }
        New-Item -ItemType Directory -Force (Join-Path $out 'tools') | Out-Null
        $bundle = Join-Path $out "tools\$tool.js"
        Invoke-Scrubbed $Esbuild @($entry, '--bundle', '--platform=node', '--format=cjs', '--target=node22', '--jsx=automatic',
            '--external:@raycast/api', '--external:react', '--external:react/jsx-runtime', '--external:react-reconciler',
            '--external:swift:*', '--external:rust:*', '--log-level=warning', "--outfile=$bundle") $work | Out-Null
        $text = [IO.File]::ReadAllText($bundle)
        $rewritten = [regex]::Replace($text, '\bimport\("((?:swift|rust):[^"]*)"\)', 'globalThis.__bpNative("$1")')
        if ($rewritten -ne $text) { [IO.File]::WriteAllText($bundle, $rewritten, (New-Object Text.UTF8Encoding $false)) }
        Write-Host ("  tool {0} → tools\{0}.js {1:N0} KB" -f $tool, ((Get-Item $bundle).Length / 1KB))
        $builtTools += $tool
    }
    if ($builtTools.Count -gt 0) {
        & $Python @PythonArgs (Join-Path $PSScriptRoot 'scripts\extension-tools.py') $work $out
        if ($LASTEXITCODE -ne 0) { throw "reading the tools' input types failed" }
    }
    if (Test-Path (Join-Path $work 'assets')) { Copy-Item (Join-Path $work 'assets') (Join-Path $out 'assets') -Recurse }

    # ---- 4. Capability scan, install, lock -------------------------------------------------------------------------
    $scanScript = Join-Path $Root 'scripts\extension-scan.py'
    & $Python @PythonArgs $scanScript $work
    if ($LASTEXITCODE -ne 0) { throw 'capability scan failed' }
    $report = (& $Python @PythonArgs $scanScript $work --json) -join "`n" | ConvertFrom-Json
    $caps = @($report.capabilities | ForEach-Object { $_.key })
    if ($caps -contains 'child_process' -or $caps -contains 'applescript') {
        Write-Host '  !! runs programs: on Windows it runs at low integrity (it can read your files) instead of in an AppContainer' -ForegroundColor Yellow
    }
    if ($caps -contains 'applescript' -or $caps -contains 'native') {
        Write-Host '  !! uses AppleScript or Swift/Rust modules: those commands will fail on Windows' -ForegroundColor Yellow
    }
    if ($caps -contains 'browser') {
        Write-Host '  !! reads browser tabs and the page on screen: on Windows through UI Automation of a running Edge, Chrome, Brave, Vivaldi, Arc or Firefox (private windows skipped, background tabs have no address)' -ForegroundColor Yellow
    }
    # @(…) around the whole if: `else { @() }` alone yields $null, whose .Count StrictMode refuses.
    $platforms = @(if ($pkg.PSObject.Properties['platforms']) { $pkg.platforms })
    if ($platforms.Count -gt 0 -and $platforms -notcontains 'Windows') {
        Write-Host "  !! its manifest declares only $($platforms -join ', '): it may not work on Windows" -ForegroundColor Yellow
    }
    if ($Plan) {
        Write-Host "==> would install to $(Join-Path $ExtRoot $Name) and record it in $(Join-Path $ExtRoot 'extensions.lock.json')"
        return
    }
    $proxied = @()
    if ($caps -contains 'oauth') {
        foreach ($c in $built) { if ((Get-Content (Join-Path $out "$c.js") -Raw) -match '\.oauth\.raycast\.com') { $proxied += $c } }
    }
    if ($proxied.Count -gt 0) { Write-Host "  !! signs in through Raycast's OAuth proxy in $($proxied -join ', '): OAuth isn't available on Windows yet; use a personal access token in its preferences" -ForegroundColor Yellow }

    Write-Host '==> install'
    $dest = Join-Path $ExtRoot $Name
    New-Item -ItemType Directory -Force $ExtRoot | Out-Null
    # The extension's own data stays; only build output is replaced.
    foreach ($keep in 'storage.json', 'state.json', 'preferences.json', 'oauth.json') {
        if (Test-Path (Join-Path $dest $keep)) { Copy-Item (Join-Path $dest $keep) (Join-Path $out $keep) }
    }
    if (Test-Path "$dest.new") { Remove-Item "$dest.new" -Recurse -Force }
    Move-Item $out "$dest.new"
    if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
    Move-Item "$dest.new" $dest
    Write-Host "  $dest"

    $lockPath = Join-Path $ExtRoot 'extensions.lock.json'
    $lock = if (Test-Path $lockPath) { Get-Content $lockPath -Raw -Encoding UTF8 | ConvertFrom-Json } else { [pscustomobject]@{} }
    if (-not $lock.PSObject.Properties['extensions']) { $lock | Add-Member -NotePropertyName extensions -NotePropertyValue ([pscustomobject]@{}) }
    $bundles = [ordered]@{}
    foreach ($c in $built) { $bundles["$c.js"] = Get-Sha256 (Join-Path $dest "$c.js") }
    foreach ($t in $builtTools) { $bundles["tools/$t.js"] = Get-Sha256 (Join-Path $dest "tools\$t.js") }
    $source = [ordered]@{ repo_path = $(if ($repoRel) { $repoRel.TrimEnd('/') } else { $Src }); commit = $sourceCommit; local_changes = $dirty }
    if ($tree) { $source.tree = $tree }
    if ($Store) {
        if ($Store -notmatch '^https://') { throw "bad store page: $Store" }
        $source.store = $Store
    }
    $entryJson = [ordered]@{
        title = $(if ($pkg.PSObject.Properties['title']) { $pkg.title } else { $Name })
        source = $source
        installed_at = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss+00:00')
        toolchain = [ordered]@{ node = $NodeVersion; esbuild = $EsbuildVersion; platform = 'win-x64' }
        bundles = $bundles
        package_lock_sha256 = Get-Sha256 (Join-Path $work 'package-lock.json')
        capabilities = $caps
        dependencies = @($report.dependencies)
    }
    $lock.extensions | Add-Member -NotePropertyName $Name -NotePropertyValue ([pscustomobject]$entryJson) -Force
    $tmp = "$lockPath.tmp"
    [IO.File]::WriteAllText($tmp, ($lock | ConvertTo-Json -Depth 10), (New-Object Text.UTF8Encoding $false))
    Move-Item $tmp $lockPath -Force
    Write-Host "`nRecorded in $lockPath. Its commands are in BetterPalette's search after Reload BetterPalette (or on the next index rebuild)."
}
finally {
    if (Test-Path $Work) { Remove-Item $Work -Recurse -Force -ErrorAction SilentlyContinue }
}

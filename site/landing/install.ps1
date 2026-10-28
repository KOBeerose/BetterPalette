# Installs BetterPalette on Windows, or updates it. In PowerShell:
#
#   irm https://betterpalette.kobeerose.workers.dev/install.ps1 | iex
#
# Downloads the current build, checks it against the sha256 the site publishes, installs the .NET 10 Desktop
# Runtime with winget if this PC lacks it, puts BetterPalette in %LOCALAPPDATA%\Programs\BetterPalette with a
# Start menu shortcut, and starts it. Run it again to update: the running copy is closed first, your settings
# (in %LOCALAPPDATA%\BetterPalette) stay. To remove it: $env:BP_UNINSTALL = 1; irm https://betterpalette.kobeerose.workers.dev/install.ps1 | iex
#
# Everything is inside Install-BetterPalette, called on the last line: a download cut short runs nothing.
# Plain ASCII on purpose: Windows PowerShell 5.1 reads a script piped to iex without knowing its encoding.

function Install-BetterPalette {
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue' # Invoke-WebRequest is many times slower with its progress bar
    $base = if ($env:BP_DOWNLOAD_BASE) { $env:BP_DOWNLOAD_BASE } else { 'https://betterpalette.kobeerose.workers.dev/download' }
    $dest = if ($env:BP_INSTALL_DIR) { $env:BP_INSTALL_DIR } else { Join-Path $env:LOCALAPPDATA 'Programs\BetterPalette' }
    $shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'BetterPalette.lnk'
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

    function Fail($why) { throw "BetterPalette was not installed: $why" }
    function Stop-Running {
        $exe = Join-Path $dest 'BetterPalette.exe'
        $running = Get-Process BetterPalette -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }
        if ($running) {
            Write-Host 'Closing the running BetterPalette...'
            $running | Stop-Process -Force
            $running | ForEach-Object { $_.WaitForExit(10000) | Out-Null }
        }
    }

    if ($env:BP_UNINSTALL) {
        Stop-Running
        if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
        if (Test-Path $shortcut) { Remove-Item $shortcut -Force }
        Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name BetterPalette -ErrorAction SilentlyContinue
        Write-Host "Removed BetterPalette. Your settings and data are still in $env:LOCALAPPDATA\BetterPalette; delete that folder to remove them too."
        return
    }

    if ([Environment]::OSVersion.Version.Major -lt 10) { Fail 'it needs Windows 10 or 11.' }
    if (-not [Environment]::Is64BitOperatingSystem) { Fail 'it needs 64-bit Windows.' }
    if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64' -or $env:PROCESSOR_ARCHITEW6432 -eq 'ARM64') { Write-Host 'This is an ARM PC: the x64 build runs under emulation.' }

    try { $latest = Invoke-RestMethod "$base/latest.json" -UseBasicParsing } catch { Fail "could not reach $base ($($_.Exception.Message))." }
    if (-not $latest.version -or -not $latest.sha256) { Fail 'the site has no release yet.' }

    # The app is framework-dependent: it needs Microsoft.WindowsDesktop.App 10.
    function Has-Runtime {
        $shared = Join-Path $env:ProgramFiles 'dotnet\shared\Microsoft.WindowsDesktop.App'
        (Test-Path $shared) -and [bool](Get-ChildItem $shared -Directory | Where-Object { $_.Name -like '10.*' })
    }
    if (-not (Has-Runtime)) {
        if (-not (Get-Command winget -ErrorAction SilentlyContinue)) {
            Fail 'it needs the .NET 10 Desktop Runtime. Install it from https://dotnet.microsoft.com/download/dotnet/10.0 (".NET Desktop Runtime", x64), then run this again.'
        }
        Write-Host 'Installing the .NET 10 Desktop Runtime (winget, Microsoft.DotNet.DesktopRuntime.10)...'
        & winget install --id Microsoft.DotNet.DesktopRuntime.10 --exact --silent --accept-package-agreements --accept-source-agreements --disable-interactivity | Out-Host
        if (-not (Has-Runtime)) { Fail 'the .NET 10 Desktop Runtime did not install. Install it from https://dotnet.microsoft.com/download/dotnet/10.0 and run this again.' }
    }

    $tmp = Join-Path ([IO.Path]::GetTempPath()) ("bp-install-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory $tmp | Out-Null
    try {
        $zip = Join-Path $tmp $latest.file
        Write-Host ("Downloading BetterPalette {0} ({1:N0} MB)..." -f $latest.version, ($latest.size / 1MB))
        try { Invoke-WebRequest "$base/$($latest.version)" -OutFile $zip -UseBasicParsing } catch { Fail "the download failed ($($_.Exception.Message))." }
        if ((Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant() -ne $latest.sha256.ToLowerInvariant()) {
            Fail 'the download does not match its published checksum. Try again.'
        }
        $staged = Join-Path $tmp 'app'
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::ExtractToDirectory($zip, $staged)
        if (-not (Test-Path (Join-Path $staged 'BetterPalette.exe'))) { Fail 'the download has no BetterPalette.exe.' }

        Stop-Running
        if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
        New-Item -ItemType Directory -Force (Split-Path $dest -Parent) | Out-Null
        Move-Item $staged $dest
    } finally {
        Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
    }

    $exe = Join-Path $dest 'BetterPalette.exe'
    if (-not $env:BP_NO_SHORTCUT) {
        $shell = New-Object -ComObject WScript.Shell
        $link = $shell.CreateShortcut($shortcut)
        $link.TargetPath = $exe
        $link.WorkingDirectory = $dest
        $link.Description = 'BetterPalette'
        $link.Save()
    }
    Write-Host "Installed BetterPalette $($latest.version) in $dest."

    if (-not $env:BP_NO_LAUNCH) {
        Start-Process $exe
        Write-Host 'It is starting. Press Ctrl+Space to open it; the welcome tour shows the rest.'
    }
}

Install-BetterPalette

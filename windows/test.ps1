<#
.SYNOPSIS
  The Windows counterpart of scripts/test.sh: must pass before every commit that touches windows/ or core/.
  1. core tests (cargo test --release);
  2. build.ps1 (warnings are errors);
  3. --selftest, with assertions on its report;
  4. --perf, with the budgets from CLAUDE.md / research/architecture.md §5.

.EXAMPLE
  .\windows\test.ps1                 # everything
  .\windows\test.ps1 -SkipBuild      # reuse windows\dist (after a build.ps1)
#>
param(
    [switch]$SkipBuild,
    [switch]$SkipPerf,
    [string]$Bangs = ''  # empty: build.ps1 uses shared\bangs.json
)
$ErrorActionPreference = 'Stop'
$Root = Split-Path $PSScriptRoot -Parent
$Exe = Join-Path $PSScriptRoot 'dist\BetterPalette.exe'
# One report folder per checkout: a second worktree running at the same time must not read this one's reports.
$Out = Join-Path ([IO.Path]::GetTempPath()) $(if ($Root -match '\\worktrees\\([^\\]+)$') { "BetterPalette-tests-$($Matches[1])" } else { 'BetterPalette-tests' })
New-Item -ItemType Directory -Force $Out | Out-Null
$failures = New-Object System.Collections.Generic.List[string]
function Check([string]$Name, [bool]$Ok, [string]$Detail = '') {
    if ($Ok) { Write-Host "  ok    $Name" -ForegroundColor DarkGray }
    else { Write-Host "  FAIL  $Name  $Detail" -ForegroundColor Red; $failures.Add("$Name $Detail") }
}
function Run-App([string]$Flag, [string]$File) {
    Remove-Item $File -ErrorAction SilentlyContinue
    $p = Start-Process $Exe -ArgumentList $Flag, "`"$File`"" -PassThru
    if (-not $p.WaitForExit(240000)) { $p.Kill(); throw "$Flag timed out" }
    if (-not (Test-Path $File)) { throw "$Flag wrote no report" }
    return Get-Content $File -Raw -Encoding UTF8 | ConvertFrom-Json
}

if (-not $SkipBuild) {
    Write-Host 'Core tests...'
    Push-Location (Join-Path $Root 'core')
    try { & cargo test --release --locked -q 2>&1 | Select-String 'test result|FAILED|panicked' | ForEach-Object { Write-Host "  $_" }; if ($LASTEXITCODE -ne 0) { throw 'cargo test failed' } }
    finally { Pop-Location }
    Write-Host 'Build...'
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'build.ps1') @(if ($Bangs) { '-Bangs', $Bangs })
    if ($LASTEXITCODE -ne 0) { throw 'build.ps1 failed' }
}
Get-Process BetterPalette -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $Exe } | ForEach-Object { $_.Kill(); $_.WaitForExit(5000) | Out-Null }

Write-Host 'Self-test...'
$t = Run-App '--selftest' (Join-Path $Out 'selftest.json')
Check 'apps indexed' ($t.counts.apps -gt 50) "($($t.counts.apps))"
Check 'settings pages' ($t.counts.settings -gt 250) "($($t.counts.settings))"
Check 'bangs' ($t.counts.bangs -gt 10000) "($($t.counts.bangs))"
Check 'emoji' ($t.counts.emoji -gt 1900) "($($t.counts.emoji))"
Check 'notepad first' ($t.queries.notepad[0].title -eq 'Notepad') "($($t.queries.notepad[0].title))"
Check 'no duplicate notepad' (@($t.queries.notepad | Where-Object { $_.title -like 'Notepad*' }).Count -eq 1)
Check '!yt bang' ($t.queries.'!yt lofi'[0].action -eq 'https://www.youtube.com/results?search_query=lofi')
Check 'calculator' ($t.queries.'2*(3+4)'[0].title -eq '14')
Check 'units' ($t.queries.'5 km to mi'[0].title -eq '3.107 mi')
Check 'time zones (ICU)' ($null -ne $t.timeZones.'Asia/Tokyo')
$a = $t.answers
Check 'colour #ff8800' ($a.'#ff8800' -like '#FF8800 `[HEX`]*')
Check 'colour hsl' ($a.'hsl(32, 100%, 50%)' -like '#FF8800 `[HEX`]*')
# Tokyo has no summer time and Paris does, so the answer is 10:00 PM or 11:00 PM depending on today's date.
$paris = [TimeZoneInfo]::FindSystemTimeZoneById('Romance Standard Time'); $tokyo = [TimeZoneInfo]::FindSystemTimeZoneById('Tokyo Standard Time')
$inTokyo = [TimeZoneInfo]::ConvertTime([DateTime]::SpecifyKind((Get-Date).Date.AddHours(15), 'Unspecified'), $paris, $tokyo).ToString('h:mm tt', [Globalization.CultureInfo]::InvariantCulture)
Check '3pm paris in tokyo' ($a.'3pm paris in tokyo' -like "$inTokyo ``[3:00 PM Paris = $inTokyo Tokyo*card*")
Check 'days until' ($a.'days until 25 dec' -like '* card *')
Check 'discount' ($a.'25% off 399' -like '299.25 *')
Check 'calc card' ($a.'2*(3+4)' -like '14 `[= 2*(3+4)`] card*')
Check 'section header' ($a.notepad -like '*§Results')
Check 'actions on 2*(3+4)' (($t.'actions:2*(3+4)' -join ',') -eq 'Copy 14 [↵],Paste 14 [Ctrl ↵],Copy Question and Answer [Ctrl Shift C]')
Check 'quicklink folder' ($t.quicklinks.folder -like 'indexed *')
Check 'quicklink tag' ($t.quicklinks.tag -eq 'found')
Check 'calc history' ($t.'calcHistory:3+4' -eq '14')
Check 'caffeinate' ($t.caffeinate -eq 'True False')
Check 'double tap' ($t.doubleTap -eq 'fire fire - - - - fire | parse Control Alt Shift None None')
Check 'image convert' ($t.convert -eq 'pic.jpg,pic (50%).png,pic 2.jpg,pic.tiff,pic.bmp | half 32px #FF8800 | jpg corner 64px white')
Check 'ai wire formats' ($t.'ai:parse' -eq 'Hel|lo|null| world|null|null')
Check 'secrets (DPAPI)' ($t.secrets -eq 'roundtrip True, sealed True, removed True')
# Every extra check the self-test reports as "checks": { name: "ok" | "FAIL: why" } (added as features land).
if ($t.checks) { foreach ($p in $t.checks.PSObject.Properties) { Check $p.Name ($p.Value -eq 'ok') "$($p.Value)" } }
# The extension installer is only parsed here: running it downloads the pinned Node (see windows\README.md, Extensions).
$parseErrors = $null
[System.Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'install-extension.ps1'), [ref]$null, [ref]$parseErrors) | Out-Null
Check 'install-extension.ps1 parses' ($parseErrors.Count -eq 0) "($($parseErrors -join '; '))"

if (-not $SkipPerf) {
    Write-Host 'Perf (the palette opens and types on screen for ~20 s)...'
    $p = Run-App '--perf' (Join-Path $Out 'perf.json')
    Write-Host ("  on screen p50 {0} ms (with taking the focus {1}) · keystroke work p50 {2} / p95 {3} ms · hidden {4} MB · {5}" -f $p.showVisible.p50, $p.show.p50, $p.'keystroke:work'.p50, $p.'keystroke:work'.p95, $p.hiddenPrivateWorkingSetMB, $p.renderMode)
    # Hotkey to first frame: on screen once uncloaked. Taking the focus afterwards depends on the app in front.
    Check 'hotkey to first frame p95 <= 30 ms' ($p.showVisible.p95 -le 30) "($($p.showVisible.p95))"
    Check 'keystroke work p95 <= 16 ms' ($p.'keystroke:work'.p95 -le 16) "($($p.'keystroke:work'.p95))"
    # A theme switched while hidden leaves nothing for the keystrokes after it (PaletteTheme.cs).
    Write-Host ("  theme switch while hidden {0} ms · keystrokes after it p95 {1} ms (after a hidden pause without one {2}) · hidden after it {3} MB" -f $p.themeSwitchHiddenMs, $p.'keystroke:afterThemeSwitch'.p95, $p.'keystroke:afterHiddenPause'.p95, $p.hiddenAfterThemeSwitchMB)
    Check 'keystrokes after a theme switch p95 <= 16 ms' ($p.'keystroke:afterThemeSwitch'.p95 -le 16) "($($p.'keystroke:afterThemeSwitch'.p95))"
    Check 'hidden after a theme switch <= 55 MB' ($p.hiddenAfterThemeSwitchMB -le 55) "($($p.hiddenAfterThemeSwitchMB))"
    foreach ($m in $p.modeOpen.PSObject.Properties) { Check "open $($m.Name) <= 40 ms" ($m.Value -le 40) "($($m.Value))" }
    # After a pause in typing: root file search answers and the list is redrawn (the longest UI-thread operation then).
    Write-Host ("  after a pause in typing p95 {0} ms · GCs while typing: {1}" -f $p.'keystroke:late'.p95, $p.'keystroke:gc')
    Check 'file rows arriving p95 <= 25 ms' ($p.'keystroke:late'.p95 -le 25) "($($p.'keystroke:late'.p95))"
    # Hidden memory (Task Manager's private working set), 4 s after hiding. Medians on the first PC (2026-10-05):
    # 42.5 at start, 43.2 after searching, 48.6 after visiting every mode (windows\README.md, Memory pass).
    Write-Host ("  hidden at start {0} MB · after searching {1} MB · after every mode {2} MB" -f $p.hiddenAtStartMB, $p.hiddenAfterTypingMB, $p.hiddenPrivateWorkingSetMB)
    Check 'hidden at start <= 48 MB' ($p.hiddenAtStartMB -le 48) "($($p.hiddenAtStartMB))"
    Check 'hidden after searching <= 50 MB' ($p.hiddenAfterTypingMB -le 50) "($($p.hiddenAfterTypingMB))"
    Check 'hidden after every mode <= 55 MB' ($p.hiddenPrivateWorkingSetMB -le 55) "($($p.hiddenPrivateWorkingSetMB))"
    # Settings: created on open, released on close (ROADMAP 6.34).
    # Warm is the median of three opens after the first, with 30 extensions installed (a sidebar entry each, their pages
    # built only when shown); memory is measured after closing it and the palette's next use.
    Write-Host ("  Settings opens in {0} ms cold, {1} ms warm with {4} extensions · hidden after closing it {2} MB, after the palette's next use {3} MB" -f $p.settingsOpenColdMs, $p.settingsOpenWarmMs, $p.hiddenRightAfterSettingsMB, $p.hiddenAfterSettingsMB, $p.settingsExtensions)
    Check 'Settings opens with 30 extensions installed' ($p.settingsExtensions -eq 30) "($($p.settingsExtensions))"
    Check 'Settings opens <= 300 ms warm' ($p.settingsOpenWarmMs -le 300) "($($p.settingsOpenWarmMs))"
    Check 'hidden after closing Settings <= 55 MB' ($p.hiddenAfterSettingsMB -le 55) "($($p.hiddenAfterSettingsMB))"
}

if ($failures.Count -gt 0) { Write-Host "`n$($failures.Count) failed" -ForegroundColor Red; exit 1 }
Write-Host "`nAll checks passed" -ForegroundColor Green

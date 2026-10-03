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
    [string]$Bangs = (Join-Path $HOME 'Coding\bang\public')
)
$ErrorActionPreference = 'Stop'
$Root = Split-Path $PSScriptRoot -Parent
$Exe = Join-Path $PSScriptRoot 'dist\BetterPalette.exe'
$Out = Join-Path ([IO.Path]::GetTempPath()) 'BetterPalette-tests'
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
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'build.ps1') -Bangs $Bangs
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
Check '3pm paris in tokyo' ($a.'3pm paris in tokyo' -like '10:00 PM `[3:00 PM Paris = 10:00 PM Tokyo*card*')
Check 'days until' ($a.'days until 25 dec' -like '* card *')
Check 'discount' ($a.'25% off 399' -like '299.25 *')
Check 'calc card' ($a.'2*(3+4)' -like '14 `[= 2*(3+4)`] card*')
Check 'section header' ($a.notepad -like '*§Results')
Check 'actions on 2*(3+4)' (($t.'actions:2*(3+4)' -join ',') -eq 'Copy 14 [↵],Paste 14 [Ctrl ↵]')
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

if (-not $SkipPerf) {
    Write-Host 'Perf (the palette opens and types on screen for ~20 s)...'
    $p = Run-App '--perf' (Join-Path $Out 'perf.json')
    Write-Host ("  show p50 {0} ms · keystroke work p50 {1} / p95 {2} ms · hidden {3} MB · {4}" -f $p.show.p50, $p.'keystroke:work'.p50, $p.'keystroke:work'.p95, $p.hiddenPrivateWorkingSetMB, $p.renderMode)
    Check 'show p50 <= 30 ms' ($p.show.p50 -le 30) "($($p.show.p50))"
    Check 'keystroke work p95 <= 16 ms' ($p.'keystroke:work'.p95 -le 16) "($($p.'keystroke:work'.p95))"
    foreach ($m in $p.modeOpen.PSObject.Properties) { Check "open $($m.Name) <= 40 ms" ($m.Value -le 40) "($($m.Value))" }
    Check 'hidden private working set <= 80 MB' ($p.hiddenPrivateWorkingSetMB -le 80) "($($p.hiddenPrivateWorkingSetMB))"
}

if ($failures.Count -gt 0) { Write-Host "`n$($failures.Count) failed" -ForegroundColor Red; exit 1 }
Write-Host "`nAll checks passed" -ForegroundColor Green

# Step 0 benchmark: the same measurement before and after every ported feature.
#   scripts\bench.ps1 -Replay <capture folder>          GPU time of one recorded frame (docs/replay.md), deterministic
#   scripts\bench.ps1 -Live [-Seconds 60]               real FPS of a running victory.exe via PresentMon (on PATH)
# Each run appends one row (date, commit, mode, median ms, fps, p95/1% low) to -Out.
param(
    [string]$Replay,
    [switch]$Live,
    [ValidateRange(1, 3600)][int]$Seconds = 60,
    [string]$PresentMon,
    [int]$Loops = 20,
    [ValidateSet('diag', 'release')][string]$Build = 'diag',
    [string]$Out = "$env:LOCALAPPDATA\VIctory\bench.csv",
    [string]$Label = ''
)
$ErrorActionPreference = 'Stop'
$root = Join-Path $PSScriptRoot '..'
$commit = (git -C $root rev-parse --short HEAD) + $(if (git -C $root status --porcelain) { '+dirty' } else { '' })

function Get-Pct([double[]]$v, [double]$p) { $s = $v | Sort-Object; $s[[math]::Min($s.Count - 1, [int][math]::Floor($p * $s.Count))] }

if ($Replay) {
    $victory = Join-Path $root "target\$Build\victory.exe"
    if (-not (Test-Path $victory)) { throw "No $victory (replay needs: cargo build --locked --profile diag -p victory --features diagnostics)" }
    $ErrorActionPreference = 'Continue'   # PS 5.1: the log's warnings on stderr must not stop the run
    $text = & $victory replay $Replay --loops $Loops 2>&1 | Out-String
    $ErrorActionPreference = 'Stop'
    $line = ($text -split "`n" | Where-Object { $_ -match 'loops, ms:' } | Select-Object -First 1)
    if (-not $line) { Write-Host $text; throw 'replay printed no frame times' }
    $ms = [double[]](($line -replace '.*loops, ms:', '').Trim() -split '\s+')
    $mode = 'replay'
} elseif ($Live) {
    $pm = if ($PresentMon) {
        (Resolve-Path -LiteralPath $PresentMon).ProviderPath
    } else {
        @((Get-Command PresentMon*.exe -ErrorAction SilentlyContinue).Source) + @((Get-ChildItem "$root\..\tools\PresentMon*.exe" -ErrorAction SilentlyContinue).FullName) | Where-Object { $_ } | Select-Object -First 1
    }
    if (-not $pm) { throw 'Supply -PresentMon, or put PresentMon on PATH.' }
    $games = @(Get-Process victory -ErrorAction SilentlyContinue)
    if ($games.Count -ne 1) { throw 'Start exactly one test runtime before recording.' }
    $csv = Join-Path $env:TEMP "victory-pm-$PID.csv"
    $ErrorActionPreference = 'Continue'   # PS 5.1: PresentMon's notes on stderr must not stop the run
    $pmOut = & $pm --process_id $games[0].Id --session_name "ClassyBench-$PID" --timed $Seconds --terminate_after_timed --no_console_stats --output_file $csv 2>&1 | Out-String
    $ErrorActionPreference = 'Stop'
    if (-not (Test-Path $csv)) { Write-Host $pmOut; throw 'PresentMon wrote no CSV (access denied? run as admin or join "Performance Log Users")' }
    $rows = Import-Csv $csv
    if (-not $rows) { throw 'PresentMon output contains no frames.' }
    $col = @('MsBetweenPresents', 'FrameTime') | Where-Object { $rows[0].PSObject.Properties.Name -contains $_ } | Select-Object -First 1
    if (-not $col) { throw 'PresentMon output has no present interval column.' }
    $ms = [double[]]($rows | ForEach-Object { [double]$_.$col } | Where-Object { $_ -gt 0 -and -not [double]::IsInfinity($_) })
    if (-not $ms) { throw 'PresentMon output contains no valid frame intervals.' }
    Remove-Item $csv
    $mode = 'live'
} else { throw 'give -Replay <capture> or -Live' }

$median = Get-Pct $ms 0.5; $p95 = Get-Pct $ms 0.95; $p99 = Get-Pct $ms 0.99
$avgFps = $ms.Count * 1000 / ($ms | Measure-Object -Sum).Sum
$row = [pscustomobject]@{
    date = (Get-Date -Format s); commit = $commit; label = $Label; mode = $mode; frames = $ms.Count
    median_ms = [math]::Round($median, 2); p95_ms = [math]::Round($p95, 2)
    avg_fps = [math]::Round($avgFps, 1); low1_fps = [math]::Round(1000 / $p99, 1)
}
New-Item -ItemType Directory -Force (Split-Path $Out) | Out-Null
$row | Export-Csv $Out -Append -NoTypeInformation
$row | Format-List | Out-String

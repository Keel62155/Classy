# SPDX-License-Identifier: GPL-3.0-or-later
<#
One-Hz health samples for matched manual routes. This does not measure per-frame
P99/1% lows or generated/displayed frame cadence; use a frame-event capture for those.
No unrelated process is closed. -StopOnPressure applies only to this test runtime.
#>
param(
    [ValidateRange(5,600)][int]$Seconds=60,
    [string]$InstallRoot=(Join-Path $PSScriptRoot '..'),
    [switch]$StopOnPressure
)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath($InstallRoot)
$runtime=Join-Path $root 'victory.exe'
$game=@(Get-Process victory -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $runtime })
if ($game.Count -ne 1) { throw 'Start exactly one game from this test installation first.' }
$game=$game[0]
$runtimeId=$game.Id
$records=[Collections.Generic.List[object]]::new()
$clock=[Diagnostics.Stopwatch]::StartNew()
$previousCpu=$game.TotalProcessorTime.TotalMilliseconds
$previousMs=0.0
try {
    while ($clock.Elapsed.TotalSeconds -lt $Seconds -and !$game.HasExited) {
        $game.Refresh()
        $now=$clock.Elapsed.TotalMilliseconds
        $cpu=$game.TotalProcessorTime.TotalMilliseconds
        $cpuPercent=if ($now -gt $previousMs) { 100*($cpu-$previousCpu)/($now-$previousMs)/[Environment]::ProcessorCount } else { 0 }
        $memory=Get-CimInstance Win32_PerfRawData_PerfProc_Process -Filter "IDProcess=$runtimeId"
        $system=Get-CimInstance Win32_PerfFormattedData_PerfOS_Memory
        $privateResident=if ($null -ne $memory.WorkingSetPrivate) { [math]::Round($memory.WorkingSetPrivate/1MB,1) } else { $null }
        $freeCommit=[math]::Round(($system.CommitLimit-$system.CommittedBytes)/1MB,1)
        $critical=$system.AvailableMBytes -lt 1536 -or $freeCommit -lt 2048
        $title=$game.MainWindowTitle
        $fps=if ($title -match '(\d+(?:\.\d+)?) fps') { [double]$Matches[1] } else { $null }
        $frameMs=if ($title -match '(\d+(?:\.\d+)?) ms/frame') { [double]$Matches[1] } else { $null }
        $records.Add([pscustomobject]@{
            ElapsedSeconds=[math]::Round($clock.Elapsed.TotalSeconds,3)
            RuntimeProcessId=$runtimeId
            TitleRealFps=$fps
            HeadlineFrameMs=$frameMs
            ProcessCpuPercent=[math]::Round($cpuPercent,1)
            PrivateCommitMiB=[math]::Round($game.PrivateMemorySize64/1MB,1)
            PrivateWorkingSetMiB=$privateResident
            TotalWorkingSetMiB=[math]::Round($game.WorkingSet64/1MB,1)
            AvailablePhysicalMiB=$system.AvailableMBytes
            AvailableCommitMiB=$freeCommit
            CriticalPressure=$critical
        })
        $previousCpu=$cpu
        $previousMs=$now
        if ($critical) {
            Write-Warning 'Memory pressure crossed the test threshold (1.5 GiB physical or 2 GiB commit headroom).'
            if ($StopOnPressure) {
                [void]$game.CloseMainWindow()
                if (!$game.WaitForExit(5000)) { $game.Kill() }
                break
            }
        }
        Start-Sleep -Seconds 1
    }
} finally {
    $out=Join-Path $root 'captures'
    New-Item -ItemType Directory -Force $out | Out-Null
    $file=Join-Path $out ('runtime-'+(Get-Date -Format 'yyyyMMdd-HHmmss')+'.csv')
    $records | Export-Csv -LiteralPath $file -NoTypeInformation -Encoding UTF8
    Write-Host "Saved $($records.Count) health samples: $file"
    Write-Host 'These one-second samples do not establish frame-time percentiles or FG output FPS.'
}

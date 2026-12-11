# SPDX-License-Identifier: GPL-3.0-or-later
# Periodic title-counter samples, NOT PresentMon frame events or P99/1% lows.
param([Parameter(Mandatory)][int]$GameProcessId,[Parameter(Mandatory)][string]$Output,[int]$Seconds=60)
$ErrorActionPreference='Stop'
$game=Get-Process -Id $GameProcessId
if($game.ProcessName -ne 'larp'){throw 'Expected the isolated LarpCity process'}
$samples=[Collections.Generic.List[object]]::new()
$startedUtc=[DateTime]::UtcNow
$timer=[Diagnostics.Stopwatch]::StartNew()
while($timer.Elapsed.TotalSeconds -lt $Seconds){
    if($game.HasExited){break}
    $game.Refresh()
    $caption=$game.MainWindowTitle
    $match=[regex]::Match($caption,'(?<fps>[\d.]+) fps (?<ms>[\d.]+) ms/frame (?<draws>[\d,]+) draws/frame')
    if(!$match.Success){throw 'No title-frame counter; do not substitute displayed FPS'}
    $os=Get-CimInstance Win32_OperatingSystem
    $samples.Add([pscustomobject]@{ElapsedSeconds=[math]::Round($timer.Elapsed.TotalSeconds,3);TitleFPS=[double]::Parse($match.Groups['fps'].Value,[Globalization.CultureInfo]::InvariantCulture);TitleFrameMs=[double]::Parse($match.Groups['ms'].Value,[Globalization.CultureInfo]::InvariantCulture);Draws=[int]$match.Groups['draws'].Value.Replace(',','');WorkingSetMiB=[math]::Round($game.WorkingSet64/1MB,1);PrivateCommitMiB=[math]::Round($game.PrivateMemorySize64/1MB,1);CPUSeconds=$game.TotalProcessorTime.TotalSeconds;FreePhysicalMiB=[math]::Round($os.FreePhysicalMemory/1024)})
    if($os.FreePhysicalMemory -lt 1572864){break} # Launcher owns the child-stop guard.
    Start-Sleep -Milliseconds 1000
}
$samples | Export-Csv -LiteralPath $Output -NoTypeInformation
[pscustomobject]@{StartUtc=$startedUtc.ToString('o');EndUtc=[DateTime]::UtcNow.ToString('o');Samples=$samples.Count;ElapsedSeconds=$timer.Elapsed.TotalSeconds;AveragePeriodicTitleFPS=($samples | Measure-Object TitleFPS -Average).Average;MinimumPeriodicTitleFPS=($samples | Measure-Object TitleFPS -Minimum).Minimum;MaximumPeriodicTitleFPS=($samples | Measure-Object TitleFPS -Maximum).Maximum;MeanWorkingSetMiB=($samples | Measure-Object WorkingSetMiB -Average).Average;MinimumFreePhysicalMiB=($samples | Measure-Object FreePhysicalMiB -Minimum).Minimum;P99='Unavailable: periodic counters are not frame-event timestamps';GeneratedFPS='Not measured';DisplayedFPS='Not measured'} | ConvertTo-Json | Set-Content -LiteralPath ($Output+'.summary.json') -Encoding utf8

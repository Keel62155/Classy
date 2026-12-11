# SPDX-License-Identifier: GPL-3.0-or-later
param(
    [string]$InstallRoot=(Join-Path $PSScriptRoot '..'),
    [ValidateSet('victory','larp')][string]$Runtime='victory',
    [ValidateRange(10,300)][int]$StartupWaitSeconds=180,
    [ValidateRange(30,1200)][int]$MaxRunSeconds=360
)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath($InstallRoot)
$expected=Join-Path $root ($Runtime+'.exe')
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class ClassyMemoryGuard {
    [StructLayout(LayoutKind.Sequential)]
    public class Status {
        public uint Length=64, Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile;
        public ulong TotalVirtual, AvailableVirtual, Extended;
    }
    [DllImport("kernel32.dll", SetLastError=true)]
    public static extern bool GlobalMemoryStatusEx([In,Out] Status status);
}
'@
$captures=Join-Path $root 'captures'
New-Item -ItemType Directory -Force $captures | Out-Null
$path=Join-Path $captures ('guard-'+(Get-Date -Format 'yyyyMMdd-HHmmss')+'.jsonl')
$writer=[IO.StreamWriter]::new($path,$false,[Text.UTF8Encoding]::new($false))
$writer.AutoFlush=$true
$waiting=[Diagnostics.Stopwatch]::StartNew()
$game=$null
try {
    Write-Host "Guard waiting for only $expected"
    while ($waiting.Elapsed.TotalSeconds -lt $StartupWaitSeconds) {
        $game=Get-Process $Runtime -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $expected } | Select-Object -First 1
        if ($game) { break }
        Start-Sleep -Milliseconds 500
    }
    if (!$game) { throw 'No test runtime started before the guard timeout.' }
    $run=[Diagnostics.Stopwatch]::StartNew()
    while (!$game.HasExited) {
        $game.Refresh()
        $memory=[ClassyMemoryGuard+Status]::new()
        if (![ClassyMemoryGuard]::GlobalMemoryStatusEx($memory)) { throw 'Could not read memory headroom.' }
        $physical=[math]::Round($memory.AvailablePhysical/1MB,1)
        $commit=[math]::Round($memory.AvailablePageFile/1MB,1)
        $reason=if ($physical -lt 1536) {'physical-headroom'} elseif ($commit -lt 2048) {'commit-headroom'} elseif ($run.Elapsed.TotalSeconds -ge $MaxRunSeconds) {'test-duration'} else {''}
        $row=[ordered]@{
            Time=(Get-Date -Format o); ElapsedSeconds=[math]::Round($run.Elapsed.TotalSeconds,3)
            RuntimeProcessId=$game.Id; AvailablePhysicalMiB=$physical; AvailableCommitMiB=$commit
            PrivateCommitMiB=[math]::Round($game.PrivateMemorySize64/1MB,1)
            TotalWorkingSetMiB=[math]::Round($game.WorkingSet64/1MB,1); StopReason=$reason
        }
        $writer.WriteLine(($row | ConvertTo-Json -Compress))
        if ($reason) {
            # Exact executable identity was checked above; the user's copied test
            # profile is disposable. Never close another installation or app.
            if (!$game.HasExited -and $game.Path -eq $expected) { Stop-Process -Id $game.Id -Force }
            Write-Warning "Stopped the isolated runtime: $reason (physical=$physical MiB; commit=$commit MiB)"
            break
        }
        Start-Sleep -Milliseconds 500
    }
} finally {
    $writer.Dispose()
    Write-Host "Memory-guard evidence: $path"
}

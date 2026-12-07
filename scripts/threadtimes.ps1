# Where the CPU goes in a running victory.exe: each thread's CPU time over a window, by thread name.
#   scripts\threadtimes.ps1 [-Seconds 20] [-Top 25]
# Reads Windows' own per-thread times (GetThreadTimes) and names (GetThreadDescription) from outside the
# process: nothing in the game or in Classy changes. Threads without a name are grouped as "(unnamed)".
param([int]$Seconds = 20, [int]$Top = 25)

Add-Type -Namespace TT -Name K -MemberDefinition @'
[DllImport("kernel32.dll")] public static extern System.IntPtr OpenThread(uint access, bool inherit, uint id);
[DllImport("kernel32.dll")] public static extern bool CloseHandle(System.IntPtr h);
[DllImport("kernel32.dll")] public static extern bool GetThreadTimes(System.IntPtr h, out long c, out long e, out long k, out long u);
[DllImport("kernel32.dll")] public static extern int GetThreadDescription(System.IntPtr h, out System.IntPtr desc);
[DllImport("kernel32.dll")] public static extern System.IntPtr LocalFree(System.IntPtr p);
'@

$p = Get-Process victory -ErrorAction SilentlyContinue | Sort-Object WorkingSet64 -Descending | Select-Object -First 1
if (-not $p) { Write-Host 'victory.exe is not running.'; exit 1 }

function Get-Sample {
    $s = @{}
    foreach ($t in (Get-Process -Id $p.Id).Threads) {
        $h = [TT.K]::OpenThread(0x1800, $false, [uint32]$t.Id)   # QUERY_LIMITED_INFORMATION | QUERY_INFORMATION
        if ($h -eq [IntPtr]::Zero) { continue }
        $c = 0L; $e = 0L; $k = 0L; $u = 0L; $name = '(unnamed)'
        if ([TT.K]::GetThreadTimes($h, [ref]$c, [ref]$e, [ref]$k, [ref]$u)) {
            $d = [IntPtr]::Zero
            if ([TT.K]::GetThreadDescription($h, [ref]$d) -ge 0 -and $d -ne [IntPtr]::Zero) {
                $n = [Runtime.InteropServices.Marshal]::PtrToStringUni($d); [void][TT.K]::LocalFree($d)
                if ($n) { $name = $n }
            }
            $s[$t.Id] = @{ Name = $name; Cpu = $k + $u }
        }
        [void][TT.K]::CloseHandle($h)
    }
    $s
}

$a = Get-Sample; $t0 = Get-Date; Start-Sleep $Seconds; $b = Get-Sample; $wall = ((Get-Date) - $t0).TotalSeconds
# Per thread: share of one core over the window (100 % = one core busy all the time).
$rows = foreach ($id in $b.Keys) {
    $before = if ($a.ContainsKey($id)) { $a[$id].Cpu } else { 0 }
    [pscustomobject]@{ Name = $b[$id].Name; Core = (($b[$id].Cpu - $before) / 1e7) / $wall * 100 }
}
$total = ($rows | Measure-Object Core -Sum).Sum
"victory.exe: {0:N0} % of one core in total ({1:N1} cores) over {2:N0} s, {3} threads" -f $total, ($total / 100), $wall, $rows.Count
""
"By name (threads of one name summed):"
$rows | Group-Object Name | ForEach-Object { [pscustomobject]@{ Name = $_.Name; Threads = $_.Count; 'Core %' = [math]::Round(($_.Group | Measure-Object Core -Sum).Sum, 1) } } |
    Sort-Object 'Core %' -Descending | Select-Object -First $Top | Format-Table -AutoSize

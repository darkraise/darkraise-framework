# Waits until no compiler of another session is working (Wait seconds at most; 0: does not look), then puts the calling
# process on the last eight logical processors at below-normal priority, and into a job of its own: at most Most processes at a
# time, and whatever is left of them ends with the caller. What the caller starts inherits all of it. Store is the folder that
# keeps job.cs compiled.
param([int]$Caller, [int]$Wait, [int]$Most, [string]$Store)
$names = 'VBCSCompiler', 'csc', 'ilc'
if ($Wait -gt 0) {
    $clock = [Diagnostics.Stopwatch]::StartNew(); $told = $false; $last = $null
    while ($true) {
        $running = @(Get-Process -Name $names -ErrorAction SilentlyContinue)
        if ($running.Count -eq 0) { break }
        $now = @{}; foreach ($p in $running) { try { $now[$p.Id] = $p.TotalProcessorTime.TotalSeconds } catch { $now[$p.Id] = 0 } }
        if ($null -ne $last) {
            # Quiet: less than a tenth of a processor since the last look, a second ago. A compiler that is new counts whole.
            $used = 0.0; foreach ($id in $now.Keys) { $used += $now[$id] - $(if ($last.ContainsKey($id)) { $last[$id] } else { 0 }) }
            if ($used -lt 0.1) { break }
            if (-not $told) { [Console]::Error.WriteLine("dq: a compiler of another session is working ($($running.Name -join ', ')), waiting for it"); $told = $true }
        }
        $last = $now
        if ($clock.Elapsed.TotalSeconds -ge $Wait) { exit 75 }
        Start-Sleep -Seconds 1
    }
}
try {
    $source = Join-Path $PSScriptRoot 'job.cs'
    $dll = Join-Path $Store "dq-job-$((Get-FileHash $source).Hash.Substring(0, 12)).dll"
    if (-not (Test-Path $dll)) { Add-Type -TypeDefinition (Get-Content -Raw $source) -OutputAssembly $dll -ErrorAction Stop }
    Add-Type -Path $dll -ErrorAction Stop
    [DqJob]::Hold($Caller, $Most)
    $me = Get-Process -Id $Caller
    $all = [Environment]::ProcessorCount
    if ($all -gt 8 -and $all -le 63) { $me.ProcessorAffinity = [IntPtr](0xFFL -shl ($all - 8)) }
    $me.PriorityClass = 'BelowNormal'
} catch { [Console]::Error.WriteLine("dq: no job object: $($_.Exception.Message)"); exit 76 }
exit 0

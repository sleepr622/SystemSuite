# Windows PowerShell 5.1. Console output only. No configuration changes.
param([ValidateRange(30,3600)][int]$Seconds = 60)
$ErrorActionPreference = 'Stop'
$apps = @(Get-Process -Name 'PerformanceStudio','PerformanceStudio-0.1.5-portable-win-x64' -ErrorAction SilentlyContinue)
if ($apps.Count -ne 1) { throw 'Open exactly one copy of Performance Studio first.' }
$app = $apps[0]
foreach ($mode in 'visible','minimized') {
    [void](Read-Host "Leave Performance Studio $mode, then press Enter here")
    Write-Host "Settling for 30 seconds, then measuring for $Seconds seconds. Leave the PC idle."
    Start-Sleep -Seconds 30
    $app.Refresh()
    $cpuStart = $app.TotalProcessorTime.TotalSeconds
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $privateSamples = @()
    $totalSamples = @()
    while ($timer.Elapsed.TotalSeconds -lt $Seconds) {
        Start-Sleep -Seconds 2
        $app.Refresh()
        if ($app.HasExited) { throw 'Performance Studio exited during the test.' }
        $totalSamples += $app.WorkingSet64 / 1048576.0
        try {
            $row = Get-CimInstance -ClassName Win32_PerfFormattedData_PerfProc_Process -Filter "IDProcess = $($app.Id)" -Property WorkingSetPrivate
            if ($null -ne $row.WorkingSetPrivate) { $privateSamples += $row.WorkingSetPrivate / 1048576.0 }
        } catch { Write-Verbose 'Private working set unavailable.' }
    }
    $app.Refresh()
    $delta = $app.TotalProcessorTime.TotalSeconds - $cpuStart
    $elapsed = $timer.Elapsed.TotalSeconds
    $privateMean = 'unmeasured'
    $early = $late = 'unmeasured'
    if ($privateSamples.Count -ge 10) {
        $early = [math]::Round(($privateSamples[0..4] | Measure-Object -Average).Average,2)
        $late = [math]::Round(($privateSamples[-5..-1] | Measure-Object -Average).Average,2)
    }
    if ($privateSamples.Count) { $privateMean = [math]::Round(($privateSamples | Measure-Object -Average).Average,2) }
    [pscustomobject]@{
        Mode = $mode
        Seconds = [math]::Round($elapsed,1)
        CPU_percent = [math]::Round(100 * $delta / $elapsed / [Environment]::ProcessorCount,3)
        Average_private_MiB = $privateMean
        First_five_private_MiB = $early
        Last_five_private_MiB = $late
        Average_total_MiB = [math]::Round(($totalSamples | Measure-Object -Average).Average,2)
        Private_samples = $privateSamples.Count
        Total_samples = $totalSamples.Count
    } | Format-List
}

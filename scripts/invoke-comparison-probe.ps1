param($Run)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/comparison-result.ps1"
$localWait = $Run.Dispatch.Elapsed.TotalSeconds
$scenario = $Run.Members -join ','
$language = $Run.Language
$runDir = $Run.Directory
foreach ($member in $Run.Members) {
    $record = Join-Path (Split-Path -Parent $runDir) "last-$member-$language.txt"
    # Windows can reject replacement of an open pointer. Never hold this lock while waiting or rendering.
    $access = [Threading.Mutex]::new($false, "Local\SeedlineComparisonResult-$member-$language")
    try {
        try { $null = $access.WaitOne() } catch [Threading.AbandonedMutexException] {}
        if ($Run.InputKey) {
            . "$PSScriptRoot/comparison-reuse.ps1"
            $prior = Find-ComparisonResult $Run $record
            if ($prior) {
                Write-Output "Reused passing checks for $scenario ($language). Screenshots and results in $prior"
                return
            }
            Start-ComparisonAttempt $Run $record
        } else {
            # Fresh attempts invalidate prior results even when reuse is off.
            [IO.File]::Delete($record)
        }
    } catch {
        foreach ($retry in $Run.Retries) { Write-Output "Rerun: $retry" }
        throw
    } finally {
        $access.ReleaseMutex()
        $access.Dispose()
    }
}
$start = $Run.Start
$log = Join-Path $runDir 'game.log'
$gameArgs = '--windowed --resolution 1280x720 --position 100,100 --audio-driver Dummy --force-steam=off'
$start.Arguments = "$gameArgs --log-file `"$log`""

function Invoke-RenderProbe([string[]]$Expected) {
    $desktop = [ComparisonDesktop]::new()
    $p = $null
    try {
        $p = $desktop.Start($start)
        Write-Output "Rendering $Scenario ($Language) on a private desktop in $runDir"
        $deadline = [DateTime]::UtcNow.AddMinutes(3)
        while (!$p.WaitForExit(1000)) {
            if ([DateTime]::UtcNow -gt $deadline) { throw "$Scenario ($Language) timed out. Inspect $log" }
        }
        $resultFile = Join-Path $runDir 'result.json'
        $logNote = if (Test-Path -LiteralPath $log -PathType Leaf) { "See $log" } else { 'No game.log was written.' }
        if (!(Test-Path -LiteralPath $resultFile)) {
            $exitCode = '{0} / 0x{0:X8}' -f $p.ExitCode
            $last = if (Test-Path -LiteralPath $log -PathType Leaf) { Get-Content -LiteralPath $log -Tail 1 }
            throw "$Scenario ($Language) exited without a result ($exitCode) on $($desktop.Name). Run directory: $runDir. $logNote $last"
        }
        $result = Get-Content -Raw -LiteralPath $resultFile | ConvertFrom-Json
        if ($p.ExitCode -ne 0 -or $result.status -ne 'passed') {
            $done = $result.completed.Count
            if ($Expected.Count -gt 1 -and $done -lt $Expected.Count -and $result.failedCase -ceq $Expected[$done]) {
                $Run.Retries = @($Run.Retries | Select-Object -Skip $done)
                $remaining = @($Expected | Select-Object -Skip ($done + 1))
                if ($remaining) { Write-Output "Not run ($Language): $($remaining -join ', ')" }
                throw "$($Expected[$done]) ($Language) failed (exit $($p.ExitCode)). $($result.error) $logNote"
            }
            throw "$Scenario ($Language) failed (exit $($p.ExitCode)). $($result.error) $logNote"
        }
        Assert-ComparisonResult $result $runDir $Expected $language
        if ($Expected.Count -gt 1) { Write-Output "$($result.completed[0].start) shared setup checks passed ($Language)." }
        foreach ($case in $result.completed) {
            $name = if ($Expected.Count -gt 1) { $case.scenario } else { $scenario }
            $count = if ($Expected.Count -gt 1) { $case.end - $case.start } else { $result.checks.Count }
            Write-Output "$count rendered UI checks passed for $name ($Language). Screenshots and results in $runDir"
        }
    } finally {
        if ($p -and !$p.HasExited) { $p.Kill(); $p.WaitForExit() }
        if ($p) { $p.Dispose() }
        $desktop.Dispose()
    }
}

# Share the two renderer slots across invocations and worktrees. A restart stays in its slot.
$slots = @([Threading.Mutex]::new($false, 'Local\SeedlineComparisonRenderer1'),
           [Threading.Mutex]::new($false, 'Local\SeedlineComparisonRenderer2'))
$slot = [Threading.WaitHandle]::WaitTimeout
$reported = $false
$wait = [Diagnostics.Stopwatch]::StartNew()
$execution = [Diagnostics.Stopwatch]::new()
try {
    while ($slot -eq [Threading.WaitHandle]::WaitTimeout) {
        try { $slot = [Threading.WaitHandle]::WaitAny($slots, 500) }
        catch [Threading.AbandonedMutexException] { $slot = $_.Exception.MutexIndex }
        if (!$reported -and $wait.Elapsed.TotalSeconds -ge 10 -and $slot -eq [Threading.WaitHandle]::WaitTimeout) {
            Write-Output "Still waiting for a renderer for $Scenario ($Language)."
            $reported = $true
        }
    }
    $wait.Stop()
    $execution.Start()
    if ($Scenario -eq 'live-partner-resume') {
        Invoke-RenderProbe 'live-partner-resume/save'
        Move-Item -LiteralPath (Join-Path $runDir 'result.json') -Destination (Join-Path $runDir 'before-restart.json')
        $log = Join-Path $runDir 'continue.log'
        $start.Arguments = "$gameArgs --log-file `"$log`""
        Invoke-RenderProbe 'live-partner-resume/continue'
    } else {
        Invoke-RenderProbe $Run.Members
    }
} catch {
    # The renderer can report a pass even when the exit code or requested cases disagree.
    Set-Content -LiteralPath "$runDir/launcher.failed" -Value $_.Exception.Message -ErrorAction Continue
    foreach ($retry in $Run.Retries) { Write-Output "Rerun: $retry" }
    throw
} finally {
    $execution.Stop()
    if ($slot -ne [Threading.WaitHandle]::WaitTimeout) { $slots[$slot].ReleaseMutex() }
    foreach ($mutex in $slots) { $mutex.Dispose() }
    Write-Output ('{0} ({1}) local queue {2:F2}s, renderer wait {3:F2}s, execution {4:F2}s.' -f
        $scenario, $language, $localWait, $wait.Elapsed.TotalSeconds, $execution.Elapsed.TotalSeconds)
}
if ($Run.InputKey) {
    try { Save-ComparisonResult $Run }
    catch { Write-Warning "Could not save reusable evidence for $scenario ($language). $($_.Exception.Message)" }
}

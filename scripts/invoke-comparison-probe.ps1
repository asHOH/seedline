param($Run)
$ErrorActionPreference = 'Stop'
$scenario = $Run.Scenario
$language = $Run.Language
$runDir = $Run.Directory
$start = $Run.Start
$log = Join-Path $runDir 'game.log'
$gameArgs = '--windowed --resolution 1280x720 --position 100,100 --audio-driver Dummy --force-steam=off'
$start.Arguments = "$gameArgs --log-file `"$log`""

function Invoke-RenderProbe {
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
        if ($p.ExitCode -ne 0 -or $result.status -ne 'passed') { throw "$Scenario ($Language) failed (exit $($p.ExitCode)). $($result.error) $logNote" }
        Write-Output "$($result.checks.Count) rendered UI checks passed. Screenshots and results in $runDir"
    } finally {
        if ($p -and !$p.HasExited) { $p.Kill(); $p.WaitForExit() }
        if ($p) { $p.Dispose() }
        $desktop.Dispose()
    }
}
Invoke-RenderProbe
if ($Scenario -eq 'live-partner-resume') {
    Move-Item -LiteralPath (Join-Path $runDir 'result.json') -Destination (Join-Path $runDir 'before-restart.json')
    $log = Join-Path $runDir 'continue.log'
    $start.Arguments = "$gameArgs --log-file `"$log`""
    Invoke-RenderProbe
}

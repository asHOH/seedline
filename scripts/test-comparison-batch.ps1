param([Parameter(Mandatory)][string]$GameDir)
$ErrorActionPreference = 'Stop'

# The routes pair passes shop checks but deliberately fails the potion probe's seed check.
# Even if the last check succeeds, a failed sibling must prevent the manual handoff.
$shopPassed = $false
$timed = @()
$retries = @()
$directories = @()
try {
    & "$PSScriptRoot/check-comparison-ui.ps1" -GameDir $GameDir -Parallel -KeepOpen -Language zhs `
        -Scenario potion-cards,decisions-shop -FixtureDir tests/inspection-histories/routes |
        ForEach-Object {
            if ($_ -match 'rendered UI checks passed for decisions-shop \(zhs\)') { $shopPassed = $true }
            if ($_ -match '^(\S+) \(zhs\) local queue .+s, renderer wait .+s, execution .+s\.$') { $timed += $Matches[1] }
            if ($_ -like 'Rerun: *') { $retries += $_ }
            if ($_ -match '^Rendering .+ on a private desktop in (.+)$') { $directories += $Matches[1] }
            if ($_ -match 'Manual inspection window ready') { throw 'Opened a window for a failed batch.' }
            $_
        }
} catch {
    if ($_.Exception.Message -notlike '*potion-cards (zhs) failed (exit 1)*potion-cards uses FLASK378*') { throw }
    if (!$shopPassed) { throw 'The successful shop check was lost when the potion check failed.' }
    if (($timed | Sort-Object) -join ',' -ne 'decisions-shop,potion-cards') { throw "Missing worker timing: $timed" }
    if ($retries.Count -ne 1 -or $retries[0] -notlike "* -Scenario 'potion-cards' -Language 'zhs' -FixtureDir 'tests/inspection-histories/routes'") {
        throw "Expected a retry for just the failed case without a handoff. Got $retries"
    }
    if ($directories.Count -ne 2) { throw "Expected two private hosts. Got $directories" }
    foreach ($dir in $directories) {
        if (Test-Path -LiteralPath (Join-Path $dir 'host')) { throw "Private host left in $dir" }
        foreach ($file in 'game.log', 'result.json', 'history-entry.png') {
            if (!(Test-Path -LiteralPath (Join-Path $dir $file))) { throw "Missing $file in $dir" }
        }
    }
    if (!(Test-Path -LiteralPath "$PSScriptRoot/../.cache/comparison-ui-host/data_sts2_windows_x86_64/sts2.dll")) {
        throw 'Cleanup removed the shared game runtime.'
    }
    Write-Output 'The launcher reported the failed probe, kept both sets of evidence, removed the hosts and skipped inspection.'
    return
}
throw 'A failed probe did not fail the batch.'

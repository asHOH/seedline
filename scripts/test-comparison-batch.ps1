param([Parameter(Mandatory)][string]$GameDir)
$ErrorActionPreference = 'Stop'

# The routes pair passes shop checks but deliberately fails the potion probe's seed check.
# Even if the last check succeeds, a failed sibling must prevent the manual handoff.
$shopPassed = $false
try {
    & "$PSScriptRoot/check-comparison-ui.ps1" -GameDir $GameDir -Parallel -KeepOpen -Language zhs `
        -Scenario potion-cards,decisions-shop -FixtureDir tests/inspection-histories/routes |
        ForEach-Object {
            if ($_ -match 'rendered UI checks passed for decisions-shop \(zhs\)') { $shopPassed = $true }
            if ($_ -match 'Manual inspection window ready') { throw 'Opened a window for a failed batch.' }
            $_
        }
} catch {
    if ($_.Exception.Message -notlike '*potion-cards (zhs) failed (exit 1)*potion-cards uses FLASK378*') { throw }
    if (!$shopPassed) { throw 'The successful shop check was lost when the potion check failed.' }
    Write-Output 'The launcher reported the failed probe, kept its sibling result and skipped inspection.'
    return
}
throw 'A failed probe did not fail the batch.'

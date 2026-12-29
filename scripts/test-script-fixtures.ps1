$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/script-fixtures.ps1"

# Use a private copy of a real test. An unexpected failure must retain its inputs and original error.
$fixture = New-ScriptFixture 'script-fixture'
trap { if ($fixture) { Write-Warning "Retained test fixture $fixture" }; break }
$scripts = New-Item -ItemType Directory -Path "$fixture/scripts"
Copy-Item -LiteralPath "$PSScriptRoot/script-fixtures.ps1", "$PSScriptRoot/test-release-package.ps1" -Destination $scripts
'throw "Simulated package failure"' | Set-Content -LiteralPath "$scripts/package-release.ps1"
try {
    & "$scripts/test-release-package.ps1" 3>&1 | ForEach-Object {
        if ($_ -is [Management.Automation.WarningRecord]) { $warning = $_.Message }
    }
    throw 'The failing test succeeded.'
} catch {
    if ($_.Exception.Message -ne 'Simulated package failure') { throw }
}
$failed = @(Get-ChildItem -LiteralPath "$fixture/.cache/release-package-tests" -Directory)
if ($failed.Count -ne 1 -or !$warning -or !$warning.Contains($failed[0].FullName) -or
    !(Test-Path -LiteralPath "$($failed[0].FullName)/src/Seedline/Seedline.json")) {
    throw 'The failing test did not retain and identify its fixture.'
}

# A second invocation must reject the first directory and a junction into it.
@'
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/script-fixtures.ps1"
$own = New-ScriptFixture 'release-package'
$other = $args[0]
try { Remove-ScriptFixture $other; throw 'Accepted a sibling fixture.' }
catch { if ($_.Exception.Message -notlike 'Not this test*') { throw } }
$link = New-Item -ItemType Junction -Path "$own/other" -Target $other
try {
    try { Remove-ScriptFixture $own; throw 'Accepted a nested junction.' }
    catch { if ($_.Exception.Message -notlike 'Linked entry in fixture*') { throw } }
} finally {
    Remove-Item -LiteralPath $link.FullName
}
Remove-ScriptFixture $own
if (Test-Path -LiteralPath $own) { throw 'Successful test left a fixture behind.' }
'@ | Set-Content -LiteralPath "$scripts/check-cleanup.ps1"
& "$scripts/check-cleanup.ps1" $failed[0].FullName
if (!(Test-Path -LiteralPath "$($failed[0].FullName)/src/Seedline/Seedline.json")) { throw 'Changed the sibling fixture.' }
Remove-ScriptFixture $fixture
Write-Output 'Script fixture cleanup preserved a failed test and refused redirected paths.'

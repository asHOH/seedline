$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/script-fixtures.ps1"
$fixture = New-ScriptFixture 'game-host'
trap { if ($fixture) { Write-Warning "Retained test fixture $fixture" }; break }
New-Item -ItemType Directory -Path "$fixture/scripts", "$fixture/first", "$fixture/second", "$fixture/prewarm" -Force | Out-Null
Copy-Item -LiteralPath "$PSScriptRoot/check-game.ps1" -Destination "$fixture/scripts"

# Stop at the first shared write. No game files or installed mods are needed.
@'
param($GameDir, $HostDir)
if ((Split-Path -Leaf $GameDir) -eq 'first') {
    Set-Content "$GameDir/entered" 'ready'
    while (!(Test-Path "$GameDir/release")) { Start-Sleep -Milliseconds 20 }
} elseif ((Split-Path -Leaf $GameDir) -eq 'second' -and !(Test-Path "$GameDir/../first/release")) {
    throw 'Host setup overlapped.'
}
throw 'Simulated copy failure.'
'@ | Set-Content "$fixture/scripts/copy-game-files.ps1"

$jobs = @()
try {
    # Prewarm has an independent host and must finish while the second standalone check waits.
    foreach ($name in 'first','second','prewarm') {
        $jobs += Start-ThreadJob -ArgumentList $fixture, $name -ScriptBlock {
            param($fixture, $name)
            try { & "$fixture/scripts/check-game.ps1" -GameDir "$fixture/$name" -Prewarm:($name -eq 'prewarm') }
            catch {
                if ($_.Exception.Message -ne 'Simulated copy failure.') { throw }
                'Reached host setup.'
            }
        }
        $deadline = [DateTime]::UtcNow.AddSeconds(10)
        while ($jobs[-1].State -in 'NotStarted','Running') {
            if ($name -eq 'first' -and (Test-Path "$fixture/first/entered")) { break }
            if ($name -eq 'second' -and $jobs[-1].Output -like 'Waiting for *') { break }
            if ([DateTime]::UtcNow -gt $deadline) { throw "$name check did not reach its expected state." }
            Start-Sleep -Milliseconds 20
        }
    }
    Set-Content "$fixture/first/release" 'ready'
    if (@($jobs | Wait-Job -Timeout 10).Count -ne 3) { throw 'Failed setup did not release its host.' }
    $output = @($jobs | Receive-Job -ErrorAction Stop)
    if (@($output -like 'Waiting for *').Count -ne 1 -or @($output -eq 'Reached host setup.').Count -ne 3) {
        throw "Only the second standalone check should wait. Got $output"
    }
} finally {
    $jobs | Remove-Job -Force
}
Remove-ScriptFixture $fixture

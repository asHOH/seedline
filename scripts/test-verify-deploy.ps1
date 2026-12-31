$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/script-fixtures.ps1"
$fixture = New-ScriptFixture 'verify-deploy'
trap { if ($fixture) { Write-Warning "Retained test fixture $fixture" }; break }
# Include both MSBuild property separators and a literal escape sequence.
New-Item -ItemType Directory -Path "$fixture/scripts", "$fixture/game%2C, path;test", "$fixture/artifacts/Seedline",
    "$fixture/src/Seedline/bin/Release/net9.0" -Force | Out-Null
Copy-Item -LiteralPath "$PSScriptRoot/verify.ps1" -Destination "$fixture/scripts/verify.ps1"
'Fresh assembly' | Set-Content -LiteralPath "$fixture/src/Seedline/bin/Release/net9.0/Seedline.dll"
'{}' | Set-Content -LiteralPath "$fixture/src/Seedline/Seedline.json"
# Run the real verifier with isolated dependencies, without building or deploying to a game.
foreach ($test in Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter 'test-*.ps1') {
    'if (Test-Path "$PSScriptRoot/../fast.signal") { throw "Fast verification ran $PSCommandPath" }' |
        Set-Content -LiteralPath "$fixture/scripts/$($test.Name)"
}
# Neither side can finish first by running serially. Restore/build failures leave the job waiting for cleanup.
@'
'started' | Set-Content -LiteralPath "$PSScriptRoot/../workshop-started.signal"
$deadline = [DateTime]::UtcNow.AddSeconds(10)
while (!(Test-Path -LiteralPath "$PSScriptRoot/../built.signal")) {
    if ([DateTime]::UtcNow -gt $deadline) { throw 'Workshop checks did not overlap the build.' }
    Start-Sleep -Milliseconds 10
}
if ((Get-Content -LiteralPath "$PSScriptRoot/../failure.txt") -eq 'workshop') {
    $pwsh = (Get-Process -Id $PID).Path
    & $pwsh -NoProfile -Command "[Console]::Error.WriteLine('Mock location'); [Console]::Error.WriteLine('Workshop failure details'); exit 1"
    if ($LASTEXITCODE) { throw 'Simulated Workshop failure' }
}
'done' | Set-Content -LiteralPath "$PSScriptRoot/../workshop-done.signal"
'Workshop checks passed.'
'@ | Set-Content -LiteralPath "$fixture/scripts/test-workshop-item.ps1"
@'
$failure = Get-Content -LiteralPath "$PSScriptRoot/failure.txt"
if ($args[0] -in 'restore', 'build') {
    $expected = Join-Path $PSScriptRoot 'game%2C, path;test' 'data_sts2_windows_x86_64'
    $managed = @($args -like '-p:GameManagedDir=*')
    if ($managed.Count -ne 1 -or $managed[0] -match '[,;]' -or
        [Uri]::UnescapeDataString($managed[0]) -ne "-p:GameManagedDir=$expected") {
        throw "Expected $($args[0]) to use the selected game's assemblies: $args"
    }
}
if ($args[0] -in 'build', 'run' -and $args -notcontains 'Release') { throw 'Expected Release configuration.' }
if ($args[0] -eq 'run' -and $args -notcontains 'tests/Seedline.Tests') { throw 'Expected foundation tests.' }
if ($failure -like 'fast*') {
    $args[0] | Add-Content -LiteralPath "$PSScriptRoot/fast.signal"
    $global:LASTEXITCODE = [int]($failure -eq "fast-$($args[0])")
    return
}
if ($args[0] -eq 'build' -and $failure -ne 'build') {
    $deadline = [DateTime]::UtcNow.AddSeconds(10)
    while (!(Test-Path -LiteralPath "$PSScriptRoot/workshop-started.signal")) {
        if ([DateTime]::UtcNow -gt $deadline) { throw 'Build did not overlap Workshop checks.' }
        Start-Sleep -Milliseconds 10
    }
    'built' | Set-Content -LiteralPath "$PSScriptRoot/built.signal"
}
if ($args[0] -eq 'run' -and !(Test-Path -LiteralPath "$PSScriptRoot/workshop-done.signal")) {
    throw 'Foundation tests started before Workshop checks passed.'
}
if ($args[0] -eq 'format') {
    if (!(Test-Path -LiteralPath "$PSScriptRoot/built.signal")) { throw 'Formatting started before build completed.' }
    'started' | Set-Content -LiteralPath "$PSScriptRoot/format-started.signal"
    $deadline = [DateTime]::UtcNow.AddSeconds(10)
    while (!(Test-Path -LiteralPath "$PSScriptRoot/standalone.signal")) {
        if ([DateTime]::UtcNow -gt $deadline) { throw 'Formatting did not overlap game checks.' }
        Start-Sleep -Milliseconds 10
    }
    'done' | Set-Content -LiteralPath "$PSScriptRoot/format-done.signal"
}
$global:LASTEXITCODE = if ($args[0] -eq $failure) { 1 } else { 0 }
'@ | Set-Content -LiteralPath "$fixture/dotnet.ps1"
@'
param([string]$GameDir, [string]$RitsuLibDir, [switch]$RitsuFirst, [switch]$Prewarm, [switch]$FloorReplay, [string]$DeactivationOrder, [string]$DeactivationMod)
$deadline = [DateTime]::UtcNow.AddSeconds(10)
if ($FloorReplay) {
    $own = 'floor-replay'
    Write-Output 'Running floor replay.'
} elseif (-not $DeactivationOrder) {
    $own, $other = if ($Prewarm) { 'prewarm', 'standalone' } else { 'standalone', 'prewarm' }
    'started' | Set-Content -LiteralPath "$PSScriptRoot/../$own.signal"
    while (!(Test-Path -LiteralPath "$PSScriptRoot/../$other.signal")) {
        if ([DateTime]::UtcNow -gt $deadline) { throw 'Standalone and prewarm checks did not overlap.' }
        Start-Sleep -Milliseconds 10
    }
}
while (!(Test-Path -LiteralPath "$PSScriptRoot/../format-started.signal")) {
    if ([DateTime]::UtcNow -gt $deadline) { throw 'Game checks did not overlap formatting.' }
    Start-Sleep -Milliseconds 10
}
$failure = Get-Content -LiteralPath "$PSScriptRoot/../failure.txt"
if ($failure -eq 'checks' -or (-not $DeactivationOrder -and $failure -eq $own)) {
    throw 'Simulated game check failure'
}
'@ | Set-Content -LiteralPath "$fixture/scripts/check-game.ps1"
@'
param([string]$GameDir)
$repo = Split-Path -Parent $PSScriptRoot
if (!(Test-Path -LiteralPath "$repo/format-done.signal")) { throw 'Deployment ran before formatting completed.' }
if ((Get-Content -Raw -LiteralPath "$repo/artifacts/Seedline/Seedline.dll").Trim() -ne 'Fresh assembly' -or
    (Get-Content -LiteralPath "$repo/artifacts/Seedline/Seedline.json") -ne '{}') {
    throw 'Deployment ran before packaging.'
}
if ((Get-Content -LiteralPath "$repo/failure.txt") -eq 'deploy') { throw 'Simulated deployment failure' }
$GameDir | Set-Content -LiteralPath "$repo/deployed.txt"
'@ | Set-Content -LiteralPath "$fixture/scripts/deploy.ps1"

# Keep verifier environment/location changes out of the caller with one child for all cases.
@'
param([string]$Fixture)
$ErrorActionPreference = 'Stop'
$originalLocation = Get-Location
$environment = @{}
foreach ($name in 'STS2_GAME_DIR', 'DOTNET_CLI_TELEMETRY_OPTOUT', 'DOTNET_SKIP_FIRST_TIME_EXPERIENCE', 'DOTNET_CLI_HOME', 'NUGET_PACKAGES') {
    $environment[$name] = [Environment]::GetEnvironmentVariable($name)
}
$cases = [ordered]@{
    fast = $null
    'fast-restore' = 'Restore failed.'
    'fast-build' = 'Build failed.'
    'fast-run' = 'Foundation tests failed.'
    'fast-deploy' = '-Fast cannot be combined with -Deploy or -RitsuLibDir.'
    'fast-ritsu' = '-Fast cannot be combined with -Deploy or -RitsuLibDir.'
    default = $null
    restore = 'Restore failed.'
    format = 'Formatting check failed.'
    build = 'Build failed.'
    workshop = 'Simulated Workshop failure'
    run = 'Foundation tests failed.'
    checks = 'Simulated game check failure'
    standalone = 'Simulated game check failure'
    'floor-replay' = 'Simulated game check failure'
    prewarm = 'Simulated game check failure'
    'deploy-failure' = 'Simulated deployment failure'
    deploy = $null
}
foreach ($case in $cases.Keys) {
    Set-Location $originalLocation
    foreach ($name in $environment.Keys) { [Environment]::SetEnvironmentVariable($name, $environment[$name]) }
    $env:GameManagedDir = Join-Path $Fixture 'unrelated build'
    $global:LASTEXITCODE = 0
    Get-ChildItem -LiteralPath $fixture -Filter '*.signal' -File | Remove-Item
    $failure = if ($case -eq 'deploy-failure') { 'deploy' } elseif ($case -in 'default', 'deploy') { 'none' } else { $case }
    $failure | Set-Content -LiteralPath "$fixture/failure.txt"
    'Stale assembly' | Set-Content -LiteralPath "$fixture/artifacts/Seedline/Seedline.dll"
    'Stale manifest' | Set-Content -LiteralPath "$fixture/artifacts/Seedline/Seedline.json"
    if (Test-Path -LiteralPath "$fixture/deployed.txt") { Remove-Item -LiteralPath "$fixture/deployed.txt" }
    $arguments = @{ GameDir = "$fixture/game%2C, path;test"; Dotnet = "$fixture/dotnet.ps1" }
    if ($case -like 'fast*') {
        $arguments.GameDir = 'game%2C, path;test'
        $arguments.Fast = $true
        New-Item -ItemType File -Path "$fixture/fast.signal" | Out-Null
        if ($case -eq 'fast-deploy') { $arguments.Deploy = $true }
        if ($case -eq 'fast-ritsu') { $arguments.RitsuLibDir = 'ritsu' }
    } elseif ($case -ne 'default') { $arguments.Deploy = $true }
    $failureMessage = $null
    $output = [Collections.Generic.List[string]]::new()
    try { & "$fixture/scripts/verify.ps1" @arguments | ForEach-Object { $output.Add($_) } }
    catch { $failureMessage = $_.Exception.Message }
    if (Get-Job) { throw "Background job was not cleaned up after $case" }
    if ($failureMessage -ne $cases[$case] -or ($null -eq $cases[$case] -and $LASTEXITCODE -ne 0)) {
        throw "Unexpected verifier result for ${case}: exit code $LASTEXITCODE, error $failureMessage"
    }
    if ($arguments.Fast) {
        $expected = switch ($case) {
            'fast-restore' { 'restore' }
            'fast-build' { 'restore,build' }
            'fast-deploy' { '' }
            'fast-ritsu' { '' }
            default { 'restore,build,run' }
        }
        if (((Get-Content -LiteralPath "$fixture/fast.signal") -join ',') -ne $expected -or
            (Get-ChildItem -LiteralPath $fixture -Filter '*.signal').Count -ne 1 -or
            (Get-Content -LiteralPath "$fixture/artifacts/Seedline/Seedline.dll") -ne 'Stale assembly' -or
            (Get-Content -LiteralPath "$fixture/artifacts/Seedline/Seedline.json") -ne 'Stale manifest') {
            throw "Unexpected steps or package changes for $case."
        }
    } elseif (!$failureMessage -and @($output -eq 'Workshop checks passed.').Count -ne 1) {
        throw 'Expected one Workshop check result in the verification output.'
    }
    if ($case -eq 'default' -and @($output -eq 'Running floor replay.').Count -ne 1) {
        throw 'Expected one floor replay check in full verification.'
    }
    if ($case -eq 'workshop' -and $output -notcontains 'Workshop failure details') { throw 'Lost child process diagnostics.' }
    if ($case -in 'workshop','floor-replay') {
        if ((Get-Content -Raw "$fixture/artifacts/Seedline/Seedline.dll").Trim() -ne 'Stale assembly') {
            throw "Packaged a build after $case checks failed."
        }
    }
    $deployed = Test-Path -LiteralPath "$fixture/deployed.txt"
    if ($deployed -ne ($case -eq 'deploy')) { throw "Unexpected deployment for $case" }
    if ($deployed -and (Get-Content -LiteralPath "$fixture/deployed.txt") -ne (Resolve-Path -LiteralPath $arguments.GameDir).Path) {
        throw 'Deployment received the wrong game directory.'
    }
}
Write-Output 'All 18 cases passed.'
'@ | Set-Content -LiteralPath "$fixture/run-cases.ps1"
$pwsh = (Get-Process -Id $PID).Path
$output = & $pwsh -NoProfile -File "$fixture/run-cases.ps1" -Fixture $fixture 2>&1 | Out-String
if ($LASTEXITCODE -or $output.Trim() -ne 'All 18 cases passed.') { throw "Verify/deploy checks failed: $output" }
Remove-ScriptFixture $fixture
Write-Output 'Verify/deploy checks passed (no game installation changed).'

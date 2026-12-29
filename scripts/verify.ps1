param(
    [Parameter(Mandatory = $true)][string]$GameDir,
    [string]$Dotnet = 'dotnet',
    [string]$RitsuLibDir,
    [switch]$Deploy,
    [switch]$Fast
)
$ErrorActionPreference = 'Stop'
if ($Fast -and ($Deploy -or $PSBoundParameters.ContainsKey('RitsuLibDir'))) {
    throw '-Fast cannot be combined with -Deploy or -RitsuLibDir.'
}
$repo = Split-Path -Parent $PSScriptRoot
Set-Location $repo
$env:STS2_GAME_DIR = (Resolve-Path -LiteralPath $GameDir).Path
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_CLI_HOME = Join-Path $repo '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $repo '.cache/nuget'

function Invoke-SolutionBuild {
    # Use the assemblies hashed by package-release.ps1 even if MSBuild inherits GameManagedDir.
    $managed = Join-Path $env:STS2_GAME_DIR 'data_sts2_windows_x86_64'
    # MSBuild parses commas and semicolons as property separators even within one argument.
    $property = '-p:GameManagedDir=' + $managed.Replace('%', '%25').Replace(',', '%2C').Replace(';', '%3B')
    & $Dotnet restore Seedline.slnx --nologo -m:1 $property
    if ($LASTEXITCODE) { throw 'Restore failed.' }
    & $Dotnet build Seedline.slnx -c Release --no-restore --nologo -m:1 $property
    if ($LASTEXITCODE) { throw 'Build failed.' }
}

function Invoke-FoundationTests {
    & $Dotnet run --project tests/Seedline.Tests -c Release --no-build -- -noLogo
    if ($LASTEXITCODE) { throw 'Foundation tests failed.' }
}

if ($Fast) {
    Invoke-SolutionBuild
    Invoke-FoundationTests
    Write-Output 'Fast checks passed. Package unchanged.'
    return
}

& (Join-Path $PSScriptRoot 'test-minimum-game-version.ps1')
# Workshop timeout tests run in a separate PowerShell process with a fake SDK and private files.
$workshopJob = Start-ThreadJob -ArgumentList $PSScriptRoot -ScriptBlock {
    param($scripts)
    $ErrorActionPreference = 'Stop'
    # Forward all child diagnostics. The wrapper throws on nonzero exit.
    & (Join-Path $scripts 'test-workshop-item.ps1') 2>&1
}
try {
    & (Join-Path $PSScriptRoot 'test-script-fixtures.ps1')
    & (Join-Path $PSScriptRoot 'test-release-package.ps1')
    & (Join-Path $PSScriptRoot 'test-workshop-package.ps1')
    & (Join-Path $PSScriptRoot 'test-workshop-descriptions.ps1')
    & (Join-Path $PSScriptRoot 'test-copy-game-files.ps1')
    & (Join-Path $PSScriptRoot 'test-game-host.ps1')
    & (Join-Path $PSScriptRoot 'test-comparison-desktop.ps1')
    & (Join-Path $PSScriptRoot 'test-comparison-fixtures.ps1')
    & (Join-Path $PSScriptRoot 'test-comparison-hosts.ps1')
    & (Join-Path $PSScriptRoot 'test-comparison-screenshots.ps1')
    & (Join-Path $PSScriptRoot 'test-comparison-reuse.ps1') -GameDir $env:STS2_GAME_DIR
    & (Join-Path $PSScriptRoot 'test-verify-deploy.ps1')

    Invoke-SolutionBuild
    $workshopJob | Receive-Job -Wait -ErrorAction Stop
}
finally {
    $workshopJob | Remove-Job -Force
}

$formatJob = Start-ThreadJob -ArgumentList $Dotnet, $repo -ScriptBlock {
    param($Dotnet, $repo)
    $ErrorActionPreference = 'Stop'
    Set-Location $repo
    & $Dotnet format Seedline.slnx --verify-no-changes --no-restore
    if ($LASTEXITCODE) { throw 'Formatting check failed.' }
}
$gameJobs = @()
$switchSave = Join-Path $repo ".cache/switch-$([guid]::NewGuid()).save"
try {
    Invoke-FoundationTests
    # Replay shares the standalone host. The deactivation cases below share another.
    foreach ($prewarm in $false, $true) {
        $gameJobs += Start-ThreadJob -ArgumentList $PSScriptRoot, $env:STS2_GAME_DIR, $prewarm -ScriptBlock {
            param($scripts, $gameDir, $prewarm)
            $ErrorActionPreference = 'Stop'
            $checkGame = Join-Path $scripts 'check-game.ps1'
            & $checkGame -GameDir $gameDir -Prewarm:$prewarm
            if (!$prewarm) { & $checkGame -GameDir $gameDir -FloorReplay }
        }
    }
    foreach ($mod in 'HextechRunes', 'CardAscension') {
        # With the incompatible fixture disabled, Seedline writes the run for the next unpatched process.
        foreach ($order in 'Disabled', 'Before', 'After') {
            $handoff = if ($mod -eq 'HextechRunes' -and $order -ne 'After') { $switchSave }
            & (Join-Path $PSScriptRoot 'check-game.ps1') -GameDir $env:STS2_GAME_DIR -DeactivationOrder $order -DeactivationMod $mod -SwitchSave $handoff
        }
    }
    $gameJobs | Receive-Job -Wait -ErrorAction Stop
    if ($RitsuLibDir) {
        & (Join-Path $PSScriptRoot 'check-game.ps1') -GameDir $env:STS2_GAME_DIR -RitsuLibDir $RitsuLibDir
        & (Join-Path $PSScriptRoot 'check-game.ps1') -GameDir $env:STS2_GAME_DIR -RitsuLibDir $RitsuLibDir -RitsuFirst
    }
    $formatJob | Receive-Job -Wait -ErrorAction Stop
}
finally {
    if (Test-Path -LiteralPath $switchSave) { Remove-Item -LiteralPath $switchSave }
    foreach ($job in $gameJobs + $formatJob) {
        $job | Stop-Job
        # ThreadJob can still report a nonterminal state after Stop-Job returns.
        $job | Remove-Job -Force
    }
}

$package = Join-Path $repo 'artifacts/Seedline'
New-Item -ItemType Directory -Path $package -Force | Out-Null
Copy-Item -LiteralPath 'src/Seedline/bin/Release/net9.0/Seedline.dll', 'src/Seedline/Seedline.json' -Destination $package
$unexpected = Get-ChildItem -LiteralPath $package -File | Where-Object Name -NotIn 'Seedline.dll', 'Seedline.json'
if ($unexpected) { throw 'Package contains unexpected files.' }
Write-Output "All checks passed. Package: $package"
if ($Deploy) {
    & (Join-Path $PSScriptRoot 'deploy.ps1') -GameDir $env:STS2_GAME_DIR
}

<#
.SYNOPSIS
Checks the current source against a matching macOS game build from Windows.
.EXAMPLE
./scripts/check-macos.ps1 -GameDir 'D:/Games/Slay the Spire 2' -MacApp 'D:/MacDepot/SlayTheSpire2.app'
.DESCRIPTION
Builds against both Mac reference sets and tests the Windows-built mod against the Intel Mac
game assembly in an isolated Windows host. This does not exercise native macOS startup or
change the mod's platform policy, version, or release package.
#>
param(
    [Parameter(Mandatory = $true)][string]$GameDir,
    [Parameter(Mandatory = $true)][string]$MacApp,
    [string]$Dotnet = 'dotnet'
)
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'This check uses the Windows game as its test host.' }
$repo = Split-Path -Parent $PSScriptRoot
$windows = (Resolve-Path -LiteralPath $GameDir).Path
$resources = Join-Path (Resolve-Path -LiteralPath $MacApp).Path 'Contents/Resources'
$winBuild = Get-Content -Raw -LiteralPath (Join-Path $windows 'release_info.json') | ConvertFrom-Json
$macBuild = Get-Content -Raw -LiteralPath (Join-Path $resources 'release_info.json') | ConvertFrom-Json
if (!$winBuild.version -or !$winBuild.commit -or $winBuild.version -cne $macBuild.version -or $winBuild.commit -cne $macBuild.commit) {
    throw "Game builds must match. Windows: $($winBuild.version)/$($winBuild.commit). macOS: $($macBuild.version)/$($macBuild.commit)."
}
Write-Output "Checking $($winBuild.version)/$($winBuild.commit)."
foreach ($arch in 'arm64', 'x86_64') {
    $managed = Join-Path $resources "data_sts2_macos_$arch"
    $artifacts = Join-Path $repo ".cache/mac-refs-$arch"
    & $Dotnet build "$repo/src/Seedline/Seedline.csproj" -c Release --nologo --artifacts-path $artifacts "-p:GameManagedDir=$managed"
    if ($LASTEXITCODE) { throw "Build against macOS $arch failed." }
}
$managed = Join-Path $windows 'data_sts2_windows_x86_64'
& $Dotnet build "$repo/tests/Seedline.Checks/Seedline.Checks.csproj" -c Release --nologo "-p:GameManagedDir=$managed"
if ($LASTEXITCODE) { throw 'Windows mod and checks build failed.' }
& "$PSScriptRoot/check-game.ps1" -GameDir $windows -IntelMacGameAssembly (Join-Path $resources 'data_sts2_macos_x86_64/sts2.dll')
Write-Output 'Managed compatibility checks passed on Windows. Native macOS startup remains untested.'

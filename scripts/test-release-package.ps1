$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/script-fixtures.ps1"
$fixture = New-ScriptFixture 'release-package'
trap { if ($fixture) { Write-Warning "Retained test fixture $fixture" }; break }
New-Item -ItemType Directory -Path "$fixture/scripts", "$fixture/src/Seedline" -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'package-release.ps1') -Destination "$fixture/scripts/package-release.ps1"
'{"version":"0.1.0"}' | Set-Content -LiteralPath "$fixture/src/Seedline/Seedline.json"
'<Project><PropertyGroup><Version>0.1.0</Version></PropertyGroup></Project>' | Set-Content -LiteralPath "$fixture/src/Seedline/Seedline.csproj"
'Test license' | Set-Content -LiteralPath "$fixture/LICENSE"
'// Original' | Set-Content -LiteralPath "$fixture/src/Seedline/Mod.cs"
$managed = New-Item -ItemType Directory -Path "$fixture/game path/data_sts2_windows_x86_64" -Force
'Game assembly' | Set-Content -LiteralPath "$managed/sts2.dll"
# Exercise packaging without a game installation or recursively running the real verifier.
@'
param([string]$GameDir, [string]$Dotnet, [string]$RitsuLibDir)
if ($GameDir -eq 'fail') { throw 'Simulated verification failure' }
$repo = Split-Path -Parent $PSScriptRoot
$PSBoundParameters | ConvertTo-Json | Set-Content -LiteralPath "$repo/arguments.json"
New-Item -ItemType Directory -Path "$repo/artifacts/Seedline" -Force | Out-Null
'Test assembly' | Set-Content -LiteralPath "$repo/artifacts/Seedline/Seedline.dll"
Copy-Item -LiteralPath "$repo/src/Seedline/Seedline.json" -Destination "$repo/artifacts/Seedline/Seedline.json"
'Must not ship' | Set-Content -LiteralPath "$repo/artifacts/Seedline/sts2.dll"
'Fixture verification passed.'
'@ | Set-Content -LiteralPath "$fixture/scripts/verify.ps1"

& "$fixture/scripts/package-release.ps1" -GameDir 'game path' -Dotnet 'SDK path' -RitsuLibDir 'Ritsu path' | Out-Null
$arguments = Get-Content -Raw -LiteralPath "$fixture/arguments.json" | ConvertFrom-Json
if ($arguments.GameDir -ne 'game path' -or $arguments.Dotnet -ne 'SDK path' -or $arguments.RitsuLibDir -ne 'Ritsu path') {
    throw 'Packaging did not forward verification arguments.'
}
$zipPath = "$fixture/artifacts/Seedline-0.1.0.zip"
$zip = [IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $names = @($zip.Entries.FullName | Sort-Object)
    if (($names -join ',') -ne 'Seedline/LICENSE,Seedline/Seedline.dll,Seedline/Seedline.json') {
        throw 'Release archive contains unexpected entries.'
    }
    foreach ($name in 'Seedline.dll', 'Seedline.json', 'LICENSE') {
        $sourcePath = if ($name -eq 'LICENSE') { "$fixture/$name" } else { "$fixture/artifacts/Seedline/$name" }
        $reader = [IO.StreamReader]::new($zip.GetEntry("Seedline/$name").Open())
        try {
            if ($reader.ReadToEnd() -ne (Get-Content -Raw -LiteralPath $sourcePath)) {
                throw "Archive content differs from validated package: $name"
            }
        }
        finally { $reader.Dispose() }
    }
}
finally { $zip.Dispose() }
$expectedHash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
if ((Get-Content -Raw -LiteralPath "$zipPath.sha256").Trim() -ne "$expectedHash  Seedline-0.1.0.zip") {
    throw 'Release checksum does not match the archive.'
}

$record = Get-Content -Raw -LiteralPath "$zipPath.build.json" | ConvertFrom-Json -AsHashtable
if ($record.version -ne '0.1.0' -or $record.archiveSha256 -cne $expectedHash -or
    $record.inputSha256['src/Seedline/Seedline.json'] -cne (Get-FileHash "$fixture/src/Seedline/Seedline.json").Hash -or
    $record.inputSha256['game/sts2.dll'] -cne (Get-FileHash "$managed/sts2.dll").Hash -or
    $record.inputSha256.LICENSE -cne (Get-FileHash "$fixture/LICENSE").Hash -or
    $record.verification[0] -cne 'Fixture verification passed.') {
    throw 'Build record does not match the verified release.'
}

function Assert-ReleaseRejected([string]$message) {
    try { & "$fixture/scripts/package-release.ps1" -GameDir 'game path' -CheckOnly | Out-Null }
    catch {
        if ($_.Exception.Message -notlike $message) { throw }
        return
    }
    throw "Expected the pre-tag check to fail: $message"
}

New-Item -ItemType Directory -Path "$fixture/docs/releases" -Force | Out-Null
'Updated notes' | Set-Content -LiteralPath "$fixture/docs/releases/0.1.0.md"
Remove-Item -LiteralPath "$fixture/arguments.json"
& "$fixture/scripts/package-release.ps1" -GameDir 'game path' -CheckOnly | Out-Null
if (Test-Path -LiteralPath "$fixture/arguments.json") { throw 'The pre-tag check reran verification.' }
'// Added' | Set-Content -LiteralPath "$fixture/src/Seedline/New.cs"
Assert-ReleaseRejected '*src/Seedline/New.cs*'
Remove-Item -LiteralPath "$fixture/src/Seedline/New.cs"
'// Same version, different code' | Set-Content -LiteralPath "$fixture/src/Seedline/Mod.cs"
Assert-ReleaseRejected '*src/Seedline/Mod.cs*'
Remove-Item -LiteralPath "$fixture/src/Seedline/Mod.cs"
Assert-ReleaseRejected '*src/Seedline/Mod.cs*'
'// Original' | Set-Content -LiteralPath "$fixture/src/Seedline/Mod.cs"
'New assembly' | Set-Content -LiteralPath "$managed/sts2.dll"
Assert-ReleaseRejected '*game/sts2.dll*'
'Game assembly' | Set-Content -LiteralPath "$managed/sts2.dll"
"$expectedHash  other.zip" | Set-Content -LiteralPath "$zipPath.sha256"
Assert-ReleaseRejected '*archive or checksum*'
'Replaced archive' | Set-Content -LiteralPath $zipPath
"$((Get-FileHash -LiteralPath $zipPath).Hash.ToLowerInvariant())  Seedline-0.1.0.zip" | Set-Content -LiteralPath "$zipPath.sha256"
Assert-ReleaseRejected '*archive or checksum*'

'{"version":"0.2.0"}' | Set-Content -LiteralPath "$fixture/src/Seedline/Seedline.json"
$rejected = $false
try { & "$fixture/scripts/package-release.ps1" -GameDir 'game path' | Out-Null }
catch {
    if ($_.Exception.Message -notlike '*same release version*') { throw }
    $rejected = $true
}
if (!$rejected) { throw 'Mismatched release versions were accepted.' }

'<Project><PropertyGroup><Version>0.2.0</Version></PropertyGroup></Project>' | Set-Content -LiteralPath "$fixture/src/Seedline/Seedline.csproj"
$rejected = $false
try { & "$fixture/scripts/package-release.ps1" -GameDir 'fail' | Out-Null }
catch {
    if ($_.Exception.Message -ne 'Simulated verification failure') { throw }
    $rejected = $true
}
if (!$rejected -or (Test-Path -LiteralPath "$fixture/artifacts/Seedline-0.2.0.zip") -or (Test-Path -LiteralPath "$fixture/artifacts/Seedline-0.2.0.zip.build.json")) {
    throw 'A failed verification produced a release archive.'
}
Remove-ScriptFixture $fixture
Write-Output 'Release packaging checks passed.'

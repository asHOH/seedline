param([Parameter(Mandatory)][string]$GameDir, [string]$FixtureDir = 'tests/comparison-prototype/histories', [string]$Scenario = 'standard', [switch]$KeepOpen, [string]$HostDir = '.cache/comparison-ui-host')
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$game = (Resolve-Path -LiteralPath $GameDir).Path
$hostDir = Join-Path $repo $HostDir
$runDir = Join-Path $repo ('.cache/comparison-ui-checks/' + [guid]::NewGuid().ToString('N'))
$project = Join-Path $repo 'tests/Seedline.ComparisonUi'
& dotnet build (Join-Path $project 'Seedline.ComparisonUi.csproj') -c Release --nologo -m:1 "-p:STS2_GAME_DIR=$game"
if ($LASTEXITCODE -ne 0) { throw 'Comparison UI build failed' }
& (Join-Path $PSScriptRoot 'copy-game-files.ps1') -GameDir $game -HostDir $hostDir
foreach ($name in 'Seedline', 'Seedline.Checks') {
    $modDir = Join-Path $hostDir "mods/$name"
    New-Item -ItemType Directory -Path $modDir -Force | Out-Null
    $source = if ($name -eq 'Seedline') { Join-Path $repo 'src/Seedline' } else { $project }
    Copy-Item -LiteralPath (Join-Path $source "bin/Release/net9.0/$name.dll"), (Join-Path $source "$name.json") -Destination $modDir -Force
}
$settingsDir = Join-Path $runDir 'SlayTheSpire2/default/1'
$historyDir = Join-Path $settingsDir 'modded/profile1/saves/history'
New-Item -ItemType Directory -Path $historyDir -Force | Out-Null
if ($Scenario -eq 'observations') {
    Copy-Item -LiteralPath (Join-Path $repo 'tests/comparison-prototype/observations/1796546499.run'), (Join-Path $repo 'tests/comparison-prototype/histories/1796503236.run') -Destination $historyDir
} else {
    Get-ChildItem -LiteralPath (Join-Path $repo $FixtureDir) -Filter '*.run' | Copy-Item -Destination $historyDir
}
@{
    schema_version = 8; volume_master = 0
    mod_settings = @{ mods_enabled = $true; mod_list = @('Seedline','Seedline.Checks' | ForEach-Object { @{id=$_;source=1;is_enabled=$true} }) }
    skip_intro_logo = $true; seen_ea_disclaimer = $true; language = 'eng'; limit_fps_in_background = $false
} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $settingsDir 'settings.save')
$start = [Diagnostics.ProcessStartInfo]::new()
$start.FileName = Join-Path $hostDir 'SlayTheSpire2.exe'
$start.WorkingDirectory = $hostDir
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Normal
$start.RedirectStandardOutput = !$KeepOpen
$start.RedirectStandardError = !$KeepOpen
$start.Environment['APPDATA'] = $runDir
$start.Environment['LOCALAPPDATA'] = $runDir
$start.Environment['COMPAT_ROOT'] = $runDir
$start.Environment['COMPARISON_SCENARIO'] = $Scenario
$start.Environment['COMPARISON_KEEP_OPEN'] = if ($KeepOpen) { '1' } else { '0' }
foreach ($a in '--windowed','--resolution','1280x720','--position','100,100','--audio-driver','Dummy','--force-steam=off','--log-file',(Join-Path $runDir 'game.log')) { $start.ArgumentList.Add($a) }
$p = [Diagnostics.Process]::Start($start)
if (!$KeepOpen) {
    $stdout = $p.StandardOutput.ReadToEndAsync()
    $stderr = $p.StandardError.ReadToEndAsync()
}
Write-Output "Rendering comparison in isolated profile $runDir"
$deadline = [DateTime]::UtcNow.AddMinutes(3)
while (!$p.WaitForExit(1000)) {
    if ($KeepOpen -and (Test-Path -LiteralPath (Join-Path $runDir 'result.json'))) { break }
    if ([DateTime]::UtcNow -gt $deadline) { $p.Kill(); $p.WaitForExit(); throw "UI checks timed out. Inspect $runDir" }
}
if (!$KeepOpen) { [IO.File]::WriteAllText((Join-Path $runDir 'stdout.log'), $stdout.GetAwaiter().GetResult()) }
if (!$KeepOpen) { [IO.File]::WriteAllText((Join-Path $runDir 'stderr.log'), $stderr.GetAwaiter().GetResult()) }
$result = Get-Content -Raw -LiteralPath (Join-Path $runDir 'result.json') | ConvertFrom-Json
if (($p.HasExited -and $p.ExitCode -ne 0) -or $result.status -ne 'passed') { throw "UI checks failed. $($result.error)" }
Write-Output "$($result.checks.Count) rendered UI checks passed. Screenshots and results in $runDir"
if ($KeepOpen) {
    if ($p.HasExited) { throw 'Manual inspection window closed before handoff' }
    Set-Content -LiteralPath (Join-Path $runDir 'game.pid') -Value $p.Id
    Write-Output "Comparison left open for manual inspection (PID $($p.Id))."
}

param([Parameter(Mandatory)][string]$GameDir, [string]$FixtureDir = 'tests/comparison-prototype/histories', [string]$Scenario = 'standard')
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$game = (Resolve-Path -LiteralPath $GameDir).Path
$hostDir = Join-Path $repo '.cache/comparison-ui-host'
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
Get-ChildItem -LiteralPath (Join-Path $repo $FixtureDir) -Filter '*.run' |
    Copy-Item -Destination $historyDir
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
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
$start.Environment['APPDATA'] = $runDir
$start.Environment['LOCALAPPDATA'] = $runDir
$start.Environment['COMPAT_ROOT'] = $runDir
$start.Environment['COMPARISON_SCENARIO'] = $Scenario
foreach ($a in '--windowed','--resolution','1280x720','--position','100,100','--audio-driver','Dummy','--force-steam=off','--log-file',(Join-Path $runDir 'game.log')) { $start.ArgumentList.Add($a) }
$p = [Diagnostics.Process]::Start($start)
$stdout = $p.StandardOutput.ReadToEndAsync()
$stderr = $p.StandardError.ReadToEndAsync()
Write-Output "Rendering comparison in isolated profile $runDir"
$deadline = [DateTime]::UtcNow.AddMinutes(3)
while (!$p.WaitForExit(1000)) {
    if ([DateTime]::UtcNow -gt $deadline) { $p.Kill(); $p.WaitForExit(); throw "UI checks timed out. Inspect $runDir" }
}
[IO.File]::WriteAllText((Join-Path $runDir 'stdout.log'), $stdout.GetAwaiter().GetResult())
[IO.File]::WriteAllText((Join-Path $runDir 'stderr.log'), $stderr.GetAwaiter().GetResult())
$result = Get-Content -Raw -LiteralPath (Join-Path $runDir 'result.json') | ConvertFrom-Json
if ($p.ExitCode -ne 0 -or $result.status -ne 'passed') { throw "UI checks failed. $($result.error)" }
Write-Output "$($result.checks.Count) rendered UI checks passed. Screenshots and results in $runDir"

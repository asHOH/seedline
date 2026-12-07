param([Parameter(Mandatory)][string]$GameDir, [string]$FixtureDir = 'tests/comparison-fixtures/histories', [string]$Scenario = 'standard', [switch]$KeepOpen, [string]$HostDir = '.cache/comparison-ui-host', [ValidateSet('eng','zhs','zht')][string]$Language = 'eng')
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$game = (Resolve-Path -LiteralPath $GameDir).Path
$runtime = Join-Path $repo $HostDir
$runDir = Join-Path $repo ('.cache/comparison-ui-checks/' + [guid]::NewGuid().ToString('N'))
$project = Join-Path $repo 'tests/Seedline.ComparisonUi'
& dotnet build (Join-Path $project 'Seedline.ComparisonUi.csproj') -c Release --nologo -m:1 "-p:STS2_GAME_DIR=$game"
if ($LASTEXITCODE -ne 0) { throw 'Comparison UI build failed' }
& (Join-Path $PSScriptRoot 'copy-game-files.ps1') -GameDir $game -HostDir $runtime
# An open inspection window locks its mod DLLs. Share the cached game files, not the mods.
$hostDir = Join-Path $runDir 'host'
New-Item -ItemType Directory -Path $hostDir -Force | Out-Null
foreach ($file in Get-ChildItem -LiteralPath $runtime -File | Where-Object { $_.Extension -in '.dll', '.pck' -or $_.Name -in 'SlayTheSpire2.exe', 'release_info.json' }) {
    New-Item -ItemType HardLink -Path (Join-Path $hostDir $file.Name) -Target $file.FullName | Out-Null
}
$managed = 'data_sts2_windows_x86_64'
New-Item -ItemType Junction -Path (Join-Path $hostDir $managed) -Target (Join-Path $runtime $managed) | Out-Null
foreach ($name in 'Seedline', 'Seedline.Checks') {
    $modDir = Join-Path $hostDir "mods/$name"
    New-Item -ItemType Directory -Path $modDir -Force | Out-Null
    $source = if ($name -eq 'Seedline') { Join-Path $repo 'src/Seedline' } else { $project }
    Copy-Item -LiteralPath (Join-Path $source "bin/Release/net9.0/$name.dll"), (Join-Path $source "$name.json") -Destination $modDir -Force
}
$settingsDir = Join-Path $runDir 'SlayTheSpire2/default/1'
$historyDir = Join-Path $settingsDir 'modded/profile1/saves/history'
New-Item -ItemType Directory -Path $historyDir -Force | Out-Null
if ($Scenario -in 'solo-only', 'solo-unmatched') {
    Copy-Item -LiteralPath (Join-Path $repo 'tests/comparison-fixtures/counter-pair/histories/1796623212.run') -Destination $historyDir
    if ($Scenario -eq 'solo-unmatched') {
        Copy-Item -LiteralPath (Join-Path $repo 'tests/comparison-fixtures/histories/1796503236.run') -Destination $historyDir
    }
} elseif ($Scenario -eq 'live-map-act2') {
    Copy-Item -Path (Join-Path $repo 'tests/comparison-fixtures/millisecond-replay/histories/*.run') -Destination $historyDir
} elseif ($Scenario -in 'boots-branch', 'live-map') {
    Copy-Item -LiteralPath (Join-Path $repo 'tests/comparison-fixtures/millisecond-replay/histories/1796580527.run'), (Join-Path $repo 'tests/comparison-fixtures/boots-branch/1796588684.run') -Destination $historyDir
} elseif ($Scenario -in 'observations', 'build-warning') {
    Copy-Item -LiteralPath (Join-Path $repo 'tests/comparison-fixtures/observations/1796546499.run'), (Join-Path $repo 'tests/comparison-fixtures/histories/1796503236.run') -Destination $historyDir
    if ($Scenario -eq 'build-warning') {
        $path = Join-Path $historyDir '1796503236.run'
        $older = Get-Content -Raw -LiteralPath $path | ConvertFrom-Json -AsHashtable
        $older.seedline_comparison.complete = $false
        $older | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath $path
    }
} else {
    Get-ChildItem -LiteralPath (Join-Path $repo $FixtureDir) -Filter '*.run' | Copy-Item -Destination $historyDir
}
if ($Scenario -in 'large-profile', 'live-no-match', 'live-unseeded') {
    $sample = Get-Content -Raw -LiteralPath (Join-Path $historyDir '1796503236.run') | ConvertFrom-Json -AsHashtable
    $sample.Remove('seedline')
    $sample.Remove('seedline_comparison')
    # One newer vanilla history and 97 older ones surround the two eligible fixtures.
    $stamps = if ($Scenario -eq 'large-profile') { @(1796503237) + (1796502935..1796503031) } else { 1796503237..1796503334 }
    foreach ($stamp in $stamps) {
        $sample.start_time = $stamp
        $sample | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath (Join-Path $historyDir "$stamp.run")
    }
}
if ($Scenario -eq 'boots-compass') {
    Copy-Item -LiteralPath (Join-Path $repo 'tests/comparison-fixtures/boots-compass/alternate/1796563355.run') -Destination $historyDir
}
@{
    schema_version = 8; volume_master = 0; fullscreen = $false; window_size = @{ X = 2560; Y = 1440 }
    mod_settings = @{ mods_enabled = $true; mod_list = @('Seedline','Seedline.Checks' | ForEach-Object { @{id=$_;source=1;is_enabled=$true} }) }
    skip_intro_logo = $true; seen_ea_disclaimer = $true; language = $Language; limit_fps_in_background = $false
} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $settingsDir 'settings.save')
$start = [Diagnostics.ProcessStartInfo]::new()
$start.FileName = Join-Path $hostDir 'SlayTheSpire2.exe'
$start.WorkingDirectory = $hostDir
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.Environment['APPDATA'] = $runDir
$start.Environment['LOCALAPPDATA'] = $runDir
$start.Environment['COMPAT_ROOT'] = $runDir
$start.Environment['COMPARISON_SCENARIO'] = $Scenario
$start.Environment['COMPARISON_KEEP_OPEN'] = if ($KeepOpen) { '1' } else { '0' }
$start.Environment['COMPARISON_INSPECT'] = '0'
$log = Join-Path $runDir 'game.log'
$gameArgs = '--windowed --resolution 1280x720 --position 100,100 --audio-driver Dummy --force-steam=off'
$start.Arguments = "$gameArgs --log-file `"$log`""

if (-not ('ComparisonDesktop' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'ComparisonDesktop.cs') }
$desktop = [ComparisonDesktop]::new()
$p = $null
try {
    $p = $desktop.Start($start)
    Write-Output "Rendering comparison on a private desktop in $runDir"
    $deadline = [DateTime]::UtcNow.AddMinutes(3)
    while (!$p.WaitForExit(1000)) {
        if ([DateTime]::UtcNow -gt $deadline) { throw "UI checks timed out. Inspect $log" }
    }
    $resultFile = Join-Path $runDir 'result.json'
    $logNote = if (Test-Path -LiteralPath $log -PathType Leaf) { "See $log" } else { 'No game.log was written.' }
    if (!(Test-Path -LiteralPath $resultFile)) {
        $exitCode = '{0} / 0x{0:X8}' -f $p.ExitCode
        throw "Renderer exited ($exitCode) without result.json. Requested desktop: $($desktop.Name). Run directory: $runDir. $logNote"
    }
    $result = Get-Content -Raw -LiteralPath $resultFile | ConvertFrom-Json
    if ($p.ExitCode -ne 0 -or $result.status -ne 'passed') { throw "UI checks failed (exit $($p.ExitCode)). $($result.error) $logNote" }
    Write-Output "$($result.checks.Count) rendered UI checks passed. Screenshots and results in $runDir"
} finally {
    if ($p -and !$p.HasExited) { $p.Kill(); $p.WaitForExit() }
    if ($p) { $p.Dispose() }
    $desktop.Dispose()
}

if ($KeepOpen) {
    # Keep the reproducible check pair selected, but make all recorded runs on its seed available for inspection.
    $fixtures = @(Get-ChildItem -LiteralPath $historyDir -Filter '*.run' -File | Sort-Object Name -Descending)
    $start.Environment['COMPARISON_FIXTURES'] = $fixtures.Name -join ','
    $seeds = @($fixtures | ForEach-Object { (Get-Content -Raw -LiteralPath $_.FullName | ConvertFrom-Json).seed })
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $repo 'tests/comparison-fixtures') -Recurse -Filter '*.run' -File) {
        if (!(Test-Path -LiteralPath (Join-Path $historyDir $file.Name)) -and
            (Get-Content -Raw -LiteralPath $file.FullName | ConvertFrom-Json).seed -cin $seeds) {
            Copy-Item -LiteralPath $file.FullName -Destination $historyDir
        }
    }
    # A PID can be reused. Only replace an inspection running from its own recorded host.
    $checksDir = Split-Path -Parent $runDir
    foreach ($record in Get-ChildItem -Path (Join-Path $checksDir '*/game.pid') -File) {
        $old = Get-Process -Id ([int](Get-Content -Raw -LiteralPath $record.FullName)) -ErrorAction SilentlyContinue
        if ($old -and $old.Path -eq [IO.Path]::Combine($record.DirectoryName, 'host', 'SlayTheSpire2.exe')) {
            $old.Kill()
            $old.WaitForExit()
            Write-Output "Closed previous inspection (PID $($old.Id))."
        }
    }
    $settings = Join-Path $settingsDir 'settings.save'
    $manual = Get-Content -Raw -LiteralPath $settings | ConvertFrom-Json -AsHashtable
    # The private renderer can save a client origin of (0, 0), leaving the title bar offscreen.
    $manual.target_display = -1
    $manual.window_position = @{ X = -1; Y = -1 }
    $manual.window_size = @{ X = 1280; Y = 720 }
    $manual.limit_fps_in_background = $true
    $manual | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $settings
    $start.Environment['COMPARISON_INSPECT'] = '1'
    $log = Join-Path $runDir 'inspection.log'
    $start.Arguments = "$gameArgs --log-file `"$log`""
    $p = [Diagnostics.Process]::Start($start)
    $deadline = [DateTime]::UtcNow.AddMinutes(1)
    while (!(Test-Path -LiteralPath (Join-Path $runDir 'inspection.ready'))) {
        if ($p.WaitForExit(250)) { throw "Inspection window exited before opening the comparison. See $log" }
        if ([DateTime]::UtcNow -gt $deadline) { $p.Kill(); throw "Inspection window timed out. See $log" }
    }
    Set-Content -LiteralPath (Join-Path $runDir 'game.pid') -Value $p.Id
    $frameRate = Get-Content -Raw -LiteralPath (Join-Path $runDir 'inspection.ready')
    Write-Output "Comparison left open for manual inspection (PID $($p.Id)). $frameRate"
}

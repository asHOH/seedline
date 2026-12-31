param(
    [Parameter(Mandatory = $true)][string]$GameDir,
    [string]$RitsuLibDir,
    [switch]$RitsuFirst,
    [string]$RewindDir,
    [switch]$RewindFirst,
    [string]$AutoAnthonyDir,
    [switch]$AutoAnthonyFirst,
    [switch]$Prewarm,
    [switch]$FloorReplay,
    [ValidateSet('Before', 'After', 'Disabled')][string]$DeactivationOrder,
    [ValidateSet('HextechRunes', 'CardAscension')][string]$DeactivationMod = 'HextechRunes',
    [string]$DeactivationModDir,
    [string]$SwitchSave,
    [string[]]$DependencyDirs = @(),
    [string]$IntelMacGameAssembly,
    [string]$ForeseerDir,
    [string]$ForeseerWorkshopDir,
    [switch]$ForeseerAbsent,
    [string]$ForeseerLegacyDir,
    [switch]$ForeseerFirst,
    [switch]$ForeseerBaseline,
    [switch]$ForeseerUi
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$game = (Resolve-Path -LiteralPath $GameDir).Path
$foreseerSmoke = if ($ForeseerAbsent) { 'absent' } elseif ($ForeseerLegacyDir) { 'legacy' } else { '' }
if (($ForeseerFirst -or $ForeseerBaseline -or $ForeseerUi -or $ForeseerWorkshopDir -or $foreseerSmoke) -and !$ForeseerDir) { throw 'Foreseer options require -ForeseerDir.' }
if (($foreseerSmoke -and ($ForeseerBaseline -or $ForeseerUi -or $ForeseerWorkshopDir)) -or ($ForeseerAbsent -and ($ForeseerFirst -or $ForeseerLegacyDir))) {
    throw 'Run each Foreseer startup check separately.'
}
if ($ForeseerUi -and $ForeseerBaseline) { throw 'The UI checks require the Foreseer providers.' }
if ($ForeseerDir) {
    if (!$RitsuLibDir -or $RitsuFirst -or $RewindDir -or $AutoAnthonyDir -or $Prewarm -or $DeactivationOrder -or $IntelMacGameAssembly -or $DependencyDirs) {
        throw 'Foreseer checks require -RitsuLibDir and run separately from other suites. Use -ForeseerFirst to switch load order.'
    }
    $ForeseerDir = (Resolve-Path -LiteralPath $ForeseerDir).Path
    $runtime = $ForeseerWorkshopDir ? $ForeseerWorkshopDir : ($ForeseerLegacyDir ? $ForeseerLegacyDir : $ForeseerDir)
    $resources = $ForeseerWorkshopDir ? 'mod-variants.manifest' : 'RandomForeseer.pck'
    foreach ($file in 'RandomForeseer.json', 'RandomForeseer.dll', $resources) {
        if (!(Test-Path -LiteralPath (Join-Path $runtime $file) -PathType Leaf)) { throw "Missing $runtime/$file" }
    }
    $RitsuFirst = $ForeseerFirst
}
$suite = if ($ForeseerDir) { 'foreseer' } elseif ($AutoAnthonyDir) { 'autoanthony' } elseif ($RewindDir) { 'rewind' } elseif ($IntelMacGameAssembly) { 'mac-intel' } elseif ($DeactivationOrder) { 'deactivation' } elseif ($RitsuLibDir) { 'ritsu' } elseif ($Prewarm) { 'prewarm' } else { 'standalone' }
if ($FloorReplay -and $suite -ne 'standalone') { throw 'Run -FloorReplay separately from other game checks.' }
$hostDir = Join-Path $repo ".cache/$suite-host"
$runDir = Join-Path $repo (".cache/$suite-checks/" + [guid]::NewGuid().ToString())
New-Item -ItemType Directory -Path $runDir -Force | Out-Null
$settingsDir = Join-Path $runDir 'SlayTheSpire2/default/1'
New-Item -ItemType Directory -Path $settingsDir -Force | Out-Null
$modOrder = if ($RitsuFirst) { @('STS2-RitsuLib', 'Seedline', 'Seedline.Checks') } else { @('Seedline', 'STS2-RitsuLib', 'Seedline.Checks') }
if ($ForeseerDir -and !$ForeseerAbsent) {
    $modOrder = if ($ForeseerFirst) { @('STS2-RitsuLib', 'RandomForeseer', 'Seedline', 'Seedline.Checks') } else { @('Seedline', 'STS2-RitsuLib', 'RandomForeseer', 'Seedline.Checks') }
}
if ($DeactivationOrder) {
    $modOrder = if ($DeactivationOrder -eq 'Before') { @($DeactivationMod, 'Seedline', 'Seedline.Checks') } else { @('Seedline', $DeactivationMod, 'Seedline.Checks') }
}
if ($AutoAnthonyDir) {
    $modOrder = if ($AutoAnthonyFirst) { @('AutoAnthony', 'Seedline', 'Seedline.Checks') } else { @('Seedline', 'AutoAnthony', 'Seedline.Checks') }
}
if ($RewindDir) {
    $modOrder = @($modOrder | ForEach-Object {
        if ($_ -eq 'Seedline' -and $RewindFirst) { 'Rewind' }
        $_
        if ($_ -eq 'Seedline' -and !$RewindFirst) { 'Rewind' }
    })
}
$modOrder = @($DependencyDirs | ForEach-Object {
    Get-ChildItem -LiteralPath $_ -Filter '*.json' | ForEach-Object { (Get-Content -Raw -LiteralPath $_.FullName | ConvertFrom-Json).id } | Where-Object { $_ }
}) + $modOrder
if ($Prewarm) { $modOrder = @('Seedline.Prewarm') + $modOrder }
$settings = @{
    schema_version = 8
    volume_master = 0
    mod_settings = @{ mods_enabled = $true; mod_list = @($modOrder | ForEach-Object { @{ id = $_; source = 1; is_enabled = !($_ -eq $DeactivationMod -and $DeactivationOrder -eq 'Disabled') } }) }
    skip_intro_logo = $true
    seen_ea_disclaimer = $true
    language = 'eng'
}
if ($ForeseerUi) {
    $settings.fullscreen = $false
    $settings.language = 'zhs'
    $settings.limit_fps_in_background = $false
    $settings.window_size = @{ X = 1600; Y = 900 }
}
$settings | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $settingsDir 'settings.save') -Encoding utf8

# Only one process may refresh or use a given suite's cached runtime and mods.
# Keep the lock file in place. Closing its handle releases ownership, even after a crash.
$deadline = [DateTime]::UtcNow.AddMinutes(4)
$lease = $null
$waiting = $false
while (!$lease) {
    try {
        $lease = [IO.File]::Open("$hostDir.lock", 'OpenOrCreate', 'ReadWrite', 'None')
    } catch [IO.IOException] {
        if (($_.Exception.HResult -band 0xffff) -ne 32) { throw } # Windows sharing violation
        if ([DateTime]::UtcNow -ge $deadline) { throw "Timed out waiting for $hostDir." }
        if (!$waiting) {
            Write-Output "Waiting for $hostDir."
            $waiting = $true
        }
        Start-Sleep -Milliseconds 200
    }
}
try {
    # Keep the installed game and its saves outside the test host.
    if ($game -ne $hostDir) {
        $hostDir = & "$PSScriptRoot/copy-game-files.ps1" -GameDir $game -HostDir $hostDir -RuntimeCache "$repo/.cache/game-runtime"
    }
    if ($IntelMacGameAssembly) {
        Copy-Item -LiteralPath $IntelMacGameAssembly -Destination (Join-Path $hostDir 'data_sts2_windows_x86_64/sts2.dll') -Force
    }
    if ($ForeseerDir) {
        # Keep the optional API reference out of ordinary builds, including their intermediate files.
        $build = Join-Path $repo '.cache/foreseer-build'
        $managed = Join-Path $hostDir 'data_sts2_windows_x86_64'
        dotnet build "$repo/tests/Seedline.Checks" -c Release --artifacts-path $build "-p:GameManagedDir=$managed" "-p:ForeseerDir=$ForeseerDir" "-p:ForeseerSmoke=$foreseerSmoke"
        if ($LASTEXITCODE -ne 0) { throw 'Foreseer check build failed.' }
    }
    # Rebuild the isolated host's mod set so previous installations cannot load alongside this build.
    $hostMods = Join-Path $hostDir 'mods'
    if (Test-Path -LiteralPath $hostMods) { Remove-Item -LiteralPath $hostMods -Recurse -Force }
    $testMods = @('Seedline', 'Seedline.Checks')
    if ($Prewarm) { $testMods += 'Seedline.Prewarm' }
    foreach ($name in $testMods) {
        $modDir = Join-Path $hostDir "mods/$name"
        New-Item -ItemType Directory -Path $modDir -Force | Out-Null
        $sourceDir = if ($name -eq 'Seedline') { 'src/Seedline' } else { "tests/$name" }
        $dll = if ($ForeseerDir) { "$build/bin/$name/release/$name.dll" } else { "$repo/$sourceDir/bin/Release/net9.0/$name.dll" }
        Copy-Item -LiteralPath $dll, (Join-Path $repo "$sourceDir/$name.json") -Destination $modDir -Force
    }

    if ($ForeseerDir -and !$ForeseerAbsent) {
        Copy-Item -LiteralPath $runtime -Destination (Join-Path $hostMods 'RandomForeseer') -Recurse
    }
    if ($RewindDir) {
        Copy-Item -LiteralPath $RewindDir -Destination (Join-Path $hostMods 'Rewind') -Recurse -Force
    }
    if ($AutoAnthonyDir) {
        Copy-Item -LiteralPath $AutoAnthonyDir -Destination (Join-Path $hostMods 'AutoAnthony') -Recurse -Force
    }
    foreach ($dependency in $DependencyDirs) {
        Copy-Item -LiteralPath $dependency -Destination $hostMods -Recurse -Force
    }
    if ($DeactivationOrder) {
        $modTarget = Join-Path $hostMods $DeactivationMod
        New-Item -ItemType Directory -Path $modTarget -Force | Out-Null
        if ($DeactivationModDir) {
            Get-ChildItem -LiteralPath $DeactivationModDir | Copy-Item -Destination $modTarget -Recurse -Force
        }
        else {
            # Exercise the real loader without depending on the incompatible mod's gameplay or settings.
            @{ id = $DeactivationMod; name = "$DeactivationMod loader fixture"; version = '1.0.0'; has_dll = $false; has_pck = $false } |
                ConvertTo-Json | Set-Content -LiteralPath (Join-Path $modTarget "$DeactivationMod.json") -Encoding utf8
        }
    }

    if ($RitsuLibDir) {
        $ritsuPackage = (Resolve-Path -LiteralPath $RitsuLibDir).Path
        $manifest = Get-Content -LiteralPath (Join-Path $ritsuPackage 'mod_manifest.json') -Raw | ConvertFrom-Json
        if ($manifest.id -ne 'STS2-RitsuLib' -or
            !(Test-Path -LiteralPath (Join-Path $ritsuPackage 'STS2-RitsuLib.dll') -PathType Leaf)) {
            throw 'Checks require the RitsuLib package root containing mod_manifest.json and STS2-RitsuLib.dll.'
        }
        $ritsuTarget = Join-Path $hostDir 'mods/STS2-RitsuLib'
        New-Item -ItemType Directory -Path $ritsuTarget -Force | Out-Null
        Get-ChildItem -LiteralPath $ritsuPackage | Copy-Item -Destination $ritsuTarget -Recurse -Force
    }

    $start = [System.Diagnostics.ProcessStartInfo]::new()
    $start.FileName = Join-Path $hostDir 'SlayTheSpire2.exe'
    $start.WorkingDirectory = $hostDir
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.WindowStyle = [System.Diagnostics.ProcessWindowStyle]::Hidden
    $start.Environment['APPDATA'] = $runDir
    $start.Environment['LOCALAPPDATA'] = $runDir
    $start.Environment['SEEDLINE_CHECK_ROOT'] = $runDir
    $start.Environment['SEEDLINE_FORESEER_CHECKS'] = if ($ForeseerDir) { if ($ForeseerFirst) { 'first' } else { 'last' } } else { '' }
    $start.Environment['SEEDLINE_FORESEER_BASELINE'] = if ($ForeseerBaseline) { '1' } else { '0' }
    $start.Environment['SEEDLINE_FORESEER_SMOKE'] = $foreseerSmoke
    $start.Environment['SEEDLINE_FORESEER_UI'] = if ($ForeseerUi) { '1' } else { '0' }
    if ($Prewarm) { $start.Environment['DOTNET_TieredCompilation'] = '0' }
    $start.Environment['SEEDLINE_REWIND_CHECKS'] = if ($RewindDir) { if ($RewindFirst) { 'first' } else { 'last' } } else { '' }
    $start.Environment['SEEDLINE_ANTHONY_CHECKS'] = if ($AutoAnthonyDir) { if ($AutoAnthonyFirst) { 'first' } else { 'last' } } else { '' }
    $start.Environment['SEEDLINE_RITSU_CHECKS'] = if ($RitsuLibDir) { '1' } else { '0' }
    $start.Environment['SEEDLINE_RITSU_VERSION'] = if ($RitsuLibDir) { $manifest.version } else { '' }
    $start.Environment['SEEDLINE_RITSU_FIRST'] = if ($RitsuFirst) { '1' } else { '0' }
    $start.Environment['SEEDLINE_DEACTIVATION_ORDER'] = $DeactivationOrder
    $start.Environment['SEEDLINE_DEACTIVATION_MOD'] = $DeactivationMod
    $start.Environment['SEEDLINE_SWITCH_SAVE'] = $SwitchSave
    $display = if ($ForeseerUi) { @('--windowed', '--resolution', '1600x900') } else { '--headless' }
    foreach ($argument in @($display) + @('--audio-driver', 'Dummy', '--force-steam=off', '--log-file', (Join-Path $runDir 'game.log'))) {
        $start.ArgumentList.Add($argument)
    }
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $timer = [Diagnostics.Stopwatch]::StartNew()
    # Only the floor replay check needs a cold launch after recording its source.
    $recordChecks = 0
    $phases = if ($FloorReplay) { 'record', 'fork' } else { '' }
    foreach ($phase in $phases) {
        $start.Environment['SEEDLINE_FLOOR_CHECKS'] = $phase
        $process = $stdout = $stderr = $null
        try {
            $stdout = [IO.File]::Create("$runDir/stdout.log")
            $stderr = [IO.File]::Create("$runDir/stderr.log")
            $process = [System.Diagnostics.Process]::Start($start)
            # Drain both pipes concurrently so a full pipe cannot block the game.
            $outTask = $process.StandardOutput.BaseStream.CopyToAsync($stdout)
            $errTask = $process.StandardError.BaseStream.CopyToAsync($stderr)
            $timedOut = !$process.WaitForExit(180000)
            if ($timedOut) { $process.Kill($true) } else { $exitCode = $process.ExitCode }
            if (![Threading.Tasks.Task]::WaitAll([Threading.Tasks.Task[]]@($outTask, $errTask), 10000)) {
                throw "Game log capture timed out. Inspect $runDir"
            }
        } finally {
            if ($process) {
                if (!$process.HasExited) {
                    $process.Kill($true)
                    $process.WaitForExit()
                }
                $process.Dispose()
            }
            if ($stdout) { $stdout.Dispose() }
            if ($stderr) { $stderr.Dispose() }
        }
        if ($phase -eq 'record') {
            if ($timedOut -or $exitCode -or !(Test-Path "$runDir/result.json")) { break }
            $record = Get-Content -LiteralPath "$runDir/result.json" -Raw | ConvertFrom-Json
            if (!$record.success) { break }
            $recordChecks = $record.checks.Count
            foreach ($file in 'stdout.log', 'stderr.log', 'game.log', 'result.json') {
                Rename-Item -LiteralPath "$runDir/$file" -NewName "record-$file"
            }
        }
    }
} finally {
    $lease.Dispose()
}

$label = if ($foreseerSmoke) { "Foreseer $foreseerSmoke" } elseif ($ForeseerDir) { "Foreseer $($start.Environment['SEEDLINE_FORESEER_CHECKS'])" } elseif ($FloorReplay) { 'floor replay' } elseif ($DeactivationOrder) { "$DeactivationMod $DeactivationOrder" } elseif ($RitsuFirst) { 'RitsuLib first' } else { $suite }
$summary = "$label ($([math]::Round($timer.Elapsed.TotalSeconds, 1))s)"
$result = $null
$resultPath = Join-Path $runDir 'result.json'
try {
    if ($timedOut) { throw 'Game checks timed out.' }
    if (!(Test-Path -LiteralPath $resultPath)) { throw "Game checks produced no result (exit $exitCode)." }
    $result = Get-Content -LiteralPath $resultPath -Raw | ConvertFrom-Json
    if (!$result.success -or $exitCode -ne 0) { throw "Game checks failed (exit $exitCode): $($result.error)" }
    if ($Prewarm -and !(Select-String -LiteralPath "$runDir/game.log" -SimpleMatch 'Seedline.Prewarm: vanilla callers compiled before Seedline.' -Quiet)) {
        throw 'Precompilation fixture did not run before Seedline.'
    }
} catch {
    $excerpt = if ($result.error) { "$_" -split '\r?\n' | Select-Object -First 8 } else {
        "$_"
        Get-Content -LiteralPath "$runDir/stdout.log", "$runDir/stderr.log" -Tail 4
    }
    throw "$summary. Logs: $runDir`n$($excerpt -join "`n")"
}
Write-Output "$summary. $($recordChecks + $result.checks.Count) in-engine checks passed. Evidence: $resultPath"

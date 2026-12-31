param(
    [Parameter(Mandatory)][string]$GameDir, [string]$FixtureDir,
    [ValidateNotNullOrEmpty()][string[]]$Scenario = 'standard',
    [switch]$KeepOpen, [switch]$InspectionOnly, [string]$HostDir = '.cache/comparison-ui-host',
    [ValidateNotNullOrEmpty()][ValidateSet('eng','zhs','zht')][string[]]$Language = 'eng',
    [switch]$WithStandard, [switch]$Parallel, [ValidateNotNullOrEmpty()][string]$Reuse, [switch]$Isolated
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/comparison-fixtures.ps1"
. "$PSScriptRoot/comparison-hosts.ps1"
$cases = @(Get-ComparisonCases $Scenario $Language $FixtureDir -WithStandard:$WithStandard -KeepOpen:$KeepOpen -InspectionOnly:$InspectionOnly)
$explicitWindowLanguage = $PSBoundParameters.ContainsKey('Language') -or $Scenario[-1].Contains(':')
Add-Type -Path (Join-Path $PSScriptRoot 'ComparisonDesktop.cs')
$repo = Split-Path -Parent $PSScriptRoot
$game = (Resolve-Path -LiteralPath $GameDir).Path
$release = Get-Content -Raw -LiteralPath (Join-Path $game 'release_info.json') | ConvertFrom-Json

$phase = [Diagnostics.Stopwatch]::StartNew()
$sessions = Get-ComparisonSessions $cases -Isolated:($Isolated -or $Reuse -or $KeepOpen -or $InspectionOnly)
$runs = @(foreach ($session in $sessions) {
    $case = $session.Cases[0]
    $retries = @(foreach ($member in $session.Cases) {
        Get-ComparisonRetry $member $game $HostDir -ExplicitLanguage:$explicitWindowLanguage
    })
    try { $run = & "$PSScriptRoot/new-comparison-run.ps1" -Release $release @case }
    catch { foreach ($retry in $retries) { Write-Host "Rerun: $retry" }; throw }
    $run.Retries = $retries
    $run.Members = @($session.Cases.Scenario)
    $run.Start.Environment['COMPARISON_SCENARIO'] = $run.Members -join ','
    $run
})
Write-Output ('Prepared {0} profile(s) in {1:F2}s.' -f $runs.Count, $phase.Elapsed.TotalSeconds)

function Initialize-ComparisonHosts {
    $phase.Restart()
    $project = Join-Path $repo 'tests/Seedline.ComparisonUi'
    & dotnet build (Join-Path $project 'Seedline.ComparisonUi.csproj') -c Release --nologo -m:1 "-p:STS2_GAME_DIR=$game"
    Write-Output ('Comparison build {0:F2}s.' -f $phase.Elapsed.TotalSeconds)
    if ($LASTEXITCODE -ne 0) { throw 'Comparison UI build failed' }
    $phase.Restart()
    $runtime = & "$PSScriptRoot/copy-game-files.ps1" -GameDir $game -HostDir (Join-Path $repo $HostDir) -RuntimeCache "$repo/.cache/game-runtime"
    Write-Output "Comparison runtime: $runtime"
    $files = Get-ChildItem -LiteralPath $runtime -File | Where-Object { $_.Extension -in '.dll', '.pck' -or $_.Name -in 'SlayTheSpire2.exe', 'release_info.json' }
    $managed = 'data_sts2_windows_x86_64'
    foreach ($run in $runs) {
        $privateHost = $run.Start.WorkingDirectory
        New-Item -ItemType Directory -Path $privateHost | Out-Null
        foreach ($file in $files) {
            $destination = Join-Path $privateHost $file.Name
            try { New-Item -ItemType HardLink -Path $destination -Target $file.FullName | Out-Null }
            catch { [IO.File]::Copy($file.FullName, $destination) }
        }
        New-Item -ItemType Junction -Path (Join-Path $privateHost $managed) -Target (Join-Path $runtime $managed) | Out-Null
        # A manual window locks its mod DLLs. Only the cached game files are shared.
        foreach ($name in 'Seedline', 'Seedline.Checks') {
            $modDir = Join-Path $privateHost "mods/$name"
            New-Item -ItemType Directory -Path $modDir -Force | Out-Null
            $source = if ($name -eq 'Seedline') { Join-Path $repo 'src/Seedline' } else { $project }
            Copy-Item -LiteralPath (Join-Path $source "bin/Release/net9.0/$name.dll"), (Join-Path $source "$name.json") -Destination $modDir -Force
        }
    }
    Write-Output ('Staged private hosts in {0:F2}s.' -f $phase.Elapsed.TotalSeconds)
}

function Invoke-ComparisonBatch {
    if ($Reuse) {
        . "$PSScriptRoot/comparison-reuse.ps1"
        Initialize-ComparisonReuse $runs $Reuse $game
    }
    # Measure time behind the standard gate and local workers separately from contention across worktrees.
    $dispatch = [Diagnostics.Stopwatch]::StartNew()
    foreach ($run in $runs) { $run.Dispatch = $dispatch }
    $probe = Join-Path $PSScriptRoot 'invoke-comparison-probe.ps1'
    $pending = $runs
    if ($WithStandard) {
        & $probe -Run $runs[0]
        $pending = @($runs | Select-Object -Skip 1)
    }
    if (!$Parallel -or $pending.Count -lt 2) {
        foreach ($run in $pending) { & $probe -Run $run }
    } else {
        # A terminating error in a parallel worker does not stop the calling script.
        # Keep each sibling's output and fail the batch before any manual handoff.
        $failures = [Collections.Generic.List[string]]::new()
        $pending | ForEach-Object -ThrottleLimit 2 -Parallel {
            try { & $using:probe -Run $_ }
            catch { $_ }
        } | ForEach-Object {
            if ($_ -is [Management.Automation.ErrorRecord]) { $failures.Add($_.Exception.Message) }
            else { $_ }
        }
        if ($failures.Count) { throw ($failures -join [Environment]::NewLine) }
    }
}

function Open-ComparisonWindow($lastRun, [bool]$ExplicitLanguage) {
    $runDir = $lastRun.Directory
    $start = $lastRun.Start
    $hostDir = $start.WorkingDirectory
    $settingsDir = Join-Path $runDir 'SlayTheSpire2/default/1'
    foreach ($path in $lastRun.Templates.Keys) { [IO.File]::WriteAllBytes($path, $lastRun.Templates[$path]) }
    # Start a clean, playable profile. Negative tests and replay checks can leave synthetic histories or a run save.
    $manualRoot = Join-Path $runDir 'inspection'
    $manualSettings = Join-Path $manualRoot 'SlayTheSpire2/default/1'
    $library = Join-Path $manualSettings 'modded/profile1/saves/history'
    New-Item -ItemType Directory -Path $library -Force | Out-Null
    if ($lastRun.DefaultWindow) {
        # The standard automated probe uses older histories than the replayable default window.
        $start.Environment['COMPARISON_SCENARIO'] = 'inspection'
    } elseif ($lastRun.Scenario -eq 'discovery-sparse') {
        # Load only the four anchors for unlocks, but keep the full library for discovery.
        $start.Environment['COMPARISON_FIXTURES'] = $lastRun.FixtureNames -join ','
    }
    $lastRun.InspectionFixtures | Copy-Item -Destination $library
    if ($lastRun.Scenario -eq 'cross-profile') { Initialize-ComparisonProfiles $manualSettings }
    $manual = Get-Content -Raw -LiteralPath (Join-Path $settingsDir 'settings.save') | ConvertFrom-Json -AsHashtable
    $manual.language = if ($ExplicitLanguage) { $lastRun.Language } else { 'zhs' }
    $manual.target_display = -1
    $manual.window_position = @{ X = -1; Y = -1 }
    $manual.window_size = @{ X = 1280; Y = 720 }
    $manual.limit_fps_in_background = $true
    $manual | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $manualSettings 'settings.save')
    foreach ($key in 'APPDATA','LOCALAPPDATA','COMPAT_ROOT') { $start.Environment[$key] = $manualRoot }
    $start.Environment['COMPARISON_INSPECT'] = '1'
    $log = Join-Path $manualRoot 'inspection.log'
    # Only this disposable host reads the startup override. The normal game and render probe are unaffected.
    Set-Content -LiteralPath (Join-Path $hostDir 'override.cfg') -Value "[display]`nwindow/size/mode=1"
    # D3D12 can lose the device on restore. Use Vulkan only for the manual window.
    $start.Arguments = "--rendering-driver vulkan --resolution 1280x720 --audio-driver Dummy --force-steam=off --log-file `"$log`""
    # Serialize handoffs across worktrees. Keep the last working window until its replacement is ready.
    $handoff = [Threading.Mutex]::new($false, 'Local\SeedlineManualInspection')
    try {
        try { $null = $handoff.WaitOne() } catch [Threading.AbandonedMutexException] {}
        $requestedAt = (Get-Item -LiteralPath $runDir).CreationTimeUtc
        $newer = $null
        $previous = @(foreach ($old in Get-Process -Name SlayTheSpire2 -ErrorAction SilentlyContinue) {
            if ($old.Path -notmatch '[\\/][.]cache[\\/]comparison-ui-checks[\\/][a-f0-9]{32}[\\/]host[\\/]SlayTheSpire2[.]exe$') { continue }
            $dir = Get-Item -LiteralPath (Split-Path -Parent (Split-Path -Parent $old.Path))
            $record = Join-Path $dir.FullName 'game.pid'
            if (!(Test-Path -LiteralPath $record) -or (Get-Content -Raw -LiteralPath $record).Trim() -ne [string]$old.Id) { continue }
            if ($dir.CreationTimeUtc -gt $requestedAt -and
                (Test-Path -LiteralPath (Join-Path $dir.FullName 'inspection/inspection.ready'))) {
                $newer = $old
            }
            $old
        })
        if ($newer) {
            Write-Output "A newer manual inspection window is already ready (PID $($newer.Id)); leaving it open."
            return
        }
        $p = [ComparisonDesktop]::StartMinimized($start)
        try {
            Set-Content -LiteralPath (Join-Path $runDir 'game.pid') -Value $p.Id
            $deadline = [DateTime]::UtcNow.AddMinutes(1)
            $ready = Join-Path $manualRoot 'inspection.ready'
            while (!(Test-Path -LiteralPath $ready)) {
                if ($p.WaitForExit(250)) { throw "Manual inspection window exited before it was ready. See $log" }
                if ([DateTime]::UtcNow -gt $deadline) { throw "Manual inspection window timed out. See $log" }
            }
            foreach ($old in $previous) {
                if (!$old.HasExited) {
                    $old.Kill()
                    $old.WaitForExit()
                    Write-Output "Closed previous manual inspection window (PID $($old.Id))."
                }
            }
            Write-Output "Manual inspection window ready (PID $($p.Id), $($manual.language)). $(Get-Content -Raw -LiteralPath $ready)"
        } catch {
            if (!$p.HasExited) { $p.Kill(); $p.WaitForExit() }
            throw
        } finally {
            $p.Dispose()
        }
    } finally {
        $handoff.ReleaseMutex()
        $handoff.Dispose()
    }
}

try {
    # Protect Release outputs and the shared cache until all private hosts have their copies.
    $build = [Threading.Mutex]::new($false, 'Local\SeedlineComparisonBuild')
    try {
        $phase.Restart()
        try { $null = $build.WaitOne() } catch [Threading.AbandonedMutexException] {}
        Write-Output ('Build lock wait {0:F2}s.' -f $phase.Elapsed.TotalSeconds)
        Initialize-ComparisonHosts
    } finally {
        $build.ReleaseMutex()
        $build.Dispose()
    }
    if (!$InspectionOnly) { Invoke-ComparisonBatch }
    if ($KeepOpen -or $InspectionOnly) {
        try { Open-ComparisonWindow $runs[-1] $explicitWindowLanguage }
        catch {
            Set-Content -LiteralPath (Join-Path $runs[-1].Directory 'launcher.failed') -Value $_.Exception.Message -ErrorAction Continue
            Write-Output "Rerun: $($runs[-1].Retries[0])"
            throw
        }
    }
} finally {
    # Includes staged siblings that never ran after a failed gate or serial probe.
    Clear-ComparisonHosts $runs.Directory
}

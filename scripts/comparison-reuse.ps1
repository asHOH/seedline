# Content keys are local to one checkout. Hash the staged inputs, not the current Git revision.
function Get-ComparisonFileKey([string]$Root, [IO.FileInfo[]]$Files) {
    $hash = [IO.Hashing.XxHash128]::new()
    $entries = foreach ($file in $Files | Sort-Object FullName) {
        $stream = [IO.FileStream]::new($file.FullName, 'Open', 'Read', 'Read', 1MB, 'SequentialScan')
        try { $hash.Append($stream) } finally { $stream.Dispose() }
        [IO.Path]::GetRelativePath($Root, $file.FullName) + '=' + [Convert]::ToHexString($hash.GetHashAndReset())
    }
    [Convert]::ToHexString([IO.Hashing.XxHash128]::Hash([Text.Encoding]::UTF8.GetBytes($entries -join "`n")))
}

function Get-ComparisonGameKey([string]$Root) {
    $files = @(Get-ChildItem -LiteralPath $Root -File | Where-Object {
        $_.Extension -in '.dll', '.pck' -or $_.Name -in 'SlayTheSpire2.exe', 'release_info.json'
    })
    $files += Get-ChildItem -LiteralPath (Join-Path $Root 'data_sts2_windows_x86_64') -File
    Get-ComparisonFileKey $Root $files
}

function Test-ComparisonReusable($Run) {
    $Run.Scenario -cmatch '^[a-z0-9-]+$' -and $Run.Start.Environment['COMPARISON_KEEP_OPEN'] -eq '0' -and
        $Run.Scenario -notmatch '^(timing-|discovery-|sweep$|large-profile$|run-years$|live-partner-resume$)'
}

function Get-ComparisonInputKey($Run, $Common) {
    $profile = @(Get-ChildItem -LiteralPath (Join-Path $Run.Directory 'SlayTheSpire2') -File -Recurse -Force)
    $mods = Get-ChildItem -LiteralPath (Join-Path $Run.Start.WorkingDirectory 'mods') -File -Recurse
    $inputs = @($Common, $Run.Scenario, $Run.Language, $Run.Start.Environment['COMPARISON_FIXTURE_BUILD'],
        (Get-ComparisonFileKey $Run.Directory ($profile + $mods)))
    [Convert]::ToHexString([IO.Hashing.XxHash128]::Hash([Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject $inputs -Compress))))
}

function Initialize-ComparisonReuse($Runs, [string]$Task, [string]$GameDir) {
    $eligible = @($Runs | Where-Object { Test-ComparisonReusable $_ })
    if (!$eligible) { return }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    Add-Type -Path (Join-Path $GameDir 'data_sts2_windows_x86_64/System.IO.Hashing.dll')
    # Check the actual private host once per batch. Runtime copies normally use length and mtime.
    $hashScript = $PSCommandPath
    $gameKeys = @($eligible[0].Start.WorkingDirectory, $GameDir | ForEach-Object -Parallel {
        $ErrorActionPreference = 'Stop'
        . $using:hashScript
        Get-ComparisonGameKey $_
    } -ThrottleLimit 2)
    if ($gameKeys.Count -ne 2 -or $gameKeys[0] -ne $gameKeys[1]) {
        throw 'The comparison host differs from the installed game. Refresh the runtime or choose a new -HostDir.'
    }
    $scripts = foreach ($name in 'check-comparison-ui.ps1','comparison-fixtures.ps1','new-comparison-run.ps1',
            'invoke-comparison-probe.ps1','comparison-reuse.ps1','ComparisonDesktop.cs','copy-game-files.ps1') {
        Get-Item -LiteralPath (Join-Path $PSScriptRoot $name)
    }
    $common = @($Task, $gameKeys[0], (Get-ComparisonFileKey $PSScriptRoot $scripts),
        [DateTime]::Today.Ticks, [TimeZoneInfo]::Local.Id, [Globalization.CultureInfo]::CurrentCulture.Name)
    foreach ($run in $eligible) { $run.InputKey = Get-ComparisonInputKey $run $common }
    Write-Output ('Fingerprinting {0} case(s) took {1:F2}s.' -f $eligible.Count, $timer.Elapsed.TotalSeconds)
}

function Get-ComparisonEvidenceKey([string]$Directory) {
    $files = @(Get-Item -LiteralPath (Join-Path $Directory 'result.json'), (Join-Path $Directory 'game.log'))
    $result = Get-Content -Raw -LiteralPath $files[0].FullName | ConvertFrom-Json
    if ($result.status -cne 'passed' -or !$result.checks) { throw 'No passing checks.' }
    $images = @(Get-ChildItem -LiteralPath $Directory -Filter '*.png' -File)
    foreach ($check in $result.checks -clike '* screenshot') {
        if (($check -creplace ' screenshot$', '.png') -cnotin $images.Name) { throw "Missing $check." }
    }
    $files += $images
    Get-ComparisonFileKey $Directory $files
}

function Start-ComparisonAttempt($Run, [string]$Record) {
    # Only a new attempt moves the pointer. An older worker finishing late cannot supersede it.
    [IO.File]::WriteAllText($Record, (Split-Path -Leaf $Run.Directory))
}

function Find-ComparisonResult($Run, [string]$Record) {
    if (![IO.File]::Exists($Record)) { return }
    try {
        $id = [IO.File]::ReadAllText($Record)
        if ($id -cnotmatch '^[a-f0-9]{32}$') { return }
        $directory = Join-Path (Split-Path -Parent $Run.Directory) $id
        $saved = [IO.File]::ReadAllText((Join-Path $directory 'reuse.json')) | ConvertFrom-Json
        if ($saved.key -isnot [string] -or $saved.key -cne $Run.InputKey -or $saved.evidence -isnot [string]) { return }
        if ($saved.evidence -ceq (Get-ComparisonEvidenceKey $directory)) { $directory }
    } catch {
        # Missing or unreadable evidence is a miss.
        Write-Verbose "Cannot reuse $Record. $($_.Exception.Message)"
    }
}

function Save-ComparisonResult($Run) {
    # Only called after both the result and the exit code passed.
    $saved = @{ key = $Run.InputKey; evidence = Get-ComparisonEvidenceKey $Run.Directory }
    $saved | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $Run.Directory 'reuse.json')
}

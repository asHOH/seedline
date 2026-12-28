param([Parameter(Mandatory)][string]$GameDir)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/comparison-reuse.ps1"
Add-Type -Path (Join-Path $GameDir 'data_sts2_windows_x86_64/System.IO.Hashing.dll')

# A tiny stand-in for a staged host and a two-profile run. No renderer required.
$temp = Join-Path (Split-Path -Parent $PSScriptRoot) '.cache/test-temp'
$dir = Join-Path $temp ([guid]::NewGuid().ToString('N'))
$privateHost = Join-Path $dir 'host'
$run = @{
    Scenario = 'cross-profile'; Language = 'eng'; Directory = $dir
    Start = @{ WorkingDirectory = $privateHost; Environment = @{ COMPARISON_KEEP_OPEN = '0'; COMPARISON_FIXTURE_BUILD = 'v1' } }
}
$record = Join-Path $dir 'last.txt'
try {
    foreach ($folder in 'host/mods', 'host/data_sts2_windows_x86_64', 'SlayTheSpire2/profile1', 'SlayTheSpire2/profile2') {
        New-Item -ItemType Directory -Path (Join-Path $dir $folder) -Force | Out-Null
    }
    $inputs = 'host/mods/Seedline.dll', 'host/mods/Seedline.Checks.dll', 'host/mods/Seedline.json',
        'SlayTheSpire2/settings.save', 'SlayTheSpire2/profile1/test.run', 'SlayTheSpire2/profile2/test.run'
    $gameFiles = 'host/SlayTheSpire2.pck', 'host/release_info.json', 'host/data_sts2_windows_x86_64/sts2.dll'
    foreach ($path in $inputs + $gameFiles) { Set-Content -LiteralPath "$dir/$path" -Value 'old' }
    $common = @('task', (Get-ComparisonGameKey $privateHost))
    $run.InputKey = Get-ComparisonInputKey $run $common
    foreach ($path in $inputs + $gameFiles) {
        Set-Content -LiteralPath "$dir/$path" -Value 'new'
        if ((Get-ComparisonInputKey $run @('task', (Get-ComparisonGameKey $privateHost))) -eq $run.InputKey) {
            throw "Failed to invalidate $path."
        }
        Set-Content -LiteralPath "$dir/$path" -Value 'old'
    }
    $run.Language = 'zhs'
    if ((Get-ComparisonInputKey $run $common) -eq $run.InputKey) { throw 'Language not checked.' }
    $run.Language = 'eng'
    if ((Get-ComparisonInputKey $run @('other-task', $common[1])) -eq $run.InputKey) { throw 'Task not checked.' }
    if (!(Test-ComparisonReusable $run)) { throw 'An ordinary automated case should allow reuse.' }
    $run.Start.Environment.COMPARISON_KEEP_OPEN = '1'
    if (Test-ComparisonReusable $run) { throw 'Must run the handoff case.' }
    $run.Start.Environment.COMPARISON_KEEP_OPEN = '0'
    foreach ($name in 'timing-entry','timing-standard','sweep','large-profile','discovery-sparse','live-partner-resume','run-years') {
        if (Test-ComparisonReusable @{ Scenario = $name; Start = $run.Start }) { throw "Must run $name." }
    }

    $passed = '{"status":"passed","language":"eng","completed":[{"scenario":"cross-profile","start":0,"end":1}],"checks":["entry screenshot"]}'
    Set-Content -LiteralPath "$dir/result.json" -Value $passed
    Set-Content -LiteralPath "$dir/game.log", "$dir/entry.png" -Value 'original'
    Start-ComparisonAttempt $run $record
    Save-ComparisonResult $run
    $differentTask = $run.Clone()
    $differentTask.InputKey = Get-ComparisonInputKey $run @('other-task', $common[1])
    if (Find-ComparisonResult $differentTask $record) { throw 'Accepted evidence from another task.' }
    if ((Find-ComparisonResult $run $record) -ne $dir) { throw 'Missed a passing result.' }
    foreach ($expected in 'standard', 'live-partner-resume/continue', 'decisions-shop') {
        try { Assert-ComparisonResult ($passed | ConvertFrom-Json) $dir $expected eng }
        catch { continue }
        throw "Accepted cross-profile for $expected."
    }
    $run.Language = 'zhs'
    if (Find-ComparisonResult $run $record) { throw 'Accepted an English result for Chinese.' }
    $run.Language = 'eng'
    foreach ($invalid in $passed.Replace('"end":1','"end":0'), '{"status":"passed","checks":["entry screenshot"]}') {
        try { Assert-ComparisonResult ($invalid | ConvertFrom-Json) $dir cross-profile eng }
        catch { continue }
        throw 'Accepted an empty or missing completion.'
    }
    foreach ($scenario in 'decisions-shop','decisions-agreement','decisions-cards','decisions-potions','decisions-rooms') {
        $setupOnly = $passed.Replace('cross-profile', $scenario) | ConvertFrom-Json
        try { Assert-ComparisonResult $setupOnly $dir $scenario eng; throw "Accepted setup alone for $scenario." }
        catch { if ($_.Exception.Message -notlike "Missing * screenshot for $scenario.") { throw } }
    }

    $later = Join-Path $temp ([guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $later | Out-Null
    try {
        Start-ComparisonAttempt @{ Directory = $later } $record
        Save-ComparisonResult $run
        if (Find-ComparisonResult $run $record) { throw 'A late pass hid a newer unsuccessful attempt.' }
    } finally { [IO.Directory]::Delete($later) }
    Start-ComparisonAttempt $run $record
    Set-Content -LiteralPath "$dir/entry.png" -Value 'modified'
    if (Find-ComparisonResult $run $record) { throw 'Accepted a replaced screenshot.' }
    Remove-Item -LiteralPath "$dir/entry.png"
    if (Find-ComparisonResult $run $record) { throw 'Accepted a missing screenshot.' }
    Set-Content -LiteralPath "$dir/entry.png" -Value 'original'
    Set-Content -LiteralPath "$dir/result.json" -Value '{"status":"failed","checks":["entry screenshot"]}'
    if (Find-ComparisonResult $run $record) { throw 'Accepted a failed result.' }
    Set-Content -LiteralPath $record -Value '{'
    if (Find-ComparisonResult $run $record) { throw 'Accepted an incomplete record.' }
    $group = '{"status":"passed","language":"eng","completed":[{"scenario":"potion-effects","start":1,"end":3},{"scenario":"potion-checks","start":3,"end":6}],
        "checks":["setup","effect-attack screenshot","effect-power screenshot","drop-miss screenshot","drop-hit screenshot","drop-skipped screenshot"]}'
    $members = 'potion-effects','potion-checks'
    foreach ($name in 'effect-attack','effect-power','drop-miss','drop-hit','drop-skipped') {
        Set-Content -LiteralPath "$dir/$name.png" -Value 'original'
    }
    Assert-ComparisonResult ($group | ConvertFrom-Json) $dir $members eng
    foreach ($invalid in $group.Replace('"start":1','"start":-1'), $group.Replace('"start":3','"start":2'),
            $group.Replace('"drop-miss screenshot"', '"gap","drop-miss screenshot"').Replace('"start":3','"start":4').Replace('"end":6','"end":7'),
            $group.Replace('"drop-skipped screenshot"', '"drop-skipped screenshot","extra"'),
            $group.Replace('"end":3','"end":2').Replace('"start":3','"start":2'),
            $group.Replace('potion-checks','potion-effects'), $group.Replace('potion-checks','wrong'),
            $group.Replace('potion-effects','temp').Replace('potion-checks','potion-effects').Replace('temp','potion-checks')) {
        try { Assert-ComparisonResult ($invalid | ConvertFrom-Json) $dir $members eng }
        catch { continue }
        throw "Accepted malformed session evidence: $invalid"
    }
    Write-Output 'Verified input invalidation, fresh-only cases and evidence checks.'
} finally {
    $root = Get-Item -LiteralPath $dir
    if ($root.Parent.FullName -eq $temp -and $root.Name -match '^[a-f0-9]{32}$' -and !$root.LinkType) {
        Remove-Item -LiteralPath $root.FullName -Recurse -Force
    }
}

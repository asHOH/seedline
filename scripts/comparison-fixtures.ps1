$roomProbes = 'fight-ordinals','event-ordinals','unknown-ordinals','potion-checks','potion-effects'
$standardHistoryProbes = 'standard','run-years','long-duration','portrait-retry','inventory-overflow','seeded-opt-out','act-map-legacy',
    'vanilla-seed','content-notice','live-no-match','live-unseeded','large-profile','sweep','timing-standard',
    'discovery-small','discovery-early','discovery-late','discovery-none','discovery-dense','discovery-interrupt',
    'discovery-same-start','discovery-backup','discovery-legacy','discovery-picker-fallback'

function Get-ComparisonCases([string[]]$Scenario, [string[]]$Language, [string]$FixtureDir,
                             [switch]$WithStandard, [switch]$KeepOpen, [switch]$InspectionOnly) {
    if ($KeepOpen -and $InspectionOnly) { throw 'Use -KeepOpen to run checks first, or -InspectionOnly to skip them, not both.' }
    if ($WithStandard -and $InspectionOnly) { throw '-WithStandard runs checks and cannot be combined with -InspectionOnly.' }
    if ($Scenario -match '[,\s]') { throw 'Pass separate scenario names to PowerShell, for example -Scenario decisions,decisions-shop without enclosing quotes.' }
    $english = 'standard','solo-switch','observations','double-boss',
        'millisecond-replay','boots-compass','natural-drift','counter-pair'
    $cases = @(foreach ($item in $Scenario) {
        $name, $override = $item -split ':', 2
        if (!$name -or ($null -ne $override -and $override -notin 'eng','zhs','zht')) {
            throw "Invalid scenario '$item'. Use a name or name:eng, name:zhs or name:zht."
        }
        $locales = $override ?? $Language
        if (!$InspectionOnly) {
            if ($name -eq 'inspection' -and !$FixtureDir) { throw 'Use -InspectionOnly for the inspection library or supply -FixtureDir with room archives.' }
            if ($name -in $english -and ($locales -ne 'eng')) { throw "The $name rendered checks expect English." }
            if ($name -eq 'localized' -and 'eng' -in $locales) { throw 'The localized checks expect Chinese.' }
        }
        foreach ($locale in $locales) {
            @{
                Scenario = $name.ToLowerInvariant(); Language = $locale.ToLowerInvariant(); FixtureDir = $FixtureDir
                InspectionOnly = $InspectionOnly; KeepOpen = $false
            }
        }
    })
    if ($InspectionOnly -and $cases.Count -ne 1) { throw '-InspectionOnly opens one scenario in one language.' }
    if ($WithStandard -and 'standard' -notin $cases.Scenario) {
        @{ Scenario = 'standard'; Language = 'eng' }
    } elseif ($WithStandard -and $cases[0].Scenario -ne 'standard') {
        throw 'Put standard first or let -WithStandard add it.'
    }
    $cases[-1].KeepOpen = [bool]$KeepOpen
    $cases
}

function Get-ComparisonSessions($Cases, [switch]$Isolated) {
    # Only consecutive, read-only room probes share a profile. Repeated requests start a new session.
    $groups = @{}
    $sessions = foreach ($case in $Cases) {
        if ($Isolated -or $case.Scenario -notin $roomProbes) {
            $groups.Clear()
            @{ Cases = @($case) }
            continue
        }
        $group = $groups[$case.Language]
        if (!$group -or $case.Scenario -in $group.Cases.Scenario) {
            $group = @{ Cases = @() }
            $groups[$case.Language] = $group
            $group
        }
        $group.Cases += $case
    }
    $sessions
}

function Get-ComparisonRetry($Case, [string]$GameDir, [string]$HostDir, [switch]$ExplicitLanguage) {
    # Use the expanded case, not the batch. KeepOpen adds checks and defaults the manual window to Chinese.
    $options = [ordered]@{ GameDir = $GameDir; Scenario = $Case.Scenario }
    if ($ExplicitLanguage -or $Case.Language -ne 'eng') { $options.Language = $Case.Language }
    if ($Case.FixtureDir) { $options.FixtureDir = $Case.FixtureDir }
    if ($HostDir -ne '.cache/comparison-ui-host') { $options.HostDir = $HostDir }
    function Quote([string]$Value) { "'$([Management.Automation.Language.CodeGeneration]::EscapeSingleQuotedStringContent($Value))'" }
    $command = '& ' + (Quote (Join-Path $PSScriptRoot 'check-comparison-ui.ps1'))
    foreach ($name in $options.Keys) { $command += " -$name $(Quote $options[$name])" }
    if ($Case.KeepOpen) { $command += ' -KeepOpen' }
    if ($Case.InspectionOnly) { $command += ' -InspectionOnly' }
    $command
}

# Paths are relative to tests/comparison-fixtures. The launcher only edits private copies.
function Get-ComparisonFixture([string]$Scenario, [string]$FixtureDir, [string]$GameBuild) {
    $root = Join-Path $PSScriptRoot '../tests/comparison-fixtures'
    $replays = '../inspection-histories'
    $requiredNames = @()
    $policy, $sources = switch ($Scenario) {
        # These probes compare a recording to a live run or require Play again.
        'inspection' {
            'Host', "$replays/coverage"
            if (!$FixtureDir) {
                # Pair the Relic Trader run with its Wing partner. Keep the routes probe's pair intact.
                "$replays/routes/1797618458.run"
                foreach ($set in 'candy-gem','leaf-draw','live-boots','ordinals','potion-grants') {
                    "$set/histories"
                }
            }
            break
        }
        { $_ -in 'replay-entry','replay-profiles','blocked-replay','active-replay','reset-prompts','cross-profile','run-sharing',
            'run-end-victory','run-end-defeat','run-end-disabled','run-end-floor-one' } { 'Host', $replays; break }
        # These probes open specific recordings by filename, including with -FixtureDir.
        'extended-profiles' {
            $requiredNames = '1797361345.run'
            'Host', $replays; break
        }
        'live-route-colors' {
            $requiredNames = '1797362837.run'
            'Host', $replays; break
        }
        { $_ -in 'live-partner-resume','live-partner-modes' } {
            $requiredNames = '1797361345.run', '1797362837.run'
            'Host', $replays; break
        }
        { $_ -in 'live-map','live-landmarks','live-shop','live-grant','live-map-act2' } {
            $requiredNames = @('1797661074.run')
            if ($Scenario -ne 'live-shop') { $requiredNames += '1797661169.run' }
            'Host', 'live-boots/histories'; break
        }

        # History-only probes use the recorded build even on a newer host.
        { $_ -in $roomProbes } { 'Current', $replays; break }
        { $_ -in 'candy-gem','reward-ordinals' } { 'Current', 'candy-gem/histories'; break }
        'ancient-cards' { 'Current', "$replays/1797362837.run", 'candy-gem/histories/1797358573.run'; break }
        { $_ -in 'potion-grants','potion-cards','relic-order' } { 'Current', "$_/histories"; break }
        { $_ -in 'permanent-ordinals','potion-discard' } { 'Current', 'ordinals/histories'; break }
        'transform-ordinals' { 'Current', 'leaf-draw/histories'; break }
        'decisions-unclaimed' { 'Current', 'unclaimed/histories/1797861429.run', 'unclaimed/histories/1797861603.run'; break }
        'dish-ordinals' { 'Current', 'conveyor/histories'; break }
        { $_ -eq 'decisions-wing' -and !$FixtureDir } {
            'Current', "$replays/routes/1797618458.run", "$replays/coverage/1797861591.run"; break
        }
        { $_ -in 'decisions','decisions-agreement','decisions-cards','decisions-potions','decisions-rooms',
            'decisions-wing','decisions-shop','entry-inventory','timing-entry' } { 'Current', "$replays/routes"; break }
        'decisions-branch' { 'Current', "$replays/branch"; break }
        'inventory-filter' { 'Current', "$replays/coverage/1798098014.run", "$replays/coverage/1798098197.run"; break }
        { $_ -in 'entry-offset','time-trend' } { 'Current', 'live-boots/histories'; break }
        { $_ -in 'hp-trend','double-boss','defeat-floor','room-spacing','history-picker-modes' } { 'Legacy', 'a9-a10/histories'; break }
        { $_ -in 'boots-compass','back-layout' } { 'Legacy', 'boots-compass/histories', 'boots-compass/alternate/1796563355.run'; break }
        'compass-ordinals' { 'Legacy', 'boots-compass/histories'; break }
        'boots-branch' { 'Legacy', 'millisecond-replay/histories/1796580527.run', 'boots-branch/1796588684.run'; break }
        'wide-hp' { 'Legacy', 'millisecond-replay/histories/1796580527.run', 'millisecond-replay/histories/1796580546.run'; break }
        { $_ -in 'observations','build-warning' } { 'Legacy', 'observations/1796546499.run', 'histories/1796503236.run'; break }
        { $_ -in 'natural-drift','localized','reward-inspection','decisions-long','decisions-bridge' } { 'Legacy', 'natural-drift/histories'; break }
        'millisecond-replay' { 'Legacy', 'millisecond-replay/histories'; break }
        { $_ -in 'counter-pair','solo-switch' } { 'Legacy', 'counter-pair/histories'; break }
        'solo-only' { 'Legacy', 'counter-pair/histories/1796623212.run'; break }
        'solo-unmatched' { 'Legacy', 'counter-pair/histories/1796623212.run', 'histories/1796503236.run'; break }

        # Only full-map layout tests substitute the host build on disposable copies.
        { $_ -in 'act-map','act-map-fur-coat','act-map-shared-coat' } { 'Layout', 'millisecond-replay/histories'; break }
        { $_ -in 'act-map-overlap','act-map-underdocks' } { 'Layout', 'natural-drift/histories'; break }
        'act-map-extra-boss' { 'Layout', 'boots-compass/histories'; break }
        'act-map-modifiers' { 'Layout', 'histories'; break }
        'discovery-sparse' {
            'Mixed', 'histories/1796503033.run', 'histories/1796503236.run',
                'boots-compass/histories/1796556208.run', 'millisecond-replay/histories/1796580546.run'; break
        }
        { $_ -in $standardHistoryProbes } { 'Legacy', 'histories'; break }
        default { throw "Unknown comparison scenario '$Scenario'." }
    }
    $files = @(foreach ($source in $sources) {
        $path = Join-Path $root $source
        if ($source.EndsWith('.run')) { Get-Item -LiteralPath $path }
        else {
            if ($FixtureDir) { $path = [IO.Path]::GetFullPath($FixtureDir, (Split-Path -Parent $PSScriptRoot)) }
            Get-ChildItem -LiteralPath $path -File -Filter '*.run'
        }
    })
    $build = switch ($policy) {
        'Host' { $GameBuild }
        'Current' { 'v0.115.0/5b7e59a8' }
        'Mixed' { $null }
        default { 'v0.114.0/a7b9a9c0' }
    }
    @{ Scenario = $Scenario; Policy = $policy; Build = $build; Files = $files; RequiredNames = $requiredNames }
}

function Initialize-ComparisonProfiles([string]$Account) {
    $two = Join-Path $Account 'modded/profile2/saves/history'
    $three = Join-Path $Account 'modded/profile3/saves/history'
    New-Item -ItemType Directory -Path $two, $three -Force | Out-Null
    $tests = Join-Path $PSScriptRoot '../tests'
    Copy-Item -LiteralPath "$tests/inspection-histories/branch/1797513936.run" -Destination "$Account/modded/profile1/saves/history"
    Copy-Item -LiteralPath "$tests/inspection-histories/branch/1797514382.run" -Destination $three
    Copy-Item -Path "$tests/comparison-fixtures/candy-gem/histories/*.run" -Destination $three
    # Same name and start as the active profile's newest run, with a different route and Ascension.
    $collision = Get-Content -Raw -LiteralPath "$tests/inspection-histories/1797361345.run" | ConvertFrom-Json -AsHashtable
    $collision.start_time = 1797513936
    $collision.ascension = 9
    $collision | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath "$two/1797513936.run"
}

function Assert-ComparisonProfiles($Fixture, [string]$Account, [switch]$InspectionOnly) {
    function Get-ProfileHistories([int]$Profile) {
        $files = @(Get-ChildItem -LiteralPath "$Account/modded/profile$Profile/saves/history" -File -Filter '*.run')
        [Array]::Sort($files, [Comparison[object]]{ param($a, $b) [string]::CompareOrdinal($b.Name, $a.Name) })
        $files
    }
    $one = @(Get-ProfileHistories 1)
    $two = @(Get-ProfileHistories 2)
    $three = @(Get-ProfileHistories 3)
    if ($one.Count -ne 3 -or $two.Count -ne 1 -or $three.Count -ne 3) {
        throw 'cross-profile needs 3, 1 and 3 histories in profiles 1, 2 and 3. Check -FixtureDir for overlapping filenames.'
    }
    # Manual inspection only needs the initial pairing. The game decides full partner eligibility.
    if ($InspectionOnly) {
        $local = Assert-ComparisonFixtureBuild $Fixture $one -PassThru
        Assert-ComparisonFixtureBuild $Fixture $two
        $foreign = Assert-ComparisonFixtureBuild $Fixture $three -PassThru
        $seed = $local[0].seed
        if (!$seed -or $seed -cnotin $foreign.seed) {
            throw "cross-profile needs a Profile 3 partner for the newest Profile 1 run on seed $seed. Check -FixtureDir."
        }
        return
    }
    # HistoryLibrary merges by descending ordinal filename, active profile first on ties.
    if ($one[0].Name -cne $two[0].Name -or [string]::CompareOrdinal($three[0].Name, $one[0].Name) -le 0 -or
        [string]::CompareOrdinal($one[2].Name, $three[1].Name) -lt 0) {
        throw 'cross-profile needs the input pair between the colliding runs and the unrelated histories in the picker. Check -FixtureDir.'
    }
    $active, $collision, $partners = Assert-ComparisonFixtureBuild $Fixture ($one[0], $two[0], $one[1], $one[2], $three[0]) -PassThru
    $others = Assert-ComparisonFixtureBuild $Fixture $three[1..2] -PassThru
    if (!$active.seed -or $collision.seed -cne $active.seed -or $partners.Where({ $_.seed -cne $active.seed }).Count -or
        $active.seed -cin $others.seed) {
        throw "cross-profile needs five runs on seed $($active.seed) and two unrelated histories. Check -FixtureDir."
    }
    $route = $active.seedline_comparison.map_coords
    $otherRoute = $collision.seedline_comparison.map_coords
    if (!$active.start_time -or $collision.start_time -ne $active.start_time -or !$route -or !$otherRoute -or
        (ConvertTo-Json -InputObject $route -Compress -Depth 4) -ceq (ConvertTo-Json -InputObject $otherRoute -Compress -Depth 4)) {
        throw 'cross-profile needs a different route with the same filename and start time in profile 2.'
    }
}

function Remove-ComparisonProfileStage([string]$Directory) {
    $root = Get-Item -LiteralPath $Directory
    $checks = Join-Path (Split-Path -Parent $PSScriptRoot) '.cache/comparison-ui-checks'
    if ($root.Parent.FullName -ne $checks -or $root.Name -notmatch '^[a-f0-9]{32}$' -or
        $root.LinkType -or $root.Parent.LinkType -or $root.Parent.Parent.LinkType -or (Test-Path -LiteralPath "$Directory/host")) {
        throw "Not a disposable comparison profile stage in $checks."
    }
    Remove-Item -LiteralPath $root.FullName -Recurse -Force
}

function Assert-ComparisonFixtureBuild($Fixture, [IO.FileInfo[]]$Files = $Fixture.Files, [switch]$Automated, [switch]$PassThru) {
    $scenario = $Fixture.Scenario
    if (!$Files) { throw "No histories for $scenario. Check -FixtureDir." }
    if ($Fixture.Policy -eq 'Mixed') { return }
    if ($Automated -and $Fixture.Policy -eq 'Host' -and $scenario -ne 'inspection' -and $Files.Count -ne 2) {
        throw "$scenario requires exactly two input histories. Found $($Files.Count). Check -FixtureDir."
    }
    $build = $Fixture.Build
    if (!$build) { throw "$scenario requires the game version and commit." }
    foreach ($file in $Files) {
        $history = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json -AsHashtable
        $environments = $history.seedline_comparison.environments
        if (!$environments -or $environments.Where({ $_.game_build -cne $build }).Count) {
            $observed = if ($environments) { ($environments.game_build | Sort-Object -Unique) -join ', ' }
            if (!$observed) { $observed = 'missing build evidence' }
            $required = if ($Fixture.Policy -eq 'Host') { "the running game build $build" } else { $build }
            throw "$scenario requires $required in every environment. $($file.Name) records $observed. Check -FixtureDir or regenerate the histories."
        }
        if ($PassThru) { $history }
    }
    foreach ($name in $Fixture.RequiredNames) {
        if ($name -notin $Files.Name) { throw "$scenario requires $name. Check -FixtureDir." }
    }
}

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/comparison-fixtures.ps1"
$repo = Split-Path -Parent $PSScriptRoot
$cases = @(Get-ComparisonCases -Scenario decisions,decisions-shop -Language eng,zhs -FixtureDir custom -WithStandard -KeepOpen)
if (($cases | ForEach-Object { "$($_.Scenario)/$($_.Language)" }) -join ',' -ne
    'standard/eng,decisions/eng,decisions/zhs,decisions-shop/eng,decisions-shop/zhs' -or
    $cases[0].FixtureDir -or $cases[-1].FixtureDir -ne 'custom' -or
    !$cases[-1].KeepOpen -or @($cases | Where-Object KeepOpen).Count -ne 1) {
    throw 'Expected an independent standard check and one final inspection window for the last scenario and language.'
}
$gate = Get-ComparisonRetry $cases[0] "D:\Game's files" '.cache/comparison-ui-host' -ExplicitLanguage
$last = Get-ComparisonRetry $cases[-1] "D:\Game's files" "custom host" -ExplicitLanguage
if (!$gate.EndsWith(" -GameDir 'D:\Game''s files' -Scenario 'standard' -Language 'eng'") -or
    !$last.EndsWith(" -Scenario 'decisions-shop' -Language 'zhs' -FixtureDir 'custom' -HostDir 'custom host' -KeepOpen")) {
    throw "Retries must reproduce the expanded case, including KeepOpen checks. Got $gate and $last"
}
$default = Get-ComparisonRetry (Get-ComparisonCases standard eng -KeepOpen) 'game' '.cache/comparison-ui-host'
if (!$default.EndsWith(" -Scenario 'standard' -KeepOpen")) { throw 'Retry changed the default manual language.' }

$selected = @(Get-ComparisonCases -Scenario Observations:ENG,localized:zhs,decisions,decisions:eng -Language eng,zhs -WithStandard -KeepOpen)
if (($selected | ForEach-Object { "$($_.Scenario)/$($_.Language)" }) -join ',' -cne
    'standard/eng,observations/eng,localized/zhs,decisions/eng,decisions/zhs,decisions/eng' -or
    !$selected[-1].KeepOpen -or @($selected | Where-Object KeepOpen).Count -ne 1) {
    throw 'Expected only the requested language overrides, preserving order, repeats and the final handoff.'
}
$gated = @(Get-ComparisonCases -Scenario standard:eng,localized:zhs -Language zhs -WithStandard)
if ($gated.Count -ne 2 -or $gated[0].Scenario -ne 'standard') { throw 'Duplicated the explicit standard gate.' }

$pilot = 'fight-ordinals','event-ordinals','unknown-ordinals','potion-checks','potion-effects'
$matrix = @(Get-ComparisonCases $pilot eng,zhs -WithStandard)
$sessions = @(Get-ComparisonSessions $matrix)
if ($sessions.Count -ne 3 -or $sessions[0].Cases.Scenario -ne 'standard' -or
    ($sessions[1].Cases.Language -ne 'eng') -or ($sessions[2].Cases.Language -ne 'zhs') -or
    ($sessions[1].Cases.Scenario -join ',') -ne ($pilot -join ',') -or
    ($sessions[2].Cases.Scenario -join ',') -ne ($pilot -join ',') -or
    @(Get-ComparisonSessions $matrix -Isolated).Count -ne 11) { throw 'Expected an isolated gate and one room session per language.' }
$mixed = @(Get-ComparisonCases fight-ordinals,fight-ordinals,event-ordinals,live-map,unknown-ordinals eng)
if (((Get-ComparisonSessions $mixed | ForEach-Object { $_.Cases.Scenario -join ',' }) -join '/') -ne
    'fight-ordinals/fight-ordinals,event-ordinals/live-map/unknown-ordinals') { throw 'Merged a repeat or crossed an isolated case.' }

function Assert-CasesRejected($Options, [string]$Expected) {
    try { Get-ComparisonCases @Options }
    catch {
        if ($_.Exception.Message -notlike $Expected) { throw }
        return
    }
    throw "Invalid batch accepted. Expected $Expected"
}
Assert-CasesRejected @{ Scenario = 'decisions'; Language = 'eng','zhs'; InspectionOnly = $true } '*one scenario in one language*'
Assert-CasesRejected @{ Scenario = 'decisions,decisions-shop'; Language = 'eng' } '*separate scenario names*'
Assert-CasesRejected @{ Scenario = 'standard','decisions'; Language = 'eng','zhs' } '*expect English*'
Assert-CasesRejected @{ Scenario = 'solo-switch'; Language = 'zhs' } '*expect English*'
Assert-CasesRejected @{ Scenario = 'localized'; Language = 'eng' } '*expect Chinese*'
Assert-CasesRejected @{ Scenario = 'inspection'; Language = 'eng' } '*InspectionOnly*'
Assert-CasesRejected @{ Scenario = 'inspection:zhs'; Language = 'eng' } '*InspectionOnly*'
Assert-CasesRejected @{ Scenario = 'standard:zhs'; Language = 'eng' } '*expect English*'
Assert-CasesRejected @{ Scenario = 'localized:eng'; Language = 'zhs' } '*expect Chinese*'
Assert-CasesRejected @{ Scenario = 'localized:zhs','standard:eng'; Language = 'eng'; WithStandard = $true } '*standard first*'
foreach ($invalid in 'decisions:', ':eng', 'decisions:en', 'decisions:eng:zhs') {
    Assert-CasesRejected @{ Scenario = $invalid; Language = 'eng' } 'Invalid scenario*'
}
foreach ($typo in 'decisions-shpo', 'run-end-typo', 'discovery-typo') {
    try { Get-ComparisonFixture $typo }
    catch { if ($_.Exception.Message -like 'Unknown comparison scenario*') { continue }; throw }
    throw "Accepted unknown scenario '$typo'."
}

# No installed game needed. Exercise the same inputs and build rules as the launcher.
$compatibility = Get-Content -Raw -LiteralPath "$repo/src/Seedline/GameCompatibility.cs"
if ($compatibility -notmatch 'ValidatedBuild\s*=\s*"([^"]+)"') { throw 'Missing validated game build.' }
$gameBuild = $Matches[1]
# Check each scenario against the source build at the top of its column.
$readme = Get-Content -Raw -LiteralPath "$repo/tests/comparison-fixtures/README.md"
$sections = $readme -split '(?m)^### Scenario index\s*$'
if ($sections.Count -ne 2) { throw 'Expected one Scenario index in the fixture guide.' }
$table = @(($sections[1] -split '(?m)^#')[0] -split '\r?\n' -match '^\|')
if ($table.Count -lt 3) { throw 'Missing or empty scenario table.' }
$columns = $table[0].Trim().Trim('|').Split('|').Trim() -replace ' sources$', ''
$sources = @{}
foreach ($row in $table | Select-Object -Skip 2) {
    $cells = $row.Trim().Trim('|').Split('|')
    if ($cells.Count -ne $columns.Count) { throw "Invalid scenario row: $row" }
    for ($i = 1; $i -lt $cells.Count; $i++) {
        foreach ($name in [regex]::Matches($cells[$i], '\x60([^\x60]+)\x60')) {
            $sources.Add($name.Groups[1].Value, $columns[$i])
        }
    }
}
$hostScenarios = 'inspection','replay-entry','replay-profiles','extended-profiles','blocked-replay','active-replay','reset-prompts',
    'run-end-floor-one','run-end-victory','run-end-defeat','run-end-disabled','cross-profile','run-sharing',
    'live-partner-resume','live-route-colors','live-partner-modes','live-map','live-grant','live-landmarks','live-shop','live-map-act2'
$layoutScenarios = 'act-map','act-map-fur-coat','act-map-shared-coat','act-map-extra-boss','act-map-overlap',
    'act-map-underdocks','act-map-modifiers'
$decisionPages = 'decisions-agreement','decisions-cards','decisions-potions','decisions-rooms'
$historyScenarios = $decisionPages + @('observations','build-warning','compass-ordinals','hp-trend','double-boss','defeat-floor','room-spacing',
    'decisions','decisions-branch','decisions-long','decisions-bridge','decisions-wing','decisions-shop','decisions-unclaimed',
    'reward-inspection','reward-ordinals','permanent-ordinals','transform-ordinals','dish-ordinals','potion-grants',
    'potion-cards','potion-discard','inventory-filter','relic-order','entry-inventory','timing-entry','entry-offset','time-trend','counter-pair','boots-branch','wide-hp','boots-compass',
    'history-picker-modes','ancient-cards','solo-only','solo-unmatched','solo-switch','discovery-sparse',
    'back-layout','candy-gem','localized','millisecond-replay','natural-drift')
foreach ($scenario in $hostScenarios + $layoutScenarios + $historyScenarios + $roomProbes + $standardHistoryProbes) {
    if ($scenario -ne 'inspection' -and !$sources.ContainsKey($scenario)) { throw "Missing scenario index entry for $scenario." }
}
foreach ($scenario in @('inspection') + $sources.Keys) {
    $fixture = Get-ComparisonFixture $scenario -GameBuild $gameBuild
    if (($scenario -in $hostScenarios) -ne ($fixture.Policy -eq 'Host') -or
        ($scenario -in $layoutScenarios) -ne ($fixture.Policy -eq 'Layout') -or
        ($scenario -eq 'discovery-sparse') -ne ($fixture.Policy -eq 'Mixed')) {
        throw "Unexpected build policy for $scenario."
    }
    Assert-ComparisonFixtureBuild $fixture -Automated:($scenario -ne 'inspection')
    if ($fixture.Policy -eq 'Mixed') {
        # Only the fixed inputs are indexed. Extra discovery histories may use any build.
        Assert-ComparisonFixtureBuild @{ Scenario = $scenario; Files = $fixture.Files; Build = $sources[$scenario] }
    } elseif ($scenario -ne 'inspection' -and $fixture.Build -cne $sources[$scenario]) {
        throw "$scenario is indexed under $($sources[$scenario]) but uses $($fixture.Build)."
    }
}

function Assert-FixtureRejected($Fixture, [string]$Expected) {
    try { Assert-ComparisonFixtureBuild $Fixture -Automated }
    catch {
        if ($_.Exception.Message -notlike $Expected) { throw }
        return
    }
    throw "$($Fixture.Scenario) accepted incompatible histories."
}

# A different commit on the same release must fail live checks, but not history inspection.
$otherBuild = $gameBuild.Split('/')[0] + '/other'
Assert-FixtureRejected (Get-ComparisonFixture live-map -GameBuild $otherBuild) "*live-map*running game build $otherBuild*.run*"
Assert-ComparisonFixtureBuild (Get-ComparisonFixture standard -GameBuild $otherBuild)
Assert-ComparisonFixtureBuild (Get-ComparisonFixture fight-ordinals -GameBuild $otherBuild)
$legacyDir = 'tests/comparison-fixtures/histories'
foreach ($scenario in 'boots-branch','wide-hp') {
    $expected = if ($scenario -eq 'boots-branch') {
        Get-Item -LiteralPath "$repo/tests/comparison-fixtures/millisecond-replay/histories/1796580527.run",
            "$repo/tests/comparison-fixtures/boots-branch/1796588684.run"
    } else { (Get-ComparisonFixture millisecond-replay).Files }
    $fixed = (Get-ComparisonFixture $scenario $legacyDir).Files
    if ($fixed.Count -ne 2 -or (Compare-Object $fixed.FullName $expected.FullName)) {
        throw "$scenario must keep its fixed pair even with a custom directory."
    }
}
Assert-FixtureRejected (Get-ComparisonFixture live-map $legacyDir $gameBuild) "*live-map*running game build $gameBuild*v0.114.0*"
Assert-FixtureRejected (Get-ComparisonFixture live-map 'tests/inspection-histories' $gameBuild) '*live-map requires 1797661074.run*'
Assert-FixtureRejected (Get-ComparisonFixture extended-profiles 'tests/inspection-histories/branch' $gameBuild) '*extended-profiles requires 1797361345.run*'
Assert-FixtureRejected (Get-ComparisonFixture fight-ordinals $legacyDir) '*fight-ordinals*v0.115.0*v0.114.0*'

# Stage the actual multi-profile library without building or starting the game.
$version, $commit = $gameBuild.Split('/')
$inspection = Get-ComparisonCases inspection zhs 'tests/inspection-histories/routes'
try {
    $stage = & "$PSScriptRoot/new-comparison-run.ps1" -Release @{ version = $version; commit = $commit } @inspection
    Remove-ComparisonProfileStage $stage.Directory
    throw 'Room replay inspection accepted histories without packs.'
} catch { if ($_.Exception.Message -notlike '*matching .run.pack*') { throw } }

# A missing pack must not silently turn a checkpoint transfer into a history-only check.
$sharing = @{ Release = @{ version = $version; commit = $commit }; Scenario = 'run-sharing'; Language = 'eng' }
$pair = & "$PSScriptRoot/new-comparison-run.ps1" @sharing
try {
    $first, $second = $pair.InspectionFixtures
    $sharing.FixtureDir = $first.DirectoryName
    Set-Content -LiteralPath "$($first.FullName).pack" -Value 'first'
    try {
        $stage = & "$PSScriptRoot/new-comparison-run.ps1" @sharing
        Remove-ComparisonProfileStage $stage.Directory
        throw 'Run sharing accepted a partial pair of archives.'
    } catch { if ($_.Exception.Message -notlike '*matching .run.pack*') { throw } }
    Set-Content -LiteralPath "$($second.FullName).pack" -Value 'second'
    $stage = & "$PSScriptRoot/new-comparison-run.ps1" @sharing
    try {
        $packs = @($stage.InspectionFixtures | Where-Object Extension -eq '.pack')
        if ($packs.Count -ne 2) { throw 'Run sharing did not stage both archives.' }
    } finally { Remove-ComparisonProfileStage $stage.Directory }
} finally { Remove-ComparisonProfileStage $pair.Directory }

$options = @{ Release = @{ version = $version; commit = $commit }; Scenario = 'cross-profile'; Language = 'eng' }
function Test-ProfileOverride([string]$Directory, [string]$Expected, [switch]$InspectionOnly) {
    try { $stage = & "$PSScriptRoot/new-comparison-run.ps1" @options -FixtureDir $Directory -InspectionOnly:$InspectionOnly }
    catch { if ($Expected -and $_.Exception.Message -like $Expected) { return }; throw }
    Remove-ComparisonProfileStage $stage.Directory
    if ($Expected) { throw "Invalid cross-profile override accepted. Expected $Expected" }
}
$profiles = & "$PSScriptRoot/new-comparison-run.ps1" @options
try {
    $account = Join-Path $profiles.Directory 'SlayTheSpire2/default/1'
    $one = "$account/modded/profile1/saves/history"
    $two = "$account/modded/profile2/saves/history"
    $three = "$account/modded/profile3/saves/history"
    # CrossProfileProbe opens these recordings by name.
    $active = Get-Item -LiteralPath "$one/1797513936.run"
    $collision = Get-Item -LiteralPath "$two/1797513936.run"
    $null = Get-Item -LiteralPath "$three/1797514382.run", "$three/1797358573.run"

    Test-ProfileOverride 'tests/inspection-histories/branch' '*overlapping filenames*'
    Test-ProfileOverride 'tests/comparison-fixtures/live-boots/histories' '*Profile 3*BOOTSCOMPASS197*' -InspectionOnly
    $customPair = New-Item -ItemType Directory -Path "$($profiles.Directory)/pair"
    $profiles.InspectionFixtures | Copy-Item -Destination $customPair.FullName
    # A tie with the newer Candy Gem run keeps the active profile first. A lower name does not.
    $original = Join-Path $customPair.FullName $profiles.InspectionFixtures[0].Name
    $candy = (Get-ComparisonFixture candy-gem).Files | Sort-Object Name -Descending | Select-Object -First 1
    $renamed = Rename-Item -LiteralPath $original -NewName $candy.Name -PassThru
    Test-ProfileOverride $customPair.FullName
    $renamed = Rename-Item -LiteralPath $renamed.FullName -NewName '0.run' -PassThru
    Test-ProfileOverride $customPair.FullName '*between the colliding runs*'
    Test-ProfileOverride $customPair.FullName -InspectionOnly
    # Underscore sorts after dot in ordinal order, unlike a culture-sensitive sort.
    $renamed = Rename-Item -LiteralPath $renamed.FullName -NewName "$($active.BaseName)_1.run" -PassThru
    Test-ProfileOverride $customPair.FullName '*between the colliding runs*'
    # The newest file can be local and still pair with Candy Gem in Profile 3.
    $newest = Rename-Item -LiteralPath $renamed.FullName -NewName '1797661169.run' -PassThru
    Copy-Item -LiteralPath $candy.FullName -Destination $newest.FullName -Force
    Test-ProfileOverride $customPair.FullName -InspectionOnly

    $cross = Get-ComparisonFixture cross-profile -GameBuild $gameBuild
    function Assert-ProfilesRejected([string]$Expected) {
        try { Assert-ComparisonProfiles $cross $account }
        catch { if ($_.Exception.Message -like $Expected) { return }; throw }
        throw "Invalid cross-profile library accepted. Expected $Expected"
    }
    Copy-Item -LiteralPath $active.FullName -Destination $collision.FullName -Force
    Assert-ProfilesRejected '*different route*'
    Copy-Item -LiteralPath $profiles.InspectionFixtures[0].FullName -Destination $collision.FullName -Force
    Assert-ProfilesRejected '*same filename and start time*'
    Copy-Item -LiteralPath $candy.FullName -Destination $collision.FullName -Force
    Assert-ProfilesRejected '*five runs on seed*'
    Copy-Item -LiteralPath (Get-ComparisonFixture standard).Files[0].FullName -Destination $collision.FullName -Force
    Assert-ProfilesRejected "*running game build $gameBuild*"
} finally {
    Remove-ComparisonProfileStage $profiles.Directory
}

$manual = (Get-ComparisonFixture inspection -GameBuild $gameBuild).Files
$case = Get-ComparisonCases -Scenario Inspection -Language ZHS -FixtureDir 'tests/inspection-histories/routes' -InspectionOnly
if ($case.Scenario -cne 'inspection' -or $case.Language -cne 'zhs') { throw 'The game requires lowercase scenario and language names.' }
$manualRetry = Get-ComparisonRetry $case 'game' '.cache/comparison-ui-host' -ExplicitLanguage
if ($manualRetry -notlike "& '*check-comparison-ui.ps1' -GameDir 'game' -Scenario 'inspection' -Language 'zhs' -FixtureDir 'tests/inspection-histories/routes' -InspectionOnly") {
    throw "Invalid inspection command: $manualRetry"
}
$customLibrary = (Get-ComparisonFixture $case.Scenario $case.FixtureDir $gameBuild).Files
if (($customLibrary.Name | Sort-Object) -join ',' -ne '1797618458.run,1797618460.run') {
    throw 'A custom inspection directory must replace the whole library exactly once.'
}
if (($manual.Name | Sort-Object -Unique).Count -ne $manual.Count) { throw 'Inspection filenames collide.' }
$seeds = $manual | ForEach-Object { (Get-Content -Raw -LiteralPath $_.FullName | ConvertFrom-Json).seed } | Group-Object
$expected = 'BOOTSCOMPASS197','SEEDLINEIRONCLADFAST3','DOCKS82200','CANDYGEM2330',
    'ORDINAL52976','DELIVERY3922','LEAFDRAW31','BELT981556'
if (($seeds | Where-Object Count -ne 2) -or (Compare-Object $expected $seeds.Name)) {
    throw "Unexpected inspection pairs: $($seeds.Name)"
}
$pair = (Get-ComparisonFixture decisions -GameBuild $gameBuild).Files
if ($pair.Count -ne 2) { throw 'Expected two routes for decision checks.' }
foreach ($scenario in $decisionPages + @('entry-inventory','timing-entry')) {
    if (Compare-Object $pair.FullName (Get-ComparisonFixture $scenario).Files.FullName) {
        throw "$scenario must use the decision routes."
    }
}
$boots = (Get-ComparisonFixture live-map -GameBuild $gameBuild).Files
if ($boots.Count -ne 2) { throw 'Expected the two live Boots routes.' }
foreach ($scenario in 'replay-profiles','run-end-victory','run-end-defeat','run-end-disabled','run-end-floor-one') {
    $alternate = Get-ComparisonFixture $scenario $boots[0].DirectoryName $gameBuild
    Assert-ComparisonFixtureBuild $alternate -Automated
    if (Compare-Object $alternate.Files.FullName $boots.FullName) { throw "$scenario ignored the replacement pair." }
}
$wing = (Get-ComparisonFixture decisions-wing).Files
$customWing = (Get-ComparisonFixture decisions-wing $boots[0].DirectoryName).Files
if (($wing.Name | Sort-Object) -join ',' -ne '1797618458.run,1797861591.run' -or
    (Compare-Object $customWing.FullName $boots.FullName)) {
    throw 'Use the recorded Wing pair unless a custom directory replaces both runs.'
}
$custom = Get-ComparisonFixture live-shop -GameBuild $gameBuild
$custom.Files = @($boots | Where-Object Name -eq '1797661074.run') + $manual[0]
Assert-ComparisonFixtureBuild $custom -Automated
$custom.Files += $manual[1]
Assert-FixtureRejected $custom '*live-shop requires exactly two*'
Assert-ComparisonFixtureBuild $custom
$coverage = Get-ChildItem -Path "$repo/tests/inspection-histories/coverage/*.run","$repo/tests/comparison-fixtures/potion-grants/histories/*.run"
foreach ($file in $coverage) {
    if ($file.FullName -notin $manual.FullName) { throw "Missing inspection recording $($file.Name)." }
}
$unclaimed = (Get-ComparisonFixture decisions-unclaimed).Files
foreach ($file in $pair + $boots + $coverage + $unclaimed) {
    $evidence = Get-Content -Raw -LiteralPath "$($file.FullName).json" | ConvertFrom-Json
    if ((Get-FileHash -LiteralPath $file.FullName).Hash -ne $evidence.sha256) { throw "History differs from evidence for $($file.Name)." }
    if (($file -in $coverage -or $file -in $unclaimed) -and $evidence.reference) {
        $partners = if ($file -in $unclaimed) { $unclaimed } else { $manual }
        $original = $partners | Where-Object Name -eq $evidence.reference.file
        if (!$original -or (Get-FileHash -LiteralPath $original.FullName).Hash -ne $evidence.reference.sha256) {
            throw "Missing original partner for $($file.Name)."
        }
    }
}
$a, $b = $pair | ForEach-Object { Get-Content -Raw -LiteralPath $_.FullName | ConvertFrom-Json }
if ($a.seed -cne $b.seed -or $a.ascension -ne 10 -or $b.ascension -ne 10 -or !$a.win -or !$b.win -or
    $a.seedline_comparison.environments[0].seedline_version -cne $b.seedline_comparison.environments[0].seedline_version) {
    throw 'Expected two same-seed wins on one Seedline version.'
}
foreach ($act in 0..2) {
    $left = $a.seedline_comparison.map_coords[$act]
    $right = $b.seedline_comparison.map_coords[$act]
    $split = 0
    for ($i = 0; $i -lt $left.Count; $i++) {
        if (($left[$i] -join ',') -ne ($right[$i] -join ',')) { $split++ }
    }
    if ($split -ne @(15,14,13)[$act]) { throw "Unexpected route divergence in Act $($act + 1): $split nodes." }
}

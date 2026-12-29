# Apply the same acceptance rules to fresh and reused renderer output.
function Assert-ComparisonResult($Result, [string]$Directory, [string[]]$Expected, [string]$Language) {
    if ($Result.status -cne 'passed' -or $Result.language -isnot [string] -or $Result.language -cne $Language -or
        $Result.checks -isnot [array] -or !$Result.checks -or $Result.completed -isnot [array] -or $Result.completed.Count -ne $Expected.Count) {
        throw "Expected $($Expected -join ',') ($Language). Got $($Result.status) [$($Result.completed.scenario -join ',')] ($($Result.language))."
    }
    $end = 0
    for ($i = 0; $i -lt $Expected.Count; $i++) {
        $case = $Result.completed[$i]
        if ($case.scenario -isnot [string] -or $case.scenario -cne $Expected[$i] -or
            $case.start -isnot [long] -or $case.end -isnot [long] -or $case.start -lt 0 -or ($i -gt 0 -and $case.start -ne $end) -or
            $case.end -le $case.start -or $case.end -gt $Result.checks.Count) {
            throw "Missing or invalid completion for $($Expected[$i]) ($Language)."
        }
        $end = $case.end
        $required = switch ($case.scenario) {
            'decisions-agreement' { 'agreement','agreement-breakdown','agreement-swapped' }
            'decisions-cards' { 'decisions-card-inspect','decisions-routes' }
            'decisions-potions' { 'decisions-linked-drops','decisions-replacement-discarded' }
            'decisions-rooms' { 'decisions-relic-inspect','decisions-symbol' }
            'decisions-shop' { 'shop-removal-right','shop-courier-left','shop-purchases','shop-removal-left','shop-courier-right','shop-different-stock-filtered' }
            'fight-ordinals' { 'fight-unknown','fight-normal','fight-reset','fight-fourth','fight-second-elite','fight-elite','fight-fourth-elite','fight-boss-room' }
            'event-ordinals' { 'event-ancient-room','event-first','event-second','event-third' }
            'unknown-ordinals' { 'unknown-event','unknown-fight','unknown-reset','unknown-chest' }
            'potion-checks' { 'drop-miss','drop-hit','drop-skipped' }
            'potion-effects' { 'effect-attack','effect-power' }
        }
        foreach ($name in $required) {
            if ("$name screenshot" -cnotin $Result.checks[$case.start..($case.end - 1)]) { throw "Missing $name screenshot for $($case.scenario)." }
        }
    }
    if ($end -ne $Result.checks.Count) { throw 'Unattributed checks after the last comparison handler.' }
    foreach ($check in $Result.checks -clike '* screenshot') {
        $path = Join-Path $Directory ($check -creplace ' screenshot$', '.png')
        if (![IO.File]::Exists($path) -or !(Get-Item -LiteralPath $path).Length) { throw "Missing $check." }
    }
}

param([Parameter(Mandatory)][string]$GameDir)
$ErrorActionPreference = 'Stop'

# Use a warm build and host cache for timing. Each fresh run includes launcher setup and cleanup.
$order = 'fight-ordinals','event-ordinals','unknown-ordinals','potion-checks','potion-effects'
$languages = 'eng','zhs'
$baseline = @{}
$times = @{}
foreach ($mode in 'isolated','grouped','reversed') {
    $isolated = $mode -eq 'isolated'
    $requested = if ($mode -eq 'reversed') { $order[($order.Count - 1)..0] } else { $order }
    $directories = @()
    $timer = [Diagnostics.Stopwatch]::StartNew()
    & "$PSScriptRoot/check-comparison-ui.ps1" -GameDir $GameDir -Parallel -Isolated:$isolated `
        -Scenario $requested -Language $languages | ForEach-Object {
            if ($_ -match '^Rendering .+ on a private desktop in (.+)$') { $directories += $Matches[1] }
            $_
        }
    $timer.Stop()
    $times[$mode] = $timer.Elapsed.TotalSeconds
    $launches = if ($isolated) { $order.Count * $languages.Count } else { $languages.Count }
    if ($directories.Count -ne $launches) { throw "Expected $launches launches in $mode. Got $($directories.Count)." }

    $seen = @{}
    foreach ($dir in $directories) {
        $result = Get-Content -Raw -LiteralPath "$dir/result.json" | ConvertFrom-Json
        if ($isolated) {
            if ($result.completed.Count -ne 1) { throw "Expected one isolated case in $dir." }
        } elseif (($result.completed.scenario -join ',') -cne ($requested -join ',')) {
            throw "Wrong case order in $dir."
        }
        $shots = $result.checks -clike '* screenshot' -creplace ' screenshot$', '.png'
        if (Compare-Object $shots (Get-ChildItem -LiteralPath $dir -File -Filter '*.png').Name -CaseSensitive) {
            throw "Screenshot files differ from the recorded checks in $dir."
        }
        $start = $result.completed[0].start
        if ($start -le 0) { throw "Missing setup in $dir." }
        # Passing layout checks include subpixel coordinates such as 389.99988 instead of 390.
        $setup = $result.checks[0..($start - 1)] -creplace '\d+\.\d+(?=[,)])', {
            [Math]::Round([double]$_.Value, 3).ToString([Globalization.CultureInfo]::InvariantCulture)
        }
        foreach ($case in $result.completed) {
            $key = "$($case.scenario) ($($result.language))"
            if ($case.scenario -cnotin $order -or $result.language -cnotin $languages -or $seen[$key]) {
                throw "Unexpected or repeated $key in $mode."
            }
            $seen[$key] = $true
            $checks = ConvertTo-Json -InputObject $result.checks[$case.start..($case.end - 1)] -Compress
            if ($isolated) {
                $baseline[$key] = @{ Setup = $setup; Checks = $checks }
                continue
            }
            if ($baseline[$key].Checks -cne $checks) { throw "Checks differ from isolated $key in $dir." }
            # Shared setup follows potion-effects and must also cover every other isolated setup.
            $diff = Compare-Object $baseline[$key].Setup $setup -CaseSensitive
            if ($diff -and ($case.scenario -eq 'potion-effects' -or '<=' -in $diff.SideIndicator)) {
                throw "Shared setup differs from isolated $key in $dir."
            }
        }
    }
    Write-Output ('{0} passed in {1:F2}s with {2} launches.' -f $mode, $times[$mode], $launches)
}
foreach ($mode in 'grouped','reversed') {
    Write-Output ('{0} matched isolated checks and screenshot names in {1:P1} of the time.' -f $mode, ($times[$mode] / $times.isolated))
}

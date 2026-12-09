$ErrorActionPreference = 'Stop'
$csv = New-TemporaryFile
$item = @{ result = 1; publishedfileid = '3843171761'; subscriptions = 0; lifetime_subscriptions = 8; views = 0 }
function Invoke-RestMethod { @{ response = @{ publishedfiledetails = @($item) } } }
function Invoke-WebRequest { @{ Content = $html } }

try {
    $headline = '<div class="changelog headline">'
    $versioned = $headline + '<p id="1"><b>v0.2.1</b>'
    $html = $versioned
    & "$PSScriptRoot/record-workshop-stats.ps1" $csv
    $html = $headline + '<p id="2">No version' + $versioned
    $item.lifetime_subscriptions = -1
    $item.Remove('views')
    & "$PSScriptRoot/record-workshop-stats.ps1" $csv

    foreach ($bad in @(@{ result = 9 }, @{ publishedfileid = '111' }, @{ subscriptions = $null })) {
        $original = $item
        $item = $item.Clone()
        foreach ($key in $bad.Keys) { $item[$key] = $bad[$key] }
        try {
            & "$PSScriptRoot/record-workshop-stats.ps1" $csv
            throw 'Accepted invalid Workshop item details.'
        } catch {
            if ($_.Exception.Message -notlike 'Steam did not return*') { throw }
        }
        $item = $original
    }

    $rows = @(Get-Content -LiteralPath $csv)
    if ($rows.Count -ne 2 -or $rows[0] -notmatch ',0,v0\.2\.1,github_actions,8,0$' -or
        $rows[1] -notmatch ',0,,github_actions,,$') {
        throw "Unexpected observations: $rows"
    }
    Clear-Content -LiteralPath $csv
    & "$PSScriptRoot/record-workshop-stats.ps1" $csv -OncePerHour -Source cloudflare
    $item.result = 9
    & "$PSScriptRoot/record-workshop-stats.ps1" $csv -OncePerHour
    $hourly = @(Get-Content -LiteralPath $csv)
    if ($hourly.Count -ne 1 -or $hourly[0] -notmatch ',cloudflare,,') { throw "Duplicate or mislabeled sample: $hourly" }
    Set-Content -LiteralPath $csv -Value @(
        'observed_at,subscribers,workshop_notes_version,source,lifetime_subscriptions,views'
        '2026-12-01T04:00:00Z,50,,manual,,'
        '2026-12-07T03:59:00Z,98,,github_actions,,'
        '2026-12-07T04:40:00Z,95,,github_actions,,'
        '2026-12-08,90,,manual,,'
        '2026-12-08T05:00:00Z,91,,github_actions,123,254'
    )
    $report = & "$PSScriptRoot/show-workshop-stats.ps1" -CsvPath $csv -Now '2026-12-08T06:30:00Z'
    if ($report[0] -notlike '*(90 minutes ago)' -or $report[2] -notlike '1-day net growth: -4 *' -or
        $report[3] -notlike '7-day net growth: +41 *') { throw "Unexpected diagnostics: $report" }
    $fixture = Get-Content -LiteralPath $csv
    Set-Content -LiteralPath $csv -Value $fixture[0,2,4,5]
    $sparse = & "$PSScriptRoot/show-workshop-stats.ps1" -CsvPath $csv
    if ($sparse[2] -ne '1-day net growth: unavailable' -or $sparse[3] -ne '7-day net growth: unavailable') {
        throw "Sparse history produced a baseline: $sparse"
    }
} finally {
    Remove-Item -LiteralPath $csv
}

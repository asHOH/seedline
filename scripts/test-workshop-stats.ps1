$ErrorActionPreference = 'Stop'
$csv = New-TemporaryFile
$item = @{ result = 1; publishedfileid = '3843171761'; subscriptions = 0 }
function Invoke-RestMethod { @{ response = @{ publishedfiledetails = @($item) } } }
function Invoke-WebRequest { @{ Content = $html } }

try {
    $headline = '<div class="changelog headline">'
    $versioned = $headline + '<p id="1"><b>v0.2.1</b>'
    $html = $versioned
    & "$PSScriptRoot/record-workshop-stats.ps1" $csv
    $html = $headline + '<p id="2">No version' + $versioned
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
    if ($rows.Count -ne 2 -or $rows[0] -notmatch ',0,v0\.2\.1,github_actions$' -or
        $rows[1] -notmatch ',0,,github_actions$') {
        throw "Unexpected observations: $rows"
    }
} finally {
    Remove-Item -LiteralPath $csv
}

param([string]$CsvPath, [DateTimeOffset]$Now = [DateTimeOffset]::UtcNow)

$ErrorActionPreference = 'Stop'
if ($CsvPath) {
    $rows = Import-Csv -LiteralPath $CsvPath
} else {
    $url = 'https://raw.githubusercontent.com/asHOH/seedline/stats/subscribers.csv'
    $rows = (Invoke-WebRequest -Uri $url).Content | ConvertFrom-Csv
}

# The date-only manual row cannot locate an hourly baseline.
$samples = @($rows | Where-Object { $_.observed_at -like '*T*' })
$latest = $samples[-1]
$end = [DateTimeOffset]::Parse($latest.observed_at)
"Latest sample: $($latest.observed_at) ($([math]::Floor(($Now - $end).TotalMinutes)) minutes ago)"
"Current subscribers: $($latest.subscribers)"
foreach ($days in 1, 7) {
    $target = $end.AddDays(-$days)
    $baseline = $samples | Where-Object {
        [math]::Abs(([DateTimeOffset]::Parse($_.observed_at) - $target).TotalMinutes) -le 60
    } | Sort-Object { [math]::Abs(([DateTimeOffset]::Parse($_.observed_at) - $target).TotalSeconds) } | Select-Object -First 1
    if ($baseline) {
        $delta = [long]$latest.subscribers - [long]$baseline.subscribers
        "${days}-day net growth: $($delta.ToString('+0;-0;0')) (from $($baseline.observed_at))"
    } else {
        "${days}-day net growth: unavailable"
    }
}

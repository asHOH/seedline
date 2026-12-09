param(
    [Parameter(Mandatory)][string]$CsvPath,
    [ValidateSet('github_actions', 'cloudflare')][string]$Source = 'github_actions',
    [switch]$OncePerHour
)

$ErrorActionPreference = 'Stop'
if ($OncePerHour) {
    $hour = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:')
    if (Select-String -LiteralPath $CsvPath -Pattern "^$hour" -Quiet) {
        Write-Host 'This UTC hour already has an observation.'
        return
    }
}
$itemId = (Get-Content -Raw -LiteralPath "$PSScriptRoot/../workshop/mod_id.txt").Trim()
$request = @{ TimeoutSec = 20; MaximumRetryCount = 2; RetryIntervalSec = 2 }
$response = Invoke-RestMethod @request -Method Post -Uri 'https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/' -Body @{
    itemcount = 1
    'publishedfileids[0]' = $itemId
}
$item = $response.response.publishedfiledetails[0]
$integerCount = $item.subscriptions -is [long] -or $item.subscriptions -is [int]
if ($item.result -ne 1 -or $item.publishedfileid -ne $itemId -or
    -not $integerCount -or $item.subscriptions -lt 0) {
    throw 'Steam did not return a current subscriber count for Seedline.'
}
$observedAt = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')

$counters = foreach ($field in 'lifetime_subscriptions', 'views') {
    $value = $item.$field
    if (($value -is [long] -or $value -is [int]) -and $value -ge 0) {
        $value
    } else {
        Write-Warning "Steam did not return a valid $field. Leaving it blank."
        ''
    }
}

$version = ''
try {
    $page = Invoke-WebRequest @request -Uri "https://steamcommunity.com/sharedfiles/filedetails/changelog/${itemId}?l=english"
    # Limit the search to the newest update, even when its notes have no version.
    $newest = ($page.Content -split '<div class="changelog headline">', 3)[1]
    if ($newest -notmatch '<p id="\d+">\s*<b>(v\d+\.\d+\.\d+)</b>') {
        throw 'No version heading in the latest Workshop change note.'
    }
    $version = $Matches[1]
} catch {
    $message = 'Workshop notes version unavailable. Recorded the subscriber count without a version.'
    Write-Warning "$message $_"
    if ($env:GITHUB_STEP_SUMMARY) { Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Value $message }
}

Add-Content -LiteralPath $CsvPath -Value "$observedAt,$($item.subscriptions),$version,$Source,$($counters -join ',')"

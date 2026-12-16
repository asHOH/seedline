param(
    [Parameter(Mandatory)][uint64]$ItemId,
    [int]$TimeoutSec = 5
)
$ErrorActionPreference = 'Stop'
$timeouts = @{ TimeoutSec = $TimeoutSec }
if ($PSVersionTable.PSVersion -ge '7.4') { $timeouts.OperationTimeoutSeconds = $TimeoutSec }
$response = Invoke-RestMethod @timeouts -Method Post -Uri 'https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/' -Body @{
    itemcount = 1
    'publishedfileids[0]' = $ItemId
}
$remote = $response.response.publishedfiledetails[0]
if ($remote.result -ne 1 -or [uint64]$remote.publishedfileid -ne $ItemId -or $remote.visibility -ne 0 -or
    $remote.banned -or [uint64]$remote.hcontent_file -eq 0 -or [long]$remote.time_updated -le 0) {
    throw 'Public Workshop manifest unavailable.'
}
$remote

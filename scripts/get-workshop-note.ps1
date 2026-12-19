param(
    [Parameter(Mandatory)][uint64]$ItemId,
    [Parameter(Mandatory)][string]$ChangeNote
)
$ErrorActionPreference = 'Stop'
$timeouts = @{ TimeoutSec = 10 }
if ($PSVersionTable.PSVersion -ge '7.4') { $timeouts.OperationTimeoutSeconds = 10 }
$page = Invoke-WebRequest @timeouts -Uri "https://steamcommunity.com/sharedfiles/filedetails/changelog/${ItemId}?l=english"
$latest = ($page.Content -split '<div class="changelog headline">', 3)[1]
if ($latest -notmatch '(?s)<p id="(\d+)">(.*?)</p>') { throw 'Latest public change note unavailable.' }
$timestamp = [long]$Matches[1]
$actual = [Net.WebUtility]::HtmlDecode(($Matches[2] -replace '<br\s*/?>', "`n" -replace '</?b>', ''))
if ($actual.Trim().ReplaceLineEndings() -cne ($ChangeNote -replace '\[/?b\]', '').Trim().ReplaceLineEndings()) {
    throw 'Public Workshop change note differs from the staged update.'
}
[pscustomobject]@{ time_updated = $timestamp }

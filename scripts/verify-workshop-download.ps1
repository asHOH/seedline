<#
.SYNOPSIS
Downloads Seedline from Steam Workshop and verifies its files match a packaged release archive.
.EXAMPLE
./scripts/verify-workshop-download.ps1 -GameDir 'D:/Games/Slay the Spire 2'
./scripts/verify-workshop-download.ps1 -GameDir 'D:/Games/Slay the Spire 2' -Archive 'artifacts/Seedline-0.2.8.zip'
#>
param(
    [Parameter(Mandatory = $true)][string]$GameDir,
    [string]$Archive,
    [string]$ChangeNote,
    [string]$StagedContent,
    [long]$PublishedAfter = 0
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$itemId = [ulong]0
if (![ulong]::TryParse(([IO.File]::ReadAllText("$repo/workshop/mod_id.txt").Trim()), [ref]$itemId) -or $itemId -eq 0) {
    throw 'workshop/mod_id.txt must contain the existing Workshop item ID.'
}

if ($ChangeNote) {
    $remote = & "$PSScriptRoot/get-workshop-manifest.ps1" -ItemId $itemId
    if ([long]$remote.time_updated -le $PublishedAfter) { throw 'Still seeing the previous public Workshop revision.' }
    Write-Output "[$(Get-Date -Format o)] Public Workshop manifest $($remote.hcontent_file) available."
}

$manifest = Get-Content -Raw -LiteralPath "$repo/src/Seedline/Seedline.json" | ConvertFrom-Json
if (!$Archive) { $Archive = Join-Path $repo "artifacts/Seedline-$($manifest.version).zip" }
$Archive = (Resolve-Path -LiteralPath $Archive).Path

$expectedHashes = [ordered]@{}
$expectedNames = @('LICENSE', 'Seedline.dll', 'Seedline.json')
$zip = [IO.Compression.ZipFile]::OpenRead($Archive)
try {
    $expectedEntries = @($expectedNames | ForEach-Object { "Seedline/$_" })
    if ((@($zip.Entries.FullName | Sort-Object) -join ',') -cne ($expectedEntries -join ',')) {
        throw 'Release archive must contain only LICENSE, Seedline.dll, and Seedline.json under Seedline/.'
    }
    foreach ($name in $expectedNames) {
        $stream = $zip.GetEntry("Seedline/$name").Open()
        try {
            $sha = [Security.Cryptography.SHA256]::Create()
            try { $expectedHashes[$name] = [Convert]::ToHexString($sha.ComputeHash($stream)) }
            finally { $sha.Dispose() }
        }
        finally { $stream.Dispose() }
    }
}
finally { $zip.Dispose() }

# Reuse the Steam SDK shipped with the game. Steam must be running and signed in.
$managed = Join-Path (Resolve-Path -LiteralPath $GameDir).Path 'data_sts2_windows_x86_64'
[Reflection.Assembly]::LoadFrom((Join-Path $managed 'Steamworks.NET.dll')) | Out-Null
[Runtime.InteropServices.NativeLibrary]::Load((Join-Path $managed 'steam_api64.dll')) | Out-Null
$previousAppId = $env:SteamAppId
$initialized = $false
$callback = $null
$notesJob = $null
try {
    if ($ChangeNote) {
        $notesJob = Start-ThreadJob -ArgumentList $itemId -ScriptBlock {
            param($id)
            $timeouts = @{ TimeoutSec = 10 }
            if ($PSVersionTable.PSVersion -ge '7.4') { $timeouts.OperationTimeoutSeconds = 10 }
            $page = Invoke-WebRequest @timeouts -ErrorAction Stop -Uri "https://steamcommunity.com/sharedfiles/filedetails/changelog/${id}?l=english"
            $page.Content
        }
    }
    $env:SteamAppId = '2868840'
    $errorText = ''
    if ([Steamworks.SteamAPI]::InitEx([ref]$errorText) -ne [Steamworks.ESteamAPIInitResult]::k_ESteamAPIInitResult_OK) {
        throw "Steam initialization failed: $errorText"
    }
    $initialized = $true
    $item = [Steamworks.PublishedFileId_t]::new($itemId)
    $completion = @{ Done = $false; Result = $null }
    $callback = [Steamworks.Callback[Steamworks.DownloadItemResult_t]]::Create({
        param($result)
        if ($result.m_nPublishedFileId.m_PublishedFileId -eq $itemId) {
            $completion.Result = $result.m_eResult
            $completion.Done = $true
        }
    }.GetNewClosure())
    Write-Output "Initial Workshop item state: $([Steamworks.SteamUGC]::GetItemState($item))"
    if (![Steamworks.SteamUGC]::DownloadItem($item, $true)) {
        throw 'Steam rejected the download request.'
    }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while (!$completion.Done) {
        [Steamworks.SteamAPI]::RunCallbacks()
        if ($timer.Elapsed.TotalSeconds -ge 60) { throw [TimeoutException]::new('Workshop download callback timed out.') }
        Start-Sleep -Milliseconds 100
    }
    if ($completion.Result -ne [Steamworks.EResult]::k_EResultOK) {
        throw "Workshop download failed: $($completion.Result)"
    }
    $size = [ulong]0
    $folder = ''
    $timestamp = [uint]0
    if (![Steamworks.SteamUGC]::GetItemInstallInfo($item, [ref]$size, [ref]$folder, 4096, [ref]$timestamp)) {
        throw 'Steam returned no installed item details.'
    }
    foreach ($name in $expectedNames) {
        $installedPath = Join-Path $folder $name
        if (!(Test-Path -LiteralPath $installedPath)) {
            throw "Downloaded Workshop folder is missing $name."
        }
        $actual = (Get-FileHash -LiteralPath $installedPath -Algorithm SHA256).Hash
        if ($StagedContent -and $actual -cne (Get-FileHash -LiteralPath "$StagedContent/$name").Hash) {
            throw "Downloaded $name does not match the staged update."
        }
        if ($actual -cne $expectedHashes[$name]) {
            throw "Downloaded $name does not match $(Split-Path -Leaf $Archive)."
        }
    }
    if ($ChangeNote) {
        Write-Output "[$(Get-Date -Format o)] Workshop download hashes verified."
        if ($remote.time_updated -ne $timestamp -or $remote.file_size -ne $size) {
            throw 'Public Workshop manifest does not match the download.'
        }
        $content = Receive-Job -Job $notesJob -Wait -ErrorAction Stop
        $latest = ($content -split '<div class="changelog headline">', 3)[1]
        if ($latest -notmatch "(?s)<p id=`"$timestamp`">(.*?)</p>") { throw 'Latest public change note unavailable.' }
        $actualNote = [Net.WebUtility]::HtmlDecode(($Matches[1] -replace '<br\s*/?>', "`n" -replace '</?b>', ''))
        if ($actualNote.Trim().ReplaceLineEndings() -cne ($ChangeNote -replace '\[/?b\]', '').Trim().ReplaceLineEndings()) {
            throw 'Public Workshop change note differs from the staged update.'
        }
    }
    Write-Output "Downloaded Workshop item $itemId matches $(Split-Path -Leaf $Archive). Folder: $folder; timestamp: $timestamp; size: $size"
}
finally {
    if ($callback) { $callback.Dispose() }
    if ($initialized) { [Steamworks.SteamAPI]::Shutdown() }
    $env:SteamAppId = $previousAppId
    if ($notesJob) { Remove-Job -Job $notesJob -Force }
}

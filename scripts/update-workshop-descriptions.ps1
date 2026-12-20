param([Parameter(Mandatory = $true)][string]$GameDir)
$ErrorActionPreference = 'Stop'
$source = Join-Path (Split-Path -Parent $PSScriptRoot) 'workshop'
$itemId = [ulong][IO.File]::ReadAllText("$source/mod_id.txt").Trim()
if (!$itemId) { throw 'mod_id.txt must contain the existing Workshop item ID.' }
$titles = Get-Content -Raw -LiteralPath "$source/titles.json" | ConvertFrom-Json -AsHashtable
$descriptions = [ordered]@{}
foreach ($language in 'english', 'schinese') {
    $title = $titles[$language]
    if ($title -isnot [string] -or [string]::IsNullOrWhiteSpace($title) -or $title.Contains([char]0)) {
        throw "$language title must be a nonempty string with no NUL."
    }
    $text = [IO.File]::ReadAllText("$source/descriptions/$language.bbcode").Trim()
    if (!$text -or $text.Contains([char]0) -or [Text.Encoding]::UTF8.GetByteCount($text) -ge 8000) {
        throw "$language description must contain 1–7999 UTF-8 bytes and no NUL."
    }
    $descriptions[$language] = $text
}

. "$PSScriptRoot/wait-steam-call.ps1"

function Get-WorkshopTitle([string]$Language) {
    $query = [Steamworks.SteamUGC]::CreateQueryUGCDetailsRequest([Steamworks.PublishedFileId_t[]]@($id), 1)
    try {
        if (![Steamworks.SteamUGC]::SetLanguage($query, $Language)) { throw 'Steam rejected the language.' }
        $response = Wait-SteamCall ([Steamworks.SteamUGC]::SendQueryUGCRequest($query)) ([Steamworks.CallResult[Steamworks.SteamUGCQueryCompleted_t]])
        $details = [Steamworks.SteamUGCDetails_t]::new()
        if ($response.m_unNumResultsReturned -ne 1 -or
            ![Steamworks.SteamUGC]::GetQueryUGCResult($query, 0, [ref]$details) -or
            $details.m_eResult -ne [Steamworks.EResult]::k_EResultOK -or
            $details.m_nConsumerAppID -ne $app -or $details.m_nPublishedFileId -ne $id -or
            [string]::IsNullOrWhiteSpace($details.m_rgchTitle)) {
            throw 'Steam did not return the expected listing.'
        }
        $details.m_rgchTitle
    }
    finally { [Steamworks.SteamUGC]::ReleaseQueryUGCRequest($query) | Out-Null }
}

function Confirm-WorkshopTitle([string]$Language, [string]$Title) {
    foreach ($delay in 0, 1, 2) {
        if ($delay) { Start-Sleep -Seconds $delay }
        try {
            if ((Get-WorkshopTitle $Language) -ceq $Title) { return $true }
            $reason = 'Steam still reports a different title.'
        }
        catch { $reason = $_.Exception.Message }
    }
    Write-Warning "Could not confirm the $Language title change. $reason"
    return $false
}

function Invoke-WorkshopSearch([hashtable]$Published) {
    try {
        $python = if (Get-Command uv -ErrorAction SilentlyContinue) { uv python find --offline --no-project } else { 'python3' }
        & $python -B -X utf8 "$PSScriptRoot/workshop_search.py" "$itemId" "$($Published.english)" "$($Published.schinese)"
        if ($LASTEXITCODE) { throw "Python exited with code $LASTEXITCODE." }
    }
    catch { Write-Warning "Workshop search check unavailable. $_" }
}

# Reuse the Steam SDK shipped with the game. Steam must be running and signed in.
$managed = Join-Path (Resolve-Path -LiteralPath $GameDir).Path 'data_sts2_windows_x86_64'
[Reflection.Assembly]::LoadFrom((Join-Path $managed 'Steamworks.NET.dll')) | Out-Null
[Runtime.InteropServices.NativeLibrary]::Load((Join-Path $managed 'steam_api64.dll')) | Out-Null
$previousAppId = $env:SteamAppId
$initialized = $false
$changed = $false
try {
    $env:SteamAppId = '2868840'
    $errorText = ''
    if ([Steamworks.SteamAPI]::InitEx([ref]$errorText) -ne [Steamworks.ESteamAPIInitResult]::k_ESteamAPIInitResult_OK) {
        throw "Steam initialization failed: $errorText"
    }
    $initialized = $true
    $app = [Steamworks.AppId_t]::new(2868840)
    $id = [Steamworks.PublishedFileId_t]::new($itemId)
    # The public storefront and search index may still show a previous publication.
    $published = @{}
    foreach ($language in $descriptions.Keys) {
        try { $published[$language] = Get-WorkshopTitle $language }
        catch { Write-Warning "Cannot detect whether the $language title changed. $_" }
    }
    foreach ($language in $descriptions.Keys) {
        $update = [Steamworks.SteamUGC]::StartItemUpdate($app, $id)
        if (![Steamworks.SteamUGC]::SetItemUpdateLanguage($update, $language) -or
            ![Steamworks.SteamUGC]::SetItemTitle($update, $titles[$language]) -or
            ![Steamworks.SteamUGC]::SetItemDescription($update, $descriptions[$language])) {
            throw "Steam rejected the $language title or description."
        }
        $result = Wait-SteamCall ([Steamworks.SteamUGC]::SubmitItemUpdate($update, $null)) ([Steamworks.CallResult[Steamworks.SubmitItemUpdateResult_t]])
        if ($result.m_bUserNeedsToAcceptWorkshopLegalAgreement) {
            throw 'Accept the Workshop agreement in Steam before retrying.'
        }
        Write-Output "Updated $language title and description for Workshop item $itemId."
        $previousTitle = $published[$language]
        $published[$language] = $titles[$language]
        if ($previousTitle -and $previousTitle -cne $titles[$language] -and
            (Confirm-WorkshopTitle $language $titles[$language])) {
            $changed = $true
        }
    }
}
finally {
    if ($initialized) { [Steamworks.SteamAPI]::Shutdown() }
    $env:SteamAppId = $previousAppId
    # A later language can fail after the first title is already live.
    if ($changed) { Invoke-WorkshopSearch $published }
}

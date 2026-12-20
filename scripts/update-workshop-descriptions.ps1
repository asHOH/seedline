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

# Reuse the Steam SDK shipped with the game. Steam must be running and signed in.
$managed = Join-Path (Resolve-Path -LiteralPath $GameDir).Path 'data_sts2_windows_x86_64'
[Reflection.Assembly]::LoadFrom((Join-Path $managed 'Steamworks.NET.dll')) | Out-Null
[Runtime.InteropServices.NativeLibrary]::Load((Join-Path $managed 'steam_api64.dll')) | Out-Null
$previousAppId = $env:SteamAppId
$initialized = $false
try {
    $env:SteamAppId = '2868840'
    $errorText = ''
    if ([Steamworks.SteamAPI]::InitEx([ref]$errorText) -ne [Steamworks.ESteamAPIInitResult]::k_ESteamAPIInitResult_OK) {
        throw "Steam initialization failed: $errorText"
    }
    $initialized = $true
    $app = [Steamworks.AppId_t]::new(2868840)
    $id = [Steamworks.PublishedFileId_t]::new($itemId)
    foreach ($language in $descriptions.Keys) {
        $update = [Steamworks.SteamUGC]::StartItemUpdate($app, $id)
        if (![Steamworks.SteamUGC]::SetItemUpdateLanguage($update, $language) -or
            ![Steamworks.SteamUGC]::SetItemTitle($update, $titles[$language]) -or
            ![Steamworks.SteamUGC]::SetItemDescription($update, $descriptions[$language])) {
            throw "Steam rejected the $language title or description."
        }
        $call = [Steamworks.SteamUGC]::SubmitItemUpdate($update, $null)
        $result = Wait-SteamCall $call ([Steamworks.CallResult[Steamworks.SubmitItemUpdateResult_t]]) -Submission "Workshop $language submission"
        if ($result.m_bUserNeedsToAcceptWorkshopLegalAgreement) {
            throw "Accept the Workshop agreement in Steam before retrying the $language update."
        }
        Write-Output "Submitted $language title and description for Workshop item $itemId."
    }
}
finally {
    if ($initialized) { [Steamworks.SteamAPI]::Shutdown() }
    $env:SteamAppId = $previousAppId
}

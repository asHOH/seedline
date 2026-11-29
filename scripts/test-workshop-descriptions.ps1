param([switch]$InChildProcess)
$ErrorActionPreference = 'Stop'
# Keep the fake SDK out of the verifier's process.
if (!$InChildProcess) {
    $pwsh = (Get-Process -Id $PID).Path
    & $pwsh -NoProfile -File $PSCommandPath -InChildProcess
    if ($LASTEXITCODE) { throw 'Workshop localized-page checks failed.' }
    return
}

$repo = Split-Path -Parent $PSScriptRoot
$fixture = Join-Path $repo ('.cache/workshop-description-tests/' + [guid]::NewGuid().ToString())
New-Item -ItemType Directory -Path "$fixture/scripts", "$fixture/workshop/descriptions", "$fixture/game" -Force | Out-Null
$script = Get-Content -Raw -LiteralPath "$PSScriptRoot/update-workshop-descriptions.ps1"
$tokens = $null
$parseErrors = $null
$ast = [Management.Automation.Language.Parser]::ParseInput($script, [ref]$tokens, [ref]$parseErrors)
if ($parseErrors) { throw "Updater syntax errors: $parseErrors" }
# Execute the updater unchanged except for loading the real managed/native SDK.
$loads = @($ast.EndBlock.Statements | Where-Object {
    $_.Extent.Text -match '^\[(Reflection\.Assembly|Runtime\.InteropServices\.NativeLibrary)\]::Load'
})
if ($loads.Count -ne 2) { throw 'Expected two SDK-loading statements.' }
foreach ($load in ($loads | Sort-Object { $_.Extent.StartOffset } -Descending)) {
    $script = $script.Remove($load.Extent.StartOffset, $load.Extent.EndOffset - $load.Extent.StartOffset)
}
$script | Set-Content -LiteralPath "$fixture/scripts/update-workshop-descriptions.ps1"
'1234567890' | Set-Content -LiteralPath "$fixture/workshop/mod_id.txt"
foreach ($language in 'english', 'schinese') {
    "  $language description`n" | Set-Content -LiteralPath "$fixture/workshop/descriptions/$language.bbcode"
}

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
namespace Steamworks {
    public enum ESteamAPIInitResult { k_ESteamAPIInitResult_OK }
    public enum EResult { k_EResultOK = 1 }
    public enum SteamAPICall_t { Invalid, Valid }
    public struct AppId_t { public uint Value; public AppId_t(uint value) { Value = value; } }
    public struct PublishedFileId_t { public ulong Value; public PublishedFileId_t(ulong value) { Value = value; } }
    public struct SubmitItemUpdateResult_t {
        public EResult m_eResult;
        public bool m_bUserNeedsToAcceptWorkshopLegalAgreement;
    }
    public static class SteamAPI {
        public static readonly List<string> Calls = new List<string>();
        public static ESteamAPIInitResult InitEx(ref string error) {
            Calls.Add("init"); return ESteamAPIInitResult.k_ESteamAPIInitResult_OK;
        }
        public static void RunCallbacks() { throw new Exception("Mock completion was not delivered."); }
        public static void Shutdown() { Calls.Add("shutdown"); }
    }
    public static class SteamUGC {
        public static string RejectTitleLanguage;
        private static string language;
        public static long StartItemUpdate(AppId_t app, PublishedFileId_t item) {
            SteamAPI.Calls.Add($"start:{app.Value}:{item.Value}"); return 1;
        }
        public static bool SetItemUpdateLanguage(long update, string value) {
            language = value; SteamAPI.Calls.Add($"language:{value}"); return true;
        }
        public static bool SetItemTitle(long update, string value) {
            SteamAPI.Calls.Add($"title:{language}:{value}"); return language != RejectTitleLanguage;
        }
        public static bool SetItemDescription(long update, string value) {
            SteamAPI.Calls.Add($"description:{language}:{value}"); return true;
        }
        public static SteamAPICall_t SubmitItemUpdate(long update, string note) {
            if (!string.IsNullOrEmpty(note)) throw new Exception("Unexpected release note.");
            SteamAPI.Calls.Add($"submit:{language}"); return SteamAPICall_t.Valid;
        }
    }
    public sealed class CallResult<T> : IDisposable {
        private Action<T, bool> callback;
        public static CallResult<T> Create(Action<T, bool> callback) {
            return new CallResult<T> { callback = callback };
        }
        public void Set(SteamAPICall_t call, object unused) {
            callback((T)(object)new SubmitItemUpdateResult_t { m_eResult = EResult.k_EResultOK }, false);
        }
        public void Dispose() { SteamAPI.Calls.Add("dispose"); }
    }
}
'@

function Invoke-Updater([hashtable]$Titles, [string]$ExpectedError) {
    $Titles | ConvertTo-Json | Set-Content -LiteralPath "$fixture/workshop/titles.json"
    [Steamworks.SteamAPI]::Calls.Clear()
    $previousAppId = $env:SteamAppId
    $failure = $null
    try { & "$fixture/scripts/update-workshop-descriptions.ps1" -GameDir "$fixture/game" | Out-Null }
    catch { $failure = $_.Exception.Message }
    if ($env:SteamAppId -cne $previousAppId) { throw 'Updater did not restore SteamAppId.' }
    if ($ExpectedError) {
        if ($failure -notlike $ExpectedError) { throw "Expected '$ExpectedError', got '$failure'." }
    } elseif ($failure) { throw $failure }
}

$titles = @{ english = 'Test mod'; schinese = '测试模组' }
Invoke-Updater $titles
$expected = @('init') + @(foreach ($language in 'english', 'schinese') {
    'start:2868840:1234567890'
    "language:$language"
    "title:${language}:$($titles[$language])"
    "description:${language}:$language description"
    "submit:$language"
    'dispose'
}) + @('shutdown')
if (([Steamworks.SteamAPI]::Calls -join "`n") -cne ($expected -join "`n")) {
    throw "Updater did not submit both localized titles and descriptions in order: $([Steamworks.SteamAPI]::Calls -join ', ')"
}

foreach ($language in 'english', 'schinese') {
    foreach ($invalid in @($null, '', '  ', 123, "bad$([char]0)title")) {
        $invalidTitles = $titles.Clone()
        if ($null -eq $invalid) { $invalidTitles.Remove($language) }
        else { $invalidTitles[$language] = $invalid }
        Invoke-Updater $invalidTitles "$language title must*"
        if ([Steamworks.SteamAPI]::Calls.Count) { throw 'Invalid titles reached Steam.' }
    }
}

[Steamworks.SteamUGC]::RejectTitleLanguage = 'schinese'
Invoke-Updater $titles 'Steam rejected the schinese title or description.'
if ([Steamworks.SteamAPI]::Calls.Contains('submit:schinese') -or
    [Steamworks.SteamAPI]::Calls[-1] -ne 'shutdown') {
    throw 'Rejected title was submitted or Steam was not shut down.'
}
Write-Output 'Workshop localized-page checks passed (no Steam calls).'

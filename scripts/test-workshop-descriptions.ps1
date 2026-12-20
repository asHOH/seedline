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
Copy-Item -LiteralPath "$PSScriptRoot/wait-steam-call.ps1" -Destination "$fixture/scripts"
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
    public struct SteamUGCQueryCompleted_t {
        public EResult m_eResult;
        public uint m_unNumResultsReturned;
    }
    public struct SteamUGCDetails_t {
        public PublishedFileId_t m_nPublishedFileId;
        public AppId_t m_nConsumerAppID;
        public EResult m_eResult;
        public string m_rgchTitle;
    }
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
        public static readonly Dictionary<string, string> Titles = new Dictionary<string, string>();
        public static bool IgnoreUpdates, RejectQuery, StaleFirstRead;
        private static string previousTitle;
        private static string language, pending;
        public static long CreateQueryUGCDetailsRequest(PublishedFileId_t[] ids, uint count) {
            if (ids[0].Value != 1234567890 || count != 1) throw new Exception("Bad item query.");
            return 1;
        }
        public static bool SetLanguage(long query, string value) {
            language = value;
            SteamAPI.Calls.Add("read:" + value);
            return !RejectQuery;
        }
        public static SteamAPICall_t SendQueryUGCRequest(long query) => SteamAPICall_t.Valid;
        public static bool GetQueryUGCResult(long query, uint index, out SteamUGCDetails_t details) {
            details = new SteamUGCDetails_t {
                m_eResult = EResult.k_EResultOK, m_rgchTitle = previousTitle ?? Titles[language],
                m_nConsumerAppID = new AppId_t(2868840), m_nPublishedFileId = new PublishedFileId_t(1234567890)
            };
            previousTitle = null;
            return true;
        }
        public static bool ReleaseQueryUGCRequest(long query) { SteamAPI.Calls.Add("release"); return true; }
        public static long StartItemUpdate(AppId_t app, PublishedFileId_t item) {
            SteamAPI.Calls.Add($"start:{app.Value}:{item.Value}"); return 1;
        }
        public static bool SetItemUpdateLanguage(long update, string value) {
            language = value; SteamAPI.Calls.Add($"language:{value}"); return true;
        }
        public static bool SetItemTitle(long update, string value) {
            pending = value; SteamAPI.Calls.Add($"title:{language}:{value}"); return language != RejectTitleLanguage;
        }
        public static bool SetItemDescription(long update, string value) {
            SteamAPI.Calls.Add($"description:{language}:{value}"); return true;
        }
        public static SteamAPICall_t SubmitItemUpdate(long update, string note) {
            if (!string.IsNullOrEmpty(note)) throw new Exception("Unexpected release note.");
            if (StaleFirstRead && Titles[language] != pending) previousTitle = Titles[language];
            if (!IgnoreUpdates) Titles[language] = pending;
            SteamAPI.Calls.Add($"submit:{language}"); return SteamAPICall_t.Valid;
        }
    }
    public sealed class CallResult<T> : IDisposable {
        private Action<T, bool> callback;
        public static CallResult<T> Create(Action<T, bool> callback) {
            return new CallResult<T> { callback = callback };
        }
        public void Set(SteamAPICall_t call, object unused) {
            if (typeof(T) == typeof(SteamUGCQueryCompleted_t)) {
                callback((T)(object)new SteamUGCQueryCompleted_t { m_eResult = EResult.k_EResultOK, m_unNumResultsReturned = 1 }, false);
                return;
            }
            callback((T)(object)new SubmitItemUpdateResult_t { m_eResult = EResult.k_EResultOK }, false);
        }
        public void Dispose() { SteamAPI.Calls.Add("dispose"); }
    }
}
'@

# Intercept the external checker so verification never searches the live Workshop.
function uv { 'Invoke-FakePython' }
function Start-Sleep([int]$Seconds) { [Steamworks.SteamAPI]::Calls.Add("delay:$Seconds") }
function Invoke-FakePython {
    [Steamworks.SteamAPI]::Calls.Add("search:$($args[-3..-1] -join '|')")
    $global:LASTEXITCODE = 0
}

function Invoke-Updater([hashtable]$Titles, [string]$ExpectedError, [switch]$ExpectSearch, [hashtable]$ExpectedTitles = $Titles) {
    $Titles | ConvertTo-Json | Set-Content -LiteralPath "$fixture/workshop/titles.json"
    [Steamworks.SteamAPI]::Calls.Clear()
    $previousAppId = $env:SteamAppId
    $failure = $null
    try { & "$fixture/scripts/update-workshop-descriptions.ps1" -GameDir "$fixture/game" | Out-Null }
    catch { $failure = $_.Exception.Message }
    if ($env:SteamAppId -cne $previousAppId) { throw 'Updater did not restore SteamAppId.' }
    $searches = @([Steamworks.SteamAPI]::Calls -like 'search:*')
    if ($searches.Count -ne [int]$ExpectSearch.IsPresent -or
        ($ExpectSearch -and ($searches[0] -cne "search:1234567890|$($ExpectedTitles.english)|$($ExpectedTitles.schinese)" -or
        [Steamworks.SteamAPI]::Calls[-2] -ne 'shutdown'))) {
        throw "Unexpected search trigger or arguments: $([Steamworks.SteamAPI]::Calls -join ', ')"
    }
    if ($ExpectedError) {
        if ($failure -notlike $ExpectedError) { throw "Expected '$ExpectedError', got '$failure'." }
    } elseif ($failure) { throw $failure }
}

$titles = @{ english = 'Test mod'; schinese = '测试模组' }
$online = [Steamworks.SteamUGC]::Titles
$online['english'] = $titles.english
$online['schinese'] = $titles.schinese
Invoke-Updater $titles
$expected = @('init','read:english','dispose','release','read:schinese','dispose','release') + @(foreach ($language in 'english', 'schinese') {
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

# One or both actual changes trigger exactly one check. Subsequent description edits do not.
foreach ($language in 'english', 'schinese') {
    $online[$language] = if ($language -eq 'english') { 'test mod' } else { '旧标题' }
    Invoke-Updater $titles -ExpectSearch
}
$online['english'] = $online['schinese'] = 'old'
Invoke-Updater $titles -ExpectSearch
'Edited copy' | Set-Content -LiteralPath "$fixture/workshop/descriptions/english.bbcode"
Invoke-Updater $titles

$online['english'] = 'old'
[Steamworks.SteamUGC]::IgnoreUpdates = $true
Invoke-Updater $titles
[Steamworks.SteamUGC]::IgnoreUpdates = $false
[Steamworks.SteamUGC]::RejectQuery = $true
Invoke-Updater $titles
if (![Steamworks.SteamAPI]::Calls.Contains('submit:schinese')) { throw 'Failed queries blocked upload.' }
[Steamworks.SteamUGC]::RejectQuery = $false

foreach ($language in 'english', 'schinese') {
    foreach ($invalid in @($null, '', '  ', 123, "bad$([char]0)title")) {
        $invalidTitles = $titles.Clone()
        if ($null -eq $invalid) { $invalidTitles.Remove($language) }
        else { $invalidTitles[$language] = $invalid }
        Invoke-Updater $invalidTitles "$language title must*"
        if ([Steamworks.SteamAPI]::Calls.Count) { throw 'Invalid titles reached Steam.' }
    }
}

$online['schinese'] = 'old'
[Steamworks.SteamUGC]::RejectTitleLanguage = 'schinese'
Invoke-Updater $titles 'Steam rejected the schinese title or description.'
if ([Steamworks.SteamAPI]::Calls.Contains('submit:schinese') -or
    [Steamworks.SteamAPI]::Calls[-1] -ne 'shutdown') {
    throw 'Rejected title was submitted or Steam was not shut down.'
}
# English succeeded before the Chinese rejection. Search the actual titles and preserve the error.
$online['english'] = 'old'
Invoke-Updater $titles 'Steam rejected the schinese title or description.' -ExpectSearch -ExpectedTitles @{
    english = $titles.english
    schinese = 'old'
}
[Steamworks.SteamUGC]::RejectTitleLanguage = $null
[Steamworks.SteamUGC]::StaleFirstRead = $true
Invoke-Updater $titles -ExpectSearch
if (![Steamworks.SteamAPI]::Calls.Contains('delay:1')) { throw 'Stale readback was not retried.' }
Write-Output 'Workshop localized-page checks passed (no Steam calls).'

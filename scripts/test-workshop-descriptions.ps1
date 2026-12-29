param([switch]$InChildProcess)
$ErrorActionPreference = 'Stop'
# Keep the fake SDK out of the verifier's process.
if (!$InChildProcess) {
    $pwsh = (Get-Process -Id $PID).Path
    & $pwsh -NoProfile -File $PSCommandPath -InChildProcess
    if ($LASTEXITCODE) { throw 'Workshop localized-page checks failed.' }
    return
}

. "$PSScriptRoot/script-fixtures.ps1"
$fixture = New-ScriptFixture 'workshop-description'
trap { if ($fixture) { Write-Warning "Retained test fixture $fixture" }; break }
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
    public enum EResult { k_EResultOK = 1, k_EResultFail = 2, k_EResultTimeout = 16 }
    public enum SteamAPICall_t { Invalid, Valid }
    public struct AppId_t { public uint Value; public AppId_t(uint value) { Value = value; } }
    public struct PublishedFileId_t { public ulong Value; public PublishedFileId_t(ulong value) { Value = value; } }
    public struct SubmitItemUpdateResult_t {
        public EResult m_eResult;
        public bool m_bUserNeedsToAcceptWorkshopLegalAgreement;
    }
    public static class SteamAPI {
        public static readonly List<string> Calls = new List<string>();
        public static Action PendingCallback;
        public static ESteamAPIInitResult InitEx(ref string error) {
            Calls.Add("init"); return ESteamAPIInitResult.k_ESteamAPIInitResult_OK;
        }
        public static void RunCallbacks() {
            var callback = PendingCallback;
            PendingCallback = null;
            if (callback == null) throw new Exception("No pending mock callback.");
            callback();
        }
        public static void Shutdown() { Calls.Add("shutdown"); }
    }
    public static class SteamUGC {
        public static string Language, RejectTitleLanguage;
        public static EResult ChineseResult = EResult.k_EResultOK;
        public static bool NeedsAgreement, IoFailure;
        public static long CreateQueryUGCDetailsRequest(PublishedFileId_t[] ids, uint count) {
            SteamAPI.Calls.Add("query"); throw new Exception("Unexpected title lookup.");
        }
        public static long StartItemUpdate(AppId_t app, PublishedFileId_t item) {
            SteamAPI.Calls.Add($"start:{app.Value}:{item.Value}"); return 1;
        }
        public static bool SetItemUpdateLanguage(long update, string value) {
            Language = value; SteamAPI.Calls.Add($"language:{value}"); return true;
        }
        public static bool SetItemTitle(long update, string value) {
            SteamAPI.Calls.Add($"title:{Language}:{value}"); return Language != RejectTitleLanguage;
        }
        public static bool SetItemDescription(long update, string value) {
            SteamAPI.Calls.Add($"description:{Language}:{value}"); return true;
        }
        public static SteamAPICall_t SubmitItemUpdate(long update, string note) {
            if (!string.IsNullOrEmpty(note)) throw new Exception("Unexpected release note.");
            SteamAPI.Calls.Add($"submit:{Language}"); return SteamAPICall_t.Valid;
        }
    }
    public sealed class CallResult<T> : IDisposable {
        private Action<T, bool> callback;
        public static CallResult<T> Create(Action<T, bool> callback) {
            return new CallResult<T> { callback = callback };
        }
        public void Set(SteamAPICall_t call, object unused) {
            var chinese = SteamUGC.Language == "schinese";
            SteamAPI.PendingCallback = () => callback((T)(object)new SubmitItemUpdateResult_t {
                m_eResult = chinese ? SteamUGC.ChineseResult : EResult.k_EResultOK,
                m_bUserNeedsToAcceptWorkshopLegalAgreement = SteamUGC.NeedsAgreement
            }, chinese && SteamUGC.IoFailure);
        }
        public void Dispose() { SteamAPI.Calls.Add("dispose"); }
    }
}
'@

# Trap the previous automatic search path, including attempts after a partial failure.
function uv { [Steamworks.SteamAPI]::Calls.Add('search'); throw 'Unexpected Python lookup.' }
function python3 { [Steamworks.SteamAPI]::Calls.Add('search'); throw 'Unexpected search.' }

function Invoke-Updater([hashtable]$Titles, [string]$ExpectedError, [string[]]$Submitted = @()) {
    $Titles | ConvertTo-Json | Set-Content -LiteralPath "$fixture/workshop/titles.json"
    $calls = [Steamworks.SteamAPI]::Calls
    $calls.Clear()
    $previousAppId = $env:SteamAppId
    $failure = $null
    $messages = [Collections.Generic.List[string]]::new()
    try {
        & "$fixture/scripts/update-workshop-descriptions.ps1" -GameDir "$fixture/game" |
            ForEach-Object { $messages.Add($_) }
    }
    catch { $failure = $_.Exception.Message }
    if ($env:SteamAppId -cne $previousAppId) { throw 'Updater did not restore SteamAppId.' }
    if ($calls.Count -and $calls[-1] -ne 'shutdown') { throw 'Steam was not shut down.' }
    if ($calls.Contains('search') -or $calls.Contains('query')) { throw 'Submission must not query titles or search.' }
    if ($ExpectedError) {
        if ($failure -notlike $ExpectedError) { throw "Expected '$ExpectedError', got '$failure'." }
    } elseif ($failure) { throw $failure }
    $expectedMessages = foreach ($language in $Submitted) {
        "Submitted $language title and description for Workshop item 1234567890."
    }
    if (($messages -join "`n") -cne ($expectedMessages -join "`n")) {
        throw "Unexpected submission report: $messages"
    }
}

$titles = @{ english = 'Test mod'; schinese = '测试模组' }
Invoke-Updater $titles -Submitted 'english', 'schinese'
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

# Report English success even when the second language fails before or after submission.
[Steamworks.SteamUGC]::RejectTitleLanguage = 'schinese'
Invoke-Updater $titles 'Steam rejected the schinese title or description.' -Submitted english
if ([Steamworks.SteamAPI]::Calls.Contains('submit:schinese')) { throw 'Rejected title was submitted.' }
[Steamworks.SteamUGC]::RejectTitleLanguage = $null
[Steamworks.SteamUGC]::ChineseResult = 'k_EResultFail'
Invoke-Updater $titles 'Workshop schinese submission failed (k_EResultFail).' -Submitted english
[Steamworks.SteamUGC]::ChineseResult = 'k_EResultTimeout'
Invoke-Updater $titles 'Workshop schinese submission unconfirmed*timeout*' -Submitted english
if (([Steamworks.SteamAPI]::Calls -like 'submit:*') -join ',' -ne 'submit:english,submit:schinese') {
    throw 'A timeout must not resubmit either language.'
}
[Steamworks.SteamUGC]::ChineseResult = 'k_EResultOK'
[Steamworks.SteamUGC]::IoFailure = $true
Invoke-Updater $titles 'Workshop schinese submission unconfirmed*I/O failure*' -Submitted english
[Steamworks.SteamUGC]::IoFailure = $false
[Steamworks.SteamUGC]::NeedsAgreement = $true
Invoke-Updater $titles 'Accept the Workshop agreement*english*'
if ([Steamworks.SteamAPI]::Calls.Contains('submit:schinese')) { throw 'Continued after an agreement error.' }

Remove-ScriptFixture $fixture
Write-Output 'Workshop localized-page checks passed (no Steam calls).'

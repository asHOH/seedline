param([switch]$InChildProcess)
$ErrorActionPreference = 'Stop'
# Keep the fake SDK out of the verifier's process.
if (!$InChildProcess) {
    $pwsh = (Get-Process -Id $PID).Path
    & $pwsh -NoProfile -File $PSCommandPath -InChildProcess
    if ($LASTEXITCODE) { throw 'Workshop item/download checks failed.' }
    return
}

$repo = Split-Path -Parent $PSScriptRoot
$fixture = Join-Path $repo ('.cache/workshop-item-tests/' + [guid]::NewGuid().ToString())
try {
    New-Item -ItemType Directory -Path "$fixture/scripts", "$fixture/workshop/artwork/gallery", "$fixture/src/Seedline", "$fixture/artifacts", "$fixture/game", "$fixture/installed" -Force | Out-Null

    function Stage-MockScript([string]$Name) {
        $script = Get-Content -Raw -LiteralPath "$PSScriptRoot/$Name"
        $tokens = $null
        $parseErrors = $null
        $ast = [Management.Automation.Language.Parser]::ParseInput($script, [ref]$tokens, [ref]$parseErrors)
        if ($parseErrors) { throw "$Name syntax errors: $parseErrors" }
        # Execute the script unchanged except for loading the real managed/native SDK.
        $loads = @($ast.EndBlock.Statements | Where-Object {
            $_.Extent.Text -match '^\[(Reflection\.Assembly|Runtime\.InteropServices\.NativeLibrary)\]::Load'
        })
        if ($loads.Count -ne 2) { throw "$Name expected two SDK-loading statements." }
        foreach ($load in ($loads | Sort-Object { $_.Extent.StartOffset } -Descending)) {
            $script = $script.Remove($load.Extent.StartOffset, $load.Extent.EndOffset - $load.Extent.StartOffset)
        }
        $script | Set-Content -LiteralPath "$fixture/scripts/$Name"
    }

    Copy-Item -LiteralPath "$PSScriptRoot/wait-steam-call.ps1" -Destination "$fixture/scripts"
    Stage-MockScript 'update-workshop-item.ps1'
    Stage-MockScript 'verify-workshop-download.ps1'

    '1234567890' | Set-Content -LiteralPath "$fixture/workshop/mod_id.txt"
    @{ tags = @('QoL', 'Utility') } | ConvertTo-Json | Set-Content -LiteralPath "$fixture/workshop/workshop.json"
    [IO.File]::WriteAllBytes("$fixture/workshop/artwork/image.png", [byte[]]@(1, 2, 3, 4))
    [IO.File]::WriteAllBytes("$fixture/workshop/artwork/gallery/01-existing.png", [byte[]]@(10, 20))
    [IO.File]::WriteAllBytes("$fixture/workshop/artwork/gallery/02-new.jpg", [byte[]]@(30, 40))

    '{"id":"Seedline","version":"0.9.9"}' | Set-Content -LiteralPath "$fixture/src/Seedline/Seedline.json" -NoNewline
    $archivePath = "$fixture/artifacts/Seedline-0.9.9.zip"
    $stage = "$fixture/stage/Seedline"
    New-Item -ItemType Directory -Path $stage -Force | Out-Null
    'MIT' | Set-Content -LiteralPath "$stage/LICENSE" -NoNewline
    [IO.File]::WriteAllBytes("$stage/Seedline.dll", [byte[]]@(7, 8, 9))
    Copy-Item -LiteralPath "$fixture/src/Seedline/Seedline.json" -Destination "$stage/Seedline.json"
    [IO.Compression.ZipFile]::CreateFromDirectory("$fixture/stage", $archivePath)
    Copy-Item -LiteralPath "$stage/LICENSE", "$stage/Seedline.dll", "$stage/Seedline.json" -Destination "$fixture/installed"

    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
namespace Steamworks {
    public enum ESteamAPIInitResult { k_ESteamAPIInitResult_OK }
    public enum EResult { k_EResultOK = 1, k_EResultFail = 2, k_EResultTimeout = 16 }
    public enum EItemPreviewType { k_EItemPreviewType_Image = 0 }
    public struct AppId_t {
        public uint m_AppId;
        public AppId_t(uint value) { m_AppId = value; }
        public override bool Equals(object obj) => obj is AppId_t other && m_AppId == other.m_AppId;
        public override int GetHashCode() => m_AppId.GetHashCode();
        public static bool operator ==(AppId_t a, AppId_t b) => a.m_AppId == b.m_AppId;
        public static bool operator !=(AppId_t a, AppId_t b) => a.m_AppId != b.m_AppId;
    }
    public struct PublishedFileId_t {
        public ulong m_PublishedFileId;
        public PublishedFileId_t(ulong value) { m_PublishedFileId = value; }
        public override bool Equals(object obj) => obj is PublishedFileId_t other && m_PublishedFileId == other.m_PublishedFileId;
        public override int GetHashCode() => m_PublishedFileId.GetHashCode();
        public static bool operator ==(PublishedFileId_t a, PublishedFileId_t b) => a.m_PublishedFileId == b.m_PublishedFileId;
        public static bool operator !=(PublishedFileId_t a, PublishedFileId_t b) => a.m_PublishedFileId != b.m_PublishedFileId;
    }
    public struct UGCQueryHandle_t { public ulong Value; public UGCQueryHandle_t(ulong v) { Value = v; } }
    public struct UGCUpdateHandle_t {
        public static readonly UGCUpdateHandle_t Invalid = new UGCUpdateHandle_t(0);
        public ulong Value;
        public UGCUpdateHandle_t(ulong v) { Value = v; }
        public override bool Equals(object obj) => obj is UGCUpdateHandle_t other && Value == other.Value;
        public override int GetHashCode() => Value.GetHashCode();
        public static bool operator ==(UGCUpdateHandle_t a, UGCUpdateHandle_t b) => a.Value == b.Value;
        public static bool operator !=(UGCUpdateHandle_t a, UGCUpdateHandle_t b) => a.Value != b.Value;
    }
    public struct SteamAPICall_t {
        public static readonly SteamAPICall_t Invalid = new SteamAPICall_t(0);
        public ulong Value;
        public SteamAPICall_t(ulong v) { Value = v; }
        public override bool Equals(object obj) => obj is SteamAPICall_t other && Value == other.Value;
        public override int GetHashCode() => Value.GetHashCode();
        public static bool operator ==(SteamAPICall_t a, SteamAPICall_t b) => a.Value == b.Value;
        public static bool operator !=(SteamAPICall_t a, SteamAPICall_t b) => a.Value != b.Value;
    }
    public struct SteamUGCQueryCompleted_t {
        public UGCQueryHandle_t m_handle;
        public EResult m_eResult;
        public uint m_unNumResultsReturned;
    }
    public struct SteamUGCDetails_t {
        public PublishedFileId_t m_nPublishedFileId;
        public EResult m_eResult;
        public AppId_t m_nConsumerAppID;
    }
    public struct SubmitItemUpdateResult_t {
        public EResult m_eResult;
        public bool m_bUserNeedsToAcceptWorkshopLegalAgreement;
    }
    public struct DownloadItemResult_t {
        public AppId_t m_unAppID;
        public PublishedFileId_t m_nPublishedFileId;
        public EResult m_eResult;
    }
    public static class SteamAPI {
        public static readonly List<string> Calls = new List<string>();
        public static System.Collections.Hashtable PublicItem, Polls;
        public static bool StallDownload;
        public static Action PendingCallback;
        public static ESteamAPIInitResult InitEx(ref string error) {
            Calls.Add("init"); return ESteamAPIInitResult.k_ESteamAPIInitResult_OK;
        }
        public static void RunCallbacks() {
            if (StallDownload) return;
            var cb = PendingCallback;
            PendingCallback = null;
            if (cb == null) throw new Exception("No pending mock callback.");
            cb();
        }
        public static void Shutdown() { Calls.Add("shutdown"); }
    }
    public static class SteamUGC {
        public static readonly List<string> ExistingPreviews = new List<string>();
        public static string InstalledFolder;
        public static bool RejectCover;
        public static EResult QueryResult = EResult.k_EResultOK, SubmitResult = EResult.k_EResultOK;
        public static ulong NextCallKind; // 1 = query, 2 = submit
        public static UGCQueryHandle_t CreateQueryUGCDetailsRequest(PublishedFileId_t[] ids, uint count) {
            SteamAPI.Calls.Add($"query-create:{ids[0].m_PublishedFileId}:{count}");
            return new UGCQueryHandle_t(1);
        }
        public static bool SetReturnAdditionalPreviews(UGCQueryHandle_t query, bool value) {
            SteamAPI.Calls.Add($"query-previews:{value}"); return true;
        }
        public static SteamAPICall_t SendQueryUGCRequest(UGCQueryHandle_t query) {
            SteamAPI.Calls.Add("query-send"); NextCallKind = 1; return new SteamAPICall_t(1);
        }
        public static bool GetQueryUGCResult(UGCQueryHandle_t query, uint index, out SteamUGCDetails_t details) {
            details = new SteamUGCDetails_t {
                m_eResult = EResult.k_EResultOK,
                m_nConsumerAppID = new AppId_t(2868840),
                m_nPublishedFileId = new PublishedFileId_t(1234567890)
            };
            return true;
        }
        public static uint GetQueryUGCNumAdditionalPreviews(UGCQueryHandle_t query, uint index) => (uint)ExistingPreviews.Count;
        public static bool GetQueryUGCAdditionalPreview(UGCQueryHandle_t query, uint index, uint previewIndex,
            out string url, uint urlSize, out string fileName, uint fileNameSize, out EItemPreviewType type) {
            fileName = ExistingPreviews[(int)previewIndex];
            url = "https://example.invalid/" + fileName;
            type = EItemPreviewType.k_EItemPreviewType_Image;
            return true;
        }
        public static bool ReleaseQueryUGCRequest(UGCQueryHandle_t query) {
            SteamAPI.Calls.Add("query-release"); return true;
        }
        public static UGCUpdateHandle_t StartItemUpdate(AppId_t app, PublishedFileId_t item) {
            SteamAPI.Calls.Add($"start:{app.m_AppId}:{item.m_PublishedFileId}"); return new UGCUpdateHandle_t(1);
        }
        public static bool SetItemPreview(UGCUpdateHandle_t update, string path) {
            SteamAPI.Calls.Add("cover:" + System.IO.Path.GetFileName(path)); return !RejectCover;
        }
        public static bool SetItemTags(UGCUpdateHandle_t update, IList<string> tags, bool allowAdmin) {
            SteamAPI.Calls.Add("tags:" + string.Join(",", tags)); return true;
        }
        public static bool AddItemPreviewFile(UGCUpdateHandle_t update, string path, EItemPreviewType type) {
            SteamAPI.Calls.Add("gallery-add:" + System.IO.Path.GetFileName(path)); return true;
        }
        public static SteamAPICall_t SubmitItemUpdate(UGCUpdateHandle_t update, string note) {
            if (!string.IsNullOrEmpty(note)) throw new Exception("Unexpected release note.");
            SteamAPI.Calls.Add("submit"); NextCallKind = 2; return new SteamAPICall_t(2);
        }
        public static uint GetItemState(PublishedFileId_t item) => 4;
        public static bool DownloadItem(PublishedFileId_t item, bool highPriority) {
            SteamAPI.Calls.Add($"download:{item.m_PublishedFileId}:{highPriority}");
            if (SteamAPI.Polls != null) SteamAPI.Polls["downloads"] = (int)SteamAPI.Polls["downloads"] + 1;
            if (SteamAPI.StallDownload) System.IO.File.WriteAllText(System.IO.Path.Combine(InstalledFolder, "pending"), "");
            var cb = Callback<DownloadItemResult_t>.Last;
            SteamAPI.PendingCallback = () => cb.Invoke(new DownloadItemResult_t {
                m_unAppID = new AppId_t(2868840),
                m_nPublishedFileId = item,
                m_eResult = EResult.k_EResultOK
            });
            return true;
        }
        public static bool GetItemInstallInfo(PublishedFileId_t item, out ulong size, out string folder, uint folderSize, out uint timestamp) {
            size = 123; folder = InstalledFolder;
            var polls = SteamAPI.Polls;
            timestamp = (string)polls?["mode"] == "old-download" && (int)polls["downloads"] == 1 ? 450u : 456u;
            return true;
        }
    }
    public sealed class CallResult<T> : IDisposable {
        private Action<T, bool> callback;
        public static CallResult<T> Create(Action<T, bool> callback) => new CallResult<T> { callback = callback };
        public void Set(SteamAPICall_t call, object unused) {
            if (typeof(T) == typeof(SteamUGCQueryCompleted_t)) {
                callback((T)(object)new SteamUGCQueryCompleted_t { m_eResult = SteamUGC.QueryResult, m_unNumResultsReturned = 1 }, false);
            } else {
                callback((T)(object)new SubmitItemUpdateResult_t { m_eResult = SteamUGC.SubmitResult }, false);
            }
        }
        public void Dispose() { SteamAPI.Calls.Add("dispose"); }
    }
    public sealed class Callback<T> : IDisposable {
        public static Callback<T> Last;
        private Action<T> callback;
        public static Callback<T> Create(Action<T> callback) {
            Last = new Callback<T> { callback = callback }; return Last;
        }
        public void Invoke(T value) => callback(value);
        public void Dispose() { SteamAPI.Calls.Add("cb-dispose"); }
    }
}
'@

    function Invoke-Checked([string]$ScriptName, [hashtable]$Params, [string]$ExpectedError, [string]$ExpectedOutput) {
        [Steamworks.SteamAPI]::Calls.Clear()
        $previousAppId = $env:SteamAppId
        $failure = $null
        try { $output = & "$fixture/scripts/$ScriptName" @Params }
        catch { $failure = $_.Exception.Message }
        if ($env:SteamAppId -cne $previousAppId) { throw "$ScriptName did not restore SteamAppId." }
        if ($ExpectedError) {
            if ($failure -notlike $ExpectedError) { throw "Expected '$ExpectedError', got '$failure'." }
        } elseif ($failure) { throw $failure }
        if ($ExpectedOutput -and ($output -join "`n") -notlike $ExpectedOutput) { throw "Expected '$ExpectedOutput', got '$output'." }
    }

    # 1. Requires at least one action flag (before Steam init).
    Invoke-Checked 'update-workshop-item.ps1' @{ GameDir = "$fixture/game" } 'Specify at least one*'
    if ([Steamworks.SteamAPI]::Calls.Count) { throw 'Validation error reached Steam.' }

    # 2. Combined Cover + Tags + Gallery uploads only missing gallery image.
    [Steamworks.SteamUGC]::ExistingPreviews.Clear()
    [Steamworks.SteamUGC]::ExistingPreviews.Add('01-existing.png')
    Invoke-Checked 'update-workshop-item.ps1' @{ GameDir = "$fixture/game"; Cover = $true; Tags = $true; Gallery = $true } -ExpectedOutput '*Submitted changes*'
    $expected = @(
        'init', 'query-create:1234567890:1', 'query-previews:True', 'query-send', 'dispose', 'query-release',
        'start:2868840:1234567890', 'cover:image.png', 'tags:QoL,Utility', 'gallery-add:02-new.jpg', 'submit', 'dispose', 'shutdown'
    )
    if (([Steamworks.SteamAPI]::Calls -join "`n") -cne ($expected -join "`n")) {
        throw "Unexpected Steam call sequence: $([Steamworks.SteamAPI]::Calls -join ', ')"
    }

    # 3. Gallery-only when all previews exist submits nothing.
    [Steamworks.SteamUGC]::ExistingPreviews.Add('02-new.jpg')
    Invoke-Checked 'update-workshop-item.ps1' @{ GameDir = "$fixture/game"; Gallery = $true }
    if ([Steamworks.SteamAPI]::Calls.Contains('submit')) { throw 'Submitted empty gallery update.' }

    # 4. Rejected cover still shuts down Steam cleanly.
    [Steamworks.SteamUGC]::RejectCover = $true
    Invoke-Checked 'update-workshop-item.ps1' @{ GameDir = "$fixture/game"; Cover = $true } 'Steam rejected the cover image.'
    [Steamworks.SteamUGC]::RejectCover = $false
    if ([Steamworks.SteamAPI]::Calls[-1] -ne 'shutdown') { throw 'Steam was not shut down on cover failure.' }

    # A failed preview lookup precedes submission. A timed-out write may already have been accepted.
    [Steamworks.SteamUGC]::QueryResult = 'k_EResultTimeout'
    Invoke-Checked 'update-workshop-item.ps1' @{ GameDir = "$fixture/game"; Gallery = $true } 'Steam query*timeout*'
    if ([Steamworks.SteamAPI]::Calls.Contains('submit')) { throw 'Submitted after a failed preview lookup.' }
    [Steamworks.SteamUGC]::QueryResult = 'k_EResultOK'
    [Steamworks.SteamUGC]::SubmitResult = 'k_EResultTimeout'
    Invoke-Checked 'update-workshop-item.ps1' @{ GameDir = "$fixture/game"; Cover = $true } 'Workshop metadata submission unconfirmed*timeout*'
    if (@([Steamworks.SteamAPI]::Calls -eq 'submit').Count -ne 1) { throw 'Expected one metadata submission.' }
    [Steamworks.SteamUGC]::SubmitResult = 'k_EResultOK'

    # 5. Verify downloaded Workshop files match release archive.
    [Steamworks.SteamUGC]::InstalledFolder = "$fixture/installed"
    Invoke-Checked 'verify-workshop-download.ps1' @{ GameDir = "$fixture/game" }
    $expectedDownload = @('init', 'download:1234567890:True', 'cb-dispose', 'shutdown')
    if (([Steamworks.SteamAPI]::Calls -join "`n") -cne ($expectedDownload -join "`n")) {
        throw "Unexpected download call sequence: $([Steamworks.SteamAPI]::Calls -join ', ')"
    }

    # Use the real background process and recovery deadline. Skip the wait between mock requests.
    (Get-Content -Raw "$PSScriptRoot/upload-workshop-update.ps1").Replace(
        '$retryDelayMs = 1500', '$retryDelayMs = 0'
    ) | Set-Content "$fixture/scripts/upload-workshop-update.ps1"
    (Get-Content -Raw "$PSScriptRoot/run-workshop-uploader.ps1").Replace(
        '$repo/.tools/sts2-mod-uploader/v0.2.0/ModUploader.exe', '$repo/uploader.ps1'
    ) | Set-Content "$fixture/scripts/run-workshop-uploader.ps1"
    @'
Add-Content "$PSScriptRoot/attempts" "upload"
$mode = (Get-Content "$PSScriptRoot/mode" -Raw).Trim()
if ($mode -eq 'late-publication') {
    Write-Output 'Status: k_EItemUpdateStatusCommittingChanges'
    $end = (Get-Date).AddSeconds(8)
    while (!(Test-Path "$PSScriptRoot/request") -and (Get-Date) -lt $end) { Start-Sleep -Milliseconds 50 }
}
if ($mode -eq 'slow-download') {
    Write-Output 'Status: k_EItemUpdateStatusCommittingChanges'
    $end = (Get-Date).AddSeconds(8)
    while (!(Test-Path "$PSScriptRoot/installed/pending") -and (Get-Date) -lt $end) { Start-Sleep -Milliseconds 50 }
    exit 0
}
if ($mode -eq 'early') {
    Write-Output 'Status: k_EItemUpdateStatusCommittingChanges'
    $end = (Get-Date).AddSeconds(12)
    while (!(Test-Path "$PSScriptRoot/release") -and (Get-Date) -lt $end) { Start-Sleep -Milliseconds 100 }
    Write-Output 'Late warning from uploader'
}
if ($mode -eq 'success') { exit 0 }
if ($mode -eq 'simultaneous') { Write-Output 'Status: k_EItemUpdateStatusCommittingChanges'; exit 0 }
if ($mode -eq 'fail') { Write-Output 'k_EResultFail'; exit 1 }
Write-Output 'k_EResultTimeout'
exit 1
'@ | Set-Content "$fixture/uploader.ps1"
    Copy-Item "$fixture/workshop/mod_id.txt" "$fixture/stage/"
    Copy-Item $stage "$fixture/stage/content" -Recurse
    @{ changeNote = "[b]v0.9.9[/b]`nA & B`n中文" } | ConvertTo-Json | Set-Content "$fixture/stage/workshop.json"
    $update = @{ GameDir = "$fixture/game"; Workspace = "$fixture/stage\"; Archive = "$fixture/custom.zip" }
    Copy-Item $archivePath $update.Archive
    $publicItem = @{ result = 1; publishedfileid = '1234567890'; visibility = 0; hcontent_file = '99'; time_updated = 456; file_size = 123 }
    [Steamworks.SteamAPI]::PublicItem = $publicItem
    (Get-Content -Raw "$PSScriptRoot/get-workshop-note.ps1").Replace('$page = Invoke-WebRequest', @'
    function Invoke-WebRequest {
        $polls = [Steamworks.SteamAPI]::Polls
        $polls.notes++
        $stamp = if ($polls.mode -eq 'old-note' -and $polls.notes -eq 1) { 455 } else { 456 }
        @{ Content = '<div class="changelog headline"><p id="' + $stamp + '"><b>v0.9.9</b><br>A &amp; B<br>中文</p>' }
    }
    $page = Invoke-WebRequest
'@) | Set-Content "$fixture/scripts/get-workshop-note.ps1"
    (Get-Content -Raw "$PSScriptRoot/get-workshop-manifest.ps1").Replace('$response = Invoke-RestMethod', @'
    function Invoke-RestMethod {
        $polls = [Steamworks.SteamAPI]::Polls
        $polls.count++
        $item = [Steamworks.SteamAPI]::PublicItem.Clone()
        if ($polls.count -eq 2 -and $polls.mode -eq 'blocked-manifest') {
            $end = (Get-Date).AddSeconds(3)
            while ((!$polls.notes -or !$polls.downloads) -and (Get-Date) -lt $end) { Start-Sleep -Milliseconds 50 }
            $polls.overlapped = $polls.notes -and $polls.downloads
            throw 'Mock manifest request timed out.'
        }
        if ($polls.count -eq 2 -and $polls.late) {
            # Return this stale response only after the mock uploader has reported a timeout.
            New-Item -ItemType File "$PSScriptRoot/../request" | Out-Null
            $end = (Get-Date).AddSeconds(5)
            while (!(Select-String -Path "$PSScriptRoot/../stage/upload-*.log" -Pattern 'Uploader exited') -and (Get-Date) -lt $end) {
                Start-Sleep -Milliseconds 50
            }
            Start-Sleep -Milliseconds 500
        }
        if ($polls.count -le $polls.stale) { $item.time_updated = 450 }
        if ($polls.count -eq 1 -and $polls.offline) { throw 'Mock baseline unavailable.' }
        @{ response = @{ publishedfiledetails = @($item) } }
    }
    $response = Invoke-RestMethod
'@) | Set-Content "$fixture/scripts/get-workshop-manifest.ps1"
    function Test-Upload([string]$Mode, [string]$ExpectedError, [int]$Stale = 1, [switch]$Offline, [string]$ExpectedOutput) {
        $Mode | Set-Content "$fixture/mode"
        $polls = [hashtable]::Synchronized(@{
            count = 0; notes = 0; downloads = 0; mode = $Mode; stale = $Stale; offline = $Offline; late = $Mode -eq 'late-publication'
        })
        [Steamworks.SteamAPI]::Polls = $polls
        $update.RecoverySeconds = if ($ExpectedError) { 1 } else { 8 }
        $attempts = @(Get-Content "$fixture/attempts").Count
        $global:LASTEXITCODE = 42
        Invoke-Checked 'upload-workshop-update.ps1' $update $ExpectedError $ExpectedOutput
        if (!$ExpectedError -and $LASTEXITCODE) { throw "Stale success exit code: $LASTEXITCODE" }
        if (@(Get-Content "$fixture/attempts").Count -ne $attempts + 1) { throw 'Expected exactly one submission.' }
        $polls.count
    }
    New-Item -ItemType File "$fixture/attempts" | Out-Null
    # A stale manifest must not delay the other checks or cause a second download.
    try {
        $probes = Test-Upload early -Stale 2
        $log = (Get-ChildItem "$fixture/stage/upload-*.log").FullName
        if ($probes -ne 3 -or (Select-String -LiteralPath $log -Pattern 'Uploader exited') -or
            ([Steamworks.SteamAPI]::Calls -join ',') -cne ($expectedDownload -join ',')) {
            throw 'Expected verified early return with one download.'
        }
    } finally {
        New-Item -ItemType File "$fixture/release" | Out-Null
    }
    $deadline = (Get-Date).AddSeconds(5)
    while (!(Select-String -LiteralPath $log -Pattern 'Uploader exited') -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 100
    }
    if (!(Select-String -LiteralPath $log -Pattern 'Late warning from uploader')) { throw 'Lost late uploader output.' }
    Rename-Item -LiteralPath $log -NewName 'early.log'
    if ((Test-Upload late-publication -Stale 2) -ne 3 -or
        ([Steamworks.SteamAPI]::Calls -join ',') -cne ($expectedDownload -join ',')) {
        throw 'Expected a fresh lookup after a stale in-flight request, with only one download.'
    }
    # Conversely, the uploader can finish first. It must not wait for a 60-second download callback.
    [Steamworks.SteamAPI]::StallDownload = $true
    $timer = [Diagnostics.Stopwatch]::StartNew()
    Test-Upload slow-download -ExpectedOutput '*Workshop update submitted*' | Out-Null
    [Steamworks.SteamAPI]::StallDownload = $false
    if ($timer.Elapsed.TotalSeconds -gt 12 -or !(Test-Path "$fixture/installed/pending") -or
        [Steamworks.SteamAPI]::Calls[-1] -ne 'shutdown') { throw 'Slow verification blocked uploader success or leaked Steam.' }
    # Only the overlap tests need another pwsh. Exercise the same worker synchronously for terminal results.
    function Start-Process {
        & "$fixture/scripts/run-workshop-uploader.ps1" -Workspace $update.Workspace -Log $log
        $completed = [pscustomobject]@{ HasExited = $true; ExitCode = $LASTEXITCODE }
        if ($Mode -eq 'simultaneous') {
            # Let all three checks finish between the first and second process polls.
            $completed | Add-Member -NotePropertyName Polled -NotePropertyValue $false
            $completed | Add-Member -Force -MemberType ScriptProperty -Name HasExited -Value {
                if (!$this.Polled) { $this.Polled = $true; return $false }
                Get-Job | Wait-Job -Timeout 5 | Out-Null
                return $true
            }
        }
        $completed | Add-Member -MemberType ScriptMethod -Name Dispose -Value {}
        $completed
    }
    if ((Test-Upload blocked-manifest) -ne 3 -or ![Steamworks.SteamAPI]::Polls.overlapped -or
        [Steamworks.SteamAPI]::Polls.notes -ne 1 -or ([Steamworks.SteamAPI]::Calls -join ',') -cne ($expectedDownload -join ',')) {
        throw 'A timed-out manifest should overlap the other checks and retry alone after uploader timeout.'
    }
    $timing = (Get-ChildItem "$fixture/stage/verification-*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1)
    $events = Get-Content -Raw -LiteralPath $timing.FullName
    foreach ($event in 'Uploader timed out', 'Mock manifest request timed out', 'Download \(\d+ ms\)', 'Notes \(\d+ ms\)', 'Workshop release files and notes match public revision 456') {
        if ($events -notmatch $event) { throw "Missing verification timing: $event" }
    }
    if ((Test-Upload old-note) -ne 2 -or [Steamworks.SteamAPI]::Polls.notes -ne 2 -or
        ([Steamworks.SteamAPI]::Calls -join ',') -cne ($expectedDownload -join ',')) {
        throw 'Only the older change note should be retried.'
    }
    if ((Test-Upload old-download) -ne 2 -or [Steamworks.SteamAPI]::Polls.notes -ne 1 -or
        ([Steamworks.SteamAPI]::Calls -join ',') -cne (($expectedDownload * 2) -join ',')) {
        throw 'A stale install should retry only the download, shutting down Steam between attempts.'
    }
    Test-Upload timeout -Offline -ExpectedOutput '*No previous revision was available*' | Out-Null
    if (![Steamworks.SteamAPI]::Calls.Contains('download:1234567890:True')) { throw 'Timeout recovery failed.' }
    Test-Upload timeout '*unconfirmed*previous public Workshop revision*' -Stale 100 | Out-Null
    [Steamworks.SteamAPI]::StallDownload = $true
    $timer = [Diagnostics.Stopwatch]::StartNew()
    Test-Upload timeout '*unconfirmed*Download: still pending*' | Out-Null
    [Steamworks.SteamAPI]::StallDownload = $false
    if ($timer.Elapsed.TotalSeconds -gt 7 -or ([Steamworks.SteamAPI]::Calls -join ',') -cne ($expectedDownload -join ',')) {
        throw 'Timed-out recovery did not cancel a stalled download and shut down Steam.'
    }
    $publicItem.file_size = 124
    Test-Upload timeout '*unconfirmed*size does not match*' | Out-Null
    $publicItem.file_size = 123
    Test-Upload fail 'Workshop upload failed*' | Out-Null
    if ([Steamworks.SteamAPI]::Calls.Count) { throw 'Unexpected verification on upload failure.' }
    Test-Upload success -ExpectedOutput '*Workshop update submitted*Independent file and note checks did not complete*' | Out-Null
    Test-Upload simultaneous -ExpectedOutput '*Workshop update submitted*release files and notes match public revision 456*' | Out-Null

    # Exercise permanent mismatches without waiting through a recovery window for each.
    $direct = @{
        GameDir = "$fixture/game"; Archive = $update.Archive; PublishedAfter = 450; StagedContent = "$fixture/stage/content"
        ChangeNote = (Get-Content -Raw "$fixture/stage/workshop.json" | ConvertFrom-Json).changeNote
    }
    Invoke-Checked 'verify-workshop-download.ps1' $direct
    $publicItem.visibility = 2
    Invoke-Checked 'verify-workshop-download.ps1' $direct '*manifest unavailable*'
    $publicItem.visibility = 0
    $publicItem.time_updated = 455
    Invoke-Checked 'verify-workshop-download.ps1' $direct '*manifest does not match*'
    $publicItem.time_updated = 456
    $direct.ChangeNote = 'wrong'
    Invoke-Checked 'verify-workshop-download.ps1' $direct '*change note differs*'
    [IO.File]::WriteAllText($update.Archive, 'broken')
    Invoke-Checked 'verify-workshop-download.ps1' $direct '*OpenRead*'

    # 6. Mismatched downloaded file fails cleanly and shuts down Steam.
    [IO.File]::WriteAllBytes("$fixture/installed/Seedline.dll", [byte[]]@(1, 1, 1))
    Invoke-Checked 'verify-workshop-download.ps1' @{ GameDir = "$fixture/game" } 'Downloaded Seedline.dll does not match*'
    if ([Steamworks.SteamAPI]::Calls[-1] -ne 'shutdown') { throw 'Steam was not shut down on hash mismatch.' }

    Write-Output 'Workshop item and download checks passed (no Steam calls).'
}
finally {
    if (Test-Path -LiteralPath $fixture) { Remove-Item -LiteralPath $fixture -Recurse -Force }
}

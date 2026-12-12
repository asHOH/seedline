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
    public enum EResult { k_EResultOK = 1, k_EResultFail = 2 }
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
        public static Action PendingCallback;
        public static ESteamAPIInitResult InitEx(ref string error) {
            Calls.Add("init"); return ESteamAPIInitResult.k_ESteamAPIInitResult_OK;
        }
        public static void RunCallbacks() {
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
            var cb = Callback<DownloadItemResult_t>.Last;
            SteamAPI.PendingCallback = () => cb.Invoke(new DownloadItemResult_t {
                m_unAppID = new AppId_t(2868840),
                m_nPublishedFileId = item,
                m_eResult = EResult.k_EResultOK
            });
            return true;
        }
        public static bool GetItemInstallInfo(PublishedFileId_t item, out ulong size, out string folder, uint folderSize, out uint timestamp) {
            size = 123; folder = InstalledFolder; timestamp = 456; return true;
        }
    }
    public sealed class CallResult<T> : IDisposable {
        private Action<T, bool> callback;
        public static CallResult<T> Create(Action<T, bool> callback) => new CallResult<T> { callback = callback };
        public void Set(SteamAPICall_t call, object unused) {
            if (typeof(T) == typeof(SteamUGCQueryCompleted_t)) {
                callback((T)(object)new SteamUGCQueryCompleted_t { m_eResult = EResult.k_EResultOK, m_unNumResultsReturned = 1 }, false);
            } else {
                callback((T)(object)new SubmitItemUpdateResult_t { m_eResult = EResult.k_EResultOK }, false);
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

    function Invoke-Checked([string]$ScriptName, [hashtable]$Params, [string]$ExpectedError) {
        [Steamworks.SteamAPI]::Calls.Clear()
        $previousAppId = $env:SteamAppId
        $failure = $null
        try { & "$fixture/scripts/$ScriptName" @Params | Out-Null }
        catch { $failure = $_.Exception.Message }
        if ($env:SteamAppId -cne $previousAppId) { throw "$ScriptName did not restore SteamAppId." }
        if ($ExpectedError) {
            if ($failure -notlike $ExpectedError) { throw "Expected '$ExpectedError', got '$failure'." }
        } elseif ($failure) { throw $failure }
    }

    # 1. Requires at least one action flag (before Steam init).
    Invoke-Checked 'update-workshop-item.ps1' @{ GameDir = "$fixture/game" } 'Specify at least one*'
    if ([Steamworks.SteamAPI]::Calls.Count) { throw 'Validation error reached Steam.' }

    # 2. Combined Cover + Tags + Gallery uploads only missing gallery image.
    [Steamworks.SteamUGC]::ExistingPreviews.Clear()
    [Steamworks.SteamUGC]::ExistingPreviews.Add('01-existing.png')
    Invoke-Checked 'update-workshop-item.ps1' @{ GameDir = "$fixture/game"; Cover = $true; Tags = $true; Gallery = $true }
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

    # 5. Verify downloaded Workshop files match release archive.
    [Steamworks.SteamUGC]::InstalledFolder = "$fixture/installed"
    Invoke-Checked 'verify-workshop-download.ps1' @{ GameDir = "$fixture/game" }
    $expectedDownload = @('init', 'download:1234567890:True', 'cb-dispose', 'shutdown')
    if (([Steamworks.SteamAPI]::Calls -join "`n") -cne ($expectedDownload -join "`n")) {
        throw "Unexpected download call sequence: $([Steamworks.SteamAPI]::Calls -join ', ')"
    }

    # A timeout can follow a successful commit. Simulate the uploader and both public endpoints.
    (Get-Content -Raw "$PSScriptRoot/upload-workshop-update.ps1").Replace(
        '$repo/.tools/sts2-mod-uploader/v0.2.0/ModUploader.exe', '$repo/uploader.ps1'
    ) | Set-Content "$fixture/scripts/upload-workshop-update.ps1"
    'Add-Content "$PSScriptRoot/attempts" "upload"; Write-Output $mockResult; exit 1' | Set-Content "$fixture/uploader.ps1"
    Copy-Item "$fixture/workshop/mod_id.txt" "$fixture/stage/"
    Copy-Item $stage "$fixture/stage/content" -Recurse
    @{ changeNote = "[b]v0.9.9[/b]`nA & B`n中文" } | ConvertTo-Json | Set-Content "$fixture/stage/workshop.json"
    $update = @{ GameDir = "$fixture/game"; Workspace = "$fixture/stage"; Archive = "$fixture/custom.zip" }
    Copy-Item $archivePath $update.Archive
    $mockResult = 'k_EResultTimeout'
    $remote = @{ result = 1; publishedfileid = '1234567890'; visibility = 0; hcontent_file = '99'; time_updated = 456; file_size = 123 }
    function Invoke-RestMethod { @{ response = @{ publishedfiledetails = @($remote) } } }
    function Invoke-WebRequest { @{ Content = '<div class="changelog headline"><p id="456"><b>v0.9.9</b><br>A &amp; B<br>中文</p>' } }
    Invoke-Checked 'upload-workshop-update.ps1' $update
    if ($LASTEXITCODE -or ![Steamworks.SteamAPI]::Calls.Contains('download:1234567890:True')) { throw 'Timeout recovery failed.' }
    [IO.File]::WriteAllText($update.Archive, 'broken')
    Invoke-Checked 'upload-workshop-update.ps1' $update '*Check publication*'
    $update.Remove('Archive')
    $remote.time_updated = 455
    Invoke-Checked 'upload-workshop-update.ps1' $update '*manifest does not match*'
    $remote.time_updated = 456
    '{"changeNote":"wrong"}' | Set-Content "$fixture/stage/workshop.json"
    Invoke-Checked 'upload-workshop-update.ps1' $update '*change note differs*'
    $mockResult = 'k_EResultFail'
    Invoke-Checked 'upload-workshop-update.ps1' $update 'Workshop upload failed*'
    if ([Steamworks.SteamAPI]::Calls.Count -or (Get-Content "$fixture/attempts").Count -ne 5) { throw 'Unexpected verification or retry.' }

    # 6. Mismatched downloaded file fails cleanly and shuts down Steam.
    [IO.File]::WriteAllBytes("$fixture/installed/Seedline.dll", [byte[]]@(1, 1, 1))
    Invoke-Checked 'verify-workshop-download.ps1' @{ GameDir = "$fixture/game" } 'Downloaded Seedline.dll does not match*'
    if ([Steamworks.SteamAPI]::Calls[-1] -ne 'shutdown') { throw 'Steam was not shut down on hash mismatch.' }

    Write-Output 'Workshop item and download checks passed (no Steam calls).'
}
finally {
    if (Test-Path -LiteralPath $fixture) { Remove-Item -LiteralPath $fixture -Recurse -Force }
}

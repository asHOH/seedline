<#
.SYNOPSIS
Updates Seedline's Steam Workshop cover image, tags, or gallery previews without changing binaries or descriptions.
.EXAMPLE
./scripts/update-workshop-item.ps1 -GameDir 'D:/Games/Slay the Spire 2' -ListGallery
./scripts/update-workshop-item.ps1 -GameDir 'D:/Games/Slay the Spire 2' -Cover -Tags -Gallery
#>
param(
    [Parameter(Mandatory = $true)][string]$GameDir,
    [switch]$Cover,
    [switch]$Tags,
    [switch]$Gallery,
    [switch]$ListGallery
)
$ErrorActionPreference = 'Stop'
if (!$Cover -and !$Tags -and !$Gallery -and !$ListGallery) {
    throw 'Specify at least one of -Cover, -Tags, -Gallery, or -ListGallery.'
}

$repo = Split-Path -Parent $PSScriptRoot
$source = Join-Path $repo 'workshop'
$itemId = [ulong]0
if (![ulong]::TryParse(([IO.File]::ReadAllText("$source/mod_id.txt").Trim()), [ref]$itemId) -or $itemId -eq 0) {
    throw 'workshop/mod_id.txt must contain the existing Workshop item ID.'
}

$previewPath = $null
if ($Cover) {
    $previewFile = Get-Item -LiteralPath "$source/artwork/image.png"
    if ($previewFile.Length -eq 0 -or $previewFile.Length -ge 1MB) {
        throw "Workshop cover must be nonempty and under 1 MiB: $($previewFile.FullName)"
    }
    $previewPath = $previewFile.FullName
}

$tagValues = $null
if ($Tags) {
    $metadata = Get-Content -Raw -LiteralPath "$source/workshop.json" | ConvertFrom-Json
    $tagValues = @($metadata.tags)
    if ($tagValues.Count -eq 0) {
        throw 'workshop/workshop.json must contain at least one tag.'
    }
    foreach ($tag in $tagValues) {
        if ($tag -isnot [string] -or [string]::IsNullOrWhiteSpace($tag) -or $tag.Contains([char]0)) {
            throw 'Workshop tags must be nonempty strings with no NUL.'
        }
    }
    $tagValues = [string[]]$tagValues
}

$galleryFiles = @()
if ($Gallery) {
    $galleryFiles = @(Get-ChildItem -LiteralPath "$source/artwork/gallery" -File |
        Where-Object Extension -In '.png', '.jpg', '.jpeg', '.gif' | Sort-Object Name)
    if ($galleryFiles.Count -eq 0) {
        throw 'No gallery images found in workshop/artwork/gallery.'
    }
    foreach ($file in $galleryFiles) {
        if ($file.Length -eq 0 -or $file.Length -ge 1MB) {
            throw "Gallery image must be nonempty and under 1 MiB: $($file.FullName)"
        }
    }
}

function Wait-SteamCall($call, [type]$callbackType) {
    if ($call -eq [Steamworks.SteamAPICall_t]::Invalid) { throw 'Steam rejected the request.' }
    $completion = @{ Done = $false; Failed = $false; Result = $null }
    $callback = $callbackType::Create({
        param($result, $failed)
        $completion.Result = $result
        $completion.Failed = $failed
        $completion.Done = $true
    }.GetNewClosure())
    try {
        $callback.Set($call, $null)
        $timer = [Diagnostics.Stopwatch]::StartNew()
        while (!$completion.Done) {
            [Steamworks.SteamAPI]::RunCallbacks()
            if ($timer.Elapsed.TotalSeconds -ge 60) { throw 'Steam call timed out. Query Steam before retrying.' }
            Start-Sleep -Milliseconds 50
        }
        if ($completion.Failed -or $completion.Result.m_eResult -ne [Steamworks.EResult]::k_EResultOK) {
            throw "Steam call failed: $($completion.Result.m_eResult) (I/O failure: $($completion.Failed))"
        }
        $completion.Result
    }
    finally { $callback.Dispose() }
}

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

    $existingPreviews = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    if ($ListGallery -or $Gallery) {
        $query = [Steamworks.SteamUGC]::CreateQueryUGCDetailsRequest([Steamworks.PublishedFileId_t[]]@($id), 1)
        try {
            if (![Steamworks.SteamUGC]::SetReturnAdditionalPreviews($query, $true)) {
                throw 'Steam rejected the preview query.'
            }
            $response = Wait-SteamCall ([Steamworks.SteamUGC]::SendQueryUGCRequest($query)) ([Steamworks.CallResult[Steamworks.SteamUGCQueryCompleted_t]])
            $details = [Steamworks.SteamUGCDetails_t]::new()
            if ($response.m_unNumResultsReturned -ne 1 -or
                ![Steamworks.SteamUGC]::GetQueryUGCResult($query, 0, [ref]$details) -or
                $details.m_eResult -ne [Steamworks.EResult]::k_EResultOK -or
                $details.m_nConsumerAppID -ne $app -or
                $details.m_nPublishedFileId -ne $id) {
                throw 'Unexpected Workshop item returned by Steam.'
            }
            $count = [Steamworks.SteamUGC]::GetQueryUGCNumAdditionalPreviews($query, 0)
            Write-Output "Workshop item $itemId has $count additional preview(s)."
            for ($i = 0; $i -lt $count; $i++) {
                $url = ''
                $name = ''
                $type = [Steamworks.EItemPreviewType]::k_EItemPreviewType_Image
                if (![Steamworks.SteamUGC]::GetQueryUGCAdditionalPreview($query, 0, $i, [ref]$url, 4096, [ref]$name, 1024, [ref]$type)) {
                    throw "Could not read preview $i."
                }
                [void]$existingPreviews.Add($name)
                if ($ListGallery) {
                    Write-Output "  [$i] $type $name $url"
                }
            }
        }
        finally { [Steamworks.SteamUGC]::ReleaseQueryUGCRequest($query) | Out-Null }
    }

    $pendingGallery = @($galleryFiles | Where-Object { !$existingPreviews.Contains($_.Name) })
    if (!$Cover -and !$Tags -and (!$Gallery -or $pendingGallery.Count -eq 0)) {
        if ($Gallery) {
            Write-Output "All $($galleryFiles.Count) gallery preview(s) are already uploaded; no update submitted."
        }
        return
    }

    $update = [Steamworks.SteamUGC]::StartItemUpdate($app, $id)
    if ($update -eq [Steamworks.UGCUpdateHandle_t]::Invalid) { throw 'Steam returned an invalid update handle.' }
    $changes = [Collections.Generic.List[string]]::new()
    if ($Cover) {
        if (![Steamworks.SteamUGC]::SetItemPreview($update, $previewPath)) {
            throw 'Steam rejected the cover image.'
        }
        $changes.Add('cover')
    }
    if ($Tags) {
        if (![Steamworks.SteamUGC]::SetItemTags($update, $tagValues, $false)) {
            throw 'Steam rejected the tags.'
        }
        $changes.Add("tags ($($tagValues -join ', '))")
    }
    foreach ($file in $pendingGallery) {
        if (![Steamworks.SteamUGC]::AddItemPreviewFile($update, $file.FullName, [Steamworks.EItemPreviewType]::k_EItemPreviewType_Image)) {
            throw "Steam rejected gallery image: $($file.Name)"
        }
    }
    if ($pendingGallery.Count -gt 0) {
        $changes.Add("gallery (+$($pendingGallery.Count): $(($pendingGallery.Name) -join ', '))")
    }

    $result = Wait-SteamCall ([Steamworks.SteamUGC]::SubmitItemUpdate($update, $null)) ([Steamworks.CallResult[Steamworks.SubmitItemUpdateResult_t]])
    if ($result.m_bUserNeedsToAcceptWorkshopLegalAgreement) {
        throw 'Accept the Workshop agreement in Steam before retrying.'
    }
    Write-Output "Updated Workshop item ${itemId}: $($changes -join '; ')."
}
finally {
    if ($initialized) { [Steamworks.SteamAPI]::Shutdown() }
    $env:SteamAppId = $previousAppId
}

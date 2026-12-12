param(
    [Parameter(Mandatory)][string]$Workspace,
    [Parameter(Mandatory)][string]$GameDir,
    [string]$Archive
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$id = (Get-Content -Raw -LiteralPath "$repo/workshop/mod_id.txt").Trim()
if ($id -notmatch '^[1-9]\d*$' -or (Get-Content -Raw -LiteralPath "$Workspace/mod_id.txt").Trim() -ne $id) {
    throw 'Expected a workspace staged with -Update for the existing Workshop item.'
}
$note = (Get-Content -Raw -LiteralPath "$Workspace/workshop.json" | ConvertFrom-Json).changeNote
if (!$note) { throw 'Missing Workshop change notes.' }

$PSNativeCommandUseErrorActionPreference = $false
& "$repo/.tools/sts2-mod-uploader/v0.2.0/ModUploader.exe" upload -w $Workspace 2>&1 | Tee-Object -Variable output
if (!$LASTEXITCODE) { return }
if (!($output -match 'k_EResultTimeout')) { throw "Workshop upload failed ($LASTEXITCODE)." }

# Steam may have committed the update before the uploader timed out. Never resubmit here.
try {
    & "$PSScriptRoot/verify-workshop-download.ps1" -GameDir $GameDir -Archive $Archive -ChangeNote $note -StagedContent "$Workspace/content"
} catch {
    throw "Workshop upload timed out. Check publication and moderation before retrying. $_"
}
Write-Output 'Workshop update verified after timeout.'
exit 0

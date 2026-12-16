# Run in an independent pwsh process. Keep writing even after the caller verifies publication.
param(
    [Parameter(Mandatory)][string]$Workspace,
    [Parameter(Mandatory)][string]$Log
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = Split-Path -Parent $PSScriptRoot
try {
    & "$repo/.tools/sts2-mod-uploader/v0.2.0/ModUploader.exe" upload -w $Workspace 2>&1 |
        ForEach-Object { Add-Content -LiteralPath $Log -Value "[$(Get-Date -Format o)] $_" }
    $code = $LASTEXITCODE
    Add-Content -LiteralPath $Log -Value "[$(Get-Date -Format o)] Uploader exited ($code)."
    exit $code
} catch {
    Add-Content -LiteralPath $Log -Value "[$(Get-Date -Format o)] Uploader error: $_"
    exit 1
}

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

# Same-content submissions can update just the notes. Compare publication times, not file IDs.
$previous = $null
try {
    $previous = & "$PSScriptRoot/get-workshop-manifest.ps1" -ItemId $id -TimeoutSec 3
} catch {
    Write-Warning "Cannot establish the previous revision. Using normal uploader completion. $_"
}
$Workspace = [IO.Path]::TrimEndingDirectorySeparator((Resolve-Path -LiteralPath $Workspace).Path)
$log = Join-Path $Workspace "upload-$([guid]::NewGuid()).log"
Write-Output "[$(Get-Date -Format o)] Starting Workshop update. Uploader log: $log"
$worker = "$PSScriptRoot/run-workshop-uploader.ps1"
$process = Start-Process -FilePath "$PSHOME/pwsh.exe" -WindowStyle Hidden -PassThru -ArgumentList (
    '-NoProfile -NonInteractive -File "{0}" -Workspace "{1}" -Log "{2}"' -f $worker, $Workspace, $log
)
$verify = @{
    GameDir = $GameDir
    Archive = $Archive
    ChangeNote = $note
    StagedContent = "$Workspace/content"
    PublishedAfter = [long]$previous.time_updated
}
$printed = 0
$probe = $null
$nextCheck = [datetime]::MinValue
try {
    while ($true) {
        $finished = $process.HasExited
        $lines = @(if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log })
        while ($printed -lt $lines.Count) { Write-Output $lines[$printed++] }
        if ($finished -and $process.ExitCode -ne 0 -and !($lines -match 'k_EResultTimeout')) {
            throw "Workshop upload failed ($($process.ExitCode)). See $log"
        }
        $timedOut = $finished -and $process.ExitCode -ne 0
        if ($probe -and ($timedOut -or $probe.State -in 'Completed', 'Failed', 'Stopped')) {
            try {
                Receive-Job -Job $probe -Wait -ErrorAction Stop
                if ($probe.State -ne 'Completed') { throw 'Workshop verification stopped.' }
                Write-Output "[$(Get-Date -Format o)] Workshop update verified. Check $log for late uploader warnings."
                exit 0
            } catch {
                # Receive-Job wraps the callback timeout. Do not start a second 60-second download.
                if ($timedOut -and $_.Exception.GetBaseException() -is [TimeoutException]) {
                    throw "Workshop upload timed out. Check publication and moderation before retrying. $_"
                }
                Write-Output "[$(Get-Date -Format o)] Verification pending: $_"
                $nextCheck = (Get-Date).AddSeconds(1.5)
            } finally {
                Remove-Job -Job $probe -Force
                $probe = $null
            }
        }
        if ($finished) {
            if ($process.ExitCode -eq 0) {
                Write-Output 'Uploader succeeded. Independent verification did not complete.'
                exit 0
            }
            # A request started before timeout can still return the old revision. Read again, never resubmit.
            try {
                & "$PSScriptRoot/verify-workshop-download.ps1" @verify
            } catch {
                throw "Workshop upload timed out. Check publication and moderation before retrying. $_"
            }
            Write-Output "[$(Get-Date -Format o)] Workshop update verified after timeout."
            exit 0
        }
        if (!$probe -and $previous -and $lines -match 'k_EItemUpdateStatusCommittingChanges' -and (Get-Date) -ge $nextCheck) {
            # Do not hold up a normal uploader result if the download callback is slow.
            $probe = Start-ThreadJob -ArgumentList $PSScriptRoot, $verify -ScriptBlock {
                param($scripts, $parameters)
                $ErrorActionPreference = 'Stop'
                & "$scripts/verify-workshop-download.ps1" @parameters
            }
        }
        Start-Sleep -Milliseconds 150
    }
} finally {
    # Only cancel our read-only probe, never the uploader.
    if ($probe) { Remove-Job -Job $probe -Force }
    $process.Dispose()
}

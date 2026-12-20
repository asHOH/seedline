param(
    [Parameter(Mandatory)][string]$Workspace,
    [Parameter(Mandatory)][string]$GameDir,
    [string]$Archive,
    [ValidateRange(1, 120)][int]$RecoverySeconds = 25
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$id = (Get-Content -Raw -LiteralPath "$repo/workshop/mod_id.txt").Trim()
if ($id -notmatch '^[1-9]\d*$' -or (Get-Content -Raw -LiteralPath "$Workspace/mod_id.txt").Trim() -ne $id) {
    throw 'Expected a workspace staged with -Update for the existing Workshop item.'
}
$note = (Get-Content -Raw -LiteralPath "$Workspace/workshop.json" | ConvertFrom-Json).changeNote
if (!$note) { throw 'Missing Workshop change notes.' }

$Workspace = [IO.Path]::TrimEndingDirectorySeparator((Resolve-Path -LiteralPath $Workspace).Path)
$run = [guid]::NewGuid()
$log = Join-Path $Workspace "upload-$run.log"
$verification = Join-Path $Workspace "verification-$run.log"
$clock = [Diagnostics.Stopwatch]::StartNew()
function Write-Verification([string]$Message) {
    $line = "[$(Get-Date -Format o)] [+$($clock.ElapsedMilliseconds) ms] $Message"
    Add-Content -LiteralPath $verification -Value $line
    Write-Output $line
}

# Same-content submissions can update just the notes. Compare publication times, not file IDs.
$previous = $null
Write-Verification "Checking previous Workshop revision. Verification log: $verification"
try {
    $previous = & "$PSScriptRoot/get-workshop-manifest.ps1" -ItemId $id -TimeoutSec 3
    Write-Verification "Previous public revision: $($previous.time_updated)"
} catch {
    Write-Verification "Cannot establish the previous revision. Waiting for uploader completion. $_"
}

$checks = [ordered]@{
    Manifest = @{ Script = 'get-workshop-manifest.ps1'; Parameters = @{ ItemId = $id; TimeoutSec = 10 } }
    Notes = @{ Script = 'get-workshop-note.ps1'; Parameters = @{ ItemId = $id; ChangeNote = $note } }
    Download = @{ Script = 'verify-workshop-download.ps1'; Parameters = @{
        GameDir = $GameDir; Archive = $Archive; StagedContent = "$Workspace/content"; PassThru = $true
    } }
}

Write-Verification "Starting Workshop update. Uploader log: $log"
$worker = "$PSScriptRoot/run-workshop-uploader.ps1"
$process = Start-Process -FilePath "$PSHOME/pwsh.exe" -WindowStyle Hidden -PassThru -ArgumentList (
    '-NoProfile -NonInteractive -File "{0}" -Workspace "{1}" -Log "{2}"' -f $worker, $Workspace, $log
)
$printed = 0
$retryDelayMs = 1500
$deadline = $null
$revision = [long]$previous.time_updated
try {
    while ($true) {
        $finished = $process.HasExited
        $lines = @(if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log })
        while ($printed -lt $lines.Count) { Write-Output $lines[$printed++] }
        if ($finished -and !$deadline) {
            if ($process.ExitCode -ne 0 -and !($lines -match 'k_EResultTimeout')) {
                Write-Verification "Workshop upload failed ($($process.ExitCode))."
                throw "Workshop upload failed ($($process.ExitCode)). See $log"
            }
            if ($process.ExitCode -ne 0) {
                $deadline = $clock.ElapsedMilliseconds + 1000 * $RecoverySeconds
                Write-Verification "Uploader timed out. Continuing read-only checks for up to $RecoverySeconds s."
            } else {
                Write-Verification 'Workshop update submitted.'
            }
        }

        # Each source can lag the others. Retain matching results, retry only missing or older ones.
        foreach ($name in $checks.Keys) {
            $check = $checks[$name]
            if (!$check.Job -or $check.Job.State -notin 'Completed', 'Failed', 'Stopped') { continue }
            $duration = $clock.ElapsedMilliseconds - $check.Started
            try {
                $result = Receive-Job -Job $check.Job -ErrorAction Stop
                if ([long]$result.time_updated -le [long]$previous.time_updated) {
                    throw 'Still seeing the previous public Workshop revision.'
                }
                $revision = [Math]::Max($revision, [long]$result.time_updated)
                $check.Result = $result
                Write-Verification "$name ($duration ms) reported revision $($result.time_updated)."
            } catch {
                $check.Error = $_.Exception.Message
                Write-Verification "$name ($duration ms) pending: $($check.Error)"
            } finally {
                Remove-Job -Job $check.Job -Force
                $check.Job = $null
                $check.Next = $clock.ElapsedMilliseconds + $retryDelayMs
            }
        }
        foreach ($name in $checks.Keys) {
            $check = $checks[$name]
            if ($check.Result -and $check.Result.time_updated -ne $revision) {
                $check.Error = "Revision $($check.Result.time_updated) is behind $revision."
                Write-Verification "$name pending: $($check.Error)"
                $check.Result = $null
            }
        }
        if ($checks.Manifest.Result -and $checks.Download.Result -and
            $checks.Manifest.Result.file_size -ne $checks.Download.Result.file_size) {
            foreach ($check in $checks.Manifest, $checks.Download) {
                $check.Result = $null
                $check.Error = 'Public Workshop manifest size does not match the download.'
            }
            Write-Verification $checks.Manifest.Error
        }
        if ($checks.Manifest.Result -and $checks.Notes.Result -and $checks.Download.Result) {
            Write-Verification "Workshop release files and notes match public revision $revision."
            if (!$previous) { Write-Verification 'No previous revision was available to confirm a new submission.' }
            if (!$finished) { Write-Verification "Uploader still running. Late warnings go to $log." }
            exit 0
        }
        if ($finished -and !$deadline) {
            Write-Verification 'Independent file and note checks did not complete.'
            exit 0
        }
        if ($deadline -and $clock.ElapsedMilliseconds -ge $deadline) {
            $missing = foreach ($name in $checks.Keys) {
                $check = $checks[$name]
                if (!$check.Result) { "${name}: $($check.Error ?? 'still pending')" }
            }
            $message = "Workshop submission unconfirmed after timeout. Check publication and moderation before retrying. $($missing -join ' / ')"
            Write-Verification $message
            throw "$message See $verification"
        }

        if ($deadline -or ($previous -and $lines -match 'k_EItemUpdateStatusCommittingChanges')) {
            foreach ($name in $checks.Keys) {
                $check = $checks[$name]
                if ($check.Job -or $check.Result -or $clock.ElapsedMilliseconds -lt $check.Next) { continue }
                $check.Started = $clock.ElapsedMilliseconds
                Write-Verification "Starting $name check."
                $check.Job = Start-ThreadJob -ArgumentList "$PSScriptRoot/$($check.Script)", $check.Parameters -ScriptBlock {
                    param($path, $parameters)
                    $ErrorActionPreference = 'Stop'
                    & $path @parameters
                }
            }
        }
        Start-Sleep -Milliseconds 150
    }
} finally {
    # Never stop or restart the uploader. It writes late warnings to its own log.
    foreach ($check in $checks.Values) {
        if ($check.Job) { Remove-Job -Job $check.Job -Force }
    }
    $process.Dispose()
}

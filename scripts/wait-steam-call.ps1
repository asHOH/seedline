function Wait-SteamCall($call, [type]$callbackType, [string]$Submission) {
    $operation = if ($Submission) { $Submission } else { 'Steam query' }
    if ($call -eq [Steamworks.SteamAPICall_t]::Invalid) { throw "$operation rejected by Steam." }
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
        while (!$completion.Done -and $timer.Elapsed.TotalSeconds -lt 60) {
            [Steamworks.SteamAPI]::RunCallbacks()
            if (!$completion.Done) { Start-Sleep -Milliseconds 50 }
        }
        if (!$completion.Done) { $reason = 'callback timeout' }
        elseif ($completion.Failed) { $reason = 'an I/O failure' }
        elseif ($completion.Result.m_eResult -eq [Steamworks.EResult]::k_EResultTimeout) { $reason = 'Steam timeout' }
        elseif ($completion.Result.m_eResult -ne [Steamworks.EResult]::k_EResultOK) {
            throw "$operation failed ($($completion.Result.m_eResult))."
        }
        else { return $completion.Result }
        if ($Submission) { throw "$Submission unconfirmed after $reason. Check Steam before retrying." }
        throw "Steam query failed after $reason."
    }
    finally { $callback.Dispose() }
}

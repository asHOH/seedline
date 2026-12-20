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

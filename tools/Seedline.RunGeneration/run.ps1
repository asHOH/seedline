# One isolated search or recording. Only the profile and evidence survive the host.
param(
    [Parameter(Mandatory)][string]$GameDir, [Parameter(Mandatory)][string]$AdvisorDir,
    [string]$DataDir = "$env:LOCALAPPDATA/SpireAdvisor",
    [string]$Seed, [ValidateRange(0,10)][int]$Ascension = 10, [string]$FromHistory,
    [ValidateRange(0,1000000)][int]$Start, [ValidateRange(0,100000)][int]$Count,
    [string]$Neow = '', [string]$FirstPotion = '', [string]$FirstRelic = '',
    [ValidateSet('OVERGROWTH','UNDERDOCKS')][string]$Act1 = '', [string]$FirstEvent = '',
    [string]$Act2Relic = '', [string[]]$Act2Fights = @(),
    [string[]]$Pick = @(), [string[]]$Expect = @(), [ValidateRange(0,100)][int]$StopFloor,
    [string]$Selection = '', [ValidateSet('partner','control','target')][string]$Purpose,
    [switch]$RecordEntries
)
$ErrorActionPreference = 'Stop'
if ($RecordEntries -and $Count) { throw 'Seed searches do not play or record floor entries.' }
$acts = @()
if (!$Purpose) { $Purpose = if ($FromHistory) { 'partner' } else { 'target' } }
if ($Purpose -ne 'target' -and !$FromHistory) { throw 'Partners and controls require -FromHistory.' }
if ($FromHistory) {
    if ($Count -or $Seed -or $PSBoundParameters.ContainsKey('Ascension')) { throw 'Use -FromHistory alone for the run setup.' }
    $source = Get-Content -Raw -LiteralPath $FromHistory | ConvertFrom-Json
    if ($source.game_mode -ne 'standard' -or $source.players.Count -ne 1 -or $source.players[0].character -ne 'CHARACTER.IRONCLAD' -or
        $source.modifiers.Count -or $source.acts.Count -ne 3) { throw 'Expected a standard Ironclad reference.' }
    $Seed = $source.seed
    $Ascension = $source.ascension
    $acts = $source.acts
    $reference = @{ path=(Resolve-Path -LiteralPath $FromHistory).Path; sha256=(Get-FileHash -LiteralPath $FromHistory).Hash }
}
if (!$Seed) { throw 'Specify -Seed or -FromHistory.' }
$filtered = $Neow -or $FirstPotion -or $FirstRelic -or $Act1 -or $FirstEvent -or $Act2Relic -or $Act2Fights
if ($Count) {
    if (!$filtered) { throw 'Specify at least one seed search filter.' }
    if ($Pick -or $Expect -or $StopFloor) { throw 'Search does not play runs.' }
} elseif ($filtered -or $Start) { throw 'Specify -Count for seed searches.' }
foreach ($step in $Pick + $Expect) {
    if ($step -cmatch '^any/event/[\w.]+$') { continue }
    if ($step -cnotmatch '^[1-9]\d*/(map/\d+,\d+|(room|event|rest|potion|card)/[\w.]+|attack-potion/SKIP|alternative/(REROLL|SACRIFICE)|reward/LEAVE_HOPPER)$') { throw "Invalid step $step" }
}
if ($Pick -match '/room/') { throw 'Use -Expect for rooms.' }
if ($Expect -match '^any/') { throw 'Use a numbered floor for -Expect.' }
if (($StopFloor -or ($FromHistory -and $Purpose -eq 'target')) -and !($Pick + $Expect)) { throw 'Specify -Pick or -Expect.' }

$repo = (Resolve-Path "$PSScriptRoot/../..").Path
$game = (Resolve-Path -LiteralPath $GameDir).Path
$advisor = (Resolve-Path -LiteralPath $AdvisorDir).Path
$data = (Resolve-Path -LiteralPath $DataDir).Path
$model = Join-Path $data 'models/ironclad-4m-ema.pt'
& dotnet build "$PSScriptRoot/Seedline.RunGeneration.csproj" -c Release -m:1 --nologo "-p:STS2_GAME_DIR=$game" "-p:AdvisorDir=$advisor"
if ($LASTEXITCODE) { throw 'Probe build failed.' }

$root = Join-Path $repo ".cache/run-generation/$([guid]::NewGuid().ToString('N'))"
$settings = "$root/SlayTheSpire2/default/1"
$hostDir = Join-Path $root 'host'
New-Item -ItemType Directory -Path $settings -Force | Out-Null
Write-Output "Workspace: $root"
$server = $process = $null
try {
    & "$repo/scripts/copy-game-files.ps1" -GameDir $game -HostDir $hostDir
    $mods = "$hostDir/mods"
    New-Item -ItemType Directory -Path "$mods/Seedline","$mods/Seedline.Checks" -Force | Out-Null
    Copy-Item -LiteralPath "$repo/src/Seedline/bin/Release/net9.0/Seedline.dll","$repo/src/Seedline/Seedline.json" -Destination "$mods/Seedline"
    Copy-Item -LiteralPath "$PSScriptRoot/bin/Release/net9.0/Seedline.Checks.dll","$repo/tests/Seedline.Checks/Seedline.Checks.json" -Destination "$mods/Seedline.Checks"
    Copy-Item -LiteralPath $advisor -Destination "$mods/SpireAdvisor" -Recurse
    $request = [ordered]@{
        purpose=$Purpose.ToLowerInvariant()
        seed=$Seed; ascension=$Ascension; acts=$acts; picks=$Pick; expect=$Expect; stopFloor=$StopFloor
        start=$Start; count=$Count; neow=$Neow; firstPotion=$FirstPotion; selection=$Selection
        act1=$Act1.ToUpperInvariant(); firstEvent=$FirstEvent; act2Relic=$Act2Relic; act2Fights=$Act2Fights; firstRelic=$FirstRelic
        seedlineSha256=(Get-FileHash -LiteralPath "$mods/Seedline/Seedline.dll").Hash
        advisorSha256=(Get-FileHash -LiteralPath "$mods/SpireAdvisor/SpireAdvisor.dll").Hash
    }
    if ($FromHistory) { $request.reference = $reference }
    if ($RecordEntries) { $request.recordEntries = $true }
    $port = 47839
    if (!$Count) {
        $request.model = Split-Path $model -Leaf
        $request.modelSha256 = (Get-FileHash -LiteralPath $model).Hash
        # Pin one model and let the OS choose a free port. Never attach to the player's server.
        $info = [Diagnostics.ProcessStartInfo]::new("$data/runtime/Scripts/python.exe")
        $info.WorkingDirectory = "$data/service"
        $info.UseShellExecute = $false
        $info.CreateNoWindow = $true
        $info.Environment['OMP_NUM_THREADS'] = $info.Environment['MKL_NUM_THREADS'] = '2'
        $info.Environment['PYTHONUTF8'] = '1'
        foreach ($arg in '-u','-B','advisor_server.py','--ckpt',$model,'--vocab-dir',"$data/service/vocab",
            '--host','127.0.0.1','--port','0','--device','cpu','--log',"$root/server.log",'--parent-pid',"$PID") {
            $info.ArgumentList.Add($arg)
        }
        $server = [Diagnostics.Process]::Start($info)
        $deadline = [DateTime]::UtcNow.AddMinutes(2)
        while ($true) {
            if ($server.HasExited -or [DateTime]::UtcNow -gt $deadline) { throw "Advisor startup failed. See $root/server.log" }
            if (Test-Path -LiteralPath "$root/server.log") {
                $ready = [regex]::Match([string](Get-Content -LiteralPath "$root/server.log" -Raw), 'READY listening on tcp://127\.0\.0\.1:(\d+)')
                if ($ready.Success) {
                    $port = [int]$ready.Groups[1].Value
                    break
                }
            }
            Start-Sleep -Milliseconds 250
        }
    }
    $request | ConvertTo-Json | Set-Content -LiteralPath "$root/request.json"
    @{
        server_host='127.0.0.1'; server_port=$port; auto_manage_server=$false; language='en'; scan_interval_ms=30
        autoplay_enabled=$false; autoplay_auto_restart=$false; assist_click_enabled=$true; background_keep_alive=$true
        autoplay_delay_combat_card_ms=50; autoplay_delay_combat_end_turn_ms=50; autoplay_delay_map_ms=50
        autoplay_delay_macro_ms=50; autoplay_delay_card_select_ms=50; autoplay_delay_shop_open_ms=100
        autoplay_delay_auto_proceed_ms=50; autoplay_hover_clear_ms=0; autoplay_double_click_guard_ms=500
    } | ConvertTo-Json | Set-Content -LiteralPath "$mods/SpireAdvisor/SpireAdvisor.config.json"
    @{
        schema_version=8; volume_master=0; skip_intro_logo=$true; seen_ea_disclaimer=$true
        language='eng'; limit_fps_in_background=$false
        mod_settings=@{mods_enabled=$true; mod_list=@('Seedline','SpireAdvisor','Seedline.Checks' |
            ForEach-Object { @{id=$_;source=1;is_enabled=$true} })}
    } | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$settings/settings.save"

    $info = [Diagnostics.ProcessStartInfo]::new("$hostDir/SlayTheSpire2.exe")
    $info.WorkingDirectory = $hostDir
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $info.RedirectStandardError = $true
    foreach ($key in 'APPDATA','LOCALAPPDATA','GENERATION_ROOT') { $info.Environment[$key] = $root }
    $info.Environment['SPIRE_ADVISOR_LOG_DIR'] = "$root/advisor"
    foreach ($arg in '--headless','--audio-driver','Dummy','--force-steam=off','--log-file',"$root/game.log") {
        $info.ArgumentList.Add($arg)
    }
    $process = [Diagnostics.Process]::Start($info)
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    if (!$process.WaitForExit(900000)) { throw 'Game timed out.' }
    $stdout.GetAwaiter().GetResult() | Set-Content -LiteralPath "$root/stdout.log"
    $stderr.GetAwaiter().GetResult() | Set-Content -LiteralPath "$root/stderr.log"
    if (Test-Path -LiteralPath "$root/error.txt") { throw (Get-Content -Raw -LiteralPath "$root/error.txt") }
    if ($process.ExitCode) { throw "Game exited $($process.ExitCode). See $root/game.log" }
    if ($Count) { Get-Content -LiteralPath "$root/matches.txt" }
    elseif ($FromHistory -or $Pick -or $Expect) {
        & node "$PSScriptRoot/fixture.mjs" validate $root
        if ($LASTEXITCODE) { throw "Validation failed. Inspect $root" }
    }
    else { Get-Content -LiteralPath "$root/result.json" }
    if ($RecordEntries) { Write-Output "Checkpoints in $root/checkpoints" }
} finally {
    foreach ($child in $process,$server) {
        if ($child -and !$child.HasExited) { $child.Kill($true); $child.WaitForExit() }
    }
    if ((Test-Path -LiteralPath $hostDir) -and (Resolve-Path -LiteralPath $hostDir).Path -eq (Join-Path $root 'host')) {
        Remove-Item -LiteralPath $hostDir -Recurse -Force
    }
}

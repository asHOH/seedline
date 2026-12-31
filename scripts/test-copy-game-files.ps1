$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/script-fixtures.ps1"
$fixture = New-ScriptFixture 'copy-game-files'
trap { if ($fixture) { Write-Warning "Retained test fixture $fixture" }; break }
$gameDir = Join-Path $fixture 'game path'
$hostDir = Join-Path $fixture 'host path'
$managedName = 'data_sts2_windows_x86_64'
New-Item -ItemType Directory -Path "$gameDir/$managedName", "$gameDir/mods/Other" -Force | Out-Null
$files = @('SlayTheSpire2.exe', 'release_info.json', 'native.dll', 'game.pck',
    "$managedName/sts2.dll", "$managedName/runtime.json")
foreach ($name in $files + @('notes.txt', 'mods/Other/Other.dll')) {
    [IO.File]::WriteAllText((Join-Path $gameDir $name), 'original')
}
function Copy-TestGame {
    & "$PSScriptRoot/copy-game-files.ps1" -GameDir $gameDir -HostDir $hostDir
}
function Assert-Copied([string]$Name) {
    $source = Get-Item -LiteralPath (Join-Path $gameDir $Name)
    $target = Get-Item -LiteralPath (Join-Path $hostDir $Name)
    if ([IO.File]::ReadAllText($source.FullName) -ne [IO.File]::ReadAllText($target.FullName) -or
        $source.LastWriteTimeUtc -ne $target.LastWriteTimeUtc) {
        throw "Game file was not refreshed: $Name"
    }
}

Copy-TestGame
foreach ($name in $files) { Assert-Copied $name }
if (@(Get-ChildItem -LiteralPath $hostDir -File -Recurse).Count -ne $files.Count) {
    throw 'Test host copied files outside the runtime/assets selection.'
}
# Read-only sharing makes an unnecessary overwrite fail, even if timestamps are preserved.
$locks = @()
try {
    foreach ($name in $files) {
        $locks += [IO.File]::Open((Join-Path $hostDir $name), 'Open', 'Read', 'Read')
    }
    Copy-TestGame
}
finally { foreach ($handle in $locks) { $handle.Dispose() } }

Remove-Item -LiteralPath "$hostDir/native.dll"
Copy-TestGame
Assert-Copied 'native.dll'
[IO.File]::WriteAllText("$gameDir/added.dll", 'new runtime dependency')
Copy-TestGame
Assert-Copied 'added.dll'

foreach ($case in @(
    @{ Name = 'game.pck'; Content = 'different length'; TimeOffset = 0 },
    @{ Name = 'SlayTheSpire2.exe'; Content = 'modified'; TimeOffset = 10 },
    @{ Name = "$managedName/sts2.dll"; Content = 'reverted'; TimeOffset = -10 }
)) {
    $sourcePath = Join-Path $gameDir $case.Name
    $originalTime = (Get-Item -LiteralPath $sourcePath).LastWriteTimeUtc
    [IO.File]::WriteAllText($sourcePath, $case.Content)
    [IO.File]::SetLastWriteTimeUtc($sourcePath, $originalTime.AddSeconds($case.TimeOffset))
    Copy-TestGame
    Assert-Copied $case.Name
}

$lockedPath = Join-Path $hostDir 'game.pck'
$handle = [IO.File]::Open($lockedPath, 'Open', 'Read', 'Read')
try {
    [IO.File]::WriteAllText("$gameDir/game.pck", 'must be copied again')
    $failed = $false
    try { Copy-TestGame } catch { $failed = $true }
    if (!$failed) { throw 'A failed game-file copy was silently accepted.' }
}
finally { $handle.Dispose() }

# Two independent suites can cold-start together. The installed files must stay independent.
$copier = "$PSScriptRoot/copy-game-files.ps1"
$cache = "$fixture/runtime cache"
$roots = "$fixture/first suite", "$fixture/second suite"
$hosts = @($roots | ForEach-Object -Parallel {
    $ErrorActionPreference = 'Stop'
    & $using:copier -GameDir $using:gameDir -HostDir $_ -RuntimeCache $using:cache
} -ThrottleLimit 2)
if ($hosts.Count -ne 2 -or $hosts[0] -eq $hosts[1] -or
    (Split-Path -Leaf $hosts[0]) -ne (Split-Path -Leaf $hosts[1])) { throw 'Expected two hosts for one build.' }
$first, $second = $hosts
$firstRoot = Split-Path -Parent $first
function Assert-SharedAsset([string]$name, [string]$otherHost) {
    $original = [IO.File]::ReadAllText("$gameDir/$name")
    # An exclusive handle on one name must lock its sibling but not the installation.
    $lock = [IO.File]::Open("$first/$name", 'Open', 'Read', 'None')
    try {
        $blocked = $false
        try { [IO.File]::ReadAllText("$otherHost/$name") | Out-Null }
        catch [IO.IOException] { $blocked = ($_.Exception.HResult -band 0xffff) -eq 32 }
        if (!$blocked -or [IO.File]::ReadAllText("$gameDir/$name") -ne $original) {
            throw "Expected only suite copies to share $name."
        }
    } finally { $lock.Dispose() }
    if ([IO.File]::ReadAllText("$otherHost/$name") -ne $original) { throw "Incomplete shared $name." }
}
foreach ($name in 'SlayTheSpire2.exe', 'game.pck') { Assert-SharedAsset $name $second }
$warmLock = [IO.File]::Open("$gameDir/game.pck", 'Open', 'Read', 'None')
try {
    $warm = & $copier -GameDir $gameDir -HostDir $firstRoot -RuntimeCache $cache
    if ($warm -ne $first) { throw 'Unchanged game started another generation.' }
} finally { $warmLock.Dispose() }

# The Intel Mac compatibility check replaces the managed assembly in just its own host.
[IO.File]::WriteAllText("$second/$managedName/sts2.dll", 'private override')
if ([IO.File]::ReadAllText("$first/$managedName/sts2.dll") -eq 'private override') {
    throw 'Managed assemblies leaked between suites.'
}

# A managed-only update needs a new host without rereading the installed pack.
[IO.File]::WriteAllText("$gameDir/$managedName/sts2.dll", 'updated assembly')
$warmLock = [IO.File]::Open("$gameDir/game.pck", 'Open', 'Read', 'None')
$locked = [IO.File]::Open("$first/game.pck", 'Open', 'Read', 'Read')
try {
    $updated = & $copier -GameDir $gameDir -HostDir $firstRoot -RuntimeCache $cache
    if ($updated -eq $first -or [IO.File]::ReadAllText("$updated/$managedName/sts2.dll") -ne 'updated assembly' -or
        [IO.File]::ReadAllText("$first/$managedName/sts2.dll") -ne 'reverted') {
        throw 'A managed-only update changed the previous runtime.'
    }
} finally { $locked.Dispose(); $warmLock.Dispose() }
foreach ($name in 'SlayTheSpire2.exe', 'game.pck') { Assert-SharedAsset $name $updated }

# An open comparison window can keep the old build locked across an update.
$locked = [IO.File]::Open("$first/game.pck", 'Open', 'Read', 'Read')
try {
    [IO.File]::WriteAllText("$gameDir/game.pck", 'new pack')
    $next = & $copier -GameDir $gameDir -HostDir $firstRoot -RuntimeCache $cache
    if ($next -eq $updated -or [IO.File]::ReadAllText("$next/game.pck") -ne 'new pack' -or
        [IO.File]::ReadAllText("$first/game.pck") -ne 'must be copied again') {
        throw 'A runtime update did not isolate the previous generation.'
    }
} finally { $locked.Dispose() }
Assert-SharedAsset 'SlayTheSpire2.exe' $next

# A different release can ship different bytes with the same size and timestamp.
$stamp = (Get-Item -LiteralPath "$gameDir/game.pck").LastWriteTimeUtc
[IO.File]::WriteAllText("$gameDir/game.pck", 'new data')
[IO.File]::SetLastWriteTimeUtc("$gameDir/game.pck", $stamp)
[IO.File]::WriteAllText("$gameDir/release_info.json", 'release2')
$release = & $copier -GameDir $gameDir -HostDir $firstRoot -RuntimeCache $cache
if ([IO.File]::ReadAllText("$release/game.pck") -ne 'new data' -or
    [IO.File]::ReadAllText("$next/game.pck") -ne 'new pack') {
    throw 'Reused an asset across different releases.'
}
Remove-ScriptFixture $fixture
Write-Output 'Game-file copy checks passed.'

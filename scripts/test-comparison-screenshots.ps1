$ErrorActionPreference = 'Stop'
# Use a private checkout layout so even a broken selector cannot reach real screenshots.
$base = Join-Path (Split-Path -Parent $PSScriptRoot) '.cache/comparison-screenshot-tests'
$fixture = Join-Path $base ([guid]::NewGuid().ToString('N'))
$checks = "$fixture/.cache/comparison-ui-checks"
$script = "$fixture/scripts/clear-comparison-screenshots.ps1"
$past = [DateTime]::Today.AddDays(-2)
$pass = '{"status":"passed","language":"eng","completed":[{"scenario":"standard","start":0,"end":1}],"checks":["entry screenshot"]}'

function New-ScreenshotRun([string]$Result = $pass) {
    $dir = New-Item -ItemType Directory -Path (Join-Path $checks ([guid]::NewGuid().ToString('N')))
    Set-Content -LiteralPath "$dir/result.json" -Value $Result
    Set-Content -LiteralPath "$dir/entry.png" -Value 'image'
    [IO.File]::SetLastWriteTime("$dir/result.json", $past)
    [IO.File]::SetLastWriteTime("$dir/entry.png", $past)
    $dir.FullName
}

try {
    New-Item -ItemType Directory -Path "$fixture/scripts", $checks -Force | Out-Null
    Copy-Item -LiteralPath "$PSScriptRoot/clear-comparison-screenshots.ps1", "$PSScriptRoot/comparison-result.ps1" -Destination "$fixture/scripts"
    $old = New-ScreenshotRun ($pass.Replace('"end":1', '"end":2').Replace('"entry screenshot"', '"entry screenshot","next screenshot"'))
    Set-Content -LiteralPath "$old/next.png" -Value 'image'
    [IO.File]::SetLastWriteTime("$old/next.png", $past)
    Set-Content -LiteralPath "$old/manual.png", "$old/ent`u{00AD}ry.png", "$old/game.log" -Value 'keep'
    foreach ($marker in 'game.pid', '.keep', 'launcher.failed', 'reuse.json') {
        $dir = New-ScreenshotRun
        Set-Content -LiteralPath "$dir/$marker" -Value 'keep'
    }
    $queued = New-ScreenshotRun
    New-Item -ItemType Directory -Path "$queued/host" | Out-Null
    $recent = New-ScreenshotRun
    [IO.File]::SetLastWriteTime("$recent/result.json", [DateTime]::Now)
    $null = New-ScreenshotRun ($pass.Replace('passed', 'failed'))
    $null = New-ScreenshotRun ($pass.Replace('"passed"', 'true'))
    $null = New-ScreenshotRun ($pass.Replace('"end":1', '"end":0'))
    $null = New-ScreenshotRun '{'
    foreach ($dir in Get-ChildItem -LiteralPath $checks -Directory) { $dir.LastWriteTime = $past }

    $before = @(Get-ChildItem -LiteralPath $checks -File -Recurse -Force).FullName
    $preview = & $script
    if (!($preview -like 'Would remove 2 PNGs from 1 *')) { throw 'Expected two eligible captures in one run.' }
    if (Compare-Object $before @(Get-ChildItem -LiteralPath $checks -File -Recurse -Force).FullName) { throw 'Preview changed the fixture.' }
    & $script -Apply | Out-Null
    $after = @(Get-ChildItem -LiteralPath $checks -File -Recurse -Force).FullName
    $expected = $before | Where-Object { [IO.Path]::GetDirectoryName($_) -ne $old -or [IO.Path]::GetFileName($_) -cnotmatch '^(entry|next)\.png$' }
    if (Compare-Object $expected $after) { throw 'Unexpected screenshot cleanup.' }
    Write-Output 'Screenshot cleanup preserved protected runs, extra images, logs and results.'
} finally {
    $root = Get-Item -LiteralPath $fixture
    if ($root.Parent.FullName -eq $base -and $root.Name -match '^[a-f0-9]{32}$' -and !$root.LinkType) {
        Remove-Item -LiteralPath $root.FullName -Recurse -Force
    }
}

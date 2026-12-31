param([switch]$Apply)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/comparison-result.ps1"

$path = Join-Path (Split-Path -Parent $PSScriptRoot) '.cache/comparison-ui-checks'
if (!(Test-Path -LiteralPath $path -PathType Container)) { return }
$root = Get-Item -LiteralPath $path
if ($root.LinkType -or $root.Parent.LinkType) { throw "Refusing to clean a linked cache: $path" }

$today = [DateTime]::Today
$runs = $count = $bytes = 0
foreach ($run in Get-ChildItem -LiteralPath $root.FullName -Directory) {
    if ($run.Name -cnotmatch '^[0-9a-f]{32}$' -or $run.LinkType -or $run.LastWriteTime -ge $today) { continue }
    $entries = @(Get-ChildItem -LiteralPath $run.FullName -Force)
    if ($entries.Name -match '^(host|game\.pid|reuse\.json|launcher\.failed|\.keep)$') { continue }
    $report = $entries | Where-Object Name -CEQ 'result.json'
    if (!$report -or $report.PSIsContainer -or $report.LinkType -or $report.LastWriteTime -ge $today) { continue }

    try {
        $result = Get-Content -Raw -LiteralPath $report.FullName | ConvertFrom-Json
        if ($result.status -isnot [string] -or $result.status -cne 'passed' -or
            $result.error -or $result.failedCase -or !$result.completed) { continue }
        $labels = $result.checks -clike '* screenshot'
        if (!$labels -or ($labels -cnotmatch '^[A-Za-z0-9_-]+ screenshot$')) { continue }
        # Take paths only from direct directory entries, never from the report.
        $names = [Collections.Generic.HashSet[string]]::new([string[]]($labels -creplace ' screenshot$', '.png'))
        $shots = @($entries | Where-Object { $names.Contains($_.Name) })
        if (!$shots -or ($shots | Where-Object { $_.PSIsContainer -or $_.LinkType -or $_.LastWriteTime -ge $today })) { continue }
        Assert-ComparisonResult $result $run.FullName $result.completed.scenario $result.language
    } catch {
        Write-Verbose "Keeping $($run.Name): $($_.Exception.Message)"
        continue
    }

    $runs++
    $count += $shots.Count
    $bytes += ($shots | Measure-Object Length -Sum).Sum
    Write-Output "$($run.Name) $($report.LastWriteTime.ToString('yyyy-MM-dd')) $($result.language) $($result.completed.scenario -join ',') ($($shots.Count) PNGs)"
    if ($Apply) { Remove-Item -LiteralPath $shots.FullName }
}
$action = if ($Apply) { 'Removed' } else { 'Would remove' }
Write-Output ('{0} {1} PNGs from {2} renderer-reported passes ({3:N2} GiB).' -f $action, $count, $runs, ($bytes / 1GB))
if (!$Apply) { Write-Output 'Older reports cannot confirm launcher success. Protect runs under review with .keep before using -Apply.' }

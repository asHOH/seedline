# Only this batch's private hosts and manual windows with a recorded PID are eligible.
# Other batches can have staged hosts without a game process while they wait for a slot.
function Clear-ComparisonHosts([string[]]$RunDirectories) {
    $checks = Join-Path (Split-Path -Parent $PSScriptRoot) '.cache/comparison-ui-checks'
    $manual = @(Get-ChildItem -LiteralPath $checks -Directory -ErrorAction SilentlyContinue | Where-Object {
        [IO.Directory]::Exists((Join-Path $_.FullName 'host')) -and [IO.File]::Exists((Join-Path $_.FullName 'game.pid'))
    } | Select-Object -ExpandProperty FullName)
    foreach ($directory in ($RunDirectories + $manual | Sort-Object -Unique)) {
        try {
            $privateHost = Get-Item -LiteralPath (Join-Path $directory 'host') -Force -ErrorAction SilentlyContinue
            if (!$privateHost) { continue }
            $run = $privateHost.Parent
            if ($run.Parent.FullName -ne $checks -or $run.Name -notmatch '^[a-f0-9]{32}$' -or
                $privateHost.LinkType -or $run.LinkType -or $run.Parent.LinkType -or $run.Parent.Parent.LinkType) {
                throw "Not a private comparison host in $checks."
            }
            $record = Join-Path $directory 'game.pid'
            if (Test-Path -LiteralPath $record) {
                $gamePid = (Get-Content -LiteralPath $record -Raw).Trim()
                if ($gamePid -notmatch '^\d+$' -or (Get-Process -Id $gamePid -ErrorAction SilentlyContinue)) { continue }
            }
            # Unlink the junction without descending into the shared runtime.
            $managed = Join-Path $privateHost.FullName 'data_sts2_windows_x86_64'
            if (Test-Path -LiteralPath $managed) { [IO.Directory]::Delete($managed) }
            Remove-Item -LiteralPath $privateHost.FullName -Recurse -Force
        } catch {
            Write-Warning "Could not remove the comparison host in $directory. $($_.Exception.Message)"
        }
    }
}

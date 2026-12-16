param([string]$ReportDesktop)
$ErrorActionPreference = 'Stop'

if ($ReportDesktop) {
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

public static class DesktopProbe
{
    [DllImport("kernel32")] private static extern uint GetCurrentThreadId();
    [DllImport("user32", SetLastError = true)] private static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetUserObjectInformation(IntPtr obj, int index, StringBuilder value, int bytes, out int needed);

    public static string Name()
    {
        var desktop = GetThreadDesktop(GetCurrentThreadId());
        if (desktop == IntPtr.Zero) throw new Win32Exception();
        var name = new StringBuilder(256);
        int needed;
        if (!GetUserObjectInformation(desktop, 2 /* UOI_NAME */, name, name.Capacity * sizeof(char), out needed))
            throw new Win32Exception();
        return name.ToString();
    }
}
'@
    [IO.File]::WriteAllText($ReportDesktop, [DesktopProbe]::Name())
    return
}

$pwsh = (Get-Process -Id $PID).Path
if ('ComparisonDesktop' -as [type]) {
    # A persistent shell can have a launcher from a different revision or worktree.
    & $pwsh -NoProfile -NonInteractive -File $PSCommandPath
    if ($LASTEXITCODE -ne 0) { throw 'Private desktop test failed in a fresh PowerShell process.' }
    return
}
Add-Type -Path (Join-Path $PSScriptRoot 'ComparisonDesktop.cs')
$desktop = [ComparisonDesktop]::new()
$report = $null
$child = $null
try {
    $temp = Join-Path (Split-Path -Parent $PSScriptRoot) '.cache/test-temp'
    New-Item -ItemType Directory -Path $temp -Force | Out-Null
    $report = (New-Item -ItemType File -Path (Join-Path $temp "$([guid]::NewGuid()).txt")).FullName
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = $pwsh
    $start.WorkingDirectory = $PSScriptRoot
    $start.Arguments = "-NoProfile -NonInteractive -File `"$PSCommandPath`" -ReportDesktop `"$report`""
    $child = $desktop.Start($start)
    if (!$child.WaitForExit(15000)) { throw 'Desktop identity probe timed out.' }
    if ($child.ExitCode -ne 0) { throw ('Desktop identity probe exited with 0x{0:X8}.' -f $child.ExitCode) }
    $actual = [IO.File]::ReadAllText($report)
    if ($actual -cne $desktop.Name) { throw "Expected desktop '$($desktop.Name)', got '$actual'." }
    Write-Output 'Renderer child started on the requested private desktop.'
} finally {
    if ($child) {
        if (!$child.HasExited) { $child.Kill(); $child.WaitForExit() }
        $child.Dispose()
    }
    $desktop.Dispose()
    if ($report) { Remove-Item -LiteralPath $report }
}

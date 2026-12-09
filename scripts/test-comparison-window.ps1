param([Parameter(Mandatory)][string]$GameDir, [string]$Scenario = 'standard')
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot

# Observe foreground transitions, not just the active window after the game has finished starting.
Add-Type -AssemblyName System.Windows.Forms
if (-not ('InspectionFocusTrace' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public sealed class InspectionFocusTrace : IDisposable
{
    private delegate void WinEvent(IntPtr hook, uint ev, IntPtr window, int obj, int child, uint thread, uint time);
    [DllImport("user32", SetLastError = true)]
    private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEvent callback, uint pid, uint tid, uint flags);
    [DllImport("user32")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32")] public static extern bool IsIconic(IntPtr window);

    private readonly WinEvent callback;
    private readonly IntPtr hook;
    public readonly HashSet<int> Activated = new HashSet<int>();

    public InspectionFocusTrace()
    {
        callback = (h, ev, window, obj, child, thread, time) => {
            GetWindowThreadProcessId(window, out int pid);
            Activated.Add(pid);
        };
        hook = SetWinEventHook(3, 3, IntPtr.Zero, callback, 0, 0, 0); // EVENT_SYSTEM_FOREGROUND, out of context
        if (hook == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
    }

    public void Dispose() { UnhookWinEvent(hook); }
}
'@
}
$trace = [InspectionFocusTrace]::new()
$job = $null
try {
    $job = Start-ThreadJob -ArgumentList $repo, (Resolve-Path -LiteralPath $GameDir).Path, $Scenario -ScriptBlock {
        param($repo, $game, $scenario)
        Set-Location -LiteralPath $repo
        & ./scripts/check-comparison-ui.ps1 -GameDir $game -Scenario $scenario -InspectionOnly -Language zhs
    }
    while ($job.State -in 'NotStarted', 'Running') {
        [Windows.Forms.Application]::DoEvents()
        Start-Sleep -Milliseconds 25
    }
    $output = @($job | Receive-Job -ErrorAction Stop)
    [Windows.Forms.Application]::DoEvents()
    $ready = $output | Select-String '^Manual inspection window ready \(PID (\d+)' | Select-Object -Last 1
    if (!$ready) { throw "No new inspection window was verified. $($output -join [Environment]::NewLine)" }
    $gamePid = [int]$ready.Matches[0].Groups[1].Value
    $gameProcess = Get-Process -Id $gamePid -ErrorAction Stop
    if ($trace.Activated.Contains($gamePid)) { throw "Inspection window $gamePid took foreground focus during startup." }
    if (![InspectionFocusTrace]::IsIconic($gameProcess.MainWindowHandle)) { throw "Inspection window $gamePid is not minimized." }
    Write-Output "$ready"
    Write-Output 'Inspection was prepared while minimized without a foreground activation.'
} finally {
    $trace.Dispose()
    if ($job) { $job | Remove-Job -Force }
}

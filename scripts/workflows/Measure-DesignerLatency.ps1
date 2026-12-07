[CmdletBinding()]
param(
    [Parameter(Mandatory)][int] $ProcessId,
    [Parameter(Mandatory)][string] $WorkflowName,
    [ValidateRange(1, 30)][int] $Cycles = 3,
    [switch] $IncludePan
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
$process = Get-Process -Id $ProcessId
if ($process.ProcessName -ne 'GaiaDesktop.WinUI' -or $process.MainWindowHandle -eq [IntPtr]::Zero) {
    throw 'Supply the PID of the open GAIA Windows app.'
}
$window = [Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)

function Get-VisibleControl([string] $Name, [string] $Type) {
    $condition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::NameProperty, $Name)
    $control = $window.FindAll([Windows.Automation.TreeScope]::Descendants, $condition) |
        Where-Object { -not $_.Current.IsOffscreen -and $_.Current.ControlType.ProgrammaticName -eq "ControlType.$Type" } |
        Select-Object -First 1
    if (-not $control) { throw "Open the expected expanded workflow designer. Missing $Type '$Name'." }
    $control
}

[void](Get-VisibleControl $WorkflowName 'Text')
[void](Get-VisibleControl 'Return to workflow' 'Button')
$buttons = @{}
foreach ($name in 'Fit workflow to canvas', 'Show selected step at 100%', 'Zoom in', 'Zoom out') {
    $button = Get-VisibleControl $name 'Button'
    $buttons[$name] = $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern)
}
$canvas = (Get-VisibleControl 'Workflow diagram' 'Pane').Current.BoundingRectangle

if (-not ('GaiaDesignerTiming' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

public static class GaiaDesignerTiming
{
    private static volatile bool active;
    private static Thread thread;
    private static int failedProbes;
    private static readonly List<double> samples = new List<double>();

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }
    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, UIntPtr w, IntPtr l, uint flags, uint timeout, out UIntPtr result);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);

    public static void Start(IntPtr window)
    {
        samples.Clear();
        failedProbes = 0;
        active = true;
        thread = new Thread(() =>
        {
            while (active)
            {
                var timer = Stopwatch.StartNew();
                var delivered = SendMessageTimeout(window, 0, UIntPtr.Zero, IntPtr.Zero, 2, 5000, out _);
                if (delivered == IntPtr.Zero) failedProbes++;
                else samples.Add(timer.Elapsed.TotalMilliseconds);
                Thread.Sleep(16);
            }
        });
        thread.IsBackground = true;
        thread.Start();
    }

    public static double[] Stop()
    {
        active = false;
        if (!thread.Join(5500)) throw new TimeoutException("The UI-thread sampler did not stop.");
        if (failedProbes > 0) throw new InvalidOperationException(failedProbes + " UI probes failed to reach the window.");
        return samples.ToArray();
    }

    private static void RequireOwner(int x, int y, int pid)
    {
        GetWindowThreadProcessId(WindowFromPoint(new Point { X = x, Y = y }), out var owner);
        if (owner != pid) throw new InvalidOperationException("Keep the QA canvas visible during a physical pan.");
    }

    public static void Pan(int x, int y, int pid)
    {
        RequireOwner(x, y, pid);
        RequireOwner(x + 90, y + 36, pid);
        GetCursorPos(out var saved);
        SetCursorPos(x, y);
        mouse_event(8, 0, 0, 0, UIntPtr.Zero);
        try
        {
            for (int i = 1; i <= 12; i++)
            {
                int moveX = x + 90 * i / 12, moveY = y + 36 * i / 12;
                RequireOwner(moveX, moveY, pid);
                SetCursorPos(moveX, moveY);
                Thread.Sleep(28);
            }
        }
        finally
        {
            mouse_event(16, 0, 0, 0, UIntPtr.Zero);
            SetCursorPos(saved.X, saved.Y);
        }
        Thread.Sleep(350);
    }
}
'@
}

$initialCpu = $process.TotalProcessorTime
$clock = [Diagnostics.Stopwatch]::StartNew()
[GaiaDesignerTiming]::Start($process.MainWindowHandle)
try {
    for ($i = 0; $i -lt $Cycles; $i++) {
        foreach ($name in 'Fit workflow to canvas', 'Show selected step at 100%', 'Zoom in', 'Zoom out') {
            $buttons[$name].Invoke()
            Start-Sleep -Milliseconds 170
        }
        if ($IncludePan) {
            [GaiaDesignerTiming]::Pan([int]($canvas.Left + $canvas.Width * 0.55),
                [int]($canvas.Top + $canvas.Height * 0.54), $ProcessId)
        }
    }
} finally {
    $samples = @([GaiaDesignerTiming]::Stop() | Sort-Object)
}
$process.Refresh()
[pscustomobject]@{
    workflow = $WorkflowName
    cycles = $Cycles
    physicalPan = [bool]$IncludePan
    samples = $samples.Count
    p95Ms = $samples[[Math]::Ceiling($samples.Count * 0.95) - 1]
    maxMs = $samples[-1]
    over50Ms = @($samples | Where-Object { $_ -gt 50 }).Count
    over100Ms = @($samples | Where-Object { $_ -gt 100 }).Count
    elapsedMs = $clock.ElapsedMilliseconds
    processCpuMs = ($process.TotalProcessorTime - $initialCpu).TotalMilliseconds
    workingSetMiB = [Math]::Round($process.WorkingSet64 / 1MB)
} | ConvertTo-Json

# The live-check driver for the Win32UI Demo. $Usage below is the contract other plans read.
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Position = 0)] [string] $Verb = '',
    [Parameter(Position = 1, ValueFromRemainingArguments = $true)] [string[]] $Rest = @(),
    [switch] $Help,
    [switch] $SelfTest,
    [switch] $DryRun
)

$Usage = @'
tools/drive.ps1: drive the running Win32UI Demo (started by tools/app.sh demo start) for live checks.

  pwsh -NoProfile -File tools/drive.ps1 <verb> [args...] [-DryRun]
  pwsh -NoProfile -File tools/drive.ps1 -Help | -SelfTest

<x> <y> are physical pixels from the top-left corner of the demo main window's client area. A shot prints
"origin <x> <y>": the client coordinate of the PNG's top-left pixel, so the PNG pixel (px, py) is the client
point (px + x, py + y). Input is sent only while the foreground window belongs to the demo process and the
pointer target is over a demo window; otherwise the script stops before sending (exit 3).

Verbs
  status                                   pid, main window, client rect, DPI, foreground; sends nothing
  focus                                    bring the demo to the front; sends no input
  maximize | restore                       maximize or restore the demo window; sends no input
  page <label|index>                       open a sidebar page (labels as tools/capture.sh takes them)
  theme dark|light                         switch the demo's theme
  state <name>                             enter a capture state of the current page (tools/capture.sh --state names)
  move <x> <y>                             move the pointer
  click <x> <y> [left|right|middle] [double] [mods=Ctrl+Shift+Alt]
  hold <x> <y> <ms> [left|right] [shot=<png>]    press, wait <ms>, take the shot if named, release
  drag <x1> <y1> <x2> <y2> [left|right] [steps=<n>] [mods=Ctrl+Shift+Alt]    press, move in n steps (8), release
  wheel <x> <y> up|down|left|right [<notches>]
  key <chord> [<count>]                    Esc Tab Enter Space Backspace Delete Insert Home End PageUp PageDown
                                           Up Down Left Right Backslash LeftBracket RightBracket F1-F24 A-Z 0-9,
                                           after Ctrl+ Shift+ Alt+ (Shift+Tab, Alt+F4, Ctrl+Z); Alt alone taps Alt
  type <text>                              type text into the focused demo control
  wait <ms>                                sleep
  shot <png> [window] [grid]               PNG of every visible demo window, menus and popups included (window:
                                           the main client only; grid: client-coordinate lines every 100 px);
                                           prints the PNG path, then "origin <x> <y>"
  pixel <png> <x> <y>                      #RRGGBB of one PNG pixel (PNG coordinates)
  contrast <png> <x1> <y1> <x2> <y2>       WCAG 2.1 contrast of two PNG pixels (ColorHelper's formula)

-DryRun prints what each verb would send and sends nothing; it needs no running demo.
-SelfTest checks argument parsing, the argument-channel payload and the contrast formula without the desktop.
Exit codes: 0 done, 1 self-test failure or unexpected error, 2 usage error, 3 not sent (the demo is not in
front, or the target is not a demo window), 4 no demo started by tools/app.sh, 5 the demo's argument channel
did not answer.
'@

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3.0
$RepoRoot = Split-Path -Parent $PSScriptRoot

# -IgnoreWarnings: Add-Type turns compiler warnings into errors, and the interop structs leave fields unassigned.
Add-Type -IgnoreWarnings -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class DriveNative
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] public struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public INPUTUNION u; }

    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr hwnd, StringBuilder name, int max);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint attach, uint attachTo, bool on);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();

    // Visible, uncloaked top-level windows of the process: the shell window, menus, popovers, tooltips.
    public static IntPtr[] WindowsOf(uint pid)
    {
        var found = new List<IntPtr>();
        EnumWindows((hwnd, lParam) =>
        {
            uint owner;
            GetWindowThreadProcessId(hwnd, out owner);
            int cloaked;
            if (owner == pid && IsWindowVisible(hwnd) && !(DwmGetWindowAttribute(hwnd, 14, out cloaked, 4) == 0 && cloaked != 0))
                found.Add(hwnd);
            return true;
        }, IntPtr.Zero);
        return found.ToArray();
    }

    // The largest visible DarkraiseWindow; menus, popovers and tooltips are windows of other classes.
    public static IntPtr MainWindowOf(uint pid)
    {
        IntPtr best = IntPtr.Zero;
        long bestArea = 0;
        foreach (var hwnd in WindowsOf(pid))
        {
            var name = new StringBuilder(64);
            GetClassNameW(hwnd, name, name.Capacity);
            RECT r;
            if (name.ToString() != "DarkraiseWindow" || !GetClientRect(hwnd, out r))
                continue;
            long area = (long)(r.Right - r.Left) * (r.Bottom - r.Top);
            if (area > bestArea)
            {
                bestArea = area;
                best = hwnd;
            }
        }
        return best;
    }

    public static bool ForegroundIs(uint pid)
    {
        var hwnd = GetForegroundWindow();
        uint owner = 0;
        return hwnd != IntPtr.Zero && GetWindowThreadProcessId(hwnd, out owner) != 0 && owner == pid;
    }

    public static bool PointIsOver(uint pid, int x, int y)
    {
        var hwnd = WindowFromPoint(new POINT { X = x, Y = y });
        if (hwnd == IntPtr.Zero)
            return false;
        var root = GetAncestor(hwnd, 2);
        uint owner;
        GetWindowThreadProcessId(root == IntPtr.Zero ? hwnd : root, out owner);
        return owner == pid;
    }

    public static INPUT Mouse(uint flags, int data)
    {
        var input = new INPUT { type = 0 };
        input.u.mi.dwFlags = flags;
        input.u.mi.mouseData = unchecked((uint)data);
        return input;
    }

    // A button or wheel event that also places the pointer on the checked screen point, so the event lands there even
    // if the pointer moved after the check: MOUSEEVENTF_MOVE | MOUSEEVENTF_VIRTUALDESK | MOUSEEVENTF_ABSOLUTE, with
    // the point normalised to 0-65535 over the virtual desktop (rounded up, so Windows maps it back to this pixel).
    public static INPUT MouseAt(int x, int y, uint flags, int data)
    {
        int left = GetSystemMetrics(76), top = GetSystemMetrics(77);
        int width = Math.Max(1, GetSystemMetrics(78)), height = Math.Max(1, GetSystemMetrics(79));
        var input = Mouse(flags | 0x0001u | 0x4000u | 0x8000u, data);
        input.u.mi.dx = (int)Math.Min(65535L, Math.Max(0L, ((long)(x - left) * 65536 + width - 1) / width));
        input.u.mi.dy = (int)Math.Min(65535L, Math.Max(0L, ((long)(y - top) * 65536 + height - 1) / height));
        return input;
    }

    public static bool CursorAt(int x, int y)
    {
        POINT point;
        return GetCursorPos(out point) && point.X == x && point.Y == y;
    }

    public static INPUT Key(ushort vk, bool up, bool extended)
    {
        var input = new INPUT { type = 1 };
        input.u.ki.wVk = vk;
        input.u.ki.dwFlags = (up ? 2u : 0u) | (extended ? 1u : 0u);
        return input;
    }

    public static INPUT Unicode(char c, bool up)
    {
        var input = new INPUT { type = 1 };
        input.u.ki.wScan = c;
        input.u.ki.dwFlags = 4u | (up ? 2u : 0u);
        return input;
    }

    public static uint Send(INPUT[] inputs)
    {
        return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
    }
}
'@

# Per-monitor aware, so window rects, ClientToScreen, SetCursorPos and the screen copy all speak physical pixels.
[void][DriveNative]::SetThreadDpiAwarenessContext([IntPtr]::new(-4))

$script:DemoPid = [uint32]0
$script:Main = [IntPtr]::Zero
$script:Pressed = [System.Collections.Generic.List[string]]::new()
$ButtonFlags = @{ left = @(0x0002, 0x0004); right = @(0x0008, 0x0010); middle = @(0x0020, 0x0040) }
$Modifiers = @{ Ctrl = 0x11; Shift = 0x10; Alt = 0x12 }
$KeyCodes = @{
    Esc = 0x1B; Escape = 0x1B; Tab = 0x09; Enter = 0x0D; Space = 0x20; Backspace = 0x08; Delete = 0x2E; Insert = 0x2D
    Home = 0x24; End = 0x23; PageUp = 0x21; PageDown = 0x22; Left = 0x25; Up = 0x26; Right = 0x27; Down = 0x28
    Backslash = 0xDC; LeftBracket = 0xDB; RightBracket = 0xDD; Ctrl = 0x11; Shift = 0x10; Alt = 0x12
}
$ExtendedKeys = @(0x2D, 0x2E, 0x24, 0x23, 0x21, 0x22, 0x25, 0x26, 0x27, 0x28)

function Stop-Drive([int] $Code, [string] $Message) {
    $exception = [System.InvalidOperationException]::new($Message)
    $exception.Data['DriveCode'] = $Code
    throw $exception
}

function Get-Int([string[]] $A, [int] $Index, [string] $What) {
    if ($Index -ge $A.Count) { Stop-Drive 2 "missing $What" }
    $value = 0
    if (-not [int]::TryParse($A[$Index], [ref]$value)) { Stop-Drive 2 "$What must be a whole number, not '$($A[$Index])'" }
    $value
}

function Get-Option([string[]] $A, [string] $Name) {
    foreach ($item in $A) { if ($item -like "$Name=*") { return $item.Substring($Name.Length + 1) } }
    return $null
}

function Get-Button([string[]] $A) {
    foreach ($name in 'right', 'middle') { if ($A -contains $name) { return $name } }
    'left'
}

function Get-Mods([string] $Text) {
    $list = [System.Collections.Generic.List[object]]::new()
    if (-not [string]::IsNullOrEmpty($Text)) {
        foreach ($name in $Text -split '\+') {
            if (-not $Modifiers.ContainsKey($name)) { Stop-Drive 2 "unknown modifier '$name' (Ctrl, Shift or Alt)" }
            $list.Add([pscustomobject]@{ Name = $name; Code = [uint16]$Modifiers[$name] })
        }
    }
    , $list.ToArray()
}

function Format-Mods([object[]] $Mods) {
    if ($Mods.Count -eq 0) { return '' }
    ' with ' + (($Mods | ForEach-Object { $_.Name }) -join '+')
}

function Get-KeyCode([string] $Name) {
    if ($KeyCodes.ContainsKey($Name)) { return [uint16]$KeyCodes[$Name] }
    if ($Name -match '^[A-Za-z]$') { return [uint16][char]$Name.ToUpperInvariant() }
    if ($Name -match '^[0-9]$') { return [uint16][char]$Name }
    if ($Name -match '^F([1-9]|1[0-9]|2[0-4])$') { return [uint16](0x6F + [int]$Matches[1]) }
    Stop-Drive 2 "unknown key '$Name'"
}

function Initialize-Demo {
    $pidFile = Join-Path $RepoRoot '.superpowers/run/demo.pid'
    if (-not (Test-Path -LiteralPath $pidFile)) {
        if ($DryRun) { return }
        Stop-Drive 4 'no demo started by tools/app.sh (.superpowers/run/demo.pid is missing): run tools/app.sh demo start'
    }
    $text = (Get-Content -LiteralPath $pidFile -Raw).Trim()
    $process = Get-Process -Id ([int]$text) -ErrorAction SilentlyContinue
    if ($null -eq $process) {
        if ($DryRun) { return }
        Stop-Drive 4 "the demo tools/app.sh started (pid $text) is not running: run tools/app.sh demo start"
    }
    $script:DemoPid = [uint32]$process.Id
    $script:Main = [DriveNative]::MainWindowOf($script:DemoPid)
    if ($script:Main -eq [IntPtr]::Zero -and -not $DryRun) { Stop-Drive 4 "the demo (pid $text) has no visible window" }
}

function Get-ScreenPoint([int] $X, [int] $Y) {
    $point = [DriveNative+POINT]::new()
    $point.X = $X
    $point.Y = $Y
    if ($script:Main -ne [IntPtr]::Zero) { [void][DriveNative]::ClientToScreen($script:Main, [ref]$point) }
    $point
}

# The only place input leaves this script. One SendInput call per batch, after both checks.
function Send-Input {
    param(
        [string] $Description,
        [object[]] $Inputs,
        [object] $Point = $null,
        [scriptblock] $Before = $null,
        [string[]] $Presses = @(),
        [string[]] $Releases = @()
    )
    if ($DryRun) { Write-Output "would send: $Description"; return }
    if (-not [DriveNative]::ForegroundIs($script:DemoPid)) {
        Stop-Drive 3 "the foreground window is not the demo's (run focus first); not sent: $Description"
    }
    if ($null -ne $Point -and -not [DriveNative]::PointIsOver($script:DemoPid, $Point.X, $Point.Y)) {
        Stop-Drive 3 "screen point ($($Point.X), $($Point.Y)) is not over a demo window; not sent: $Description"
    }
    if ($null -ne $Before) { & $Before }
    if ($null -ne $Point -and -not [DriveNative]::CursorAt($Point.X, $Point.Y)) {
        Stop-Drive 3 "the pointer is not at screen point ($($Point.X), $($Point.Y)), moved by hand?; not sent: $Description"
    }
    $batch = [DriveNative+INPUT[]]$Inputs
    $sent = [DriveNative]::Send($batch)
    if ($sent -ne $batch.Length) { Stop-Drive 3 "SendInput took $sent of $($batch.Length) events for: $Description" }
    foreach ($name in $Presses) { $script:Pressed.Add($name) }
    foreach ($name in $Releases) { [void]$script:Pressed.Remove($name) }
}

# After a failed check between a press and its release, the releases still go out, without the checks and without
# moving the pointer: a key or button left down would reach whatever window is in front next.
function Send-Release([object[]] $Inputs, [string[]] $Releases) {
    if ($DryRun -or $script:Pressed.Count -eq 0) { return }
    $batch = [DriveNative+INPUT[]]$Inputs
    if ([DriveNative]::Send($batch) -eq $batch.Length) {
        foreach ($name in $Releases) { [void]$script:Pressed.Remove($name) }
        [Console]::Error.WriteLine("drive: released $($Releases -join ', ') after the failed check")
    }
}

function Invoke-Wait([int] $Milliseconds) {
    if ($DryRun) { Write-Output "would wait $Milliseconds ms"; return }
    Start-Sleep -Milliseconds $Milliseconds
}

function Invoke-MoveScreen($Screen, [string] $What) {
    $place = { [void][DriveNative]::SetCursorPos($Screen.X, $Screen.Y) }.GetNewClosure()
    Send-Input -Description "move to $What" -Point $Screen -Before $place -Inputs @([DriveNative]::MouseAt($Screen.X, $Screen.Y, 0, 0))
}

function Invoke-Move([int] $X, [int] $Y) { Invoke-MoveScreen (Get-ScreenPoint $X $Y) "($X, $Y)" }

function Get-Offset($Origin, [int] $X, [int] $Y) {
    $point = [DriveNative+POINT]::new()
    $point.X = $Origin.X + $X
    $point.Y = $Origin.Y + $Y
    $point
}

function Invoke-Click([string[]] $A) {
    $x = Get-Int $A 0 'x'
    $y = Get-Int $A 1 'y'
    $button = Get-Button $A
    $mods = Get-Mods (Get-Option $A 'mods')
    $times = if ($A -contains 'double') { 2 } else { 1 }
    Invoke-Move $x $y
    $flags = $ButtonFlags[$button]
    $screen = Get-ScreenPoint $x $y
    $batch = [System.Collections.Generic.List[object]]::new()
    foreach ($mod in $mods) { $batch.Add([DriveNative]::Key($mod.Code, $false, $false)) }
    for ($i = 0; $i -lt $times; $i++) {
        $batch.Add([DriveNative]::MouseAt($screen.X, $screen.Y, $flags[0], 0))
        $batch.Add([DriveNative]::MouseAt($screen.X, $screen.Y, $flags[1], 0))
    }
    for ($i = $mods.Count - 1; $i -ge 0; $i--) { $batch.Add([DriveNative]::Key($mods[$i].Code, $true, $false)) }
    $what = "$button click at ($x, $y)" + (Format-Mods $mods) + $(if ($times -eq 2) { ' (double)' } else { '' })
    Send-Input -Description $what -Point $screen -Inputs $batch.ToArray()
}

function Invoke-Hold([string[]] $A) {
    $x = Get-Int $A 0 'x'
    $y = Get-Int $A 1 'y'
    $ms = Get-Int $A 2 'milliseconds'
    $button = Get-Button $A
    $shot = Get-Option $A 'shot'
    Invoke-Move $x $y
    $flags = $ButtonFlags[$button]
    $screen = Get-ScreenPoint $x $y
    Send-Input -Description "$button press at ($x, $y)" -Point $screen -Inputs @([DriveNative]::MouseAt($screen.X, $screen.Y, $flags[0], 0)) -Presses "$button button"
    $released = $false
    try {
        Invoke-Wait $ms
        if ($shot) { Save-Shot $shot $false $false }
        Send-Input -Description "$button release at ($x, $y)" -Point $screen -Inputs @([DriveNative]::MouseAt($screen.X, $screen.Y, $flags[1], 0)) -Releases "$button button"
        $released = $true
    }
    finally {
        if (-not $released) { Send-Release @([DriveNative]::Mouse($flags[1], 0)) @("$button button") }
    }
}

function Invoke-Drag([string[]] $A) {
    $x1 = Get-Int $A 0 'x1'
    $y1 = Get-Int $A 1 'y1'
    $x2 = Get-Int $A 2 'x2'
    $y2 = Get-Int $A 3 'y2'
    $button = Get-Button $A
    $mods = Get-Mods (Get-Option $A 'mods')
    $stepsText = Get-Option $A 'steps'
    $steps = 8
    if ($null -ne $stepsText -and (-not [int]::TryParse($stepsText, [ref]$steps) -or $steps -lt 1)) {
        Stop-Drive 2 "steps must be a whole number of at least 1, not '$stepsText'"
    }
    # Every point is converted once, from the client origin before the press, so a drag that moves the window (a
    # title-bar drag) still travels the distance asked instead of chasing the moving client area.
    $origin = Get-ScreenPoint 0 0
    Invoke-MoveScreen (Get-Offset $origin $x1 $y1) "($x1, $y1)"
    $flags = $ButtonFlags[$button]
    $down = [System.Collections.Generic.List[object]]::new()
    $up = [System.Collections.Generic.List[object]]::new()
    $held = [System.Collections.Generic.List[string]]::new()
    foreach ($mod in $mods) {
        $down.Add([DriveNative]::Key($mod.Code, $false, $false))
        $held.Add($mod.Name)
    }
    $start = Get-Offset $origin $x1 $y1
    $end = Get-Offset $origin $x2 $y2
    $down.Add([DriveNative]::MouseAt($start.X, $start.Y, $flags[0], 0))
    $held.Add("$button button")
    $up.Add([DriveNative]::MouseAt($end.X, $end.Y, $flags[1], 0))
    for ($i = $mods.Count - 1; $i -ge 0; $i--) { $up.Add([DriveNative]::Key($mods[$i].Code, $true, $false)) }
    # The emergency release: the same button and keys up, with no pointer move.
    $rescue = [System.Collections.Generic.List[object]]::new()
    $rescue.Add([DriveNative]::Mouse($flags[1], 0))
    for ($i = $mods.Count - 1; $i -ge 0; $i--) { $rescue.Add([DriveNative]::Key($mods[$i].Code, $true, $false)) }
    Send-Input -Description "$button press at ($x1, $y1)$(Format-Mods $mods)" -Point $start -Inputs $down.ToArray() -Presses $held.ToArray()
    $released = $false
    try {
        for ($i = 1; $i -le $steps; $i++) {
            $x = [int][math]::Round($x1 + (($x2 - $x1) * $i / $steps))
            $y = [int][math]::Round($y1 + (($y2 - $y1) * $i / $steps))
            Invoke-MoveScreen (Get-Offset $origin $x $y) "($x, $y)"
            if (-not $DryRun) { Start-Sleep -Milliseconds 15 }
        }
        Send-Input -Description "$button release at ($x2, $y2)$(Format-Mods $mods)" -Point $end -Inputs $up.ToArray() -Releases $held.ToArray()
        $released = $true
    }
    finally {
        if (-not $released) { Send-Release $rescue.ToArray() $held.ToArray() }
    }
}

function Invoke-Wheel([string[]] $A) {
    $x = Get-Int $A 0 'x'
    $y = Get-Int $A 1 'y'
    if ($A.Count -lt 3) { Stop-Drive 2 'missing wheel direction (up, down, left or right)' }
    $direction = $A[2].ToLowerInvariant()
    $notches = if ($A.Count -gt 3) { Get-Int $A 3 'notches' } else { 1 }
    switch ($direction) {
        'up' { $flag = 0x0800; $delta = 120 }
        'down' { $flag = 0x0800; $delta = -120 }
        'right' { $flag = 0x1000; $delta = 120 }
        'left' { $flag = 0x1000; $delta = -120 }
        default { Stop-Drive 2 "wheel direction must be up, down, left or right, not '$direction'" }
    }
    Invoke-Move $x $y
    $screen = Get-ScreenPoint $x $y
    for ($i = 0; $i -lt $notches; $i++) {
        Send-Input -Description "wheel $direction at ($x, $y)" -Point $screen -Inputs @([DriveNative]::MouseAt($screen.X, $screen.Y, $flag, $delta))
        if (-not $DryRun) { Start-Sleep -Milliseconds 40 }
    }
}

function Invoke-Key([string[]] $A) {
    if ($A.Count -lt 1) { Stop-Drive 2 'missing key chord' }
    $parts = @($A[0] -split '\+')
    $mods = Get-Mods (($parts | Select-Object -SkipLast 1) -join '+')
    $vk = Get-KeyCode $parts[-1]
    $count = if ($A.Count -gt 1) { Get-Int $A 1 'count' } else { 1 }
    $extended = $ExtendedKeys -contains [int]$vk
    for ($i = 0; $i -lt $count; $i++) {
        $batch = [System.Collections.Generic.List[object]]::new()
        foreach ($mod in $mods) { $batch.Add([DriveNative]::Key($mod.Code, $false, $false)) }
        $batch.Add([DriveNative]::Key($vk, $false, $extended))
        $batch.Add([DriveNative]::Key($vk, $true, $extended))
        for ($j = $mods.Count - 1; $j -ge 0; $j--) { $batch.Add([DriveNative]::Key($mods[$j].Code, $true, $false)) }
        Send-Input -Description "key $($A[0])" -Inputs $batch.ToArray()
        if (-not $DryRun -and $count -gt 1) { Start-Sleep -Milliseconds 60 }
    }
}

function Invoke-Type([string[]] $A) {
    if ($A.Count -lt 1) { Stop-Drive 2 'missing text' }
    foreach ($c in ($A -join ' ').ToCharArray()) {
        Send-Input -Description "type '$c'" -Inputs @([DriveNative]::Unicode($c, $false), [DriveNative]::Unicode($c, $true))
    }
}

function Set-WindowShow([int] $Command, [string] $What) {
    if ($DryRun) { Write-Output "would $What the demo window"; return }
    [void][DriveNative]::ShowWindow($script:Main, $Command)
    Start-Sleep -Milliseconds 500
    Write-Output "demo window: $What"
}

function Invoke-Focus {
    if ($DryRun) { Write-Output 'would bring the demo to the front'; return }
    if ([DriveNative]::ForegroundIs($script:DemoPid)) { Write-Output 'the demo is in front'; return }
    if ([DriveNative]::IsIconic($script:Main)) { [void][DriveNative]::ShowWindow($script:Main, 9) }
    $owner = [uint32]0
    $foregroundThread = [DriveNative]::GetWindowThreadProcessId([DriveNative]::GetForegroundWindow(), [ref]$owner)
    $me = [DriveNative]::GetCurrentThreadId()
    $attached = $foregroundThread -ne 0 -and $foregroundThread -ne $me -and [DriveNative]::AttachThreadInput($me, $foregroundThread, $true)
    try {
        [void][DriveNative]::BringWindowToTop($script:Main)
        [void][DriveNative]::SetForegroundWindow($script:Main)
    }
    finally {
        if ($attached) { [void][DriveNative]::AttachThreadInput($me, $foregroundThread, $false) }
    }
    for ($i = 0; $i -lt 20 -and -not [DriveNative]::ForegroundIs($script:DemoPid); $i++) { Start-Sleep -Milliseconds 50 }
    if (-not [DriveNative]::ForegroundIs($script:DemoPid)) {
        Stop-Drive 3 'Windows kept the demo behind the foreground window; a check that needs input cannot be driven now'
    }
    Write-Output 'the demo is in front'
}

function Show-Status {
    if ($script:Main -eq [IntPtr]::Zero) { Write-Output 'no demo window (a dry run without a running demo)'; return }
    $client = [DriveNative+RECT]::new()
    [void][DriveNative]::GetClientRect($script:Main, [ref]$client)
    $origin = Get-ScreenPoint 0 0
    Write-Output "pid $($script:DemoPid)"
    Write-Output ('window 0x{0:X} client {1}x{2} at screen {3},{4} dpi {5}' -f $script:Main.ToInt64(), $client.Right, $client.Bottom, $origin.X, $origin.Y, [DriveNative]::GetDpiForWindow($script:Main))
    Write-Output ('foreground ' + $(if ([DriveNative]::ForegroundIs($script:DemoPid)) { 'yes' } else { 'no' }))
    Write-Output "visible demo windows $([DriveNative]::WindowsOf($script:DemoPid).Length)"
}

# ArgumentChannel.Encode's layout: a little-endian count, then each argument's UTF-8 length and bytes.
function ConvertTo-ForwardPayload([string[]] $Arguments) {
    $bytes = [System.Collections.Generic.List[byte]]::new()
    $bytes.AddRange([BitConverter]::GetBytes([int]$Arguments.Count))
    foreach ($argument in $Arguments) {
        $utf8 = [System.Text.Encoding]::UTF8.GetBytes($argument)
        $bytes.AddRange([BitConverter]::GetBytes([int]$utf8.Length))
        $bytes.AddRange($utf8)
    }
    , $bytes.ToArray()
}

function Send-Forward([string[]] $Arguments, [int] $SettleMs) {
    $session = (Get-Process -Id $PID).SessionId
    $pipe = "Darkraise.Darkraise Win32UI Demo.$session.args"
    if ($DryRun) { Write-Output "would forward: $($Arguments -join ' ') over \\.\pipe\$pipe"; return }
    $payload = ConvertTo-ForwardPayload $Arguments
    [void][DriveNative]::AllowSetForegroundWindow([int]$script:DemoPid)
    $client = [System.IO.Pipes.NamedPipeClientStream]::new('.', $pipe, [System.IO.Pipes.PipeDirection]::Out, [System.IO.Pipes.PipeOptions]::CurrentUserOnly)
    try {
        $client.Connect(2000)
        $client.Write($payload, 0, $payload.Length)
        $client.Flush()
        $client.WaitForPipeDrain()
    }
    catch {
        Stop-Drive 5 "the demo's argument channel did not answer ($($_.Exception.Message)); rebuild and restart it with tools/app.sh demo stop, then start"
    }
    finally {
        $client.Dispose()
    }
    Start-Sleep -Milliseconds $SettleMs
    Write-Output "forwarded $($Arguments -join ' ')"
}

function Add-Grid($Graphics, [int] $Width, [int] $Height, [int] $Dx, [int] $Dy) {
    $pen = [System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(150, 255, 0, 255), 1)
    $brush = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255, 255, 0, 255))
    $font = [System.Drawing.Font]::new('Segoe UI', 9)
    try {
        for ($cx = [int]([math]::Ceiling($Dx / 100.0) * 100); $cx -lt $Dx + $Width; $cx += 100) {
            $px = $cx - $Dx
            $Graphics.DrawLine($pen, $px, 0, $px, $Height)
            $Graphics.DrawString("$cx", $font, $brush, $px + 2, 2)
        }
        for ($cy = [int]([math]::Ceiling($Dy / 100.0) * 100); $cy -lt $Dy + $Height; $cy += 100) {
            $py = $cy - $Dy
            $Graphics.DrawLine($pen, 0, $py, $Width, $py)
            $Graphics.DrawString("$cy", $font, $brush, 2, $py + 2)
        }
    }
    finally {
        $pen.Dispose()
        $brush.Dispose()
        $font.Dispose()
    }
}

function Save-Shot([string] $Path, [bool] $WindowOnly, [bool] $Grid) {
    $full = [System.IO.Path]::GetFullPath($Path, (Get-Location).ProviderPath)
    if ($DryRun) { Write-Output "would save $full"; return }
    Add-Type -AssemblyName System.Drawing
    $origin = Get-ScreenPoint 0 0
    if ($WindowOnly) {
        $client = [DriveNative+RECT]::new()
        [void][DriveNative]::GetClientRect($script:Main, [ref]$client)
        $left = $origin.X; $top = $origin.Y; $right = $origin.X + $client.Right; $bottom = $origin.Y + $client.Bottom
    }
    else {
        $left = [int]::MaxValue; $top = [int]::MaxValue; $right = [int]::MinValue; $bottom = [int]::MinValue
        foreach ($hwnd in [DriveNative]::WindowsOf($script:DemoPid)) {
            $rect = [DriveNative+RECT]::new()
            if (-not [DriveNative]::GetWindowRect($hwnd, [ref]$rect)) { continue }
            $left = [math]::Min($left, $rect.Left); $top = [math]::Min($top, $rect.Top)
            $right = [math]::Max($right, $rect.Right); $bottom = [math]::Max($bottom, $rect.Bottom)
        }
    }
    $screenLeft = [DriveNative]::GetSystemMetrics(76)
    $screenTop = [DriveNative]::GetSystemMetrics(77)
    $left = [math]::Max($left, $screenLeft)
    $top = [math]::Max($top, $screenTop)
    $right = [math]::Min($right, $screenLeft + [DriveNative]::GetSystemMetrics(78))
    $bottom = [math]::Min($bottom, $screenTop + [DriveNative]::GetSystemMetrics(79))
    $width = $right - $left
    $height = $bottom - $top
    if ($width -le 0 -or $height -le 0) { Stop-Drive 4 'no part of the demo is on screen to capture' }
    $dx = $left - $origin.X
    $dy = $top - $origin.Y
    $bitmap = [System.Drawing.Bitmap]::new([int]$width, [int]$height)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.CopyFromScreen([int]$left, [int]$top, 0, 0, [System.Drawing.Size]::new([int]$width, [int]$height))
        if ($Grid) { Add-Grid $graphics $width $height $dx $dy }
        [void](New-Item -ItemType Directory -Force -Path ([System.IO.Path]::GetDirectoryName($full)))
        $bitmap.Save($full, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $graphics.Dispose()
        $bitmap.Dispose()
    }
    if (-not [DriveNative]::ForegroundIs($script:DemoPid)) {
        [Console]::Error.WriteLine('drive: the demo is not in front, so another window may cover part of this shot')
    }
    Write-Output $full
    Write-Output "origin $dx $dy"
}

function Read-PngPixel([string] $Path, [int] $X, [int] $Y) {
    Add-Type -AssemblyName System.Drawing
    $full = [System.IO.Path]::GetFullPath($Path, (Get-Location).ProviderPath)
    if (-not (Test-Path -LiteralPath $full)) { Stop-Drive 2 "no PNG at $full" }
    $bitmap = [System.Drawing.Bitmap]::new($full)
    try {
        if ($X -lt 0 -or $Y -lt 0 -or $X -ge $bitmap.Width -or $Y -ge $bitmap.Height) {
            Stop-Drive 2 "($X, $Y) is outside the $($bitmap.Width)x$($bitmap.Height) PNG"
        }
        $color = $bitmap.GetPixel($X, $Y)
        [pscustomobject]@{ R = [int]$color.R; G = [int]$color.G; B = [int]$color.B }
    }
    finally {
        $bitmap.Dispose()
    }
}

function Format-Hex($Color) { '#{0:X2}{1:X2}{2:X2}' -f $Color.R, $Color.G, $Color.B }

# ColorHelper.GetLuminance and GetContrastRatio (src/Darkraise.Win32UI/Theming/ColorHelper.cs), WCAG 2.1.
function Get-Luminance($Color) {
    $linear = foreach ($channel in @($Color.R, $Color.G, $Color.B)) {
        $value = $channel / 255.0
        if ($value -le 0.04045) { $value / 12.92 } else { [math]::Pow(($value + 0.055) / 1.055, 2.4) }
    }
    (0.2126 * $linear[0]) + (0.7152 * $linear[1]) + (0.0722 * $linear[2])
}

function Get-ContrastRatio($First, $Second) {
    $a = Get-Luminance $First
    $b = Get-Luminance $Second
    ([math]::Max($a, $b) + 0.05) / ([math]::Min($a, $b) + 0.05)
}

function Format-Ratio([double] $Ratio) { $Ratio.ToString('F2', [System.Globalization.CultureInfo]::InvariantCulture) + ':1' }

function Invoke-Verb([string] $Name, [string[]] $A) {
    switch ($Name) {
        'status' { Show-Status; return }
        'focus' { Invoke-Focus; return }
        'maximize' { Set-WindowShow 3 'maximize'; return }
        'restore' { Set-WindowShow 9 'restore'; return }
        'page' {
            if ($A.Count -lt 1) { Stop-Drive 2 'missing page label' }
            Send-Forward @('--page', ($A -join ' ')) 800
            return
        }
        'theme' {
            if ($A.Count -ne 1 -or $A[0] -notin 'dark', 'light') { Stop-Drive 2 'theme takes dark or light' }
            Send-Forward @('--theme', $A[0].ToLowerInvariant()) 400
            return
        }
        'state' {
            if ($A.Count -lt 1) { Stop-Drive 2 'missing state name' }
            Send-Forward @('--state', $A[0]) 1500
            return
        }
        'move' { Invoke-Move (Get-Int $A 0 'x') (Get-Int $A 1 'y'); return }
        'click' { Invoke-Click $A; return }
        'hold' { Invoke-Hold $A; return }
        'drag' { Invoke-Drag $A; return }
        'wheel' { Invoke-Wheel $A; return }
        'key' { Invoke-Key $A; return }
        'type' { Invoke-Type $A; return }
        'wait' { Invoke-Wait (Get-Int $A 0 'milliseconds'); return }
        'shot' {
            if ($A.Count -lt 1) { Stop-Drive 2 'missing PNG path' }
            Save-Shot $A[0] ($A -contains 'window') ($A -contains 'grid')
            return
        }
        'pixel' {
            if ($A.Count -lt 3) { Stop-Drive 2 'pixel takes <png> <x> <y>' }
            Write-Output (Format-Hex (Read-PngPixel $A[0] (Get-Int $A 1 'x') (Get-Int $A 2 'y')))
            return
        }
        'contrast' {
            if ($A.Count -lt 5) { Stop-Drive 2 'contrast takes <png> <x1> <y1> <x2> <y2>' }
            $first = Read-PngPixel $A[0] (Get-Int $A 1 'x1') (Get-Int $A 2 'y1')
            $second = Read-PngPixel $A[0] (Get-Int $A 3 'x2') (Get-Int $A 4 'y2')
            Write-Output "$(Format-Hex $first) $(Format-Hex $second) $(Format-Ratio (Get-ContrastRatio $first $second))"
            return
        }
        default { Stop-Drive 2 "unknown verb '$Name'" }
    }
}

function Invoke-SelfTest {
    $script:DryRun = $true
    $script:Main = [IntPtr]::Zero
    $failures = [System.Collections.Generic.List[string]]::new()
    $passed = 0
    $cases = @(
        @{ Line = 'move 10 20'; Sends = 1 },
        @{ Line = 'click 10 20 right double mods=Ctrl'; Sends = 2 },
        @{ Line = 'hold 10 20 600 shot=.superpowers/tmp/live/selftest.png'; Sends = 3 },
        @{ Line = 'drag 0 0 100 0 steps=4 mods=Alt'; Sends = 7 },
        @{ Line = 'wheel 5 5 down 3'; Sends = 4 },
        @{ Line = 'key Shift+Tab 2'; Sends = 2 },
        @{ Line = 'key Alt+F4'; Sends = 1 },
        @{ Line = 'key Alt'; Sends = 1 },
        @{ Line = 'type ab'; Sends = 2 },
        @{ Line = 'page Slider'; Sends = 0 },
        @{ Line = 'theme light'; Sends = 0 },
        @{ Line = 'state panel-Develop'; Sends = 0 },
        @{ Line = 'wait 5'; Sends = 0 }
    )
    foreach ($case in $cases) {
        $words = @($case.Line -split ' ')
        try {
            $out = @(Invoke-Verb $words[0] @($words | Select-Object -Skip 1))
            $sends = @($out | Where-Object { "$_" -like 'would send:*' }).Count
            if ($sends -eq $case.Sends) { $passed++ } else { $failures.Add("$($case.Line): $sends sends, expected $($case.Sends)") }
        }
        catch {
            $failures.Add("$($case.Line): $($_.Exception.Message)")
        }
    }
    foreach ($line in 'click 10', 'key Ctrl+Nope', 'wheel 1 1 sideways', 'frobnicate', 'theme blue', 'drag 1 2 3', 'click 1 2 mods=Win') {
        $words = @($line -split ' ')
        try {
            $null = Invoke-Verb $words[0] @($words | Select-Object -Skip 1)
            $failures.Add("${line}: accepted, expected a usage error")
        }
        catch {
            if ($_.Exception.Data['DriveCode'] -eq 2) { $passed++ } else { $failures.Add("${line}: $($_.Exception.Message)") }
        }
    }
    $hex = [System.Convert]::ToHexString((ConvertTo-ForwardPayload @('--page', 'Slider')))
    if ($hex -eq '02000000060000002D2D7061676506000000536C69646572') { $passed++ } else { $failures.Add("payload $hex") }
    $white = [pscustomobject]@{ R = 255; G = 255; B = 255 }
    $black = [pscustomobject]@{ R = 0; G = 0; B = 0 }
    $grey = [pscustomobject]@{ R = 0x77; G = 0x77; B = 0x77 }
    foreach ($check in @(@{ Pair = @($white, $black); Want = '21.00:1' }, @{ Pair = @($grey, $white); Want = '4.48:1' })) {
        $got = Format-Ratio (Get-ContrastRatio $check.Pair[0] $check.Pair[1])
        if ($got -eq $check.Want) { $passed++ } else { $failures.Add("contrast $got, expected $($check.Want)") }
    }
    if ($failures.Count -gt 0) {
        foreach ($failure in $failures) { [Console]::Error.WriteLine("self-test: FAIL $failure") }
        exit 1
    }
    Write-Output "self-test: $passed passed"
}

try {
    if ($SelfTest) { Invoke-SelfTest; exit 0 }
    if ($Help -or $Verb -eq '' -or $Verb -eq 'help') { Write-Output $Usage; exit 0 }
    if ($Verb -notin 'pixel', 'contrast', 'wait') { Initialize-Demo }
    Invoke-Verb $Verb $Rest
    exit 0
}
catch {
    $code = $_.Exception.Data['DriveCode']
    [Console]::Error.WriteLine("drive: $($_.Exception.Message)")
    if ($null -eq $code) { $code = 1 }
    if ($code -eq 2) { [Console]::Error.WriteLine('drive: pwsh -NoProfile -File tools/drive.ps1 -Help lists the verbs') }
    if ($script:Pressed.Count -gt 0) {
        [Console]::Error.WriteLine("drive: still pressed, the release did not go out: $($script:Pressed -join ', '); press and release each once by hand")
    }
    exit $code
}

# Popover Control Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a Popover control to Darkraise.Win32UI — a floating popup anchored to a trigger control with click-toggle, 12-position placement, auto-flip, optional arrow, and fade+scale animation.

**Architecture:** WS_POPUP native window (same pattern as Toast/MenuPopup). Popover extends Control, creates a separate popup window with its own D2D render target. Positioning logic is extracted to a dedicated PopoverPositioner class. Arrow is rendered as a D2D path triangle.

**Tech Stack:** C#/.NET 10, Win32 P/Invoke (user32.dll), Direct2D via IDrawingContext, BoxModel rendering pipeline.

**Spec:** `docs/superpowers/specs/2026-03-31-popover-control-design.md`

**Deferred:** Animation (fade+scale) is deferred to a follow-up task. The WS_POPUP window would need `WS_EX_LAYERED` + `UpdateLayeredWindow` for opacity, and scale transforms require DWM or manual bitmap compositing. The existing Toast and MenuPopup controls also have no animation. Core functionality ships first.

---

## File Structure

| File | Responsibility |
|---|---|
| `Controls/PopoverPlacement.cs` | 12-position placement enum |
| `Controls/PopoverPositioner.cs` | Placement calculation, auto-flip, arrow offset |
| `Controls/Popover.cs` | Main control: WS_POPUP window, content hosting, input, animation |
| `Builder/PopoverBuilder.cs` | Fluent builder API |
| `Builder/View.cs` | Add `Popover()` factory method (modify existing) |
| `Core/NativeStructs.cs` | Add MONITORINFO struct (modify existing) |
| `Core/NativeMethods.User32.cs` | Add MonitorFromPoint, GetMonitorInfo P/Invoke (modify existing) |

All paths are relative to `src/Darkraise.Win32UI/`.

---

### Task 1: Add Click Event to Control Base Class

The Popover needs to subscribe to `Target.Click` to implement click-toggle. `Control` has `OnClick()` virtual but no public event. Add one.

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Control.cs`

- [ ] **Step 1: Add Click event declaration**

Add to the events/properties section of `Control.cs` (near other public properties):

```csharp
public event Action? Click;
```

- [ ] **Step 2: Invoke the event from OnClick()**

Change `OnClick()` from:

```csharp
protected internal virtual void OnClick() { }
```

To:

```csharp
protected internal virtual void OnClick() { Click?.Invoke(); }
```

- [ ] **Step 3: Add base.OnClick() call to Button.OnClick()**

`Button.OnClick()` does not call `base.OnClick()`, so the Click event won't fire for buttons.

In `src/Darkraise.Win32UI/Controls/Button.cs`, change:

```csharp
protected internal override void OnClick()
{
    if (Command?.CanExecute(CommandParameter) == true)
        Command.Execute(CommandParameter);
}
```

To:

```csharp
protected internal override void OnClick()
{
    base.OnClick();
    if (Command?.CanExecute(CommandParameter) == true)
        Command.Execute(CommandParameter);
}
```

- [ ] **Step 4: Build to verify**

Run: `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj`
Expected: Build succeeded.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Control.cs src/Darkraise.Win32UI/Controls/Button.cs
git commit -m "feat(win32ui): add Click event to Control base class"
```

---

### Task 2: PopoverPlacement Enum

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/PopoverPlacement.cs`

- [ ] **Step 1: Create the enum file**

```csharp
namespace Darkraise.Win32UI.Controls;

public enum PopoverPlacement
{
    Top,
    TopStart,
    TopEnd,
    Bottom,
    BottomStart,
    BottomEnd,
    Left,
    LeftStart,
    LeftEnd,
    Right,
    RightStart,
    RightEnd,
}
```

- [ ] **Step 2: Build to verify**

Run: `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj`
Expected: Build succeeded.

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/PopoverPlacement.cs
git commit -m "feat(win32ui): add PopoverPlacement enum"
```

---

### Task 3: Add MonitorFromPoint and GetMonitorInfo P/Invoke

The positioning logic needs screen work area bounds for auto-flip. Win32UI doesn't have these yet.

**Files:**
- Modify: `src/Darkraise.Win32UI/Core/NativeStructs.cs`
- Modify: `src/Darkraise.Win32UI/Core/NativeMethods.User32.cs`
- Modify: `src/Darkraise.Win32UI/Core/NativeConstants.cs`

- [ ] **Step 1: Add MONITORINFO struct to NativeStructs.cs**

Add at the end of the file, before the closing of the namespace (after the `WndProcDelegate` line):

```csharp
[StructLayout(LayoutKind.Sequential)]
internal struct MONITORINFO
{
    public uint cbSize;
    public RECT rcMonitor;
    public RECT rcWork;
    public uint dwFlags;
}
```

- [ ] **Step 2: Add MONITOR_DEFAULTTONEAREST constant to NativeConstants.cs**

Add alongside the other constants:

```csharp
internal const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
```

- [ ] **Step 3: Add P/Invoke declarations to NativeMethods.User32.cs**

Add at the end of the `partial class NativeMethods` block:

```csharp
[LibraryImport("user32.dll")]
internal static partial IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

[LibraryImport("user32.dll")]
[return: MarshalAs(UnmanagedType.Bool)]
internal static partial bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
```

- [ ] **Step 4: Build to verify**

Run: `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj`
Expected: Build succeeded.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Core/NativeStructs.cs src/Darkraise.Win32UI/Core/NativeMethods.User32.cs src/Darkraise.Win32UI/Core/NativeConstants.cs
git commit -m "feat(win32ui): add MonitorFromPoint/GetMonitorInfo P/Invoke"
```

---

### Task 4: PopoverPositioner — Placement Calculation and Auto-Flip

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/PopoverPositioner.cs`

- [ ] **Step 1: Create the positioner class**

This is a static utility class. It takes the trigger's screen rect, the popover size, the requested placement, offset, arrow size, and returns the final screen position + resolved placement (after auto-flip) + arrow offset.

```csharp
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Controls;

internal readonly record struct PopoverPosition(
    int X,
    int Y,
    PopoverPlacement ResolvedPlacement,
    int ArrowOffset);

internal static class PopoverPositioner
{
    private const int ArrowWidth = 16;
    private const int ArrowHeight = 8;
    private const int MinArrowPadding = 8;

    public static PopoverPosition Calculate(
        RECT triggerScreenRect,
        int popoverWidth,
        int popoverHeight,
        PopoverPlacement placement,
        int offset,
        bool showArrow)
    {
        int totalOffset = offset + (showArrow ? ArrowHeight : 0);

        var workArea = GetWorkArea(triggerScreenRect);

        var (x, y) = ComputeRawPosition(triggerScreenRect, popoverWidth, popoverHeight, placement, totalOffset);

        var resolved = placement;
        if (!FitsOnScreen(x, y, popoverWidth, popoverHeight, workArea))
        {
            var flipped = FlipPrimaryAxis(placement);
            var (fx, fy) = ComputeRawPosition(triggerScreenRect, popoverWidth, popoverHeight, flipped, totalOffset);
            if (FitsOnScreen(fx, fy, popoverWidth, popoverHeight, workArea) ||
                AvailableSpace(flipped, triggerScreenRect, workArea) > AvailableSpace(placement, triggerScreenRect, workArea))
            {
                (x, y, resolved) = (fx, fy, flipped);
            }
        }

        // Clamp to work area on secondary axis
        (x, y) = ClampToWorkArea(x, y, popoverWidth, popoverHeight, workArea);

        int arrowOffset = CalculateArrowOffset(triggerScreenRect, x, y, popoverWidth, popoverHeight, resolved);

        return new PopoverPosition(x, y, resolved, arrowOffset);
    }

    private static RECT GetWorkArea(RECT triggerRect)
    {
        var pt = new POINT { X = triggerRect.Left, Y = triggerRect.Top };
        var monitor = NativeMethods.MonitorFromPoint(pt, NativeConstants.MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        NativeMethods.GetMonitorInfo(monitor, ref info);
        return info.rcWork;
    }

    private static (int X, int Y) ComputeRawPosition(
        RECT trigger, int pw, int ph, PopoverPlacement placement, int offset)
    {
        int triggerCx = trigger.Left + trigger.Width / 2;
        int triggerCy = trigger.Top + trigger.Height / 2;

        return placement switch
        {
            PopoverPlacement.Top => (triggerCx - pw / 2, trigger.Top - ph - offset),
            PopoverPlacement.TopStart => (trigger.Left, trigger.Top - ph - offset),
            PopoverPlacement.TopEnd => (trigger.Right - pw, trigger.Top - ph - offset),

            PopoverPlacement.Bottom => (triggerCx - pw / 2, trigger.Bottom + offset),
            PopoverPlacement.BottomStart => (trigger.Left, trigger.Bottom + offset),
            PopoverPlacement.BottomEnd => (trigger.Right - pw, trigger.Bottom + offset),

            PopoverPlacement.Left => (trigger.Left - pw - offset, triggerCy - ph / 2),
            PopoverPlacement.LeftStart => (trigger.Left - pw - offset, trigger.Top),
            PopoverPlacement.LeftEnd => (trigger.Left - pw - offset, trigger.Bottom - ph),

            PopoverPlacement.Right => (trigger.Right + offset, triggerCy - ph / 2),
            PopoverPlacement.RightStart => (trigger.Right + offset, trigger.Top),
            PopoverPlacement.RightEnd => (trigger.Right + offset, trigger.Bottom - ph),

            _ => (triggerCx - pw / 2, trigger.Bottom + offset),
        };
    }

    private static bool FitsOnScreen(int x, int y, int w, int h, RECT work)
        => x >= work.Left && y >= work.Top && x + w <= work.Right && y + h <= work.Bottom;

    private static PopoverPlacement FlipPrimaryAxis(PopoverPlacement p) => p switch
    {
        PopoverPlacement.Top => PopoverPlacement.Bottom,
        PopoverPlacement.TopStart => PopoverPlacement.BottomStart,
        PopoverPlacement.TopEnd => PopoverPlacement.BottomEnd,
        PopoverPlacement.Bottom => PopoverPlacement.Top,
        PopoverPlacement.BottomStart => PopoverPlacement.TopStart,
        PopoverPlacement.BottomEnd => PopoverPlacement.TopEnd,
        PopoverPlacement.Left => PopoverPlacement.Right,
        PopoverPlacement.LeftStart => PopoverPlacement.RightStart,
        PopoverPlacement.LeftEnd => PopoverPlacement.RightEnd,
        PopoverPlacement.Right => PopoverPlacement.Left,
        PopoverPlacement.RightStart => PopoverPlacement.LeftStart,
        PopoverPlacement.RightEnd => PopoverPlacement.LeftEnd,
        _ => p,
    };

    private static int AvailableSpace(PopoverPlacement p, RECT trigger, RECT work) => p switch
    {
        PopoverPlacement.Top or PopoverPlacement.TopStart or PopoverPlacement.TopEnd
            => trigger.Top - work.Top,
        PopoverPlacement.Bottom or PopoverPlacement.BottomStart or PopoverPlacement.BottomEnd
            => work.Bottom - trigger.Bottom,
        PopoverPlacement.Left or PopoverPlacement.LeftStart or PopoverPlacement.LeftEnd
            => trigger.Left - work.Left,
        PopoverPlacement.Right or PopoverPlacement.RightStart or PopoverPlacement.RightEnd
            => work.Right - trigger.Right,
        _ => 0,
    };

    private static (int X, int Y) ClampToWorkArea(int x, int y, int w, int h, RECT work)
    {
        if (x < work.Left) x = work.Left;
        if (y < work.Top) y = work.Top;
        if (x + w > work.Right) x = work.Right - w;
        if (y + h > work.Bottom) y = work.Bottom - h;
        return (x, y);
    }

    private static int CalculateArrowOffset(
        RECT trigger, int popX, int popY, int popW, int popH, PopoverPlacement resolved)
    {
        bool isVertical = resolved is PopoverPlacement.Top or PopoverPlacement.TopStart or PopoverPlacement.TopEnd
            or PopoverPlacement.Bottom or PopoverPlacement.BottomStart or PopoverPlacement.BottomEnd;

        if (isVertical)
        {
            int triggerCx = trigger.Left + trigger.Width / 2;
            int arrowCenter = triggerCx - popX;
            return Math.Clamp(arrowCenter, MinArrowPadding + ArrowWidth / 2, popW - MinArrowPadding - ArrowWidth / 2);
        }
        else
        {
            int triggerCy = trigger.Top + trigger.Height / 2;
            int arrowCenter = triggerCy - popY;
            return Math.Clamp(arrowCenter, MinArrowPadding + ArrowWidth / 2, popH - MinArrowPadding - ArrowWidth / 2);
        }
    }
}
```

- [ ] **Step 2: Build to verify**

Run: `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj`
Expected: Build succeeded.

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/PopoverPositioner.cs
git commit -m "feat(win32ui): add PopoverPositioner with auto-flip"
```

---

### Task 5: Popover Control — Core Window and Content

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/Popover.cs`

- [ ] **Step 1: Create the Popover class with window management, content hosting, and BoxStyle**

```csharp
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Win32UI.Controls;

public class Popover : Control
{
    private static Popover? _activePopover;
    private Control? _target;
    private bool _isOpen;
    private bool _suppressNextToggle;
    private PopoverPlacement _resolvedPlacement;
    private int _arrowOffset;

    public Popover()
    {
        UsesBoxModel = true;
    }

    // ── Properties ──

    public Control? Target
    {
        get => _target;
        set
        {
            if (_target is not null)
                _target.Click -= OnTargetClick;
            _target = value;
            if (_target is not null)
                _target.Click += OnTargetClick;
        }
    }

    public PopoverPlacement Placement { get; set; } = PopoverPlacement.Bottom;
    public bool ShowArrow { get; set; }
    public int Offset { get; set; } = 8;
    public string? Text { get; set; }
    public Control? Content { get; set; }

    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen == value) return;
            if (value) Open();
            else Close();
        }
    }

    public event Action? Opened;
    public event Action? Closed;

    // ── Public API ──

    public void Toggle()
    {
        if (_isOpen) Close();
        else Open();
    }

    // ── Window style ──

    protected override string GetWindowClassName() => "DarkraisePopover";

    protected override uint GetWindowStyle()
        => NativeConstants.WS_POPUP | NativeConstants.WS_CLIPCHILDREN | NativeConstants.WS_CLIPSIBLINGS;

    protected override uint GetWindowExStyle()
        => NativeConstants.WS_EX_TOPMOST | NativeConstants.WS_EX_TOOLWINDOW;

    // ── BoxStyle ──

    protected override BoxStyle ComputeBoxStyle() => new()
    {
        Background = Tokens.Surface1,
        BorderColor = Tokens.Border,
        BorderWidth = 1,
        Radius = new CornerRadius(Tokens.RadiusMd),
        Shadows = BoxShadow.ShadowLg,
    };

    // ── Content rendering ──

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        if (Text is not null)
        {
            ctx.DrawText(
                Text, Tokens.FontFamily, Tokens.FontSizeSm, 0,
                Tokens.Foreground,
                contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height,
                hAlign: 0, vAlign: 1);
        }

        if (ShowArrow)
            PaintArrow(ctx);
    }

    // ── Arrow ──

    private void PaintArrow(IDrawingContext ctx)
    {
        const int aw = PopoverPositioner.ArrowWidth;
        const int ah = PopoverPositioner.ArrowHeight;

        bool isTop = _resolvedPlacement is PopoverPlacement.Top or PopoverPlacement.TopStart or PopoverPlacement.TopEnd;
        bool isBottom = _resolvedPlacement is PopoverPlacement.Bottom or PopoverPlacement.BottomStart or PopoverPlacement.BottomEnd;
        bool isLeft = _resolvedPlacement is PopoverPlacement.Left or PopoverPlacement.LeftStart or PopoverPlacement.LeftEnd;
        bool isRight = _resolvedPlacement is PopoverPlacement.Right or PopoverPlacement.RightStart or PopoverPlacement.RightEnd;

        var bg = Tokens.Surface1;
        var border = Tokens.Border;

        using var path = ctx.CreatePath();

        if (isTop)
        {
            // Arrow below the popover, pointing down
            float ax = _arrowOffset - aw / 2f;
            float ay = Height - 1f;
            path.MoveTo(ax, ay);
            path.LineTo(ax + aw / 2f, ay + ah);
            path.LineTo(ax + aw, ay);
            path.CloseFigure();
        }
        else if (isBottom)
        {
            // Arrow above the popover, pointing up
            float ax = _arrowOffset - aw / 2f;
            float ay = 1f;
            path.MoveTo(ax, ay);
            path.LineTo(ax + aw / 2f, ay - ah);
            path.LineTo(ax + aw, ay);
            path.CloseFigure();
        }
        else if (isLeft)
        {
            // Arrow to the right of the popover, pointing right
            float ax = Width - 1f;
            float ay = _arrowOffset - aw / 2f;
            path.MoveTo(ax, ay);
            path.LineTo(ax + ah, ay + aw / 2f);
            path.LineTo(ax, ay + aw);
            path.CloseFigure();
        }
        else if (isRight)
        {
            // Arrow to the left of the popover, pointing left
            float ax = 1f;
            float ay = _arrowOffset - aw / 2f;
            path.MoveTo(ax, ay);
            path.LineTo(ax - ah, ay + aw / 2f);
            path.LineTo(ax, ay + aw);
            path.CloseFigure();
        }

        ctx.FillPath(path, bg);
        ctx.StrokePath(path, border, 1f);
    }

    // ── Lifecycle ──

    private void Open()
    {
        if (_isOpen) return;

        // Close any other active popover
        if (_activePopover is not null && _activePopover != this)
            _activePopover.Close();

        _isOpen = true;
        _activePopover = this;

        var (x, y, w, h) = CalculatePopupBounds();
        CreateHandleCore(IntPtr.Zero, x, y, w, h);

        if (Content is not null)
        {
            Content.Parent = this;
            Content.IsVisualNode = true;
            Content.OwnerWindow = FindOwnerWindow();
            Content.ArrangeOverride(new Layout.Rectangle(
                Tokens.SpacingMd, Tokens.SpacingMd,
                w - Tokens.SpacingMd * 2, h - Tokens.SpacingMd * 2));
        }

        NativeMethods.ShowWindow(Handle, NativeConstants.SW_SHOWNORMAL);
        NativeMethods.SetFocus(Handle);

        Opened?.Invoke();
    }

    private void Close()
    {
        if (!_isOpen) return;
        _isOpen = false;

        if (_activePopover == this)
            _activePopover = null;

        if (Content is not null)
        {
            Content.Parent = null;
            Content.IsVisualNode = false;
            Content.OwnerWindow = null;
        }

        DestroyHandle();

        // Return focus to target
        if (_target?.Handle != IntPtr.Zero)
            NativeMethods.SetFocus(_target.Handle);

        Closed?.Invoke();
    }

    // ── Positioning ──

    private (int X, int Y, int W, int H) CalculatePopupBounds()
    {
        var (pw, ph) = MeasurePopupContent();

        var triggerRect = GetTriggerScreenRect();

        var pos = PopoverPositioner.Calculate(
            triggerRect, pw, ph, Placement, Offset, ShowArrow);

        _resolvedPlacement = pos.ResolvedPlacement;
        _arrowOffset = pos.ArrowOffset;

        return (pos.X, pos.Y, pw, ph);
    }

    private (int Width, int Height) MeasurePopupContent()
    {
        int pad = Tokens.SpacingMd * 2;

        if (Content is not null)
        {
            var contentSize = Content.MeasureOverride(new Size(400, 600));
            return (contentSize.Width + pad, contentSize.Height + pad);
        }

        if (Text is not null)
        {
            // Estimate text bounds — use a generous default
            int textWidth = Text.Length * 7 + pad;
            int textHeight = 20 + pad;
            return (Math.Max(textWidth, 60), textHeight);
        }

        return (120, 40 + pad);
    }

    private RECT GetTriggerScreenRect()
    {
        if (_target is null)
            return new RECT { Left = 0, Top = 0, Right = 100, Bottom = 30 };

        // For HWND controls, get the window rect directly
        if (_target.Handle != IntPtr.Zero)
        {
            NativeMethods.GetWindowRect(_target.Handle, out var rect);
            return rect;
        }

        // For visual-node controls, convert from local to screen coords
        var ownerWindow = _target.FindOwnerWindow();
        if (ownerWindow is null)
            return new RECT { Left = _target.X, Top = _target.Y, Right = _target.X + _target.Width, Bottom = _target.Y + _target.Height };

        var pt = new POINT { X = _target.X, Y = _target.Y };
        NativeMethods.ClientToScreen(ownerWindow.Handle, ref pt);
        return new RECT { Left = pt.X, Top = pt.Y, Right = pt.X + _target.Width, Bottom = pt.Y + _target.Height };
    }

    // ── Message handling ──

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case NativeConstants.WM_ACTIVATE:
                if ((int)(wParam & 0xFFFF) == NativeConstants.WA_INACTIVE)
                {
                    // Check if the click is on the target — if so, suppress and let toggle handle it
                    if (_target is not null)
                    {
                        NativeMethods.GetCursorPos(out var cursorPt);
                        var targetRect = GetTriggerScreenRect();
                        if (cursorPt.X >= targetRect.Left && cursorPt.X < targetRect.Right &&
                            cursorPt.Y >= targetRect.Top && cursorPt.Y < targetRect.Bottom)
                        {
                            _suppressNextToggle = true;
                        }
                    }
                    Close();
                    return IntPtr.Zero;
                }
                break;

            case NativeConstants.WM_KEYDOWN:
                if ((int)wParam == 0x1B) // VK_ESCAPE
                {
                    Close();
                    return IntPtr.Zero;
                }
                break;
        }

        return base.HandleMessage(msg, wParam, lParam);
    }

    // ── Target click handler ──

    private void OnTargetClick()
    {
        if (_suppressNextToggle)
        {
            _suppressNextToggle = false;
            return;
        }
        Toggle();
    }

    // ── Cleanup ──

    protected override void OnDisposing()
    {
        if (_isOpen)
            Close();
        Target = null; // unsubscribes click
        base.OnDisposing();
    }

    // ── Layout (for MeasureOverride when used as visual node — not typical) ──

    public override Size MeasureOverride(Size available)
    {
        var (w, h) = MeasurePopupContent();
        return new Size(w, h);
    }
}
```

- [ ] **Step 2: Make ArrowWidth and ArrowHeight public constants on PopoverPositioner**

The `Popover.PaintArrow` method references `PopoverPositioner.ArrowWidth` and `PopoverPositioner.ArrowHeight`. Update `PopoverPositioner.cs` to make these `internal const` instead of `private const`:

Change in `PopoverPositioner.cs`:
```csharp
// Change from:
private const int ArrowWidth = 16;
private const int ArrowHeight = 8;

// Change to:
internal const int ArrowWidth = 16;
internal const int ArrowHeight = 8;
```

- [ ] **Step 3: Build to verify**

Run: `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj`
Expected: Build succeeded.

- [ ] **Step 4: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Popover.cs src/Darkraise.Win32UI/Controls/PopoverPositioner.cs
git commit -m "feat(win32ui): add Popover control with content hosting"
```

---

### Task 6: PopoverBuilder and View Factory

**Files:**
- Create: `src/Darkraise.Win32UI/Builder/PopoverBuilder.cs`
- Modify: `src/Darkraise.Win32UI/Builder/View.cs`

- [ ] **Step 1: Create PopoverBuilder**

```csharp
using Darkraise.Win32UI.Controls;

namespace Darkraise.Win32UI.Builder;

public class PopoverBuilder : ViewBuilder<Popover, PopoverBuilder>
{
    public PopoverBuilder() : base(new Popover()) { }

    public PopoverBuilder Target(Control target) { Control.Target = target; return this; }
    public PopoverBuilder Placement(PopoverPlacement p) { Control.Placement = p; return this; }
    public PopoverBuilder Offset(int px) { Control.Offset = px; return this; }
    public PopoverBuilder Text(string text) { Control.Text = text; return this; }
    public PopoverBuilder Content(Control content) { Control.Content = content; return this; }
    public PopoverBuilder ShowArrow(bool show = true) { Control.ShowArrow = show; return this; }
    public PopoverBuilder OnOpened(Action action) { Control.Opened += action; return this; }
    public PopoverBuilder OnClosed(Action action) { Control.Closed += action; return this; }
}
```

- [ ] **Step 2: Add factory method to View.cs**

Add to the static `View` class, in the primitives section (after existing control factories like `DatePicker`, before the containers section):

```csharp
public static PopoverBuilder Popover() => new();
```

- [ ] **Step 3: Build to verify**

Run: `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj`
Expected: Build succeeded.

- [ ] **Step 4: Commit**

```bash
git add src/Darkraise.Win32UI/Builder/PopoverBuilder.cs src/Darkraise.Win32UI/Builder/View.cs
git commit -m "feat(win32ui): add PopoverBuilder and View.Popover() factory"
```

---

### Task 7: Demo Page in Win32UIDemo

**Files:**
- Create: `samples/Darkraise.Win32UIDemo/ViewModels/PopoverViewModel.cs`
- Create: `samples/Darkraise.Win32UIDemo/Views/PopoverView.cs`
- Modify: `samples/Darkraise.Win32UIDemo/ViewModels/ShellViewModel.cs`

- [ ] **Step 1: Create PopoverViewModel**

```csharp
using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

namespace Darkraise.Win32UIDemo.ViewModels;

[TransientViewModel]
public class PopoverViewModel : DarkraiseScreen
{
    public PopoverViewModel() => DisplayName = "Popover";
}
```

- [ ] **Step 2: Create PopoverView**

```csharp
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class PopoverView : ViewBase<PopoverViewModel>
{
    protected override Control BuildView(PopoverViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 16,
                View.Label("Popover").FontSize(FontSize.Xl).Bold(),
                View.Label("Floating content anchored to a trigger control.").Muted(),

                View.Divider(),

                // Simple text popover
                View.Label("Simple Text").FontSize(FontSize.Lg).Bold(),
                CreateSimpleTextDemo(),

                View.Divider(),

                // Rich content popover
                View.Label("Rich Content").FontSize(FontSize.Lg).Bold(),
                CreateRichContentDemo(),

                View.Divider(),

                // Arrow variants
                View.Label("With Arrow").FontSize(FontSize.Lg).Bold(),
                CreateArrowDemo(),

                View.Divider(),

                // Placement grid
                View.Label("All Placements").FontSize(FontSize.Lg).Bold(),
                View.Label("Click each button to see the popover at that placement.").Muted(),
                CreatePlacementGrid(),

                View.Spacer(16)
            ).Padding(24)
        );
    }

    private static Control CreateSimpleTextDemo()
    {
        var trigger = View.Button("Hover for info");
        View.Popover()
            .Target(trigger)
            .Text("This is a simple text popover.")
            .Placement(PopoverPlacement.Top);
        return trigger;
    }

    private static Control CreateRichContentDemo()
    {
        var trigger = View.Button("Open Settings");
        View.Popover()
            .Target(trigger)
            .Placement(PopoverPlacement.BottomStart)
            .Content(
                View.Stack(Orientation.Vertical, 8,
                    View.Label("Dimensions").Bold(),
                    View.Stack(Orientation.Vertical, 4,
                        View.Label("Width").FontSize(FontSize.Sm).Muted(),
                        View.Slider().Min(0).Max(100).Value(50).Width(200),
                        View.Label("Height").FontSize(FontSize.Sm).Muted(),
                        View.Slider().Min(0).Max(100).Value(30).Width(200)
                    ),
                    View.Button("Apply").Variant(ButtonVariant.Primary)
                )
            );
        return trigger;
    }

    private static Control CreateArrowDemo()
    {
        return View.Stack(Orientation.Horizontal, 12,
            CreateArrowButton("Top", PopoverPlacement.Top),
            CreateArrowButton("Bottom", PopoverPlacement.Bottom),
            CreateArrowButton("Left", PopoverPlacement.Left),
            CreateArrowButton("Right", PopoverPlacement.Right)
        );
    }

    private static Control CreateArrowButton(string label, PopoverPlacement placement)
    {
        var btn = View.Button(label);
        View.Popover()
            .Target(btn)
            .Text($"Arrow pointing from {label.ToLowerInvariant()}")
            .Placement(placement)
            .ShowArrow();
        return btn;
    }

    private static Control CreatePlacementGrid()
    {
        return View.Stack(Orientation.Vertical, 8,
            View.Stack(Orientation.Horizontal, 8,
                View.Spacer(120),
                PlacementButton("Top Start", PopoverPlacement.TopStart),
                PlacementButton("Top", PopoverPlacement.Top),
                PlacementButton("Top End", PopoverPlacement.TopEnd)
            ),
            View.Stack(Orientation.Horizontal, 8,
                PlacementButton("Left Start", PopoverPlacement.LeftStart),
                View.Spacer(280),
                PlacementButton("Right Start", PopoverPlacement.RightStart)
            ),
            View.Stack(Orientation.Horizontal, 8,
                PlacementButton("Left", PopoverPlacement.Left),
                View.Spacer(280),
                PlacementButton("Right", PopoverPlacement.Right)
            ),
            View.Stack(Orientation.Horizontal, 8,
                PlacementButton("Left End", PopoverPlacement.LeftEnd),
                View.Spacer(280),
                PlacementButton("Right End", PopoverPlacement.RightEnd)
            ),
            View.Stack(Orientation.Horizontal, 8,
                View.Spacer(120),
                PlacementButton("Bottom Start", PopoverPlacement.BottomStart),
                PlacementButton("Bottom", PopoverPlacement.Bottom),
                PlacementButton("Bottom End", PopoverPlacement.BottomEnd)
            )
        );
    }

    private static Control PlacementButton(string label, PopoverPlacement placement)
    {
        var btn = View.Button(label).Width(120);
        View.Popover()
            .Target(btn)
            .Text(label)
            .Placement(placement)
            .ShowArrow();
        return btn;
    }
}
```

- [ ] **Step 3: Register the page in ShellViewModel**

Add to the `Pages.AddRange` list in `ShellViewModel.cs`, after the `("Dialogs", ...)` entry:

```csharp
("Popover", () => Resolve<PopoverViewModel>()),
```

- [ ] **Step 4: Build the entire solution to verify**

Run: `dotnet build "Darkraise Framework.slnx"`
Expected: Build succeeded.

- [ ] **Step 5: Commit**

```bash
git add samples/Darkraise.Win32UIDemo/ViewModels/PopoverViewModel.cs samples/Darkraise.Win32UIDemo/Views/PopoverView.cs samples/Darkraise.Win32UIDemo/ViewModels/ShellViewModel.cs
git commit -m "feat(win32ui): add Popover demo page"
```

---

### Task 8: Manual Visual Verification

- [ ] **Step 1: Run the demo app**

Run: `dotnet run --project samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj`

- [ ] **Step 2: Navigate to the "Popover" page and verify**

Check each section:
1. **Simple Text** — click trigger, popover appears above with text, click outside to dismiss, click trigger again to dismiss
2. **Rich Content** — click trigger, popover with sliders and button appears below-start, tab between controls works, escape dismisses
3. **Arrow variants** — click each directional button, verify arrow points toward trigger from each direction
4. **Placement grid** — click each of the 12 placement buttons, verify popover appears at correct position
5. **Edge case** — drag the window so a trigger is near a screen edge, verify auto-flip activates
6. **Single popover rule** — click one trigger, then immediately click another, verify first popover closes

- [ ] **Step 3: Fix any issues found during testing**

Address any visual, positioning, or interaction bugs discovered during manual verification.

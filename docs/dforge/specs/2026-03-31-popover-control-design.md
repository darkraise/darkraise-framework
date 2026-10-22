# Popover Control Design — Darkraise.Win32UI

**Date**: 2026-03-31
**Status**: Approved

## Overview

A Popover control for the Win32UI framework, inspired by shadcn/ui Popover. Displays floating content anchored to a trigger control, with click-toggle interaction, 12-position placement, auto-flip, optional arrow indicator, and fade+scale animation.

## Architecture

**Approach**: Separate `WS_POPUP` native window (same pattern as `Toast`/`MenuPopup`).

**Rationale**: Follows established framework patterns, provides OS-managed z-order, free click-outside dismiss via `WA_INACTIVE`, and can extend beyond parent window bounds (useful for screen-edge cases). The overhead of a separate D2D render target is negligible for a single popup.

### Class: `Popover : Control`

| Property | Type | Default | Description |
|---|---|---|---|
| `Target` | `Control` | required | Trigger control to anchor to |
| `Placement` | `PopoverPlacement` | `Bottom` | 12-position placement enum |
| `IsOpen` | `bool` | `false` | Controls visibility; toggled by clicking Target |
| `ShowArrow` | `bool` | `false` | Opt-in arrow indicator |
| `Offset` | `int` | `8` | Gap between trigger and popover (px) |
| `Text` | `string?` | `null` | Simple text content |
| `Content` | `Control?` | `null` | Rich content (arbitrary control tree) |

### Window Style

```
Style:   WS_POPUP | WS_CLIPCHILDREN | WS_CLIPSIBLINGS
ExStyle: WS_EX_TOPMOST | WS_EX_TOOLWINDOW
```

Note: Unlike Toast, Popover does NOT use `WS_EX_NOACTIVATE` because it needs keyboard focus for rich content (tab cycling, escape key handling).

### Lifecycle

1. `Target.Click` toggles `IsOpen`
2. `IsOpen = true` — create `WS_POPUP` window, calculate position, run open animation, render content
3. `IsOpen = false` — run close animation, destroy popup window
4. `WA_INACTIVE` — sets `IsOpen = false` (click-outside dismiss)
5. `VK_ESCAPE` — sets `IsOpen = false`

## Placement & Positioning

### PopoverPlacement Enum (12 positions)

```
Top, TopStart, TopEnd
Bottom, BottomStart, BottomEnd
Left, LeftStart, LeftEnd
Right, RightStart, RightEnd
```

### Positioning Algorithm

1. Get trigger's screen rect via `MapWindowPoints` (local to screen coordinates)
2. Measure popover content to determine size
3. Apply placement: anchor popover relative to trigger edge + alignment (start/center/end)
4. Add `Offset` gap between trigger edge and popover edge
5. If `ShowArrow`, account for arrow height in the offset

### Auto-Flip Logic

1. After calculating position, check against screen work area (`MonitorFromWindow` + `GetMonitorInfo`)
2. If popover overflows screen edge on the primary axis — flip to opposite side (e.g., Bottom to Top)
3. If still overflows after flip — keep the side with more available space
4. Adjust alignment (start/center/end) if popover overflows on the secondary axis — slide along the edge to stay on-screen

### Arrow Tracking

- Arrow is centered on the trigger along the secondary axis
- If alignment slides during auto-flip, the arrow tracks the trigger (clamped to popover bounds with padding so it doesn't sit at the corner)

## Rendering & Theming

### BoxStyle

```
Background:  Tokens.Surface1
Border:      Tokens.Border, 1px
Radius:      Tokens.RadiusMd
Shadow:      BoxShadow.ShadowLg
Padding:     Tokens.SpacingMd
```

Rendered via BoxModel pipeline (`UsesBoxModel = true`, `ComputeBoxStyle()`, `OnPaintContent()`).

### Content Rendering (OnPaintContent)

- **Simple mode** (`Text` set): Draw text with `Tokens.Foreground`, `Tokens.FontSizeSm`, centered vertically
- **Rich mode** (`Content` set): Content control tree added as child, laid out by popover's arrange pass, rendered by visual tree pipeline

### Arrow Rendering (when ShowArrow = true)

- Filled triangle drawn via D2D path geometry in `OnPaintContent()`
- Same background color as popover surface, matching border on exposed edges
- Size: ~8px tall, ~16px wide
- Positioned outside the rounded rect, on the edge facing the trigger

### Animation

- **Open**: Opacity 0 to 1, Scale 0.95 to 1.0 over ~150ms ease-out. Transform origin = anchor edge
- **Close**: Opacity 1 to 0, Scale 1.0 to 0.95 over ~100ms ease-in. Destroy window on animation complete
- Uses `SetLayeredWindowAttributes` or per-pixel alpha for opacity on the `WS_POPUP` window

## Builder API

### PopoverBuilder : ViewBuilder<Popover, PopoverBuilder>

```csharp
public class PopoverBuilder : ViewBuilder<Popover, PopoverBuilder>
{
    // Core
    public PopoverBuilder Target(Control target);
    public PopoverBuilder Placement(PopoverPlacement p);
    public PopoverBuilder Offset(int px);

    // Content
    public PopoverBuilder Text(string text);
    public PopoverBuilder Content(Control content);

    // Arrow
    public PopoverBuilder ShowArrow(bool show = true);

    // Events
    public PopoverBuilder OnOpened(Action action);
    public PopoverBuilder OnClosed(Action action);
}
```

### View Factory

```csharp
public static PopoverBuilder Popover() => new();
```

### Usage Examples

```csharp
// Simple text popover
var btn = View.Button("Info");
View.Popover()
    .Target(btn)
    .Text("This is a hint.")
    .Placement(PopoverPlacement.Top)
    .ShowArrow();

// Rich content popover
var trigger = View.Button("Settings");
View.Popover()
    .Target(trigger)
    .Placement(PopoverPlacement.BottomStart)
    .Content(
        View.Stack(Orientation.Vertical,
            View.Label("Width"),
            View.Slider().Min(0).Max(100),
            View.Label("Height"),
            View.Slider().Min(0).Max(100)
        )
    )
    .OnClosed(() => ApplySettings());

// Programmatic control
popover.IsOpen = true;
popover.IsOpen = false;
popover.Toggle();
```

## Input Handling & Dismiss Behavior

### Click-Toggle on Trigger

- Popover subscribes to `Target.Click`
- `IsOpen == false` — open popover
- `IsOpen == true` — close popover

### Click-Outside Dismiss

- `WS_POPUP` receives `WM_ACTIVATE` with `WA_INACTIVE` — close
- Exception: clicks on `Target` are ignored (handled by click-toggle, avoids open-close-reopen flicker)

### Escape Key

- Popover handles `WM_KEYDOWN` for `VK_ESCAPE` — close
- Focus returns to `Target` after dismiss

### Focus Behavior

- When popover opens, focus moves into the popup window
- Tab key cycles through focusable children (trapped focus)
- When popover closes, focus returns to `Target`

### Single Popover Rule

- Opening a new popover closes any currently open popover
- Managed via static `_activePopover` field (same pattern as Toast's `_activeToasts`)

## Files to Create/Modify

| File | Action |
|---|---|
| `Controls/Popover.cs` | New — main control class |
| `Controls/PopoverPlacement.cs` | New — 12-position enum |
| `Controls/PopoverPositioner.cs` | New — placement calculation + auto-flip logic |
| `Builder/PopoverBuilder.cs` | New — fluent builder |
| `Builder/View.cs` | Modify — add `Popover()` factory method |

## Testing

- Demo in `Darkraise.Win32UIDemo` with simple text popover, rich content popover, all 12 placements, arrow toggle, and edge-of-screen auto-flip verification

# Darkraise.Win32UIGuiVerify

Real-window GUI verification harness for `Darkraise.Win32UI`.

The xUnit suite is enforced HWND-free: `NativeWindow.DisallowHandleCreation` is armed for the whole
test assembly by a module initializer, so `CreateHandle` throws there. Real windows on xUnit worker
threads have no message pump — they linger as unresponsive ghost windows and destabilize the parallel
suite. Anything that can only be proven against a **real HWND, a real DWM frame, or real composited
pixels** therefore lives here instead: one console EXE, one real window, a real message pump, and a
clean exit.

## Running

```bash
dotnet run --project samples/Darkraise.Win32UIGuiVerify              # all checks
dotnet run --project samples/Darkraise.Win32UIGuiVerify -- popup     # only checks whose name contains "popup"
```

A real window opens for a few seconds. The process exits with **the number of failed checks** (0 =
all passed). A watchdog force-exits with code 99 if the run exceeds 120s, so it can never hang
unattended.

## How it works

`App` uses the standard `DarkraiseApplication` bootstrap (the same one the demo uses — it is the only
public way to start the message loop, since `MessageLoop.Initialize` is internal). `OnStarted` hands
over the real root window, queues the run onto the loop, and exits it with the failure count.

The host window is made **topmost**: every check reads the composited desktop with GDI `GetPixel`, so
anything overlapping the host would be sampled instead of the control under test.

`GuiCheckContext` gives each check the host `Window`, `Mount(Control)`, real `PumpFor` / `PumpUntil`
pumping, `SamplePixel(screenX, screenY)`, and screen-rect helpers. Checks throw (via `Verify`) to
fail. Registration is an **explicit list** in `CheckRunner.All()` — never reflection scanning.

The harness deliberately consumes only the framework's **public** API — the same surface a real app
sees — rather than widening `InternalsVisibleTo`. It declares its own P/Invokes in `Native.cs` and
finds the popup HWND by window class name.

### Comparing pixels

Prefer `Verify.Nearer` (relative) over absolute thresholds. The dark theme's `SurfaceOverlay`
(`#212429`) and `Background` (`#131417`) are only **18/channel apart**, so a fixed "must differ by N"
bound is either vacuous or wrong. Where a check discriminates between two reference colours, call
`Verify.Discriminable` first so a theme change that collapses them fails loudly instead of passing
vacuously.

Measured on this machine (Windows 11, DWM): the popup's frame border pixel comes back **exactly**
equal to `Tokens.Border` in both themes, i.e. DWM does not blend the frame against what is behind it.
The 8/channel tolerance is headroom for other DWM builds.

## Current checks

| Name | Proves |
| --- | --- |
| `popup-frame-theme-repush` | A live theme switch re-pushes an **open** popup's DWM frame border (SM #17). |
| `popup-rounded-corners` | The popup's DWM corner rounding clips its corners; the straight edge is still painted. |
| `progressbar-rounded-ends` | The ProgressBar's filled end is a rounded cap, not a square block. |
| `datagrid-bottom-corners` | The DataGrid's bottom outline is a rounded clip; the edge is drawn but the corners are not. |
| `app-window-corner-radius-repush` | A live Radius switch re-pushes the **application window's own** DWM frame corner (T-3.13), not just popups. |

## Planned check backlog

Follow-ups, not yet built:

- **`menu-cascade-deep-open` (Phase 7.7)** — open a submenu chain three levels deep and assert each
  sub-popup's HWND rect sits beside its parent (flipping at the monitor edge rather than overlapping
  it), and that every level's frame border is themed.
- **`angleslider-focus-halo` (Phase 7.10)** — keyboard-focus an `AngleSlider` and assert the focus
  halo ring is actually painted around the knob on screen, sampling the ring pixels against
  `Tokens.BorderFocus` and the surrounding surface.
- **`swatch-hover-surface` (finding #35)** — hover a colour swatch and assert the hover fill is one
  visible step above the swatch's **actual** host surface (the `HostSurface` / `HoverStepFor` rule),
  not a hardcoded `Surface3`.

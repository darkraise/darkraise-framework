# Task GUI-1 — real-window GUI verification harness (report)

## 1. Commit range, suite counts, real output

**Commits (LOCAL-ONLY, never pushed):**

| Commit | Subject |
| --- | --- |
| `1d5f0f6` | `test(win32ui): add real-window GUI verification harness` |
| `7c8deb9` | `chore(win32ui): drop probe-only interop from the GUI harness` |

Baseline recorded at start: **`de9726a`**. Final HEAD: **`7c8deb9`**.

> **HEAD moved under me mid-task.** Four commits from a concurrent session
> (`82814ed`, `fb3dcb3`, `af8b53f`, `e0bb8dc`) landed between my baseline measurement and my first
> commit, so `de9726a..HEAD` contains work that is not mine. `de9726a` is still an ancestor of HEAD
> (verified with `git merge-base --is-ancestor`), and my two commits are purely additive —
> 18 files, +998 lines, all under `samples/Darkraise.Win32UIGuiVerify/` plus one line in
> `Darkraise Framework.slnx`. Verified with `git diff --stat e0bb8dc..HEAD`.

**Suite (throttled, `capped.runsettings`):**

| When | Result |
| --- | --- |
| Before (at `de9726a`) | `Failed: 0, Passed: 6359, Skipped: 1, Total: 6360` |
| After (at `7c8deb9`) | `Failed: 0, Passed: 6359, Skipped: 1, Total: 6360` |

+0 as required — the harness adds no suite-side tests and perturbs nothing.
`dotnet build "Darkraise Framework.slnx" -m:4` → **Build succeeded, 0 Errors** with the new project
registered.

**Real harness run** (`dotnet run --project samples/Darkraise.Win32UIGuiVerify`):

```
PASS popup-frame-theme-repush (1855 ms)
PASS popup-rounded-corners (1064 ms)
PASS progressbar-rounded-ends (586 ms)
PASS datagrid-bottom-corners (685 ms)

4/4 passed, 0 failed in 4312 ms
=== EXIT: 0 ===
```

Filter path also exercised:

```
--- filter: popup ---
PASS popup-frame-theme-repush (1856 ms)
PASS popup-rounded-corners (1069 ms)

2/2 passed, 0 failed in 2927 ms
=== EXIT: 0 ===
--- filter: nonexistent ---
No checks matched filter 'zzz'.
=== EXIT: 1 ===
```

**Process hygiene:** after the runs, `tasklist` showed no `Darkraise.Win32UIGuiVerify.exe`, no
`testhost.exe`, no `vstest.console.exe`. `dotnet build-server shutdown` run at the end. One window
opens per run and dies with the process; no orphan window or process remains.

## 2. The deliberate-FAIL demonstration

The brief asked for a broken *expectation*. I did something strictly stronger: I reverted the
**actual product fix** that check 1 exists to guard — commit `6efd1bf`'s `PushDwmBorderColor()` call
in `MenuPopup.OnThemeChanged` (`src/Darkraise.Win32UI/Controls/MenuPopup.cs`). A broken expectation
only proves the assertion can throw; reverting the fix proves the check **detects the real
regression it was written for**.

With the SM #17 fix removed:

```
FAIL popup-frame-theme-repush: the popup frame did not change on theme switch: dark sample #2E3138, light sample #2E3138 (delta 0 < 24). Expected it to move from #2E3138 to #D8DCE2.
PASS popup-rounded-corners (1053 ms)
PASS progressbar-rounded-ends (595 ms)
PASS datagrid-bottom-corners (687 ms)

3/4 passed, 0 failed in 4315 ms
=== EXIT: 1 ===
```

That is the SM #17 bug exactly: the frame stays on the dark border (`#2E3138`) after switching to
Light, delta **0**. Non-zero exit code (**1**) propagates.

**Restored and verified:** `git checkout -- src/Darkraise.Win32UI/Controls/MenuPopup.cs`, working
tree clean (`git status --short` empty), `PushDwmBorderColor();` back in place, and the harness
re-run green 4/4 exit 0. The revert never entered a commit.

## 3. Per-check: what it samples, tolerances, why it proves the on-screen behavior

All checks read the **composited desktop** via GDI `GetPixel` on the screen DC. The host window is
forced **topmost** — otherwise an overlapping window would be sampled instead of the control. The
process is per-monitor-DPI-aware (`MessageLoop.Initialize` sets V2), so `GetWindowRect` coordinates
and `GetPixel` coordinates are both physical and line up with no extra scaling.

Every sampling offset below was derived from a **throwaway probe** that dumped real pixel grids and
strips (built, run, then deleted — not shipped). Nothing here is a guess.

### `popup-frame-theme-repush`

Opens a real `MenuPopup` through the **public** `ContextMenu.Show`, waits for its enter animation
(700 ms), and samples the left edge at mid-height (`pr.Left`, midY) — on the straight run of the
frame, clear of the rounded corners, so it is frame border and nothing else. Then
`ThemeManager.SetTheme(Light)`, pump 700 ms, re-sample the same pixel.

Four assertions: the frame **changed** (≥24/channel); the dark sample was **nearer** the dark
`Tokens.Border` than the light one; the light sample is **nearer** the light token (the relative
pair is immune to any DWM blending); and both samples **are** their token within 8/channel.

**Tolerance 8/channel.** Measured: the border pixel came back *exactly* equal to `Tokens.Border` in
both themes (dark `#2E3138`, light `#D8DCE2`) — DWM does **not** blend the frame against what is
behind it. 8 is headroom for other DWM builds, and is far tighter than the ~170/channel gap between
the two themes' borders, so a missing re-push cannot slip through. Proven by the FAIL demo above.

This can only be checked here: the frame is a DWM non-client attribute, so no in-tree repaint and no
HWND-free seam can observe it.

### `popup-rounded-corners`

Same real popup. The proof is a contrast at a **constant 0px inset** from the window rect: at all
four extreme corners the popup is not painted (the host behind shows through), while at the same
inset halfway down the edge the frame border is solidly present, and 1px further in is
`SurfaceOverlay`. Only a rounded corner produces that pattern. The edge assertions are what rule out
the degenerate explanation "the corner is background because the popup never drew".

Tolerance 8/channel; corner-vs-fill and corner-vs-border use **relative** `Verify.Nearer`.

### `progressbar-rounded-ends`

Mounts a `ProgressBar` (Value 70, 320×8) in a padded `Panel`. Screen rect via a rebuilt-on-public-API
mirror of the framework's own anchoring math. Samples the bar's rect top-left and bottom-left
corners — outside a cap of radius height/2 — which must show the host background, and the bar's
centre plus a point 4px inside the left end, which must be the `Primary` fill. The centre sample is
what stops "corner shows background" passing for a bar that never rendered.

Measured: corners `#141518` = `Tokens.Background` exactly; fill `#14B8A5` = `Primary.Base` exactly;
gap 163/channel, so tolerance 8 is comfortable.

### `datagrid-bottom-corners`

Mounts a `DataGrid` (420×160, 3 rows, 2 text columns). Samples the bottom edge at mid-width — must be
the outline `Tokens.Border` (`#2E3138`) — and the two bottom corners — must be host background
(`#141518`). Same anti-degenerate structure: the mid-edge sample proves the outline exists, so the
corners' absence is a **clip**, not a missing outline.

Background-vs-border gap measured at 32/channel; tolerance 8 with a `Verify.Discriminable` guard.

## 4. NAMED deferrals

Documented as the planned backlog in `samples/Darkraise.Win32UIGuiVerify/README.md`, and named here:

1. **`menu-cascade-deep-open`** (Phase 7.7 residual) — open a submenu chain three levels deep; assert
   each sub-popup's HWND rect sits beside its parent (flipping at the monitor edge rather than
   overlapping) and that every level's frame border is themed.
2. **`angleslider-focus-halo`** (Phase 7.10 residual) — keyboard-focus an `AngleSlider`; assert the
   focus halo ring is actually painted around the knob, sampling ring pixels against
   `Tokens.BorderFocus` and the surrounding surface.
3. **`swatch-hover-surface`** (finding #35) — hover a colour swatch; assert the hover fill is one
   visible step above the swatch's **actual** host surface (the `HostSurface` / `HoverStepFor` rule),
   not a hardcoded `Surface3`.

Also deferred:

4. **The user's manual feel pass is not replaced by this harness.** Four checks cover four specific
   pixel claims; they are not a substitute for a human looking at the UI.
5. **Light-theme coverage of checks 2–4.** All three corner/cap checks run under Dark only. The
   dark theme is the tighter case (background-vs-overlay gap is only 18/channel), but a Light-theme
   pass is not proven.
6. **Single-DPI, single-monitor.** Every measurement was taken at the primary monitor's DPI. The
   screen-rect helper does scale by `GetDpiForWindow`, but no mixed-DPI run was performed.

## 5. What the brief got wrong (with evidence)

**(a) Check 2's premise about which pixel is the fill — wrong.** The brief says "the popup's centre
edge pixels are [the popup's fill colour]". They are not: the extreme edge pixel at mid-height is the
**DWM frame border**, and the fill starts 1px inside. Probe output, dark theme:

```
DARK tokens: Border=#2E3138 SurfaceOverlay=#212429 Background=#141518
DARK left-edge strip @midY:
    x=L+0 -> #2E3138      <- Border, not fill
    x=L+1 -> #212429      <- SurfaceOverlay (fill) starts here
```

The check was written to the observed reality: edge = border, edge+1 = fill.

**(b) The DWM compositing-tolerance worry — unfounded.** The brief says "DWM composites, so compare
with tolerance" and asks for a change-plus-nearer-than assertion. In fact the frame border pixel is
returned **exactly** equal to `Tokens.Border` in both themes (`#2E3138` dark, `#D8DCE2` light — see
strip above and the LIGHT strip: `x=L+0 -> #D8DCE2`). DWM does not blend the frame against the
backdrop. I kept the relative assertion anyway (it costs nothing and is portable across DWM builds)
but added the stricter absolute token assertion, which is what actually catches the regression.

**(c) "bottom-only rounded outline clip" for the DataGrid — the top corners are rounded too.** The
brief frames check 4 around 8.5a's "bottom-only" clip. The probe shows the **top** corners are
equally clipped:

```
grid TOP-left corner grid (rows y=T..T+5, cols x=L..L+5):
    y=T+0: #141518 #141518 #141518 #141518 #19191E #212328
```

`#141518` is the background — i.e. the top-left corner is not painted either. The check still
asserts only the bottom corners as briefed (that claim is true), but "bottom-only" is not an accurate
description of the on-screen geometry, and anyone extending this check should know that.

**(d) The brief's core model was buildable as specified, with one API correction.** It asks for a
console EXE that reuses "the established `MessageLoop`/window startup pattern". `MessageLoop.Initialize`
is **internal**, so the harness cannot stand up the pump directly; the only public bootstrap is
`DarkraiseApplication`, whose `OnStarted(Window rootWindow)` hook is exactly what the demo's own
`CaptureHarness` uses. I used that rather than widening `InternalsVisibleTo`. Consequence: the
harness needs a `[RootViewModel]` + a `View`, which is why `HarnessViewModel`/`HarnessView` exist.

**(e) An absolute "must differ by N" threshold does not work on this theme — found by a real
failure.** My first full run failed honestly:

```
FAIL popup-rounded-corners: popup top-left corner should be clipped by the rounding, not the popup fill: expected NOT ≈#212429 (±24/channel), but got #131417 — max channel delta 18
```

The dark theme's `SurfaceOverlay` (`#212429`) and the host background (`#131417`) are only
**18/channel apart**, so a fixed 24 threshold was wider than the gap it was testing — the instrument
was wrong, not the framework. Fixed by switching to relative `Verify.Nearer` comparisons, and adding
`Verify.Discriminable`, which fails loudly if two reference colours a check discriminates between are
closer than 2× tolerance — so a future theme change that collapses them cannot make a check pass
vacuously.

**(f) Nit:** the brief names the popup's own colour as the thing to compare corners against. Because
the popup is opened over the host window, the corner shows the **host background**, which is a
different colour from both `Background` token (`#141518`) and the sampled value (`#131417`) — so the
checks sample a live reference pixel rather than trusting a token. Self-calibrating, and it is why
they survive the theme switch.

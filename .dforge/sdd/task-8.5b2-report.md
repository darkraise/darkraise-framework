# Task 8.5b2 — §M finding #35 (ThemeSettings accent swatch hover wash)

**Outcome: NO CODE CHANGE. The brief's core premise is false against the current tree — #35 was
already fixed, and already pinned by a passing regression test, before this task started.**

## 1. Suite counts + DRUI020

| Metric | Baseline (6efd1bf) | Final (6efd1bf — unchanged) |
| --- | --- | --- |
| Passed | 6,359 | 6,359 |
| Skipped | 1 | 1 |
| Failed | 0 | 0 |
| DRUI020 (distinct) | 400 | 400 |

Both suite runs used the capped runsettings. DRUI020 taken from a `-t:Rebuild` of
`Darkraise.Win32UI` that explicitly printed `Build succeeded.` — 800 raw lines ÷ 2 = **400 distinct**
(counted by unique `file(line,col)`), exactly on the pin, unmoved.

Note: an *incremental* build reports 0 DRUI020 because the analyzer only emits when the project
actually compiles. `-t:Rebuild` is required to get a true count. Both builds were checked for the
literal string `Build succeeded.` rather than trusting a clean-looking tail.

## 2. The premise is false — with evidence

The brief states the hover ellipse "is painted first, then an opaque base ellipse at identical bounds
paints straight over it." **That was true of the code the 2026-07-10 audit read. It is not true of
HEAD.** Commit `a4c80f6` ("feat(win32ui): shell-chrome keyboard + state matrix (MS-26, MS-29,
SF-21)", 2026-07-15) already fixed it. `git merge-base --is-ancestor a4c80f6 HEAD` → **true**.

Pre-fix code (`git show a4c80f6^:.../ThemeSettings.cs`) — the finding, exactly as described:

```csharp
if (IsHovered && !IsActive)
    ctx.FillEllipse(cx - r, cy - r, r * 2, r * 2, ColorHelper.ShiftLightness(color, 0.10f));

float inset = IsActive ? 3f : 0f;
ctx.FillEllipse(cx - r + inset, cy - r + inset, (r - inset) * 2, (r - inset) * 2, color); // overdraws
```

Current code at HEAD — one fill, shift folded in:

```csharp
var fill = IsHovered && !IsActive ? ColorHelper.ShiftLightness(color, 0.10f) : color;

float inset = IsActive ? 3f : 0f;
ctx.FillEllipse(cx - r + inset, cy - r + inset, (r - inset) * 2, (r - inset) * 2, fill);
```

The fix also already carries its regression test, in the seam the brief asked for
(`RecordingDrawingContext`): `Wave1bShellChromeTests.AccentSwatch_HoverFill_IsTheLightnessShift_NotOverdrawn`
(`tests/Darkraise.Tests/Win32UI/Wave1bShellChromeTests.cs:49-65`). It asserts the hovered swatch
records **exactly one** `FillEllipse` and that its colour **is** the lightness shift.

## 3. RED evidence — the existing test genuinely pins the fix

I ran the reviewer's own check: reverted the product code to the pre-fix version, ran the test, then
restored. It fails, and the failure *is* finding #35 reproduced mechanically:

```
Darkraise.Tests.Win32UI.Wave1bShellChromeTests.AccentSwatch_HoverFill_IsTheLightnessShift_NotOverdrawn [FAIL]
  Assert.Single() Failure: The collection contained 2 items
  Collection: [
    RecordedRect { Op = FillEllipse, X=0, Y=0, W=24, H=24, Color = {R=20,  G=230, B=160}, Sequence = 0 },  // hover wash
    RecordedRect { Op = FillEllipse, X=0, Y=0, W=24, H=24, Color = {R=16,  G=183, B=127}, Sequence = 1 }   // opaque base, same bounds
  ]
```

Two fills at **identical bounds (0,0,24,24)**; sequence 1 (opaque base) lands on top of sequence 0
(the wash). That is the finding, verbatim. Product code was restored via `git checkout --`; the tree
is clean and the full suite is back to 6,359 passed / 1 skipped / 0 failed.

The test is therefore not a pass-anyway test: it is RED without the fix and GREEN with it.

## 4. Reading of the intended hover recipe

The intended recipe is **the hover shift IS the fill**, not a wash layered over a base. The landed
fix expresses it by collapsing to a single `FillEllipse` whose colour is
`ShiftLightness(base, +0.10)` when hovered and un-active. This is better than the paint-order fix the
brief floated (base first, wash over): with an opaque wash the two are visually equivalent, but the
single-fill form cannot regress into overdraw and costs one fewer draw call.

`Control.HostSurface` / `SurfaceStepping.HoverStepFor` correctly does **not** apply here, and the
brief's own instinct on this was right: the swatch is an accent-coloured disc, not a neutral fill
over a host surface. There is no surface rung to step. Visibility in **both themes** holds trivially
and by construction — `AccentColor.GetBaseColor(_preset)` is theme-independent at the swatch call
site (see §5), so the hovered/un-hovered delta is byte-identical in Light and Dark. The emerald delta
measured above, `(16,183,127) → (20,230,160)`, is ~47 points on green: plainly visible.

No clamping risk: `ShiftLightness` clamps L to [0,1], but accent shade-500s are saturated mid-tones
(L ≈ 0.45–0.65), so +0.10 never saturates into a no-op for any of the 18 presets.

## 5. Named deferrals

Anything not on this list does not exist.

1. **On-screen hover appearance → GUI harness.** The pin is a paint-record assertion. That the wash
   is perceptible to a human eye on a real HWND is not verified here and is deferred to the separate
   GUI harness, per the zero-real-HWND suite policy.
2. **Hover feedback on the ACTIVE swatch → deferred, not a defect.** `IsHovered && !IsActive` means
   an already-active swatch shows no hover shift. It carries the 2px foreground ring instead, so it
   is already visually distinguished. Called out only so it is on the record; no change made.
3. **The shade-500-in-light-mode preview mismatch → OUT OF SCOPE, untouched, confirmed still
   present.** `GetBaseColor(AccentPreset, AppTheme theme = AppTheme.Dark)` defaults to Dark → shade
   500; the swatch calls it with no theme argument, so light mode previews 500 while applying 600.
   This is the accepted known minor the brief fenced off. I confirmed it is real and deliberately
   did **not** fix it.
4. **The `AccentSwatch_HoverFill` test proves application, not perceptibility.** It asserts
   `fill.Color == ShiftLightness(base, 0.10f)`, which would still pass if the shift ever clamped to a
   no-op. Reasoned out as unreachable for all 18 presets (§4) rather than pinned by an assertion.
   Deferred as not worth a test.

## 6. Where the brief proved wrong

- **"the accent swatch hover wash is fully overdrawn by the base fill" (the whole task):** false at
  HEAD. Fixed at `a4c80f6`, an ancestor of the 6efd1bf baseline. Evidence in §2/§3.
- **"You own #35 only, and all commits from 6efd1bf forward":** there is nothing to land. Writing a
  `fix(win32ui):` commit here would mean inventing a change to justify the task. This report is
  committed as `docs(win32ui):` instead — the honest type for a no-op finding.
- **Line reference `~:615-619`:** stale, as the brief anticipated. The swatch paint method now lives
  at `src/Darkraise.Win32UI/Controls/ThemeSettings.cs:641-657`.

**Root cause of the bogus finding:** the §M audit was taken 2026-07-10; the MS-29 shell-chrome work
on 2026-07-15 fixed #35 as part of the swatch state matrix and pinned it, but the §M finding list was
never reconciled against it. Worth checking whether any other still-open §M finding was likewise
closed by the MS-26 / MS-29 / SF-21 batch in `a4c80f6`.

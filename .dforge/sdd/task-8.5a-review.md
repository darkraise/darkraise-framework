# Task 8.5a review — perf/graphics leftovers, render core (§M #45, #3, #1/#2, #6, #19)

Reviewer: independent verification pass over `78e2853..88cc17a` (8 commits), branch
`feat/win32ui-framework`. Every number below was produced by my own runs, not taken from the report.

## Verdict: **APPROVED**

All five findings are genuinely fixed. Every RED claim in the report reproduced under my own
probes. No vacuous tests, no fabricated mechanism comments, no quiet deferrals. The three places
the implementer says the brief was wrong — **all three are correct**, and none is a rationalisation.
Three Minor findings follow; none blocks the task.

---

## 1. Independent verification of the counts

| Metric | Report claims | I measured | Verdict |
| --- | --- | --- | --- |
| Solution build | succeeded, 0 errors | `Build succeeded.` / 0 errors (clean `--no-incremental`) | ✅ |
| Suite passed | 6,334 | **6,334** | ✅ |
| Suite skipped / failed | 1 / 0 | **1 / 0** | ✅ |
| Delta vs baseline | +13 | +13 accounted for exactly by the 13 new tests | ✅ |
| DRUI020 | 400 (raw 800 ÷ 2) | **400** | ✅ |
| csharpier | (implied clean) | `Checked 912 files` — clean | ✅ |

**On the DRUI020 halving rule** — I initially measured 800 *unique* sites and thought the report had
overstated its dedup claim. That was my own regex bug (MSBuild's `2>` node prefix and differing
indentation between the inline emission and the end-of-build summary made every line look distinct).
After normalising both, the histogram is decisive: **400 unique `file(line,col)` sites, each appearing
exactly twice — no site appears once or three times.** The double-emit is pure duplication, and the
report's independent-confirmation claim is verified, not merely asserted. DRUI020 = 400, baseline held.

## 2. Vacuous-test audit — the weight item

I did not take the RED evidence on trust. I reverted the product fixes while keeping the tests and
ran them. Results:

| Probe | Result |
| --- | --- |
| Revert `DataGrid.Editing.cs`, `VisualTreeRenderer.cs`, `Menu.cs` to `78e2853` | **4 of 5 FAIL** |
| Restore the `SetClipRoundedRect` non-uniform + `SetClipPath` degradations | **3 of 4 FAIL** |
| Disable only the image cache-hit lookup (`if (false && …)`) | **2 of 4 FAIL** |

**Every test the report claims proves a fix goes RED without that fix.** The tests that stayed green
under each probe are precisely the ones the report identifies as deliberate guards:

- `UniformBorder_InsetShadow_StillClipsRounded` — pins against over-correction (#6).
- `SetClipRoundedRect_UniformRadius_ClipsEveryCorner` — proves the D2D harness genuinely observes
  clipping rather than reporting transparent everywhere. This is the load-bearing control, and it
  does its job.
- `SameBuffer_AtNewDimensions_ReUploads` / `CachedImage_StillRasterizes` — key-correctness and
  "cached ≠ silently stopped drawing" guards.

**On the perf findings specifically** (the brief's hard case): the report's claim that #45 and #3 are
tested through observable seams rather than timings survives scrutiny.

- **#45** asserts *upload counts* (`ImageUploadsForTest`) through a live D2D context, not elapsed time.
  The counts move correctly and only correctly.
- **#3** asserts a process-wide construction count (`ConstructedCountForTest`). This is the weakest of
  the new tests in principle — it would pass trivially if nothing anywhere constructed a measurer —
  but I confirmed it goes RED against the real pre-fix code, and `rg` shows the production tree now
  has **zero** `new DWriteTextMeasurer()` sites outside the audit docs. The `[Collection("ThemeManager")]`
  sharing with `MenuTests` is a correct precaution.

The `D2DOffscreenHarness` deserves credit: it renders through a real software D2D DC render target
bound to a DIB section and reads pixels back, and every test carries a "the centre must paint"
assertion so a dead harness fails loudly instead of passing vacuously. It `Assert`s each HRESULT
rather than early-returning — the exact trap `ControlRasterizerTests` fell into. The report's claim
that a recorded-call assertion "literally cannot see this defect" is accurate:
`RecordingDrawingContext.SetClipPath` is an empty method.

## 3. Fabricated-mechanism-comment audit

I checked every new comment against the code. **None fabricated.** Specifically:

- *"Marshal.GetIUnknownForObject returns garbage for [GeneratedComInterface] objects (SYSLIB1099)"* —
  not invented; restates `docs/win32ui/implementation-notes.md:249` and a pre-existing comment at
  `Direct2DDrawingContext.cs:741-742`.
- *"D2D clamps RadiusX/Y per axis…"* — established codebase knowledge, already carried by
  `ClampRadius`'s own comment (mildly redundant, not wrong).
- *"the bitmap … is released on Dispose … device loss disposes the context and builds a new one"* —
  I verified this against all five recreation sites (below). Accurate.
- *"Qualified: the `Control.CornerRadius` property shadows the type name here"* — verified;
  `Control.cs:636` is `public int? CornerRadius`.
- The `DWriteTextMeasurer` leak comment — verified (below).

## 4. Resource lifetime (#45) — the brief's explicit "worse than the re-upload" concern

Verified correct on every axis:

- **Ordering.** `GetOrUploadBitmap` creates the new bitmap, *then* `ReleaseImageCache()`s the old, then
  stores. No window where the old is leaked or the new is released.
- **Image change.** `ImageView.SetImage` / `BuildAlpha` / `ClearImage` all swap the array wholesale, so
  identity changes and the entry is replaced. I confirmed `ImageView`'s buffer choice
  (`_alphaPixels` vs `_pixels`) keys off the stable `_alphaOnly` mode flag, not per-frame state — so
  the report's "100% hit rate while panning/zooming" claim is real, not aspirational.
- **Device loss.** I did not stop at the one site the report cites. **All five** recreation paths
  dispose the context before rebuilding it — `Window.cs:945-947` (WM_SIZE), `Window.cs:1349-1353`
  (EndDraw), `MenuPopup.cs:307-311`, `NotificationBanner.cs:240-244`, `Popover.cs:279-283` — and
  `Dispose()` calls `ReleaseImageCache()`. The bitmap cannot outlive its render target.
- **Bound.** One entry, not a dictionary. The report's reasoning for choosing this (a
  reference-keyed dictionary would grow unbounded) is sound and is exactly the failure mode the
  brief warned about.

## 5. Adjudicating the three "the brief was wrong" claims

**(1) #45's "`ImageData` identity" names a nonexistent type — implementer is RIGHT.**
`rg` over `src/Darkraise.Win32UI/` returns **zero** standalone `ImageData` occurrences; every hit is
the method name `DrawImageData`. The only `ImageData` type in the repo is
`src/Darkraise/Automation/Screen/ImageData.cs`, a different assembly Win32UI does not reference here.
The brief's *intent* (key the cache on the image's identity) was honoured via the `byte[]` reference.
This is a correct correction, not a convenient reading.

**(2) #1/#2's "document it as a known limitation" escape was disproved — implementer is RIGHT.**
This is the claim most worth distrusting, because "I fixed it instead of documenting it" is exactly
what an implementer would say after over-reaching. It holds up. The in-code blocker claimed the
fallback stood "until the `ID2D1PathGeometry` → `IntPtr` conversion is plumbed"; the identical
conversion (`ComInterfaceMarshaller<T>.ConvertToUnmanaged`) was already being used on the render
target 35 lines below, and `implementation-notes.md` item 2 in the same file calls that pattern "the
canonical .NET 8+ approach". More decisively: the fix **works**, proven by real rasterized pixels.
A wrong theory does not produce a correctly-clipped ellipse. Taking the documentation escape here
would have been the weaker choice.

**(3) #3 is a COM leak, not just churn — implementer is RIGHT.**
`DWriteTextMeasurer` is not `IDisposable` and has no path that releases `_formatCache` entries (the
only `Release` calls cover the per-call `layout` and `sign`). A per-call instance therefore leaks one
`IDWriteTextFormat` per distinct key, permanently. The report's escalation is accurate, not dramatised.

**Text-measurement trap:** correctly heeded. The call remains
`DWriteTextMeasurer.MeasureText(text, Tokens.FontFamily, Tokens.FontSizeMd, 0)` — same API, same args.
The bold/weight disagreement between `ThemeRenderer` and `IDrawingContext` cannot bite.

## 6. Public API narrowing + the two latent-bug claims

**API narrowing** (`IDrawingContext.DrawImageData`: `ReadOnlySpan<byte>` → `byte[]`) is properly named
as deferral #2 and justified — a span has no identity to key a cache on, and a `byte[]` address is not
stable under a compacting GC, so pointer-keying would be unsound. That reasoning is correct.

I found one gap the implementer did not: **the new tests call `DrawImageData` on the concrete
`Direct2DDrawingContext`, but `ImageView` calls it through `IDrawingContext`.** Had the override
stopped implementing the interface member, the no-op default would have silently won and images would
have stopped rendering entirely — with a green suite. I wrote a throwaway test driving the call
through the interface: **it passes**, dispatch reaches the D2D override. No defect, but the suite
would not have caught one. (Probe removed; tree left clean.)

**Both latent-bug claims VERIFIED:**

- **MenuPopup** (`MenuPopup.cs:425-427`) builds `AddRoundedRect(1, 1, w-2, h-2, radius-1)` and calls
  `SetClipPath` under a comment reading *"Clip to rounded interior to prevent item highlights from
  bleeding outside border"* — which the bbox degradation defeated exactly. Real bug, now fixed.
- **ProgressBar** (`ProgressBar.cs:106/120`) same pattern; the fill escaped the track's rounded ends.
- **Bonus claim also verified:** `implementation-notes.md:255`'s assertion that the callers were
  "`SegmentedControl` and `ProgressBar`" was stale — `rg` shows the only Win32UI callers are
  `MenuPopup` and `ProgressBar`. The doc correction is right.

## 7. NativeAOT

Clean. The added diff contains no `typeof`/`Activator`/`GetType()`/`Reflection`/`MakeGenericType`.
`ComInterfaceMarshaller<T>` is the source-generated marshaller (AOT-friendly by design) and
`Marshal.Release` on an `IntPtr` is trim-safe. No regression.

## 8. Deferrals — completeness check

The named list of 11 is honest. I looked specifically for anything changed-but-unnamed and found
nothing: the `MenuTests.cs:55` edit, the `RecordingDrawingContext.Corners` field, and
`CornerRadius.Bottom` are each disclosed in §2/§4. The `FillFallback` claim in deferral #6 ("reachable
only with a uniform-or-zero radius") is correct — the non-uniform branch returns before it. Deferral #7
(asymmetric outer shadows) is genuinely distinct from #6 (the inset clip) and remains accurately
documented. Deferral #10's admission that there is no live on-screen verification is the right call to
surface rather than bury.

---

## Findings

### Minor 1 — `SetClipPath`/`ResetClip` pairing is unbalanced on the no-push paths
`Direct2DDrawingContext.SetClipPath` can return **without pushing a clip entry** (when
`path is not D2DPathBuilder`, or when `Geometry` is null), but `FillRoundedRectGradient`'s new
non-uniform branch calls it and then unconditionally `ResetClip()`s in a `finally`. Since `ResetClip()`
pops the top of the stack regardless of who pushed it, an unbalanced call would silently pop the
**caller's** clip and unclip everything painted afterwards — a hard bug to trace.

I confirmed this is **not reachable today**: the path is a locally-constructed `D2DPathBuilder` whose
constructor throws on failure, so geometry is always non-null, and every reachable branch pushes
exactly one entry. It is a latent trap rather than a live defect. Consider having `SetClipPath` return
`bool`, or gating the `ResetClip()` on the observed clip depth.

### Minor 2 — deferral #1's stated root cause went stale via the implementer's own change
Deferral #1 says *"Nothing calls `D2DFactoryManager.Initialize()` in the test process."* That was true
at baseline, and I verified the underlying mechanism (`D2DFactoryManager.D2DFactory` throws when
uninitialised at line 19-20; `DWriteFactory` lazily self-initialises at 22-30). But
`D2DOffscreenHarness.Render` — added by this task — **calls `Initialize()`**, and it is a process-wide
static. So in a full-suite run, D2D is now initialised, and `ControlRasterizerTests`' `if (result is
null) return;` early-out may or may not fire depending on test ordering.

The direction is harmless (the test is now *more* likely to assert, not less) and the deferral's
substance stands — the early-out is still wrong, and `AppIcon`/`TrayIcon` still lack effective
coverage. But the ticket should record that the test is now **order-dependent** rather than reliably
vacuous, which is arguably worse to diagnose later.

### Minor 3 — the image cache retains the last bitmap after `ClearImage()`
`ImageView.ClearImage()` sets `_pixels = null` and the paint path early-returns, but nothing evicts the
cache entry. The last uploaded bitmap stays resident until the context is disposed (i.e. the window
closes) or a different image is drawn. For a large image this holds real GPU memory well past the
point the consumer believes it released it.

Bounded at one bitmap and consistent with how the brush/stroke caches already behave, so this is not
the unbounded leak the brief warned about. It is not covered by deferral #3 (single-entry thrash) or
#4 (in-place mutation), so it is the one item that escaped the named list. An `IDrawingContext` seam to
drop the cache, called from `ClearImage`, would close it.

---

## Summary

Unusually well-evidenced work. The implementer disproved a brief premise with evidence rather than
taking its escape hatch, escalated a finding the brief understated, corrected a nonexistent type name,
fixed two latent live bugs as a side effect, retired the stale docs that had encoded the old
degradations, and caught their own DRUI020 regression before finishing. The report's self-reported
numbers all reproduce. The three deviations are all correct on the merits.

The three Minor findings are follow-ups, not corrections. **APPROVED.**

# Task 8.5a report — perf/graphics leftovers, render core (§M #45, #3, #1/#2, #6, #19)

Branch `feat/win32ui-framework`. Baseline `78e2853`. Commits are local; nothing pushed.

## 1. Counts

| Metric | Baseline (`78e2853`) | Final (`88cc17a`) |
| --- | --- | --- |
| Suite passed | 6,321 | 6,334 (+13) |
| Suite skipped | 1 | 1 |
| Suite failed | 0 | 0 |
| DRUI020 (raw ÷ 2) | 400 | **400 — unchanged** |
| Solution build | succeeded | succeeded, 0 errors |

DRUI020: raw 800 ÷ 2 = 400. The halving rule was confirmed independently — deduplicating raw
diagnostics by `file(line,col)` also yields exactly 400, so the double-emit is a pure duplicate.

**I introduced +2 DRUI020 mid-task and removed them before finishing** (commit `741dddd`); see #19 below.

All five findings were **fixed**. Nothing was documented-instead-of-fixed.

## 2. Per-finding

### #6 — Inset shadow clipped to the raw Radius — FIXED (`928a57d`)

The brief is correct. The clip gated on `style.Radius.HasRounding`, but a **per-edge** border paints
SQUARE corners (`VisualTreeRenderer` lines ~296–316 fill the background and each edge as plain
rectangles). So the element painted square while its inset shadow clipped round, carving the shadow
away from corners the element fills squarely.

`BoxStyle.EffectiveRadius` already encodes exactly this collapse
(`PaintedBorderThickness.IsUniform ? Radius : CornerRadius.Zero`) and its own doc-comment says
"Anything that must hug the painted box edge (the focus ring, outer clips) reads this, never the raw
`Radius`." The inset-shadow clip was an outer clip violating that stated rule. The child clip
(line ~137) and focus ring already read it. Fix = read it here too.

- Test: `tests/Darkraise.Tests/Win32UI/InsetShadowClipRadiusTests.cs`
- **RED evidence:** `PerEdgeBorder_InsetShadow_ClipsSquare_NotRounded` →
  `Assert.Empty() Failure: Collection was not empty` (a rounded clip was emitted for a per-edge border).
  The companion `UniformBorder_InsetShadow_StillClipsRounded` **passed before and after**, so the fix
  is pinned against over-correction.

### #3 — Menu.GetItemWidth constructs a DWriteTextMeasurer per call — FIXED (`a8fcc31`)

The brief understates this. `DWriteTextMeasurer` is **not** `IDisposable` and **never releases** its
`_formatCache` entries. A per-call instance therefore gets a private `IDWriteTextFormat` cache whose
COM objects leak permanently — one native text format per item per measure pass, not just COM churn.
(The same file's `ApplyEllipsisTrimming` comment shows the codebase's discipline here: "or leak one
native object per distinct trim-enabled format".)

`DWriteTextMeasurer.Instance` already existed. Fix = route through it.

**Text-measurement trap heeded:** the call is still `DWriteTextMeasurer.MeasureText(text,
Tokens.FontFamily, Tokens.FontSizeMd, 0)` — same API, same args, same `fontStyle: 0`. I did not move
to `ThemeRenderer`, so the bold/weight disagreement cannot bite. `MenuTests.Unbounded_ReportsSumOfItemWidths`
pins the resulting width and still passes.

- Test: `tests/Darkraise.Tests/Win32UI/MenuMeasurerReuseTests.cs` (upload-free seam:
  `DWriteTextMeasurer.ConstructedCountForTest`)
- **RED evidence:** `MeasureOverride_ConstructsNoAdditionalMeasurer` → `Assert.Equal() Failure: Values differ`
  (count grew — one measurer per item per pass).
- I also changed `MenuTests.cs:55` from `new DWriteTextMeasurer()` to `.Instance` so it mirrors the
  production path and the process-wide count stays deterministic; the new test shares
  `[Collection("ThemeManager")]` with `MenuTests` so construction cannot be raced.

### #1 / #2 — clip degradations — FIXED (`f1cd861`, `3832bfc`)

**The brief's premise that this might be a real constraint does not survive contact with the code.**
The in-code blocker comment claimed the fallback stood "until the `ID2D1PathGeometry` → `IntPtr`
conversion is plumbed", and `implementation-notes.md:255` called that extraction "more involved".
Both are false: `TryPushLayerWithMask` **35 lines below** already converts the render target with
`ComInterfaceMarshaller<ID2D1RenderTarget>.ConvertToUnmanaged`, and `implementation-notes.md` item 2
in the *same file* calls that marshaller pattern "the canonical .NET 8+ approach". `ID2D1PathGeometry`
is a `[GeneratedComInterface]` like the render target; the identical call converts it.

Fixed both:
- `SetClipPath` pushes a real geometry mask (bounding box retained only if `PushLayer` fails).
- Non-uniform `CornerRadius` traces `IPathBuilder.AddRoundedRect` — the per-corner figure the matching
  **fill** already used — so clip and fill agree corner for corner. Square `SetClip` retained as fallback.
- Uniform radius still clamps to `min(w,h)/2` before D2D (per-axis clamp note in the brief); unchanged.
- Ownership: the acquired reference is owned by the clip-stack entry and released when popped, matching
  the uniform rounded-rect geometry's existing lifetime. I verified `RestoreState` unwinds via
  `ResetClip()` (which pops the layer **and** releases the geometry), and that `SuspendClips`/`ResumeClips`
  keep exactly one owning reference — so the two live callers, which use `SaveState`/`RestoreState`
  rather than `ResetClip`, do not leak.

**Gradient half of #2 also fixed** (`3832bfc`): `FillRoundedRectGradient` took a `CornerRadius` but
painted every corner at `radius.TopLeft`. D2D's rounded-rect primitive carries one radius pair, so
asymmetric corners now come from the clip: mask to the per-corner figure, fill square. This *composes
on* the #1 fix — it would have been a no-op before.

- Tests: `tests/Darkraise.Tests/Win32UI/D2DClipGeometryTests.cs` + harness `D2DOffscreenHarness.cs`
- **These assert real rasterized pixels** from a live software D2D DC render target bound to a DIB
  section (HWND-free, so parallel-suite safe). A recorded-call assertion literally cannot see this
  defect — `RecordingDrawingContext.SetClipPath` is an empty method.
- **RED evidence:**
  - `SetClipRoundedRect_NonUniformRadius_ClipsTheRoundedCorner` → "top-left is rounded by 24px, so (1,1)
    must be clipped away" (pixel painted; degraded to square).
  - `SetClipPath_ClipsToTheGeometry_NotItsBoundingBox` → "(1,1) lies outside the inscribed ellipse"
    (pixel painted; degraded to bbox).
  - `FillRoundedRectGradient_HonoursPerCornerRadii` → "top-right radius is 0, so (62,1) must stay square
    and paint" (wrongly rounded by `TopLeft`).
  - **Not vacuous:** `SetClipRoundedRect_UniformRadius_ClipsEveryCorner` **passed before the fix**,
    proving the harness genuinely observes clipping rather than reporting transparent everywhere.

**Bonus — two latent live bugs fixed as a side effect.** The only `SetClipPath` callers in Win32UI are
`MenuPopup.cs:427` and `ProgressBar.cs:106/120`. Both built a rounded path and were silently getting a
box. MenuPopup's own comment reads "Clip to rounded interior to prevent item highlights from bleeding
outside border" — the degradation defeated exactly what the comment promised. ProgressBar's fill escaped
the track's rounded ends. Both are now correct. (`implementation-notes.md:255` also claimed the callers
were "`SegmentedControl` and `ProgressBar`"; `SegmentedControl` no longer calls it — that too was stale.)

### #19 — DataGrid selection outlines clipped square — FIXED (`0d4d3ed`, `741dddd`)

Correct, and correctly gated on #1/#2. The data area's **bottom** corners coincide with the grid's
rounded frame, but its top edge sits under the header, mid-frame. The needed clip is therefore
`CornerRadius(0, 0, r, r)` — **non-uniform**, i.e. inexpressible until #2 was fixed.

That dependency was not theoretical: `DataGrid.cs:230-236` carried a comment saying "Uniform radius
only — the Direct2D backend falls back to a plain rect for asymmetric corners, so a bottom-only clip
would not round at all." That was a **workaround for #2**, and is now stale; I corrected it.

- Test: `tests/Darkraise.Tests/Win32UI/DataGridSelectionOutlineClipTests.cs`
- **RED evidence:** both tests → `Assert.Single() Failure: The collection was empty` (no rounded clip
  emitted at all — only the square one).
- I extended `RecordingDrawingContext.RecordedRect` with a `Corners` field, because it previously
  recorded only `radius.TopLeft` and so could not distinguish a bottom-only clip from a uniform one.

### #45 — ImageView re-uploads the full bitmap every paint — FIXED (`8229cb2`)

Real: `DrawImageData` created and released a D2D bitmap per call, and `ImageView.OnPaintContent` calls
it per frame while panning/zooming.

**The brief is wrong on one detail:** it says to key the cache "on the `ImageData` identity". **There
is no `ImageData` type in `Darkraise.Win32UI`** — `rg` finds zero occurrences outside the method name
`DrawImageData`. The only `ImageData` in the repo is `src/Darkraise/Automation/Screen/ImageData.cs`, a
different assembly that Win32UI neither references nor uses here. The actual data is `byte[] _pixels`
in `ImageView`, arriving as `ReadOnlySpan<byte>`. The brief's *intent* is sound; the type name is not.

A `ReadOnlySpan<byte>` has **no identity a cache can key on** (and a `byte[]`'s address is not stable
under a compacting GC, so pointer-keying would be unsound). So `DrawImageData` now takes `byte[]` and
the cache keys on the array **reference**. Width/height are part of the key since a cached bitmap's
dimensions are baked in.

**Invalidation + device loss (the brief's explicit concern):**
- *Image changes:* `ImageView.SetImage`/`BuildAlpha`/`ClearImage` swap the array wholesale, so identity
  changes and the entry is replaced (old bitmap released first).
- *Device loss:* verified by reading `Window.cs:944-948` — `_d2dContext?.Dispose()` runs **before** the
  context is recreated, and `Dispose()` now calls `ReleaseImageCache()` alongside the existing brush /
  stroke / clip-geometry releases. The bitmap cannot outlive its render target.
- *Leak bound:* the cache is **one entry**, not a dictionary. A dictionary keyed on array references
  would grow unbounded as images are swapped — precisely the "leak worse than the re-upload" the brief
  warns about. One slot serves the pan/zoom case at a 100% hit rate, and a miss costs exactly what the
  old code cost on *every* call, so it is never worse than the baseline.

- Test: `tests/Darkraise.Tests/Win32UI/D2DImageCacheTests.cs` — asserts **upload counts** through a live
  D2D context via the `ImageUploadsForTest` seam, plus one test that the cached bitmap still rasterizes
  real pixels (so "cached" cannot mean "silently stopped drawing"). No timing assertions.
- **RED evidence:** the signature change means the pre-fix code cannot compile against the test, so I
  proved RED by disabling **only** the cache-hit lookup (`if (false && ReferenceEquals(...))`), isolating
  the caching behaviour exactly:
  - `RepeatedDraws_OfSameBuffer_UploadOnce` → **Expected: 1, Actual: 5** (five blits, five uploads — the
    defect verbatim).
  - `DrawingADifferentBuffer_ReUploads` → **Expected: 2, Actual: 3**.
  - The lookup was restored immediately; final state is GREEN.

## 3. NAMED deferrals

Everything consciously left undone, individually named. Nothing here is deferred only in a commit message.

1. **`ControlRasterizerTests` is vacuous in this suite — NOT fixed.** `ControlRasterizer.Render` returns
   `null` in the test host, so both its assertions no-op via the `if (result is null) return;` early-out.
   Root cause (established, not guessed): `D2DFactoryManager.D2DFactory` **throws**
   `InvalidOperationException` when uninitialised, whereas `DWriteFactory` lazily self-initialises;
   `ControlRasterizer` catches everything and returns null. Nothing calls `D2DFactoryManager.Initialize()`
   in the test process. This is a **test-harness gap, not a product bug** — the real app initialises D2D
   at startup. Out of scope; my own harness calls `Initialize()` explicitly and `Assert`s each HRESULT,
   so my tests fail loudly rather than skipping. Worth a ticket: `AppIcon`/`TrayIcon` depend on
   `ControlRasterizer` and have no effective coverage.
2. **`IDrawingContext.DrawImageData` public API narrowed** from `ReadOnlySpan<byte>` to `byte[]`.
   Deliberate (identity is required for the cache; the span bought nothing — no caller slices). Blast
   radius is small: default interface method, only `Direct2DDrawingContext` overrides it, only `ImageView`
   calls it. Full solution builds clean. Naming it because it is a public API change.
3. **Image cache is single-entry.** Two `ImageView`s in one window alternating buffers would thrash
   (each miss = the old cost, never worse). Chosen over a dictionary to keep the leak bound at one bitmap.
   Revisit only if a real multi-image consumer appears.
4. **In-place mutation of an already-drawn pixel array will not refresh.** Inherent to keying on identity.
   Documented on both `IDrawingContext.DrawImageData` and the D2D override. `ImageView` never mutates in
   place (it swaps arrays), so no current caller is affected.
5. **`FillRoundedRectBackdropBlur` fallback paths still use `radius.TopLeft`** (`Direct2DDrawingContext`
   ~1051–1172). Not fixed — out of the named scope, and these are degraded fallbacks already.
6. **`FillFallback`'s stripe approximation uses `radius.TopLeft`** (~line 314). Left as-is: it is now
   reachable only with a uniform-or-zero radius (my non-uniform branch runs first), so it is benign today.
7. **Asymmetric per-corner OUTER shadows still fall back to the max corner radius**
   (`VisualTreeRenderer` ~218–220; documented at `implementation-notes.md:256`). Still true, still
   documented, not touched — distinct from #6, which is the INSET clip.
8. **`Button.cs:268` and `Calendar.cs:777` still spell partial rounding with `0` literals** and carry
   4 of the 400 DRUI020 warnings. They could now use a named `CornerRadius` factory. Not done: it would
   lower the DRUI020 count and require moving the pin, which is out of scope for this task.
9. **`ImageView.PixelPerfect` is inert** — its own summary says "(currently informational)". Noticed
   while working in the file; not in scope, not addressed.
10. **No live on-screen verification.** All D2D evidence is offscreen software rasterisation. The
    geometry-mask path is exercised for real (`PushLayer` + `PopLayer` on a real device), but I did not
    run the demo app or eyeball a real HWND. A human feel-pass on MenuPopup corners, ProgressBar ends,
    and DataGrid bottom corners is still worth doing.
11. **`ControlRasterizer` duplicates the offscreen setup my test harness now also has.** I did not
    refactor them to share code — the harness lives in the test project and `ControlRasterizer` is
    product code; merging them was not worth the coupling.

## 4. Where the brief was wrong

1. **#45's "`ImageData` identity" names a type that does not exist in `Darkraise.Win32UI`.** Zero
   occurrences; the only `ImageData` is in `Darkraise.Automation.Screen`, an unrelated assembly. The real
   identity is the `byte[]` pixel buffer. Intent honoured, type name corrected. (Evidence: §2 #45.)
2. **#1/#2's framing as possibly-a-real-constraint is disproved by the code.** The "not plumbed" blocker
   was contradicted 35 lines below in the same file, and by `implementation-notes.md` item 2 in the same
   document that called it "more involved". Both were fixed, not documented. (Evidence: §2 #1/#2.)
3. **#3 is worse than described.** Not merely per-call COM allocation: an unbounded, permanent COM leak,
   because `DWriteTextMeasurer` never releases its format cache and is not disposable. (Evidence: §2 #3.)
4. **The brief's own warnings both fired, and were both right.**
   - *"The build's printed error list can silently omit CS1061-class errors — trust the test RUN."*
     Exactly this happened: a build I read as clean was in fact `Build FAILED` with
     `CS1061: 'int?' does not contain a definition for 'Bottom'`, while still emitting all 800 DRUI020
     warnings — so a DRUI020 count I took from it was worthless. Cause: `Control.CornerRadius` is an
     `int?` property that **shadows the `CornerRadius` type** inside control classes (which is why the
     original code wrote `new CornerRadius(...)`). Fixed by qualifying `Graphics.CornerRadius.Bottom(...)`.
     **Every count in §1 is from a build I explicitly verified printed `Build succeeded` with 0 errors.**
   - *"DRUI020 baseline is 400 and must not increase."* My first #19 fix wrote
     `new CornerRadius(0, 0, innerRadius, innerRadius)`, and the two `0` literals tripped the
     "Hardcoded radius literal" rule at `DataGrid.Editing.cs(203,30)` and `(203,33)` → 402. Rather than
     move the pin, I added `CornerRadius.Bottom(float)` in `Graphics/` — which is both the better API
     (it states intent) and legitimately outside the rule's `Controls/Builder` scope, i.e. the
     "§3.6 named rule" escape the diagnostic itself recommends. Back to exactly 400.

## 5. Commits (local only — `78e2853..88cc17a`)

| Commit | Subject |
| --- | --- |
| `928a57d` | `fix(win32ui): clip inset shadow to painted radius` (#6) |
| `a8fcc31` | `perf(win32ui): measure menu item widths via shared measurer` (#3) |
| `f1cd861` | `fix(win32ui): clip to real geometry, not bounding box` (#1, #2 clip) |
| `0d4d3ed` | `fix(win32ui): round DataGrid selection outline clip` (#19) |
| `8229cb2` | `perf(win32ui): cache the uploaded image bitmap` (#45) |
| `3832bfc` | `fix(win32ui): honour per-corner radii in gradient fills` (#2 fills) |
| `741dddd` | `refactor(win32ui): name the bottom-only corner radius` (#19 follow-up, DRUI020 back to 400) |
| `88cc17a` | `docs(win32ui): retire the resolved clip limitations` (stale docs for #1/#2/#6) |

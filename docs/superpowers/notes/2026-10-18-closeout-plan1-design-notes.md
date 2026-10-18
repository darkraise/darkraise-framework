# Closeout plan 1 (Part D): design notes for the plan writer

Draft input for `docs/superpowers/plans/2026-10-18-closeout-analysis-worker.md`, which is not yet written. Spec: `docs/superpowers/specs/2026-10-18-framework-closeout-design.md` section 8 (revision 2). Register: `docs/superpowers/registers/2026-10-18-framework-closeout.md` row 1. Execution strategy is sequential (spec header).

## Step 1 of spec section 8 is already measured (2026-10-18)

`tools/test.sh --project editor BinningATwoMegapixelFrame` (Release, the test alone): best of nine **4.47 ms** (log `.superpowers/run/test-editor-20261018-194340.log`). It matches the 4.15 ms recorded at a1d8793d and Task 70's 4.18 ms. So the 63 to 76 ms failures were contention from parallel Canvas test classes, not a regression; no regression row is needed. This machine is not the reference machine and misses 2 ms in isolation.

## Proposed spec amendment (fold into the spec as revision 3 before planning)

Spec 8 step 2 says "the pump copies the surviving frame's pixels ... The render lane's cost becomes the copy". The code shows a better point: the canvas decides per frame whether a frame is shown (`CanvasControl.ApplyFrame`: a frame withheld by the compare capture, or a superseded spec's frame failing `UploadRegion`, drops its measurement; a frame before the first bitmap publishes). So:

- The render lane stops measuring entirely: `ViewportFramePump.OnFrameAvailable` no longer calls `Analyse`.
- `uiApply` becomes `Func<IFramePayload, RectI, bool>`: it returns whether the frame is now the shown picture. That is true exactly where `ApplyFrame` calls `PublishAnalysis` today, and false where it calls `DropAnalysis`. The legacy `Action<IFramePayload, RectI>` constructor maps to true.
- In `Drain` (UI thread), after `uiApply` returns true and while the payload is still owned, the pump copies the payload's pixels into an `ArrayPool<byte>.Shared` buffer when `FrameAnalyzer.Wants(Analysis, payload.IsPreviewQuality)`. It stores the job in a latest-wins slot (a newer job replaces an unstarted one and returns its buffer) and posts one run through `analyseOn`, the same `_dispatchPending` pattern as frames.
- The run rents a result (existing `Rent`), analyses, returns the buffer in `finally`, and posts delivery through `_post` to a new `Action<FrameAnalysisResult> uiAnalysis`. Delivery drops (recycles) a result whose job sequence is older than the last delivered one, and any result after `Dispose`. A measurement exception is caught and dropped (the next frame measures again), so the worker thread cannot crash the process.
- `analyseOn` defaults to a new `FrameAnalysisWorker` (one per pump, created lazily): a background `Thread` named "Darkraise frame analysis" draining a `BlockingCollection<Action>`. `Dispose` calls `CompleteAdding` and joins with a timeout; the pump returns the pending job's buffer.
- The UI-thread copy is the new cost (about 8 MB at 2 MP); the second timing test pins it.

## Consumers that change

- `CanvasControl` (`src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs`): `ApplyFrame` returns bool; `PublishAnalysis` becomes the `uiAnalysis` callback. Its existing guard that recycles a result arriving after the request was dropped stays. Both pump constructions (around lines 2104 and 2110) pass `ApplyFrame`, `PublishAnalysis`, `_post` and an internal `AnalyseOnForTest` property (default null, meaning the worker), so tests stay deterministic.
- Tests to update:
  - `tests/Darkraise.Imaging.Editor.Tests/Canvas/FrameAnalysisDeliveryTests.cs` (pump section rewritten to the new API).
  - The `HeldMeasurement` race tests become worker-ordering tests: an older result arriving after a newer one is dropped.
  - The canvas rigs set `AnalyseOnForTest` and drain the posted queue to empty: `Canvas/CanvasCompareCaptureTests.cs`, `Canvas/ClippingDisplayTests.cs` and `Panels/HistogramPanelViewTests.cs` (which builds its canvas with `Posted.Enqueue` and dequeues once at lines 106 and 122).
  - `DevelopCompareWiringTests.Present` invokes `ApplyFrame` by reflection with three arguments; it must pass two.
- Tests the spec asks for: a slow analyser does not delay frame delivery; a newer job supersedes a queued one; dispose mid-analysis returns every buffer and result; no result is delivered twice.

## Timing-test gating (spec 8 step 3)

- `HardwareFingerprint` and `ReferenceFingerprint` live in `tests/Darkraise.Imaging.Benchmarks` (`HardwareFingerprint.cs`, `BenchmarkTargets.cs`), namespace `Darkraise.Imaging.Benchmarks`.
- **darkfoto uses `HardwareFingerprint.Current()`** in `darkfoto/tests/Darkfoto.Benchmarks/DfverifyProgram.cs` and `Spikes/SpikeApplication.cs`, so moving the type to another namespace breaks darkfoto's build. Option to decide while planning: move it to `Darkraise.Imaging.Testing` and keep it reachable as `Darkraise.Imaging.Benchmarks.HardwareFingerprint` (darkfoto needs a using change, a cross-repo edit to hand to a darkfoto session). Simpler: leave both types where they are and add a portable `ReferenceMachine` check in `Darkraise.Imaging.Testing` that does not depend on them. The editor tests reach `Darkraise.Imaging.Testing` through `Darkraise.Imaging.Editor.Testing`.
- Portability: drop the kernel32 `GlobalMemoryStatusEx` import for `GC.GetGCMemoryInfo().TotalAvailableMemoryBytes`; `X86Base.CpuId` already has its `X86Base.IsSupported` guard.
- The reference fingerprint is `{ "cpuBrandRegex": "Ryzen 7 5800X|Core.* i7-12700", "minRamBytes": 34359738368, "minOsBuild": 22631 }` in `tests/Darkraise.Imaging.Benchmarks/targets/imaging-benchmarks.json`. `ImagingBenchmarks.TargetsPath` loads it. A test in `tests/Darkraise.Win32UI.Tests/Imaging/Benchmarks/BenchmarkTargetsTests.cs` pins the constant equal to the file's.
- Move the two timing tests out of `FrameAnalysisTests` into a class in a `DisableParallelization` collection. The 2 ms test skips unless on the reference machine. The copy-cost test keeps the Debug skip, `Category=Timing` and no hardware gate, with a budget of 4x the implementer's measured best-of-nine rounded up to whole ms, recorded in the test's summary.
- Last task: register row 1 to done; editor-redesign row 69, ER-P-T29-b and ER-P-T70-gate closed with the measurement and the commit.

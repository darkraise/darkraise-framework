# Incremental Win32UI rendering, 13 December 2026

The largest change was typing in a 10 MB editor. Median frame time fell from 15.741 to 3.044 ms on default Direct2D and from 16.666 to 1.351 ms on forced software. The median cost of the edit action itself fell below 0.025 ms in both modes. These figures are relative to the [first renderer pass](2026-12-13-renderer-performance.md) at `d4f930c31`, measured again with identical instrumentation.

## Real windows

Each entry shows the earlier build → updated build in milliseconds. Each reported value is the median of three independent run statistics. The change column compares median frame durations. Negative values mean less time spent. Tail values use nearest rank within each run.

| Mode | Scene | Frame median | Change | Frame p95 | Frame p99 | Action median |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| Default | cards-50 | 2.983 → 2.952 | -1% | 4.519 → 4.312 | 6.035 → 6.015 | 0.715 → 0.668 |
| Default | list-scroll | 3.070 → 3.057 | 0% | 3.736 → 4.056 | 5.196 → 5.299 | 0.008 → 0.008 |
| Default | animation | 2.958 → 2.937 | -1% | 4.166 → 3.747 | 9.878 → 5.347 | 0.109 → 0.114 |
| Default | code-edit-10mb | 15.741 → 3.044 | -81% | 19.182 → 3.893 | 22.088 → 5.106 | 12.872 → 0.023 |
| Default | grid-sort-100k | 1.124 → 1.084 | -4% | 1.492 → 1.554 | 1.704 → 2.590 | 15.237 → 15.218 |
| Software | cards-50 | 2.929 → 2.784 | -5% | 4.024 → 3.757 | 5.569 → 4.980 | 0.726 → 0.710 |
| Software | list-scroll | 2.674 → 2.229 | -17% | 3.903 → 3.832 | 4.197 → 4.986 | 0.007 → 0.007 |
| Software | animation | 4.378 → 3.349 | -24% | 6.033 → 4.361 | 13.003 → 5.044 | 0.117 → 0.119 |
| Software | code-edit-10mb | 16.666 → 1.351 | -92% | 19.810 → 2.521 | 22.371 → 3.607 | 14.099 → 0.017 |
| Software | grid-sort-100k | 2.093 → 1.850 | -12% | 2.767 → 2.447 | 3.280 → 3.642 | 15.454 → 15.491 |

The median of the run-level p99 frame times was under 8.33 ms for all ten updated combinations. Individual runs vary. Grid sort still took about 15 ms of action time. The render timings alone cannot establish a sustained frame rate or input latency. Default scrolling p95 increased and both scrolling and grid had higher frame p99s in both modes. Animation p99 improved in both modes.

### Where the time went

| Mode | Scene | Paint median | EndDraw median | Action p99 |
| --- | --- | ---: | ---: | ---: |
| Default | cards-50 | 0.960 → 0.744 | 1.434 → 1.687 | 1.534 → 1.443 |
| Default | list-scroll | 1.586 → 1.160 | 1.455 → 1.926 | 0.026 → 0.049 |
| Default | animation | 1.147 → 0.155 | 1.798 → 2.789 | 0.456 → 0.355 |
| Default | code-edit-10mb | 15.040 → 0.295 | 0.624 → 2.762 | 22.767 → 0.085 |
| Default | grid-sort-100k | 0.786 → 0.737 | 0.325 → 0.339 | 23.419 → 26.194 |
| Software | cards-50 | 1.412 → 0.959 | 0.847 → 1.248 | 1.323 → 1.290 |
| Software | list-scroll | 1.824 → 1.201 | 0.778 → 1.037 | 0.041 → 0.032 |
| Software | animation | 1.210 → 0.165 | 3.149 → 3.161 | 0.368 → 0.475 |
| Software | code-edit-10mb | 15.167 → 0.217 | 1.469 → 1.070 | 23.042 → 0.175 |
| Software | grid-sort-100k | 0.911 → 0.816 | 1.148 → 1.022 | 25.273 → 28.928 |

Default cards, scrolling and animation saw large reductions in paint work and longer EndDraw calls. The median frame time stayed near 3 ms. The targets below 2 ms for cards and below 1.5 ms for scrolling and animation remain open. The editor met its sub-5 ms median target on both modes. The renderer retained the existing presentation options and device-loss behavior.

These are UI-thread wall times. [FrameTimings](../../../src/Darkraise.Win32UI/Diagnostics/FrameTimings.cs) records paint up to EndDraw, which includes a command flush. [SceneReport](../../../tests/Darkraise.Win32UI.Scenes/SceneReport.cs) sums layout, record, paint and EndDraw **per frame** before calculating percentiles. Action time can overlap layout. Separately summarized columns do not necessarily add up. Default mode allows hardware acceleration and fallback. The runner does not identify the adapter or measure GPU execution.

## Shared changes and tradeoffs

- The editor updates same-line text and token data in place. It builds a normalized string on demand, so hosts reading the entire document on every edit will still pay that cost. Bracket depths propagate until the cached depth and token state agree. Widest-line shrinkage can require a rescan. Wrapped, folded and annotated rows keep their full rebuild path where needed. Highlighting stores matches in the viewport's line range and still checks for a second occurrence outside it when necessary.
- Stack layout uses local or pooled measurement buffers. The renderer checks unclipped rows for actual visible overflow before creating transforms or layers. It retains vector geometry for repeated ellipses and progress clips with a 64-entry limit per drawing context. A spinner arc starts at a new angle on every frame, so it is built per draw and never retained. Text admission remembers a rolling set of fingerprints, so labels no longer evict unrelated candidates that share a bucket. The actual layout key still compares text, format and box.
- Windows can supply two disjoint update rectangles. When their combined area is at most one third of their bounding rectangle, both can render under separate physical clips in a single BeginDraw/EndDraw pair. This requires valid retained content, no pending whole-window repaint, no previous backdrop blur and a matching system update region. Complex updates outside these conditions keep the conventional paint path. The extra traversal can paint a spanning control twice, once per clip.
- This pass keeps existing public APIs. It reuses vector resources and retained pixels. It does not cache arbitrary control output, virtualize control lifetimes or make arbitrary animation subtrees transform-only.

## Verification on screen

A separate visible-window check changed two fixed-width labels at opposite ends of a row. Each edit went through ordinary invalidation and produced one partial frame. In both modes and both builds, each end changed 35 pixels and reverted exactly on the next edit. The earlier build painted the middle label once per edit. The updated build skipped it on all eight edits. The probe read only the test row after DwmFlush. It saved numeric counts. A retained software surface also matched a full repaint byte for byte at 100% and 150% scale.

## Offscreen comparisons

Three alternating pairs of .NET Release JIT processes measured 200 iterations per workload after 30 warmups. Managed bytes refer to the calling thread and exclude native resources. These measurements are separate from live presentation.

| Workload | Median ms | Change | p95 ms | p99 ms | Managed bytes per iteration |
| --- | ---: | ---: | ---: | ---: | ---: |
| mixed-software | 5.61080 → 5.46400 | -3% | 8.044 → 6.987 | 9.474 → 9.375 | 52,610 → 319 |
| sparse-traversal | 0.02710 → 0.03125 | 15% | 0.030 → 0.037 | 0.033 → 0.039 | 0 → 0 |
| text-software | 2.92685 → 1.17985 | -60% | 5.788 → 1.636 | 9.074 → 2.236 | 0 → 0 |
| edit-and-draw | 14.84445 → 7.72550 | -48% | 26.270 → 12.828 | 35.387 → 17.654 | 4,326,703 → 6,377 |
| mixed-motion | 8.95815 → 9.04485 | 1% | 12.781 → 15.280 | 21.400 → 20.973 | 48,418 → 2,003 |

- The mixed software viewport contains a root and 1,000 clipped panels of four controls each. Only 32 panels fit the viewport. The tree has 5,001 controls. It missed the 4 ms target. Managed allocations fell by over 99%.
- The small dirty-region traversal still allocates zero bytes. The median went up by about 4 microseconds. This measures traversal with a measuring context.
- Repainting 240 labels met the 3 ms text target.
- The edit-and-draw loop types into an 80,000-line document and draws the viewport to a software target. Its contents and timings differ from the live 10 MB scene.
- The moving spinner over 32 mixed panels reduced allocations by 96%. The median was essentially flat and p95 worsened. This workload draws the full surface each time.

## How to repeat

Use the [first report's build commands](2026-12-13-renderer-performance.md#reproduction-and-provenance). For the earlier build at `d4f930c31` apply only the updated scene reporting code and the [expanded offscreen workload fixture](../../../tests/Darkraise.Win32UI.Tests/RendererWorkloadTests.cs). Use the same runner for both revisions. Use this sequence for the comparison.

1. Run the explicit `ReportRendererWorkloads` test alone for offscreen data.
2. Publish the scenes runner for Release win-x64 NativeAOT. Keep the desktop clear for foreground runs. The host parks the pointer.
3. Start a fresh runner process for each value of `DRUI_SOFTWARE_RENDER`, first `0`, then `1`. Set `DRUI_PARTIAL_REPAINT=1`, `DRUI_PAINT_CULLING=1`, `DRUI_OUTLINE_DIRTY=0`. Run `win32ui-scenes.exe --frames 200 --machine local --commit <label> --json <unique-path>`. Use a separate file per launch.
4. Alternate builds in three pairs, earlier/updated, updated/earlier, earlier/updated. Validate all scene samples, counts, client size, visibility and DPI before comparing. Compare runs made with these options. The previous report used shorter default runs for the grid and editor.

All 12 NativeAOT launches returned zero. The 60 scene records each have 30 warmup and 200 measured frames. The desktop observer recorded a visible, foreground, unobstructed window at 96 DPI. Client size was 960 × 640 at scale 1. Local evidence is under `artifacts/win32ui-renderer-d4f930c31/` in `paired-{old,new}-{1,2,3}/`, `cpu-{old,new}-{1,2,3}.log` and `probe/display-*.log`. The shared historical baseline file was unchanged.

| Runner label | Executable SHA-256 |
| --- | --- |
| `d4f930c31+tail-report` | `6B5724C6224FF42FA3BEA794FF82E2E3BF0EC2F0111EC413B274D8A2757DEFBF` |
| `d4f930c31+incremental` | `B3E6887842709EA8B603F03FE2C4CB45E0CA299A5F9B86234E6011C92F022F23` |

## Regression checks

The Release build completed with no warnings or errors. CSharpier checked 18 C# files. The focused run passed 3,710 tests with four skips. The explicit benchmark and isolated late registration of Roboto passed separately. [IncrementalRenderTests](../../../tests/Darkraise.Win32UI.Tests/IncrementalRenderTests.cs) includes deferred text reads, width shrinkage, wrapping, multiline token state, occurrence allocation, layout buffer reuse, overflow, sparse painting, text layout reuse, and first-draw versus cached geometry pixels. A broader initial filter also selected clipboard automation. Its 15 ms contention case failed, including in isolation, matching the earlier December Release log. The 150 ms case passed.

The broader Release run excluding the automation namespace passed 14,985, skipped four and failed ten. The ten names and case parameters match the earlier renderer run. They cover five pre-move fixtures, four metadata cases and repository PNG parity. The suite remains red. Owner E2E, the historical pre-December settlement comparison and the branch integration gates remain separate.

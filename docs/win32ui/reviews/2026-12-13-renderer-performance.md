# Win32UI renderer measurements, 13 December 2026

The largest repeatable live gains were default Direct2D grid rendering and forced software card rendering. Software list scrolling and grid rendering also improved in alternating trials, with smaller or negligible gains in the first batch. The editor and animation results are inconclusive. Default Direct2D p90 frame time increased in both of those scenes in both batches.

## Shared rendering work

- Containers cache visible visual descendant counts, overlay candidates and whether any direct child paints on top. Changes in membership, visibility, visual attachment or paint order invalidate the affected summaries up the tree. The renderer still checks overlay scope and size at paint time. Traversal uses the list's value enumerator and skips unnecessary second passes.
- Both modes use the same drawing context implementation. It skips unchanged transforms, reuses up to 64 rounded masks per context, and keeps a separate reference for each active clip. Each context can now retain up to 384 DirectWrite layouts, up from 64. Frequent short strings qualify for reuse. A fingerprint only controls admission. Reuse requires a match on text, resolved format and layout box. The brush and position remain draw-time inputs.
- Animation ticks rent separate arrays for snapshots, including during reentry. Returning an array clears control references. The renderer still paints live controls. There is no new bitmap snapshot of a subtree and no change to the layout or dirty-region policy.

## Live windows

Each cell shows the earlier build → updated build in milliseconds. Each number is the median of three run-level statistics. The first two columns of measurements and the action column use medians. Frame change is relative to the earlier median. Lower is better.

| Mode | Scene | Paint | EndDraw | Frame median | Change | Frame p90 | Action |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Default | cards-50 | 1.716 → 0.926 | 0.658 → 1.404 | 2.997 → 2.967 | -1% | 3.892 → 3.637 | 0.659 → 0.713 |
| Default | list-scroll | 2.300 → 1.640 | 0.739 → 1.432 | 3.128 → 3.068 | -2% | 4.291 → 3.705 | 0.008 → 0.007 |
| Default | animation | 1.162 → 1.146 | 1.776 → 1.784 | 2.956 → 2.939 | -1% | 3.800 → 4.074 | 0.110 → 0.112 |
| Default | code-edit-10mb | 16.074 → 15.938 | 0.690 → 0.764 | 16.961 → 16.757 | -1% | 19.608 → 20.814 | 14.099 → 15.186 |
| Default | grid-sort-100k | 1.238 → 0.835 | 0.395 → 0.355 | 1.628 → 1.191 | -27% | 2.087 → 1.786 | 15.483 → 16.169 |
| Software | cards-50 | 2.404 → 1.494 | 1.079 → 0.943 | 4.163 → 3.105 | -25% | 5.355 → 4.407 | 0.812 → 0.757 |
| Software | list-scroll | 2.312 → 1.733 | 0.898 → 0.745 | 3.263 → 2.427 | -26% | 5.309 → 3.749 | 0.008 → 0.007 |
| Software | animation | 1.217 → 1.184 | 3.149 → 3.134 | 4.387 → 4.364 | -1% | 5.541 → 5.477 | 0.119 → 0.115 |
| Software | code-edit-10mb | 15.695 → 15.310 | 1.679 → 1.803 | 17.423 → 17.180 | -1% | 21.561 → 20.797 | 14.410 → 14.395 |
| Software | grid-sort-100k | 1.401 → 0.962 | 1.227 → 1.107 | 2.628 → 2.076 | -21% | 3.365 → 2.938 | 15.907 → 16.015 |

These are UI-thread wall times. [FrameTimings](../../../src/Darkraise.Win32UI/Diagnostics/FrameTimings.cs) measures paint up to the start of EndDraw. EndDraw includes the Direct2D flush. [SceneReport](../../../tests/Darkraise.Win32UI.Scenes/SceneReport.cs) sums layout, record, paint and EndDraw per frame before calculating percentiles. Separate column medians need not sum to the frame median. Input actions can overlap layout work. For example, the updated default grid still took 16.169 ms for its median sort action. Its 1.191 ms render time covers only the frame. The default renderer allows driver selection and fallback. The runner does not verify GPU use, measure GPU execution or measure input-to-display latency.

Default card and list paint fell 46% and 29% in these trials. Longer EndDraw calls absorbed most of the savings. In the editor, p90 rose from 19.608 to 20.814 ms in default mode. A 1% difference in the median is too small here to infer a general improvement.

### Sensitivity to run order

The table above alternated builds in three pairs, earlier/updated, updated/earlier, then earlier/updated. Each build ran default then software in separate processes. An initial batch ran the three earlier pairs of modes together before the three updated pairs. Its results illustrate the variation with time and system load.

| Mode | Scene | Initial frame median | Initial frame p90 |
| --- | --- | ---: | ---: |
| Default | cards-50 | 2.987 → 2.946 | 3.368 → 3.695 |
| Default | list-scroll | 3.069 → 3.050 | 3.335 → 3.604 |
| Default | animation | 2.968 → 2.946 | 3.228 → 3.716 |
| Default | code-edit-10mb | 15.341 → 16.302 | 15.970 → 18.627 |
| Default | grid-sort-100k | 1.480 → 1.066 | 1.598 → 1.317 |
| Software | cards-50 | 3.168 → 2.648 | 3.712 → 3.350 |
| Software | list-scroll | 2.349 → 2.314 | 2.990 → 3.386 |
| Software | animation | 4.013 → 4.373 | 4.372 → 5.220 |
| Software | code-edit-10mb | 15.903 → 17.416 | 16.370 → 20.464 |
| Software | grid-sort-100k | 2.076 → 2.086 | 2.320 → 2.442 |

All 24 NativeAOT launches returned zero. All 120 scene summaries had the expected frame counts. Each desktop log recorded a foreground, visible, unobstructed 960 × 640 client at 96 DPI. Each scene warmed up for 30 frames. Cards, scrolling and animation measured 200 frames each. Editor and grid measured 50 each. These trials used one Windows 10.0.26300.0 host with 30 logical processors. No percentile here establishes a frame budget for arbitrary compositions.

## Offscreen and traversal tests

Three alternating pairs of Release JIT processes used the same timed loops with 30 warmups and 200 samples per workload. The table shows medians of the three run-level values. Bytes are managed allocations on the calling thread per iteration. Native allocations and retained cache memory are outside that measurement.

| Workload | Median ms | p95 ms | Bytes per frame |
| --- | ---: | ---: | ---: |
| Mixed software drawing | 11.93445 → 6.86590 | 22.06220 → 13.45630 | 100,172 → 52,510 |
| Sparse traversal | 0.15675 → 0.07295 | 0.23030 → 0.08840 | 40,120 → 0 |
| Repeated software text | 10.07845 → 4.71650 | 14.86600 → 8.93280 | 80 → 0 |

[RendererWorkloadTests](../../../tests/Darkraise.Win32UI.Tests/RendererWorkloadTests.cs) uses a root with 1,000 clipped panels containing a multilingual label, button, checkbox and progress bar each. Only 32 panels fit the viewport. The sparse pass uses a 20 × 20 dirty rectangle and a measuring drawing context to isolate traversal. The text workload draws 240 labels. Positions are fixed to exclude layout cost. The two software workloads include offscreen drawing and exclude window presentation.

## Verification

- The Release build finished with zero errors and warnings. The focused run passed 1,858 tests and skipped three explicit tests. The renderer benchmark and isolated late font registration passed separately. Cached and first-draw text matched byte for byte at simulated scales 1, 1.25, 1.5 and 2. Other tests cover nested tree changes, top-layer ordering, clip eviction under an active layer, bounded layout reuse, scheduler allocations and rejection of an early-only event through WindowSceneHost.
- A live JIT probe warmed an unwrapped monospaced label, then alternated its text between `Value 25.1` and `Value 25.2` four times. After each normal repaint it read the visible 79 × 50 screen region following DwmFlush. Both builds in both modes showed one frame per edit and 36, 0, 36, 0 pixels different from the initial image. Label width and sibling bounds stayed fixed. No capture API forced a paint.
- The sandboxed full Release run passed 16,089, skipped 5 and failed 44. Failures included 32 automation cases, two system-font images and ten other imaging cases. The two font cases and four affected automation cases passed with normal Windows access. The broad rerun with normal access excluded the automation namespace to keep the desktop available. It passed 14,972, skipped 4 and failed 10. These ten cases match the December Release log by name and parameters, covering five pre-move file cases, four metadata cases and repository PNG parity. The complete suite remains red.
- Owner E2E is pending. This comparison starts from the December renderer and uses the same strict redraw rule on both sides. The earlier pre-December `c87cfdf6a` settlement comparison was unqualified at the time of this note; both sides were measured again under one runner on 2026-12-14, recorded in [the December proof](../../dforge/ui-ux/proofs/2026-12-13-win32ui-december.md) under Matched comparison.

## Reproduction and provenance

The earlier live binary used `acd8d8e26292a8197f0270f56921b2194351b6d6`. The following commit `e295e224d` changed only proof documents. The updated binary used that tree plus this renderer change and was labeled `e295e224d+renderer-0b1c59ad` before commit. SHA-256 hashes were checked before launch.

| Build | win32ui-scenes.exe SHA-256 |
| --- | --- |
| Earlier | `0D7DC9B5944E4E04CCA1D3DFA99D62DAF6AA9911C0EADAFB7438E5CC80F5A695` |
| Updated | `C47A19C6CA85901158566BBC4B75A54493B4D8AE06C10E556325F47D9F4C2EF3` |

From the repository root on Windows, build each revision separately. For the earlier offscreen build copy only the benchmark fixture, its construction helpers and reporting method from RendererWorkloadTests into the earlier tests project. The other tests use the new internal diagnostics. Run each live command with an unobstructed foreground desktop. The host parks the pointer. Use a separate output directory for each build and repetition.

```powershell
dotnet build tests/Darkraise.Win32UI.Tests -c Release --disable-build-servers -m:2
& tests/Darkraise.Win32UI.Tests/bin/Release/net10.0-windows/Darkraise.Win32UI.Tests.exe --filter 'FullyQualifiedName~ReportRendererWorkloads' --explicit on --output Detailed
$revision = git rev-parse HEAD
$out = "artifacts/renderer-$revision-$(New-Guid)"
dotnet publish tests/Darkraise.Win32UI.Scenes -c Release -r win-x64 --disable-build-servers -m:2 -o $out
$previous = $env:DRUI_SOFTWARE_RENDER
try {
    foreach ($mode in '0','1') {
        $env:DRUI_SOFTWARE_RENDER = $mode
        & "$out/win32ui-scenes.exe" --machine local --commit $revision --json "$out/$mode.json"
        if ($LASTEXITCODE) { throw "Scene run failed for mode $mode" }
    }
} finally {
    $env:DRUI_SOFTWARE_RENDER = $previous
}
```

Local logs are under `artifacts/win32ui-renderer-e295e224d/`. The initial batch uses `original/` and `updated/`. The alternating batch uses `paired-old-1/` through `paired-new-3/`. The offscreen logs use `cpu-{old,new}-{1,2,3}.log`. The screen probe and its numeric logs are under `presented/`. The shared scene baseline file was left unchanged.

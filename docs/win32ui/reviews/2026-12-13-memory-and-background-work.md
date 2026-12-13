# Win32UI memory and background processing, 13 December 2026

The baseline is [the incremental rendering pass](2026-12-13-incremental-rendering.md) at `d2a5e88b1`. These results describe one Windows x64 machine. The [large data guide](../large-data.md) describes the loading pattern. The dispatcher extension measured below, `UiDataPipeline.ProcessBatchesAsync`, is internal until a host needs it.

## Managed memory

Medians of three fresh Release processes per build. Each pair alternated which build ran first. MB means one million bytes. The allocation counter covers the calling thread. Live heap estimates use the difference in managed memory across forced collections with the objects still reachable. Neither measure includes GPU, native or process working-set memory.

| Workload | Allocated MB before → after | Reduction | Live MB before → after | Time in ms before → after |
| --- | ---: | ---: | ---: | ---: |
| 50,000 labels with first style and handle read | 35.20 → 24.40 | 31% | 35.15 → 24.38 | 20.57 → 12.45 |
| Plain text, 100,000 source lines | 26.80 → 8.24 | 69% | 22.59 → 8.22 | 26.78 → 24.12 |
| C# highlighting, same lines | 50.80 → 26.61 | 48% | 30.53 → 20.93 | 92.12 → 70.57 |
| 100 order snapshots of a sorted 100,000-row grid | 40.003 → 0.004 | 99.99% | — | 10.78 → 0.33 |
| Four warm numeric sorts of that grid | 4.80 → 1.60 | 67% | — | 70.05 → 60.53 |

The label measurement includes the array of references. Each label went from 704 to 488 bytes including its slot. Visual controls defer the native window wrapper and border overrides until needed. They share plain styles and keep custom styles private. Savings vary by control type. A control that needs all three objects saves less.

The editor input was already allocated and consisted of `var x = 42;` followed by LF 100,000 times, with a final empty line. The test loaded it and requested bracket depths. Plain runs of up to 256 characters share immutable tokens. Highlighting uses compact arrays and reuses unchanged-size token buffers on edits. Large pastes shift the cached suffix once per list. Line storage still grows with document size.

Grid snapshots now reference an immutable order or compute an identity index. An old snapshot can keep a prior sort array alive. The numeric key buffer is native memory, freed when the sort ends: nothing is pooled or kept between sorts, and the counter above does not include it (eight bytes per row for the length of the sort). Each sort still allocates a new index array. The sort test runs one sort first and excludes source creation. The last two rows report allocation only because retaining the returned results was unnecessary for the workload.

## Background processing

The 960 × 640 offscreen software test draws a tree with 1,000 clipped groups, each containing a label, button, checkbox and progress bar, plus the root. A synthetic producer streams 1,048,576 integers through 512 rounds of arithmetic per record. Each batch of 4,096 yields one label update and contributes to a checksum. All loaded runs returned 302121447. The harness drains at most one callback before a draw. This deliberate pacing means that completion time includes waiting for the UI.

The table reports medians of three process runs. Each process draws 256 warmup frames, then the four cases in order. Idle passes update the same label once per frame. Frame times include the UI callback and rendering.

| Load | Frames | Elapsed ms | Frame median ms | p95 ms | p99 ms |
| --- | ---: | ---: | ---: | ---: | ---: |
| Idle before | 256 | 1786.47 | 7.312 | 8.964 | 10.006 |
| 1 worker | 263 | 2089.02 | 7.806 | 9.005 | 10.19 |
| 4 workers | 257 | 2087.49 | 8.044 | 9.174 | 10.123 |
| Idle after | 256 | 1883.78 | 7.241 | 8.194 | 8.935 |

Four workers delivered the same overall throughput as one at this update rate. Relative to the first idle pass, the median frame rose by 0.49 ms with one worker and 0.73 ms with four. One process saw a four-worker p99 of 34.801 ms and an initial idle p99 of 25.707 ms. Scheduling and garbage collection can still cause stalls. Start with one worker for this workload and measure before increasing concurrency. The dispatcher extension bounds queued work per invocation. It cannot isolate the renderer from all CPU or memory pressure.

## Foreground windows

These runs compare ordinary scene rendering with no extra background job. Each value is the median of three independent run statistics, in milliseconds. Each fresh NativeAOT win-x64 process drew five 960 × 640 scenes at 100% scale, with 30 warmup frames and 200 measured frames per scene. The launch order was old/new, new/old, old/new. Each build ran in default Direct2D mode and with forced software rendering. Times cover the synchronous render frame, including presentation calls. Grid sorting is timed separately as an action. These measurements cannot guarantee input latency or a sustained display refresh rate.

| Mode | Scene | Frame median before → after | Change | Frame p95 | Frame p99 | Action median |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| Default | cards-50 | 2.975 → 3.003 | 1% | 3.366 → 3.316 | 3.702 → 3.705 | 0.604 → 0.559 |
| Default | list-scroll | 3.080 → 3.086 | 0% | 3.333 → 3.358 | 3.635 → 3.648 | 0.004 → 0.004 |
| Default | animation | 2.983 → 2.978 | 0% | 3.136 → 3.180 | 3.463 → 3.483 | 0.100 → 0.099 |
| Default | code-edit-10mb | 3.081 → 3.079 | 0% | 3.429 → 3.327 | 3.652 → 3.559 | 0.012 → 0.011 |
| Default | grid-sort-100k | 0.885 → 0.911 | 3% | 1.116 → 1.180 | 1.274 → 1.321 | 14.378 → 13.691 |
| Software | cards-50 | 2.306 → 2.129 | -8% | 2.825 → 2.373 | 3.204 → 2.682 | 0.596 → 0.557 |
| Software | list-scroll | 1.690 → 1.320 | -22% | 2.380 → 1.612 | 2.804 → 1.734 | 0.005 → 0.004 |
| Software | animation | 2.858 → 2.853 | 0% | 3.216 → 3.091 | 3.505 → 3.283 | 0.104 → 0.102 |
| Software | code-edit-10mb | 1.025 → 1.047 | 2% | 1.272 → 1.397 | 1.430 → 1.501 | 0.010 → 0.010 |
| Software | grid-sort-100k | 1.562 → 1.487 | -5% | 2.134 → 1.910 | 2.456 → 2.191 | 14.773 → 13.800 |

All 12 processes completed with the expected headers, binary hashes and sample counts. The observer saw each scene process in the foreground with no overlapping windows. Direct2D median frame differences were within 0.028 ms of the baseline across these scenes. Software scrolling and cards improved in this sample. Software editor median increased by 0.022 ms. Grid sort action time fell by 0.69 ms on Direct2D and 0.97 ms on software, but a local sort can still occupy most of a 60 Hz frame. Three pairs are insufficient to attribute small differences to any one change or guarantee equivalent performance on other machines.

## Reproduction

- Build `tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj` in Release. Run the test executable with `--filter FullyQualifiedName~ReportMemoryWorkloads --explicit on --output Detailed` in fresh processes. For the baseline, use the same measurement method against the earlier framework binaries.
- Repeat with `--filter FullyQualifiedName~ReportBackgroundRendering --explicit on --output Detailed` on the updated framework. The benchmark uses a manually drained dispatcher and software offscreen target. It exercises concurrent work in the same process. It does not model the entire Windows message queue.
- For live scenes use the [earlier runner settings](2026-12-13-incremental-rendering.md) and `--frames 200`. Keep the desktop unobstructed. SHA-256 of the baseline executable was `B3E6887842709EA8B603F03FE2C4CB45E0CA299A5F9B86234E6011C92F022F23`. The candidate was `C1CBF75375AD7A34B507E93A6B0B127CFB27C19D0837EB267F4B6305F414ED58`.

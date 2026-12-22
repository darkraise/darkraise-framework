# Win32UI December improvements

**Execution strategy:** sequential — inline execution
**Depth:** light — approach,intricate

## Decisions

- On 13 December the owner selected all four [register items](../registers/2026-12-13-win32ui-december.md), then chose “Approve all four but stabilize the benchmark before any other changes” and “Include annotated state boards for the affected controls”.
- **Benchmark prerequisite.** Only the benchmark investigation, its tests and the smallest evidence-backed fix for sample reliability may precede A1 and A2. Both must pass before changing theme initialization, placeholder contrast, grid sorting or label measurement, including their implementation tests and visual boards. If a live run is unavailable or the failure is unexplained, pause those changes and retain the evidence.
- Keep the work on the isolated branch based on `63f93b508`. Use the [UI profile](../ui-ux/profile.md). Preserve public APIs, rendering stack, existing settings and template defaults. Exclude new appearances, UI Automation, editor work, general virtualization and unrelated baseline repairs.

## Evidence

The December review measured `5572dfddb`. The Win32UI source, its tests and the fixed scenes were unchanged at the branch base. In the original checkout the source documents are `docs/win32ui/reviews/2026-12-13-framework-review.md` and `2026-12-13-measurements.md`.

| Observation | What it establishes |
|---|---|
| Two long cards runs missed FrameTimings at indices 57 and 44. A 20-frame run passed. | The short run does not cover the observed failures. The cause is unresolved. |
| Fresh Light displayed Light and captured Dark. | Reproduced in the isolated build. This checks capture, without claiming that a file was written. |
| Placeholder tokens tested against SurfaceSunken | In both Default and Flat, all 24 subtle pairs failed 4.5:1 and all 24 muted pairs passed. |
| 100,000 Price rows in the review | The warm Release JIT call made 3,850,148 getter calls and allocated 92,803,688 bytes on the thread. A separate typed-array experiment used 1,200,112 bytes and excluded callbacks. |
| One edit in 50 cards | Each headless pass called 900 label overrides. This count alone cannot tell how many native text layouts were created. |

The unchanged build passed 106 focused tests. The full Win32UI baseline had 16,001 passes, 14 failures and two skips. Keep the original log at `.dforge/suites/1797103864-594533.log` for comparison. Record new failures separately and avoid unrelated repairs.

## 1. Establish the benchmark before changing controls

### Diagnose the lost frame

The existing scene alternates one value in card 25 in a 50-card WrapPanel. Preserve its content, viewport, animation advance, visibility, invalidation and 300-second scene limit. The runner settles the scene, then steps, advances and paints. The host currently clears its last event immediately before requesting the redraw. A frame that fired earlier, an empty update region and a missed redraw are different hypotheses.

Trace one step from just before its mutation through the end of synchronous redraw. Distinguish settlement, warm-up and measured indices. Capture timing event count, frame numbers and phase, pending update rectangle, redraw return value, window visibility and minimized state, and the paint decision when observable. Use bounded opt-in diagnostics or a debugger for internal state. Keep the public-API-only scene project and report schema intact. Keep diagnostics outside the measured paths for qualifying runs.

Exercise the failing sequence with a deterministic test before choosing the fix. If the trace shows an early frame, correlate it to the active step and exclude settlement and prior steps. If it shows no paint, determine whether the edit produced damage and whether the window could draw. Correct the responsible layer only. If the problem is environmental, document and validate the preconditions and retain a useful failure message. Preserve the original invalidation policy. A missing result, duplicate event or gap must stay visible. Do not force whole-window invalidation, replay a step, copy a prior sample or insert a synthetic timing.

Extend `SceneRunnerTests` and host-level coverage for a valid single event, absent event, stale or skipped number, duplicate delivery within a step and an event outside its step. Cover both warm-up and measurement. Keep the existing measured-phase checks for positive Paint and Present, zero Record and consecutive FrameNumber. A failed scene has an error and no timing figures, exits nonzero and permits the next scene to report. Never include the settling paint in the measured population.

### Qualify a fixed candidate

Run on a dedicated interactive Windows desktop because the runner uses a visible window and moves the pointer. Publish one Release win-x64 NativeAOT build for the candidate and launch three fresh processes with `--scene cards-50`, the same machine label and commit, and a distinct JSON and console log for each attempt. Omit frame and warm-up overrides. Leave header-only mode off. Preserve unsuccessful attempts, keep the retained results file unchanged and reset the streak on any failure or binary change. Never discard an in-run failure as an outlier.

Check exit status, build, identity, scale, rendering mode, logical 960×640 client area, scene ID, 30 warm-ups, 200 measured frames and a successful report per process. The JSON header has physical pixels. Verify logical size through the host, accounting for scale. The summary aggregates frames, so verify continuity inside the runner and test it with injected faults. Save separate action, layout, paint and frame medians and p10–p90 spreads. Layout can overlap the action. Never add the two. These three runs supply the pre-change baseline and unlock the other work only when A1 and A2 pass.

## 2. Changes after qualification

### 2.1 Explicit theme startup

`ThemeManager.Initialize` sets the effective theme and leaves the previous mode in place. Match the mapping used by `SetTheme` without firing a startup notification or rebuilding twice. Keep `CaptureState` based on Mode so a saved System choice can keep following Windows. Preserve the default Dark argument and the on-disk settings schema.

Extend `ThemePersistenceTests` for Light after Dark, Dark after Light and explicit initialization after System. Extend `ThemeBootstrapTests` to compare configuration-only startup with startup without a saved section. Reopen a saved System section with opposing configuration and verify that System survives capture regardless of the OS color. Retain the existing silence and preset checks.

### 2.2 TextBox placeholder contrast

The field uses `ForegroundSubtle` in `TextBox.OnPaintContent`. Use the existing `ForegroundMuted` for the standard placeholder and revise the placeholder guidance in sections 3 and 10 of the [design system](../../win32ui/design-system.md). Leave disabled hints, tertiary metadata, field fill, selection, focus ring and entered text alone.

On the isolated build, initialize each built-in palette in both modes and set each preset. Compare the resolved opaque foreground and SurfaceSunken by linearizing sRGB and using (lighter luminance + 0.05) / (darker luminance + 0.05). In each preset the worst current pair was Light Sand at 2.27:1. The lowest muted pair was Light Neutral at 5.68:1. These are token results. Verify the color passed to drawing as well as the math in `ContrastFloorTests`. Include blurred empty, focused empty, retained-on-focus hint, filled, cleared, invalid and read-only examples. Inspect inline fields separately where backgrounds differ.

### 2.3 Built-in numeric grid sort

Specialize only `DataGridColumn.Number<T>` with its original key getter. Extract double keys once per sort and order a source-index array. Represent missing or incompatible rows separately from NaN. A double array, an int array and optional byte flags cost about 1.3 MB for the probe before overhead. Avoid pooling or retaining keys between sorts. Publish only a completed permutation.

Keep the public writable `SortKey` authoritative, including replacement and clearing. Preserve existing synchronous calls, notifications, edit cancellation, selection by source row, focus behavior, sort arrow and `SortsItems = false`. Keep text, dates, and custom keys on their existing paths. Reconcile with [R73 / P7](../specs/2026-12-06-framework-improvement-design.md) before implementation. This numeric case alone cannot close R73.

Extend `DataGridSortByTests` with a reference comparison for ascending, descending, reset and rapid repeated sorts. Include zero and one row, duplicates, infinities, NaN, null, wrong row types, changed prices, custom keys and a throwing getter. Check all row identities exactly once and preserve existing tie behavior without promising a new stable sort. Exercise the public SortBy entry point with a singleton whose getter throws if called. Require zero reads and normal success. For two or more rows, use a getter that always throws an ApplicationException. Compare with the original comparator path. Preserve the InvalidOperationException wrapper and original inner exception, previous display permutation, cancelled edit, requested direction and cleared peer indicators. Do not raise SortChanged on failure. Warm up outside the allocation counter. Alternate Name and Price as in the review with the unattached Release JIT grid and scene data, checking four ascending Price sorts. Report per-column times separately from mixed NativeAOT frame timing.

### 2.4 Local label measurement

For unwrapped labels reuse the last intrinsic text measurement when text, resolved family, size, weight, scale and measurement environment are equivalent. Resolve the actual fallback family and collection before a cache hit, or invalidate on an equivalent font-registration revision. Exercise late registration after a fallback measurement with the same requested family. The next measurement must match a fresh label using the newly registered face. Keep the existing last measured natural-size comparison distinct from a speculative measurement while processing a text change. Reapply insets, explicit dimensions and offered-width clamps. Keep wrap and custom measurement behavior conservative. Avoid a global cache or a new container invalidation system.

Count native text layout creation separately from calls to MeasureOverride. Measure the inner WrapPanel at width 960 and unrestricted height, cold and unchanged, then after changing the first value in card 25. Count DirectWrite creation within the measurement scope of each label using a test-only observer. Include synchronous work in the setter and exclude paint, reference-tree construction and unrelated text. Begin observation before the first measure of each label, including any measures during panel construction. Require at least one successful native text layout per distinct label identity across all 900 cold labels. Finish warming the panel at the target offer. Reset counts for the unchanged pass and again before setting the new value. Keep the same observer connected through the immediate and explicit remeasurements. Missing identities or no cold signal invalidate the probe. Compare all bounds with a freshly built uncached equivalent. Exercise font and DPI changes, constraints, wrapping, scrollbar appearance, removal, same-size edits and a change that moves siblings. Extend `LabelRelayoutTests` and `CardsSceneTests`. Record before/after medians and spread under matched conditions without promising a fixed millisecond gain.

## UI/UX contract

**UI/UX depth:** feature — existing Windows controls and startup behavior in both presets.

### UI

- **UI-1** — Default and Flat retain their existing typography, surfaces, preset identity and saved values. The field hint is the sole intended color change.
- **UI-2** — Standard TextBox placeholders use the existing muted foreground on the sunken field. Entered values, labels, focus and error cues stay distinct. Do not recolor unrelated subtle hints.

### UX

- **UX-1** — Explicit and persisted startup preserve the intended theme choice without new startup events.
- **UX-2** — Preserve the existing focus, type, clear and blur transitions, including the keep-visible-on-focus option.
- **UX-3** — Preserve the existing sorting, selection, keyboard, focus and edit lifecycle across sort and reset.
- **UX-4** — Repaint new content and reflow dependent geometry on edits, resize and metric changes without introducing clipping.

### Output promise

- **OP-1** — Use real components, the profile matrix and annotated boards below. Cover pointer and keyboard interactions, long unbroken text, RTL text, accents, emoji, empty fields and large values. There are no new network, busy or navigation states.
- **OP-2** — Enforce the numeric getter and allocation budgets independently of mixed scene frame time.
- **OP-3** — Establish reliable sampling first. After the label change compare matched runs with the original qualified results and verify native work directly.

### Annotated state boards

Produce the following local PNGs under `artifacts/win32ui-review/boards/` after qualification. Use separate sheets by preset and mode if necessary. Put state names, contract IDs, preset, effective mode, viewport and scale outside the captured controls. Capture the qualified baseline before changing controls. Show comparable before and after captures at the same scale. Keep captions distinct from application copy. Each board links through the proof report to the underlying capture, action and test evidence. A screenshot alone cannot establish a saved preference, allocation count or event sequence.

| Board | Required panels and annotations |
|---|---|
| `startup.png` | UI-1, UX-1. Explicit Light, explicit Dark, saved System. Pair the visible result with recorded captured mode. Compare Default and Flat. |
| `fields.png` | UI-2, UX-2. Empty at rest, hover, focused hidden and retained hints, filled, cleared, read-only, disabled and invalid. Label measured foreground, fill and ratio for visible standard hints. Include Light Sand and Light Neutral, and attach the complete 48-case table. |
| `grid.png` | UX-3, OP-2. Unsorted, ascending, descending, reset, selected row, focused cell, active edit and post-sort state. Mark source identity, arrow, and the linked warm Price measurements. |
| `cards.png` | UX-4, OP-3. Short and long value, same-size edit, reflow with moved siblings and a constrained case. Mark changed bounds and measurement counts. Use a separate visible control fixture when card 25 is offscreen. Leave the benchmark scroll position unchanged. |

## Acceptance

A1. [demo, confirmed] OP-3: Before other changes, three consecutive default NativeAOT cards-50 runs on the same candidate each pass 30 warm-ups and 200 measured frames at 960×640 logical pixels, with distinct retained reports and no missing or stale events.
A2. [test, neg, high] OP-3: Missing, duplicate, stale and discontinuous events fail the affected scene with its index and no timing figures. No failed step is retried or counted as a successful sample.
A3. [test, confirmed] UX-1: Explicit Light and Dark survive capture and reapplication, including after System. Saved System wins over configuration and silent startup emits no TokensChanged event.
A4. [test, high] UI-1: Default and Flat preserve preset identity, typography, surface recipes and the saved settings format. The default mode remains Dark.
A5. [test, confirmed] UI-2: The color used to paint a visible standard TextBox placeholder clears 4.5:1 against the actual field fill in all 12 palettes × 2 modes × 2 presets.
A6. [test, high] UX-2: Empty hints follow the existing focus option, disappear with entered text and return on clear or blur according to focus state. Value, selection and validation behavior remain unchanged.
A7. [test, confirmed] OP-2: Each of four warmed ascending Price SortBy calls on 100,000 deterministic rows reads at most 100,000 numeric keys and allocates fewer than 2,097,152 managed bytes on the calling thread.
A8. [test, high] UX-3: Ascending, descending, repeated and cleared sorts preserve source identities, comparator behavior, selection, edit cancellation, focus, arrows and notifications. Replaced or cleared custom keys and externally sorted items retain their existing behavior. A singleton does not read its key. A failing multirow getter retains the exception chain, edit and indicator state, previous order and absence of SortChanged described in section 2.3.
A9. [test, high] UX-4: Edited, resized and metric-changed labels match fresh geometry, including late font registration under the same family name, a sibling-moving edit, explicit constraints, wrapping and scrollbar transitions.
A10. [test, confirmed] OP-3: The cold observer records a successful DirectWrite layout for each of 900 distinct labels. After resetting counters, the 899 untouched labels create zero new DirectWrite text layouts in the warm same-offer single-edit probe. The edited result matches a fresh reference layout.
A11. [demo, confirmed] OP-1: Four annotated real-control boards and the walkthrough show the specified states, profile coverage and pointer and keyboard results, mapped to each contract ID. The final ui-proof check passes against the branch base.

## Riskiest assumption

The host can attribute one genuine paint to each mutation without changing the scene. **Unverified — the plan's first task verifies it.** Evidence for the uncertainty is the clear-before-redraw in `tests/Darkraise.Win32UI.Scenes/WindowSceneHost.cs:51`, the step order in `SceneRunner.cs:69` and the empty-region skip in `src/Darkraise.Win32UI/Controls/Window.cs:2882`. The failures at indices 44 and 57 do not select a cause. If the workload legitimately produces no paint for a step, stop and review the measurement contract before altering it.

## Completion evidence

Collect the successful benchmark reports, diagnostics from failed attempts, regression results, before/after timing and allocation comparisons, boards and a stamped UI proof report. Compare the complete Win32UI run with the original failure list. Run `bash <plugin-root>/scripts/ui-proof check --base 63f93b508 --spec docs/dforge/specs/2026-12-13-win32ui-december-design.md` before claiming implementation is complete. Keep generated evidence local.

## Critic findings

- High, A10. Added the 900-identity cold positive control so an inactive observer fails the probe.
- Medium, A9. Added late registration of a font with an unchanged family name to cache invalidation and geometry checks.
- Medium, A8. Pinned singleton getter count and multirow failure behavior to the existing public sort path.

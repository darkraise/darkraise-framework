## Verdict
verdict: fix b6e4e8c976f35d13
scores: coverage 11 / fidelity 16 / states 11 / deviations 12

# UI proof judgement: Image inspector (2026-12-09)

Inputs read: criteria `ui-ux-proof.md`; the report `docs/dforge/ui-ux/proofs/2026-12-09-image-inspector.md` (its own
contract); the profile `docs/dforge/ui-ux/profile.md`. Every cited path exists. Opened: image-inspector 1280x800 dark
fitted, grid, black, worst-case; 1280x800 light animated, empty; 800x600 dark fitted, no-readout; 800x600 light red,
alpha, worst-case; app 1280x800-dark-inspect, 800x600-light-inspect, 800x600-dark-failed; app-shell
1280x800-dark/inspect-animated, 800x600-light/inspect-zoomed, board-1280x800-dark; both manifest.tsv files. Tests read:
`tests/Darkraise.Win32UI.Tests/ImageInspectorTests.cs` in full; in the app repository `ImageInspectionTests.cs`,
`PreviewInfoTests.cs`, `PreviewPaneTests.cs` (the cited cases). Code checked: `ImageBackdrop` (Red, Green, Blue,
Custom exist), the `[ThemeExempt]` backdrop and grid colours, and the demo's `worst-case` capture state.

## Disputed items

- UX-9: the worst-case row promises 1 × 1, 16,384 × 1, 8,192 × 8,192, fully transparent, 300 frames, a 0 ms delay and
  the narrowest pane. The demo's `worst-case` state (`ImageInspectorDemos.cs`, `StripWidth = 8192`) sets only an
  8,192 × 1 strip, and the captures show exactly that ("8192 × 1", 8.1% and 2.2%). 16,384 × 1 is not shown anywhere.
  The report's claim that "1 × 1, 8,192 × 8,192, fully transparent, 300 frames and a 0 ms delay are in the demo's worst
  case and its tests" is false: the demo has none of them, and `ImageInspectorTests` has no 1 × 1, 8,192 × 8,192,
  fully transparent or 300-frame case (only the 0 ms delay, in `ADelayOfTenMillisecondsOrLess_ShowsForATenthOfASecond`).
  The "decoding (app)" row of the matrix has no picture or test, only a code reading.
- UX-8: marked pass, but the Tab order (grid, bar buttons, inspector) and the tooltips naming each key are "read from
  the code; owed to a live walk". The cited tests drive key handling and the focus-ring style on a detached control;
  none proves Tab order, Tab reachability of the bar buttons or any tooltip text. No keyboard walk was done and there is
  no `**Accepted by:**` line.
- UX-7: the over-budget case "shows its first frame and says so" in the pane is proven only at the loader
  (`FramesBeyondTheMemoryBudget_LeaveOnlyTheFirstFrame_AndSaySo` asserts `FramesDropped`); no picture or test shows the
  pane saying so. "While it decodes the previous image is cleared" is from code only. The failed state itself is shown
  (800x600-dark-failed: "broken.png cannot be previewed: No codec in this registry recognises the content.").

## Per criterion

### Every Item Has Evidence: 11
Most rows hold evidence I opened that shows the item: UI-2 (grid at 1600%, `ThePixelGrid_...` theory), UI-3 (red and
alpha as opaque grey; channel test), UI-4 (strip "640 × 400 / 78%", "64 × 64 · frame 6 of 12", no-readout capture;
pointer readout and strip tests), UI-5 (empty text centred, no strip; test), UI-6 (focus-ring test), UI-8/UI-9 (app
pane: toolbar, inspector, facts Folder, Kind, Dimensions, Format, Bit depth, Alpha, Frames "12 · 0.96 s", Size,
Modified, in the promised order), UX-1 to UX-6 (tests read, each asserting its behaviour), OP-1/OP-2 (manifests list
the ten promised states plus `regions` at both sizes and themes; the app board holds `inspect-zoomed` and
`inspect-animated`). Gaps: UX-7, UX-8 and UX-9 as disputed; UI-1's sampling switch (linear at or below 100%) has no
test, only a code reading, though the 1600% grid capture does show crisp nearest sampling above 100%.

### Built Matches Promised: 16
Components, tokens and copy match: the canvas over a checkerboard or solid black, theme-tokened strip and empty text
in both themes, exempt backdrop and grid colours marked `[ThemeExempt]`, the app toolbar with fit, 1:1, zoom out, zoom
in, All/R/G/B/A, backdrop dropdown, grid toggle and the frame buttons for the GIF, facts in order. Smaller points: at
800x600 the facts column wraps the file name mid-extension ("sample-04-1024x768.p / ng") and "1024 × / 768"; the demo's
backdrop segment offers only Checkerboard, Black and White (the control supports red, green, blue and custom, but no
picture shows them).

### Every State Is Shown: 11
Data states shown: no image, still fitted, zoomed with grid, single channel, solid backdrop, animated with "frame n of
m" (demo and app), failed (app). Not shown: decoding, the over-budget message, most of the worst-case list (only
8,192 × 1 and the narrow 800x600 pane). Control states: focus ring by test only; hover, pointer readout and pan by
test; the keyboard-only walk is not evidenced (no live walk at all, playback never watched).

### Deviations Are Cited: 12
The report states its limits honestly in notes, but several differences are left marked pass without a cited
decision: 8,192 × 1 in place of the promised 16,384 × 1; the untested worst cases; the keyboard walk owed; the
over-budget message without proof; "Alpha: Yes" for every GIF (noted as "open", not as an owner-accepted deviation).
The control-only canvas and the no-full-window choice are covered by the report's Decisions; the M8 deferral is a
profile decision.

Verdict: fix b6e4e8c976f35d13

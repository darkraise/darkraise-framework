## Verdict
verdict: fix b6e4e8c976f35d13
scores: coverage 9 / fidelity 13 / states 9 / deviations 10

Report judged: docs/dforge/ui-ux/proofs/2026-12-10-audio-playback.md (contract: its own "## UI/UX contract" section, plus docs/dforge/ui-ux/profile.md).

## What I opened

Screenshots, each opened and read:
- demo/default_comfortable_dark_151_WaveformView__playing.png, __empty.png, __reading.png, __failed.png, __worst-case.png
- demo/default_comfortable_light_151_WaveformView__states.png
- 1280x800-dark/audio-wav.png, audio-failed.png, audio-mp3.png
- 800x600-dark/audio-wav.png
- 1280x800-light/audio-ogg.png, audio-grid.png
- board-1280x800-dark.png (all five app boards: wav, ogg, mp3, failed, grid)

Tests, each read in its file:
- tests/Darkraise.Win32UI.Tests/Audio/WaveformViewTests.cs, read in full.
- AudioPlayerTests, WaveformPeaksTests and AudioPreviewProviderTests: every test name the report cites exists.
- App repository (D:/Repositories/Personal/darkraise-asset-viewer/tests/DarkraiseAssetViewer.Tests): AssetTextTests, AudioInspectionTests, PreviewInfoTests, ShellViewModelTests and ViewerSettingsTests. Every cited name exists.

## Criterion notes

### Every Item Has Evidence (9)
- UI-1, UI-2, UI-3, UI-5: covered by captures and by WaveformViewTests and AudioPreviewProviderTests. Those tests check the colours as tokens, the playhead, the caption strings, the state texts and the no-device caption.
- UI-4: covered by the app boards and the PreviewInfoTests facts tests.
- UX-6 is marked "pending" and has no evidence. It carries no `**Accepted by:**` line, so it is unproven.
- Several app-side halves are "read from the code", with no test or capture:
  - UX-1: the play button's icon and its "Play (Space)" / "Pause (Space)" tip.
  - UX-3: the volume tip "Volume 80 %".
  - UX-4: the app stops the sound on a change of selection or on close. The only test, Disposing_ClosesTheOutput_AndTheStream, covers the player and not the shell.
  - UX-5: the app's disabled play button with the tip "No audio output device".
  - UI-6: tokens only.
- OP-2: no underrun measurement beyond one probe that has no record.
- Under the ground-truth rule, "read from the code" is not evidence.

### Built Matches Promised (13)
- The waveform matches the promise: min and max per column, the played part in primary, the rest muted, a playhead line and two stereo lanes.
- The state texts "No audio", "Reading…" and the failure reason match. The unknown MP3 length shows "0:00.0 / —".
- The app's bar holds play, loop, auto-play and volume, and the facts list matches UI-4, including "Bits per sample" for the WAV.
- The grid's thumbnails are neutral grey and click.wav shows the broken-image tile.
- The difference: in every app capture the caption's right side is cut off before the codec, so the app never shows the promised "… · <codec>" text:
  - 1280x800-dark audio-wav: "22.05 kHz · Stereo · 706 kb…"
  - ogg: "… · 45 kbp…"
  - mp3: "… · 29 kbp…"
  - 800x600: "22.05 kHz · Ster…"
  - The demo's states board cuts several captions as well (Reading, Silent, 10 ms, 6 channels).
- Minor:
  - The report says the bar wraps to two rows at 800x600. It also wraps at 1280x800: volume is on its own row there too. This is not a contract breach.
  - At 800x600 the facts values wrap ("22.05 / kHz", "706 / kbps").

### Every State Is Shown (9)
- Shown: empty, reading, failed, silent, 10 ms, 6 channels, MP3 of unknown length and the 8 kHz mono file at 10 minutes, in the demo; corrupt file in the app; light and dark; both viewports for the app.
- No-device: covered by a test only (WithNoDevice_SpaceIsLeft_AndTheCaptionSaysSo), which the criterion accepts.
- Not shown:
  - Keyboard-only walk: none (UX-6 pending).
  - The waveform's focus ring: no capture and no test.
  - Hover, pressed and disabled states of the bar's controls: none, apart from the disabled play icon in the app's failed board.
  - The "playing" capture: the playground button still reads "Play", so it shows a positioned paused view and not a playing one.
- Worst-case data that is missing:
  - No 10-minute Ogg. The worst-case capture is an "8 kHz · Mono · 128 kbps · PCM" WAV.
  - No file with a long name, in the demo or in the app.
  - The app is never shown with any worst-case file; it only gets the small sample files.

### Deviations Are Cited (10)
- The caption cut in UI-1 is a visible difference from the promised caption. The row marks it "pass" and cites only open item 175, which is not a user answer, a profile decision or an accessibility need.
- The UI-4 auto-play switch rests on the agent's own design reasoning. The contract does not name a component for auto-play, so I do not count it as a deviation.
- The Decisions section cites the owner for auto-play off by default and for the grey thumbnails. Those are cited.

## Disputed items
- UI-1: every app capture cuts the caption's right side before the codec ("22.05 kHz · Stereo · 706 kb…"), against the promised "44.1 kHz · Stereo · 128 kbps · Vorbis" form. The row marks it pass with no user or profile citation.
- UI-2: the "playing" demo capture shows the playground's button reading "Play", so it shows a paused view at 3.4 s, not the playing state.
- UX-1: the app button's icon and its "Play (Space)" / "Pause (Space)" tip have no test and no capture, only "read from the code".
- UX-4: there is no test or capture of the app stopping the sound on a change of selection or on close. The cited test covers only the player's Dispose.
- UX-5: the app's disabled play button with the tip "No audio output device" has no evidence beyond "read from the code".
- UX-6: pending, with no keyboard walk, no focus-ring capture or test, and no `**Accepted by:**` line.
- Worst-case data: the contract's 10-minute Ogg and long-name file are not shown anywhere. The app is shown with none of the worst-case files.

Verdict: fix b6e4e8c976f35d13

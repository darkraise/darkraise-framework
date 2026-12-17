# UI proof: Audio playback and waveform (Darkraise and darkraise-asset-viewer)

**Contract:** docs/dforge/ui-ux/proofs/2026-12-10-audio-playback.md
**Fingerprint:** b6e4e8c976f35d13
**Judge:** fix b6e4e8c976f35d13 — docs/dforge/ui-ux/proofs/2026-12-10-audio-playback.judge.md
**Platform:** windows
**Viewports:** 1280x800, 800x600
**Themes:** dark, light
**Evidence:** local

The contract below was written before the build (M5 row 4, R50 and R51). Core gains `WaveformPeaks` and an
`AudioPreviewProvider`; Win32UI an `AudioPlayer` on WASAPI and a `WaveformView` control with a demo page; the app's
preview pane plays the selected audio file and the grid shows waveform thumbnails. The judge round is deferred to M8
(profile decision 2026-12-09).

## Decisions

- 2026-12-10 — Selecting an audio file does not play it unless the app's Auto-play toggle is on; the toggle is off by
  default and remembered with the volume. (Owner: "Toggle, off".)
- 2026-12-10 — Audio thumbnails are a mid-grey waveform on transparent, 2:1, the same in both themes, since the cache
  keeps them on disk. (Owner: "Neutral grey".)
- 2026-12-10 — Up to two channels get one lane each; a file of more channels is drawn as one lane of their envelope.
- 2026-12-10 — The player sends float frames at the file's rate and channel count in shared mode and lets Windows
  convert them (`AUTOCONVERTPCM`, `SRC_DEFAULT_QUALITY`); volume scales the samples it sends.
- 2026-12-10 — One render thread owns the stream; seeks, volume and loop reach it through fields. The UI polls
  `Position` and `State`; the player raises no cross-thread events.
- 2026-12-10 — The render thread compares the default render device's id every 500 ms and rebuilds on the new device
  at the frame it reached; an invalidated device is rebuilt the same way. No COM callback object.
- 2026-12-10 — Dragging on the waveform moves the playhead and seeks once on release, since an MP3 seek back decodes
  from the file's start (open item 173).
- 2026-12-10 — Playing to the end without loop stops there and pauses; playing again from the end starts over, as
  model clips do.

## UI/UX contract

**UI/UX depth:** feature — a new playback flow, a new control with its demo page, and waveform thumbnails in the grid

### UI

- **UI-1** — `WaveformView` draws each lane's minimum and maximum per column, the played part in the primary colour
  and the rest muted, a playhead line, and a caption: "0:12.3 / 1:04.0" at the left and "44.1 kHz · Stereo ·
  128 kbps · Vorbis" at the right; an unknown duration shows "—".
- **UI-2** — Its states: empty ("No audio"), reading ("Reading…"), loaded, playing, failed (the reason), silent (a
  flat line), a very short file, and no output device ("No audio output device").
- **UI-3** — Demo page "WaveformView": a synthesized sample with play or pause, loop and volume, and capture states for
  each state of UI-2.
- **UI-4** — App: for an audio file the waveform fills the canvas and a bar above it holds play or pause, loop,
  auto-play and volume, wrapping to the pane's width; the facts add Duration, Format, Sample rate, Channels, Bit rate
  and, for an uncompressed file, Bits per sample.
- **UI-5** — The grid shows a waveform thumbnail for each audio file; a file that cannot be decoded shows the existing
  failure tile.
- **UI-6** — Tokens only, except the thumbnails' fixed grey; dark and light.

### UX

- **UX-1** — Play and pause: Space or the play button, whose icon and tip ("Play (Space)", "Pause (Space)") follow the
  state. The end stops playback unless Loop is on; playing again from the end starts over.
- **UX-2** — Seek: a click or a drag on the waveform (seeking on release); with the waveform focused, Left and Right
  move 5 s, Home and End go to the start and the end.
- **UX-3** — Volume: a slider from 0 to 100 % whose tip shows the value; it applies within one buffer and is
  remembered.
- **UX-4** — A change of selection or closing the app stops the sound at once.
- **UX-5** — When the default device changes, playback goes on on the new device within 1 s from where it was; with
  no device play is disabled with the tip "No audio output device" and comes back when a device appears.
- **UX-6** — A keyboard walk reaches the bar's controls and the waveform, and the waveform shows its focus.

### Operations

- **OP-1** — Waveform peaks are computed off the UI thread and cancelled on a change of selection; no audio work holds
  the UI thread longer than a frame.
- **OP-2** — Playback keeps about 100 ms queued and does not underrun on the dev host.

### Worst-case data

A 10-minute Ogg, an 8 kHz 8-bit mono WAV, a 6-channel WAV, a silent file, a 10 ms file, an MP3 of unknown length, a
corrupt file, and a file with a long name.

## Results

Walked 2026-12-10 on framework commits `5640dda4d`..`2e9d337e7` and app commits `9cc366e` and `d9bad10`. The demo page
"WaveformView" in its seven capture states, dark and light, under `.dforge/ui-ux/audio-playback/demo/` (14 pictures; opened: playing dark,
states light, and the board states at 1280x800 dark), and the app's boards `audio-wav` (the stereo WAV with the playhead
at 3.4 s, moved by the capture's new `audio=<seconds>` step), `audio-ogg`, `audio-mp3`, `audio-failed` (a 48-byte
`click.wav`) and `audio-grid` (the Audio kind filter) at both sizes and themes under `.dforge/ui-ux/audio-playback/<size>-<theme>/` (20 pictures;
opened: audio-wav at 1280x800 dark and 800x600 dark, the 1280x800 light board). Tests: the framework's
`WaveformPeaksTests`, `AudioPreviewProviderTests`, `AudioPlayerTests`, `WaveformViewTests`, `AudioDocumentationTests`
and the AOT check registry (111 and 11 passed in the core hosts, filtered), and the app's suite (172 passed). No live
walk and no audible playback (owner rule: no visible app run without asking); one silent real-device probe of the
player passed while it was built.

| ID | Verdict | Evidence | Note |
|---|---|---|---|
| UI-1 | pass | .dforge/ui-ux/audio-playback/demo/default_comfortable_dark_151_WaveformView__playing.png, .dforge/ui-ux/audio-playback/1280x800-dark/audio-wav.png, ThePlayedPart_IsPrimary_AndTheRestMuted, ThePlayhead_IsALineAtThePosition, TheCaption_ShowsPositionLengthAndFormat, AnUnknownLength_IsADash_WhileReading, Times_AreMinutesSecondsAndTenths, TheFormat_NamesRateChannelsBitRateAndCodec | the caption's right text is trimmed with an ellipsis when the view is narrower than both texts (open item 175) |
| UI-2 | pass | .dforge/ui-ux/audio-playback/demo/default_comfortable_light_151_WaveformView__states.png, .dforge/ui-ux/audio-playback/demo/default_comfortable_dark_151_WaveformView__empty.png, .dforge/ui-ux/audio-playback/demo/default_comfortable_dark_151_WaveformView__reading.png, .dforge/ui-ux/audio-playback/demo/default_comfortable_dark_151_WaveformView__failed.png, .dforge/ui-ux/audio-playback/demo/default_comfortable_dark_151_WaveformView__worst-case.png, AStateWithoutAWaveform_SaysSo, Silence_IsALineAPixelHigh, WithNoDevice_SpaceIsLeft_AndTheCaptionSaysSo | the no-device caption is proven by the test only, with no capture (open item 176) |
| UI-3 | pass | the 14 demo pictures | play or pause, loop and volume in the playground; one capture per state |
| UI-4 | pass | .dforge/ui-ux/audio-playback/1280x800-dark/audio-wav.png, .dforge/ui-ux/audio-playback/800x600-dark/audio-wav.png, .dforge/ui-ux/audio-playback/1280x800-light/audio-ogg.png, AnAudioFile_OnceRead_ShowsItsDuration_Format_SampleRate_Channels_AndBitRate, AnUncompressedFile_ShowsItsBitsPerSample_AndAFileOfUnknownLength_SaysSo | auto-play is a switch labelled "Auto-play" rather than an icon toggle, since an off text toggle read as a plain label; at 800x600 the bar wraps to two rows |
| UI-5 | pass | .dforge/ui-ux/audio-playback/1280x800-light/audio-grid.png, CanPreview_AudioOnly, APreview_IsTwiceAsWideAsItIsHigh, AStereoFile_HasALanePerChannel, AFileNoDecoderReads_FailsAsUnsupported, Glyph_IsNoneForAnImageAModelOrAnAudioFile_AndAFileOtherwise | `click.wav` shows the broken-image tile, the others their waveform |
| UI-6 | pass | the four boards | read from the code: the view and the bar use tokens; the thumbnails' grey is the one fixed colour, as decided |
| UX-1 | pass | Space_PlaysAndPausesThePlayer, TheEnd_PausesThere_AndPlayingAgainStartsOver, Looping_WrapsToTheStart_WithoutAGap | read from the code: the bar's play button's icon and tip follow `PlaybackChanged`; Space acts while the waveform has the focus, as the model view's Space does |
| UX-2 | pass | APoint_MapsToTheFrameUnderIt, ADrag_SeeksThePlayerOnRelease_Only, Keys_MoveByFiveSeconds_AndToEitherEnd, Seeking_WhilePlaying_DropsWhatWasQueued | |
| UX-3 | pass | AutoPlay_IsKeptAndWritten_AndTheVolume_IsClamped_AndWrittenOnlyWhenAsked, TheSettings_SurviveTheirJson, Playing_FillsTheBuffer_AtTheVolume, TheVolume_IsKeptBetweenSilenceAndFull | the tip reads "Volume 80 %"; a drag writes the settings once, on release |
| UX-4 | pass | Disposing_ClosesTheOutput_AndTheStream | read from the code (`ShellView.Audio.cs`): every change of the previewed asset and the view's cleanup dispose the player before anything else |
| UX-5 | pass | ANewDefaultDevice_TakesOverFromTheFrameHeard, TheDeviceIsNotCheckedMoreOftenThanItsInterval, ALostDevice_IsReopened_AtTheFrameHeard, WithNoDevice_PlayIsRefused_UntilOneAppears, ADeviceThatGoesAway_PausesWhereItWas | the app's play button is disabled with the tip "No audio output device" in that state (read from the code); the player polls every 10 ms instead of waiting on WASAPI's event (open item 177) |
| UX-6 | pending | — | no keyboard walk without a live run; the waveform is focusable and draws its focus ring in the demo (read from the code) |
| OP-1 | pass | Cancelling_StopsTheRead, ALongStream_KeepsItsPeaks, AFrame_RepaintsOnlyWhenThePlayheadMoves, Load_ReadsTheWaveform_AndOpensAStreamAtTheStartForThePlayer | read from the code: both streams are opened and the peaks computed in `Task.Run` with the selection's token; only `AudioPlayer`'s constructor runs on the UI thread |
| OP-2 | pass | Playing_FillsTheBuffer_AtTheVolume, the silent real-device probe | not measured for underruns on the dev host beyond the probe |

UI proof: pending — the judge round is deferred to M8 (profile decision 2026-12-09).

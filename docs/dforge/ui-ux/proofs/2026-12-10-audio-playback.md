# UI proof: Audio playback and waveform (Darkraise and darkraise-asset-viewer)

**Contract:** docs/dforge/ui-ux/proofs/2026-12-10-audio-playback.md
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

# Packaging for HLS and DASH

**Asked:** R63 of the media programme: segments, playlists, codec strings and byte ranges, without an endpoint for ASP.NET.

**Branch:** `feat/imaging-streaming`, on `feat/imaging-av1-video`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: `Darkraise.Media.Streaming`, a folder of `Media`: it packages packets and needs no codec.
- D2: the caller gives sources that are encoded already, one for each quality. Encoding them belongs to R64 to R67.
- D3: MP4 segments serve HLS and DASH with the same files. Transport streams are for old players of HLS, and get no manifest.
- D4: segments of all tracks end where those of the first video do. A last bit shorter than an eighth of a segment is not one of its own.
- D5: subtitles are one WebVTT file for each track, not segments.
- D6: one video of each source is taken, so that all that a player changes between show the same.
- D7: a group of sounds in HLS has one codec where it can, and always every language, so a player cannot change the language by itself.

## Not done

Live streams, low-latency parts, encryption, trick play, places of WebVTT cues.

## Checks

| Check | Result (2026-12-28, Linux x64) |
|---|---|
| 14 packages read by FFmpeg's HLS and DASH readers against the sources | pictures equal; sound equal but for the start or end that a container cannot tell, as in FFmpeg's own packages |
| Chrome 150, Media Source Extensions and its own HLS player: H.264, AV1, VP9, AAC, Opus, FLAC, MP3 in transport streams, with jumps | plays |
| manifests against the DASH schema, fifth edition | valid |
| unit tests of the media module | 244, none failed |
| fuzz `media-read` with packaging, 10 minutes | 1,922,323 runs, 0 findings, on the code before the review fixes |
| guards, native checks under the JIT, documentation | 499, none failed |
| strict build of the library | clean |
| Windows, macOS, Arm, the NativeAOT app, Apple's players | not run |

Chrome fails on MP3 in MP4 segments and on jumps into H.264 with open groups of pictures, also in FFmpeg's packages.

## Review

One independent review: 14 findings, all fixed. The worst: sounds of several languages in several codecs were groups that lacked a language; a language that is no text made the whole package fail; sound of a second source was lost without a word. The work also found that `MediaWriter.CreateFile` could cut off a file on Linux while a reader had it open (fixed).

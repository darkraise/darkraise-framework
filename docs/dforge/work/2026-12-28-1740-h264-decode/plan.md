# H.264 video decoding

**Asked:** the first part of R61 of the media programme: H.264 for video files. HEVC with motion is the second part.

**Branch:** `feat/imaging-h264`, on `feat/imaging-streaming`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: written from the text of ITU-T H.264, not ported. OpenH264 has neither B pictures of all kinds nor fields nor more than 8 bits, so little of it would have stayed.
- D2: off by default because of the patents (programme decision 28). A host calls `VideoDecodeOptions.Default.WithH264()`; the module's README tells distributors to clear their licences. Only that call names the decoder, so that trimming can leave it out (not measured).
- D3: all of the Baseline (without divided slices), Main, High, High 10, High 4:2:2 and High 4:4:4 profiles: fields, adaptive frames, groups of slices, lossless blocks, up to 14 bits.
- D4: frames come as soon as the stream allows it, by what it says of reordering. `VideoPacketDecoder.Finish` gives those that still wait.
- D5: streams without key pictures begin at a recovery point. The frames up to it are hidden, and `VideoReader.Seek` steps back until it finds the picture asked for.
- D6: pictures are decoded on one thread, and the edges are smoothed on several. Decoding several frames at once is left out until a host needs it.

## Refused

Pictures for switching between streams (SP, SI), divided slices, separately coded colours, and different depths for brightness and colours.

## Checks

| Check | Result (2026-12-28, Linux x64) |
|---|---|
| ITU conformance streams, 188 raw streams of the version 1 and FRExt sets, against FFmpeg | equal |
| three more streams with groups of slices (FM1_BT_B, FM1_FT_E, FM2_SVA_C), against the ITU's own pictures, since FFmpeg does not decode them | equal |
| FM2_SVA_B | no reference to compare with |
| 29 further raw streams, 14 clips in MP4, Matroska and transport streams | equal |
| 40 seeks to random times in each of the 14 clips | none wrong |
| 2,400 damaged packets of each of the 14 clips | no exception that is not documented, slowest packet 0.04 s |
| `slice2_field_aurora4` | differs from FFmpeg, which seems to be wrong there (inference) |
| speed at 1080p | 50 frames a second on one thread, 59 on eight; 720p: 135 and 166 |
| tests of video, architecture, guards and the native checks under the JIT | 1,004, none failed; `Darkraise.Core.Tests` for video 67, none failed |
| strict build of the library | clean |
| antivirus scan of the corpus and the seeds | clean |
| Windows, macOS, Arm, the NativeAOT app | not run |

More than 10 bits were not compared, because no encoder or stream at hand has them. The committed corpus has no pictures of single fields, because x264 makes none; they were compared with the ITU streams, which are not committed.

## Fuzzing

Target `video-decode`, on the dev host (Linux x64). Neither run is a campaign of an hour.

- 1,199 s, 264,533 runs, 0 findings, before the fixes of the review.
- 599 s, 127,348 runs, 0 findings, of the committed state (`5db63822e1`).

## Review

One independent review: seven ways in which a hostile file broke the decoder, three wrong results in rare streams, and five notes on the documentation. The worst: a packet of 10 MB made it loop without end, and small sets that changed in turn kept it busy far longer than their size allows (estimated, not measured). All are fixed or documented, and `H264DamageTests` has streams for five of them. Left: a packet or a picture over a limit loses the frames that still wait.

# AV1 video decoding

**Asked:** the second part of R60 of the media programme: AV1 with motion, for AVIF and for video.

**Branch:** `feat/imaging-av1-video`, on `feat/imaging-video`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: one AV1 decoder, that of AVIF. `Darkraise.Video.Av1` is a thin layer over it, so its frames have two bytes a sample at every depth.
- D2: motion is ported after dav1d 1.5.1 (BSD-2-Clause) and libaom 3.14.1. The files carry the repository's owner attestation, which the owner has to confirm for dav1d.
- D3: motion in AVIF is new too: animations play whose frames depend on each other, and layered pictures decode. The warning `avif.inter-sequence` is gone.
- D4: tiles and the rows of the filters run on several threads for video. AVIF stays on one, because the server runs many pictures side by side.
- D5: the last part of a packet may have no length, against libaom and as the binding to MP4 files has it.
- D6: a reference slot whose order hint tells that its frame was lost is not used, so the packet is damaged. libaom puts grey there.

## Found on the way

- Vectors had the wrong sign where a reference is 64 of 128 frames away. None of the 85 test vectors shows it, real films did. The corpus has a clip that does (`av1-long.webm`).
- The transforms of 32 and 64 samples were ten times slower than their work, because the JIT gives up on very long methods. They are split now, in the encoder too: 32 samples 3.6 times and 64 samples 6.3 times faster, with the same numbers.

## Not done

Cancellation within a packet. Large-scale tile lists. What the container says of colours.

## Checks

| Check | Result (2026-12-28, Linux x64) |
|---|---|
| 85 libaom vectors, 26 own clips, 12 clips of real films, on one and on eight threads, against FFmpeg (dav1d) | equal |
| 26 clips of VP9 on the changed vector code | equal |
| after the review's fixes: 118 clips on eight threads | equal |
| speed on one thread | 1280 x 534: 102 frames a second, up from 64; 1080p: 46, up from 32 |
| speed on eight threads, 1080p in one tile | 79 frames a second |
| tests of AVIF, HEIF, video, guards, documentation and the native checks under the JIT | 25,062, none failed |
| strict build of the library | clean |
| antivirus scan of the corpus and the seeds | clean |
| Windows, macOS, Arm, the NativeAOT app | not run |
| fuzz campaigns of AVIF, AV1 and video | void by this change; run again at the wave's end |

## Review

One independent review: 11 findings and 5 wrong comments. Nine findings are fixed or documented. Left: cancellation within a packet, and hooks of the fuzz target that do not see the memory of other threads (the same input also runs on one).

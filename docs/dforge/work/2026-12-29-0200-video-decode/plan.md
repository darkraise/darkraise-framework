# VP8 and VP9 decoding

**Asked:** the first part of R60 of the media programme: video decoding, VP8 and VP9. AV1 follows on its own branch.

**Branch:** `feat/imaging-video`, on `feat/imaging-aac`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: ported from libvpx 1.15.0 (BSD-3-Clause with a grant of patents). Its frames are the measure, bit for bit.
- D2: the module is `Darkraise.Video`, not a folder of `Media` as the programme has it, because `MediaLayeringTests` keeps containers free of codecs.
- D3: the VP8 decoder of WebP is not used again (R12 asked for it). It decodes still pictures into another form of planes, and a change would void the campaigns of WebP. Both are tested against libvpx's output.
- D4: samples have two bytes at every depth. One set of kernels serves 8 to 12 bits.
- D5: columns of tiles and rows of the edge filter run on several threads; frames follow one another.
- D6: a packet of VP9 gives one picture at most, that of its last frame, as libvpx does.
- D7: behind damage or a refused size nothing is decoded up to the next key.

## Not done

What the container says of colours and HDR is not read. Frames are not turned. Error concealment, and decoding of single layers.

## Checks

| Check | Result (2026-12-28, Linux x64) |
|---|---|
| 59 test vectors of VP8 and 300 of VP9 against their checksums | equal |
| 10 long clips, about 208,000 frames, and 26 clips of every format against FFmpeg | equal |
| 160 seeks in four files | exact |
| about 13,000 broken packets | no exception that is not documented |
| speed at 1080p | 75 to 85 frames a second; 263 with tiles on four threads |
| unit tests, video and media | 225, none failed |
| conformance, native checks under the JIT, guards, documentation, with analysers | 804, none failed |
| antivirus scan of the corpus and the seeds | clean |
| fuzz `video-decode`, 20 minutes | 173,357 runs, 0 findings, on the code before the review fixes; run again at the wave's end |
| Windows, macOS, Arm, the NativeAOT app | not run |

## Review

One independent review: 16 findings, 15 fixed and one documented (memory: a decoder of VP9 may hold ten pictures). The worst: a stream that begins with an intra-only frame ended in an exception of the wrong kind; behind a picture over the limit the next ones were made from older pictures; a packet of 64 MiB could ask for 67 million pictures. The work also found that `MediaReader.Seek` could jump past the picture asked for in files with coarse units of time (fixed).

# AV1 encoding

**Asked:** the second half of R64 of the media programme: encode AV1 with a preset within about 15 percent of libaom.

**Branch:** `feat/imaging-av1-encode`, on `feat/imaging-vp9-encode`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: the groups, their steps and the rate control of the VP9 encoder became `GroupEncoder`, and its search for vectors `VectorSearch`; both encoders derive from them. VP9 files are the same bytes as before.
- D2: the encoder asks the decoder's `ModeInfoReader` for every context, and the headers it writes are read back by the decoder's readers, so that the two cannot differ. The values, transforms, edge filter and CDEF are those of the still encoder.
- D3: tools that are used: all block shapes but the three-part ones, seven references, mixes of two, skip mode, three filters, all kinds of transforms to 64 x 64, cut transforms, CDEF. Left out: 128 x 128 squares, warped and overlapped motion, masks, palettes, restoration, film grain, layers.
- D4: two presets, `Good` and `Fast`, though the plan asks for one, because VP9 has two.
- D5: `MediaTrack.CodecData` is there from the beginning only when `Color` is set; else MP4 and Matroska take it from the first packet.

## Checks

| Check | Result (2026-12-29, Linux x64) |
|---|---|
| Good against libaom 3.12.1, two passes, `cpu-used 6`, size for the same difference, brightness and with colours | busy clip -15.5 and -13.9 percent; film -2.2 and -0.1; animation -2.5 and +0.1 |
| Fast against the same | -7.0 and -5.9; +7.9 and +9.6; +8.7 and +10.6 |
| Bit rate for 4 s at 100, 300 and 1000 kbit/s | 101, 306 and 1022 |
| dav1d and libaom give the encoder's own pictures | 9 files: 1 x 1 to 7680 x 4320, 10 bits, WebM, Matroska, MP4, IVF |
| Chrome plays them | 7 files, no corrupt picture |
| Random runs of sizes, contents, references, rates and times | 13,593 before the review and 5,341 after it, none failed |
| The same bytes with any number of threads | 1, 5, 16 threads at 832 x 480; 1, 7, 16 at 7680 x 4320 |
| Speed for 1920 x 1080 with 16 threads | about 0.6 pictures a second (good), 2.5 (fast) |
| Memory for 1920 x 1080 | 236 MB live |
| Windows, macOS, Arm, the NativeAOT app, players in hardware | not run |

libaom 3.14.1, which the plan pins, is not on the machine; 3.12.1 is what FFmpeg has. Quality is measured by PSNR and not by eye.

## Review

One review, 11 findings, all but two parts fixed. The worst: vectors expected more than 2,047 pixels away could end the encoding of a wide picture with an exception, and from about 19 million pixels on the bytes depended on the number of threads. Also: colours were tried with the transform of another block, the level ignored the bit rate, CDEF weighed bits too much with 10 bits, `Fast` smoothed moved pictures as key pictures, a sum could overflow, and pictures under 8 pixels had a level.

Random runs had found before it that pairs of references without a name could be chosen.

Not changed: the level is for 60 pictures a second, because the times are not known when it is written (documented); and the last picture of a group takes its references as before, because dealing them out to both sides won nothing (-0.3 to +0.5 percent).

## Open

A picture is searched by rows of squares that wait for each other, so that more than eight threads hardly help at 1080p. Encoding pictures of the same layer at the same time would.

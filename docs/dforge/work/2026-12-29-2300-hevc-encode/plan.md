# HEVC encoding

**Asked:** the second half of R65 of the media programme: encode HEVC. x265 only measures.

**Branch:** `feat/imaging-hevc-encode`, on `feat/imaging-h264-encode`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: the encoder's search is the framework's own, over the groups, rate control and vector search of the other video encoders. It writes values with the residual coder of the HEIC still encoder (ported from Kvazaar) and predicts with the decoder's classes; `HevcIntraBlocks` was taken out of the decoder for that.
- D2: `HevcEncoderOptions` stands in `Darkraise.Video.Hevc`: its use is the explicit choice of a codec under patents (decision 28).
- D3: tools that are used: blocks of 64 down to 8, all intra modes, merged and moved blocks, halves and uneven halves, transforms of 32 down to 4, up to three references, sample adaptive offsets, a row of blocks as a part of its own (wavefronts). One quantizer for a picture. Main and Main 10. Left out: weights, PCM, tiles, scaling lists, a quantizer for each block, 4:2:2 and 4:4:4.
- D4: a block whose best way leaves nothing to tell is not cut further, for both efforts.
- D5: the track tells the colours before the first picture, so they come from `Color` or the size.

## Checks

Linux x64, 2026-12-29. Those marked * were made before the changes of the review.

| Check | Result |
|---|---|
| Good against x265 `medium`, size for the same difference, brightness and with colours | busy clip -24.1 and -23.2 percent; film -30.9 and -32.0; animation -35.9 and -36.8 |
| Good against `slower` | +2.6 and +1.8; -14.7 and -18.1; -23.0 and -25.5 |
| Fast against `veryfast` | -17.2 and -17.6; -22.3 and -23.7; -32.6 and -34.8 |
| Bit rate at 200, 600 and 2000 kbit/s * | 221, 634 and 2002 |
| FFmpeg gives the pictures of our decoder | 8 files of noise and grain with 8 and 10 bits; MP4, Matroska and TS * |
| Random runs of sizes, contents, references, rates and times | 69,586 before the review and 7,205 after it, none failed |
| The same bytes with 1, 3 and 16 threads | yes |
| Speed for 1920 x 1080 with 16 threads * | 1.5 pictures a second (good), 5.3 (fast); x265 `medium` 45.7, `veryfast` 75.8 |
| Memory for 1920 x 1080 * | 224 MB live |
| The decoder after the refactoring: 186 streams against FFmpeg * | 175 equal, the same 11 as before are not |
| Strict builds | .NET 10, and .NET 11 for six projects |
| Chrome | not possible: the Chrome here decodes no HEVC, x265's neither |
| Windows, macOS, Arm, the NativeAOT app, players in hardware, a conformance checker | not run |

Quality is measured by PSNR and not by eye.

## Review

One review, all findings handled. The worst: with 10 bits the squares of a block of 64 x 64 samples passed 32 bits where black and white change places, so that the worst prediction seemed the best and stayed. Random runs could not see it, because a decoder makes the same wrong picture; `Black_turns_white` compares with the source. Also: the search for whole pixels measured other columns than those of parts 12 and 24 samples wide, and primaries or curves above 255 were cut without a word, for every codec.

Random runs had found one defect before it: at equal costs, a search that had stopped among four smaller blocks could count as the best, and the stream could not be read. No test holds that fix: the sweeps of plain pictures that were meant to do not fail without it since D4.

Not changed, but documented: nothing holds a single picture of much grain to the size that its level allows.

## Open

It is about 30 times slower than x265 `medium` at 1080p. Encoding pictures of the same layer at the same time would help, as for H.264.

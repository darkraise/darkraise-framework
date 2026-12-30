# H.264 encoding

**Asked:** the first half of R65 of the media programme: encode H.264, without interlacing. x264 only measures.

**Branch:** `feat/imaging-h264-encode`, on `feat/imaging-av1-encode`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: written from ITU-T H.264 over the decoder's own prediction, contexts and tables, and not ported from OpenH264 as the plan says: it shares the groups, rate control and vector search of the VP9 and AV1 encoders, and what the decoder reads and the encoder writes cannot differ.
- D2: `H264EncoderOptions` stands in `Darkraise.Video.H264`, apart from the others: its use is the explicit choice of a codec under patents (decision 28).
- D3: `GroupEncoder` gives a packet for each picture in the order of decoding when a codec hides none. The first decode times lie at most 1/25 s apart before the video.
- D4: tools that are used: CABAC, 8 x 8 and 4 x 4 transforms, all intra modes, partitions down to 8 x 8, up to three references, pictures from both sides that others are made from. One quantizer for a picture. Left out: interlacing, weights, more than one slice, 10 bits, 4:2:2 and 4:4:4.
- D5: a macroblock that would take more bits than its samples is told as they are (I_PCM), and `cabac_zero_words` follow slices with many symbols.
- D6: the track tells the colours before the first picture, so they come from `Color` or the size.

## Checks

Linux x64, 2026-12-29. Those marked * were measured before the changes of the review, which touch only macroblocks above 3,072 bits, padding, the first decode times and one limit in the head.

| Check | Result |
|---|---|
| Good against x264 `medium`, size for the same difference, brightness and with colours * | busy clip +0.4 and +0.9 percent; film -14.9 and -17.6; animation -48.8 and -50.2 |
| Good against `slower` * | +8.0 and +8.8; -11.9 and -14.2; -18.9 and -19.7 |
| Fast against `veryfast` * | -5.1 and -5.1; -21.2 and -25.7; -53.8 and -56.7 |
| Bit rate at 200, 600, 2000 and 3000 kbit/s * | 202, 605, 1990 and 2784 |
| FFmpeg gives the pictures of our decoder | MP4, Matroska and TS *; 12 files of noise and grain at quality 80 to 100, where noise at 92 and 100 equals its source |
| Chrome plays them * | two MP4 files and one Matroska file, no corrupt picture |
| Random runs of sizes, contents, references, rates and times | 44,135 before the review and 42,242 after it, none failed |
| The same bytes with any number of threads * | 1, 3 and 16 |
| Speed for 1920 x 1080 with 16 threads * | 5.9 pictures a second (good), 10 to 12 (fast); x264 `medium` 30.6, `veryfast` 61 |
| Memory for 1920 x 1080 * | 227 MB live |
| Strict builds | .NET 10 after the review; .NET 11, six projects, before it |
| Windows, macOS, Arm, the NativeAOT app, players in hardware, a conformance checker | not run |

Quality is measured by PSNR and not by eye.

## Review

One review, 7 findings with notes on documentation and dead code, all handled. The worst: a first picture shown for long put the first decode times as far before the video, 40 s for a title of 10 s, which transport streams wrapped. Also: no way out for macroblocks above the 3,200 bits that the standard allows, no `cabac_zero_words`, a vector limit in the head that newer versions of the standard refuse, vectors that could overflow from level 6 on, and no test with the settings of HD video.

Random runs had found two defects before it: the end of a slice could overflow what the arithmetic writer holds, and the weights of a picture set could be seen half made by parallel rows.

Not changed, but documented: the level follows the size, 60 pictures a second and `BitRate`; with `Quality` nobody knows the bits before.

## Open

About half of the time for a picture at 1080p runs on one thread, mostly the writing of symbols, so that more threads help little. Encoding pictures of the same layer at the same time would.

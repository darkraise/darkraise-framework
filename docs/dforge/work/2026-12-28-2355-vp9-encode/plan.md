# VP9 encoding

**Asked:** the first half of R64 of the media programme: encode VP9 with one good and one fast preset, each within about 15 percent of libvpx.

**Branch:** `feat/imaging-vp9-encode`, on `feat/imaging-audio-encode`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: `VideoPacketEncoder` gives packets for a `MediaWriter`, as `AudioPacketEncoder` does; the type of the options names the codec.
- D2: the encoder is the framework's own and not a port of libvpx: it tries whole, halved and quartered blocks by the price of their bits. What writes the stream follows libvpx.
- D3: pictures are encoded in groups of 16 whose order is that of a tree, with steps after how much is made from each picture (the idea of x264's macroblock tree). `GroupAnalysis`, `CutFinder`, `RateControl`, `PaddedPlane` and `SampleMatch` do not know VP9, so that the AV1 encoder can use them.
- D4: 4:2:0 with 8 or 10 bits, one pass. Left out: two passes, segments, filtering over time, lossless, alpha, layers for calls.
- D5: pictures above 1280 x 768 pixels keep six others and those above 2048 x 1088 four, as the levels of VP9 want. Hidden pictures stand closer together than the levels allow.
- D6: 256 bits are always used, so that a video is the same on every processor.

## Checks

| Check | Result (2026-12-28, Linux x64) |
|---|---|
| Good against libvpx 1.15.0, two passes, `cpu-used 1`, size for the same difference | brightness -6.3 percent, with colours -2.5 (mean of two clips); a busy clip -5.5 and -2.7 |
| Fast against two passes, `cpu-used 4` | -4.9 and -1.1; busy clip -14.4 and -11.2 |
| Bit rate for 20 s at 60, 300 and 1500 kbit/s | 62, 304 and 1502 |
| Our decoder and FFmpeg's (and vpxdec for three) give the encoder's own pictures | 13 files: odd sizes, 10 bits, up to 2562 x 1442 |
| Random runs of sizes, contents, references, rates and times | 34,869, none failed (10,568 of them after the review) |
| Speed for 1920 x 1080 with 16 threads | 3 pictures a second (good), 6 (fast); a thread does a third to a quarter of what libvpx does |
| Strict builds | .NET 10 clean; .NET 11 clean for six projects, before the fixes after the review |
| Windows, macOS, Arm, the NativeAOT app, players in hardware | not run |

Quality is measured by the difference from the original (PSNR), not by eye.

## Review

One review, 22 findings. Fixed: BGR and floating point pixels had wrong colours; RGB kept in 4:4:4 was written as if it were YUV; a still scene let the next take many times its share, and credit and debt had no limit; noise and flashes were taken for cuts; a sum overflowed for large pictures; many keys were never paid; an encoder that had failed could go on; frames whose colours mean something else were not converted; the keys came one picture late; the last picture could last too long; levels of VP9; documentation and dead code.

Not changed: planes are allocated for each picture instead of kept (speed), and the primaries and the curve of HDR are not told to players, because `MediaTrack` has no place for them (for R67).

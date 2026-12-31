# Audio encoding

**Asked:** R66 of the media programme: encode FLAC, Opus, AAC and Vorbis.

**Branch:** `feat/imaging-audio-encode`, on `feat/imaging-hevc`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: `AudioFileWriter` writes files and `AudioPacketEncoder` gives packets for a `MediaWriter`. The type of the options names the codec.
- D2: Opus is the music half (CELT) of libopus 1.5.2, ported. Left out: SILK for speech at low rates, the tone analysis by a trained network, and the search for the angle of stereo pairs (theta RDO).
- D3: AAC low complexity is the framework's own encoder, not a port of vo-aacenc. Left out: temporal noise shaping, noise substitution, intensity stereo and high efficiency. Its options are the explicit choice that programme decision 28 asks for, and the README tells distributors to clear their licences.
- D4: the Vorbis encoder is written anew, with short windows, coupled pairs and trained code books. `VorbisEncoder` and `VorbisEncoderOptions` stay; the same `Quality` gives smaller files.
- D5: `AudioResampler` is part of this, because Opus has one rate only. The transcoding of R67 can use it.
- D6: packets from encoders have exact times, so writers do not round their ends to whole packets. Matroska files keep what is cut off the last packet in nanoseconds.

## Checks

| Check | Result (2026-12-28, Linux x64) |
|---|---|
| Opus frames against libopus 1.5.2 with the parts of D2 off | 70 of 70 comparisons equal (14 clips, 5 bit rates) |
| FLAC through FFmpeg | 50 files equal, 0.5 to 2.5 percent smaller than FFmpeg's |
| AAC against FFmpeg's own encoder, one clip of 100 s | 18.8 against 12.8 dB at 64 kbit/s, 28.5 against 23.0 at 128, 38.4 against 36.4 at 256 |
| Vorbis at the default quality, the same clip | 110 kbit/s and 25.9 dB; libvorbis q4: 17.0 dB at the same size |
| channel order for 3 to 8 channels in each container, read by FFmpeg | right |
| random sound, rates, channels and bit rates, read by our decoders | 47,265 runs without a failure after the fixes for what earlier runs found; 15,936 of them after the review |
| tests of audio, media, video and conversion | 673, none failed |
| guard, architecture and native check tests | 1,022, none failed |
| strict build with .NET 10 | clean |
| strict builds with .NET 11 | clean, six projects |
| Windows, macOS, Arm, the NativeAOT app, gate 17 | not run |

The figures are signal to noise ratios and opus_compare errors, not listening tests. FFmpeg's AAC encoder replaces noise, which such measures punish.

## Found by the new tests

- Vorbis wrote channels in the wrong order; 6.1 Opus had the wrong streams; the low channel of Opus had too few bits.
- FFmpeg refused 7.1 AAC, because its pairs had one number.
- AAC below 8,000 samples a second and Vorbis at its greatest values threw exceptions.
- Our reader took the end of an Opus track in Matroska away twice, from FFmpeg's files too.

## Review

One review, nine findings, all fixed:

- AAC left out loud clean tones at high bit rates, and quiet ones at the default rate, so that they were almost silent: steps became too fine for any code. Each band has a finest step now, and the price of a bit a least value;
- AAC frames could be greater than the buffer of a player at the highest rates;
- Opus in Matroska was up to 47 samples off in length;
- after a failed write a file could be finished as if it were whole, by `MediaWriter` too;
- the price of a bit drifted without limit in long easy passages;
- the resampler left out the last values of some filters (error 5e-6);
- a file that is there is lost when the source is damaged; the documentation says so now;
- the documentation of rates, of `BitsPerSample` and an error message were wrong;
- a cut packet of unknown length lasted no time.

## Known

- FFmpeg reads an Opus file of one packet in Matroska 120 samples too long.
- No fuzz target of its own: encoders take no untrusted files. The random runs above stand for it.

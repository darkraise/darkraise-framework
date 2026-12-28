# Audio decoding

**Asked:** R62 of the media programme: FLAC, MP3 and Opus decoded on any system, and the sound of media files. AAC follows as its own part.

**Branch:** `feat/imaging-audio-decode`, on `feat/imaging-media`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: FLAC is written from RFC 9639; MPEG audio follows minimp3 (CC0) and Opus libopus 1.5.2 (BSD).
- D2: the containers stay in `Darkraise.Media`. `Darkraise.Audio` references it, never the other way round.
- D3: one decoder per codec works on packets (`AudioPacketDecoder`); `MediaSound` puts what it gives on the timeline of the file.
- D4: channels come in WAVE order from every format. Vorbis had its own order before, so sound with more than two channels went to the wrong speakers.
- D5: files behind each other play as one when channels and rate are the same; a FLAC file or a stream that changes either is refused, and of such an Ogg Vorbis file only the first link plays.
- D6: Opus starts 500 ms before a place after a seek. Its samples are then nearly equal, not equal.

## Checks

| Check | Result (2026-12-28, Linux x64) |
|---|---|
| 73 FLAC files against FFmpeg | 62 equal; 8 play here where FFmpeg gives up partway or at once; 3 change channels or rate and are refused |
| seeks in the 70 FLAC files that open | equal |
| about 70 files of every codec and container against FFmpeg | equal, or within 3.3e-5; Opus within 3.4e-4 of FFmpeg's own decoder, but for voices, whose resampler differs |
| RFC 8251 vectors against libopus | all 12 equal, final ranges and lost packets too |
| seeks in MP3, MP2 and the MPEG vectors | equal |
| 177 copies of media files, decoded by FFmpeg beside their sources, after the media fixes | 0 differ |
| antivirus scan of the corpus | clean |
| Windows, macOS, Arm, the NativeAOT app | not run |
| unit tests with analysers, audio and media | 290, none failed |
| corpus and layering tests with analysers | 134, none failed |
| fuzz `sound-decode` | 25 minutes at `1315abd02a`: 3,097,313 runs, no finding. The fixes of the review came after, so a new campaign at the wave's end counts |

## Review

- Automated security reviews: 5 findings, fixed.
- One independent review: 14 findings, fixed or documented. The worst: FLAC files with frames over 64 KiB failed as damaged after some 18 minutes of sound, and MP4 files with samples in their head and in fragments stopped after the first part.
- The unit tests found one defect that was there before: `VorbisEncoder`'s files lost up to a block of samples at the start in our own decoder.

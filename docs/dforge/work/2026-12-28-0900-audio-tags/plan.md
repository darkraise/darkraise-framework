# Audio tags

**Asked:** the audio metadata of wave G of the media programme (R81): the tags of MP3, MP4, FLAC, Ogg Vorbis and Opus files read and written, chapters and pictures included, without touching the sound.

**Branch:** `feat/imaging-audio-tags`, on `feat/imaging-office`; three later fixes are on `feat/imaging-conversion`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: written from the specifications of the formats, not after ATL as the plan said. mutagen and TagLib were only run for comparison.
- D2: what a file has beside the changed tags stays as it is, unknown fields included.
- D3: ID3 is always written as 2.4. APE tags are neither read nor changed.
- D4: Ogg FLAC, raw AAC, WAV and WMA are refused. QuickTime tags with key names read as none. Frames of ID3 2.2 without a counterpart, `RVAD` and `EQUA` are lost when an old tag is written anew; the README says so.

## Checks

| Check | Result (2026-12-28, Linux x64) |
|---|---|
| 15 files, 6 kinds of change, against ffmpeg, ffprobe and mutagen: tags, and the hash of the sound | no difference |
| the test files of mutagen and TagLib | compared before the last review fixes, not repeated after them |
| corpus and fuzz seeds (ClamAV) | 20 files, nothing found |
| unit tests, with analysers | 37 run, 0 failed |
| corpus and guard tests | 44 run, 0 failed |
| fuzz `audio-tags` at `dbe5ac7990` | clean: 1,500.9 s, 18,639,278 inputs, no finding |
| gate 17 (`tools/assets-sweep.sh sweep`), Windows, macOS, Arm, the NativeAOT app | not run |

## Review

- Automated security reviews: five findings, fixed in `93fb2cadd2` and `2f2b185612`.
- One independent review: 13 findings, fixed or, for the frames of D4, documented in `d4bd13d730`.
- Fuzzing found three defects: a second ID3 tag showed after the first was cleared (`e7e0ac77b3`), and an MP4 field with a damaged name could not be written back (`13438a8a0a`), and the playing time depended on the bytes of an old tag behind the sound.
- Older code, not changed: `OggPages.Index` of the Vorbis decoder takes quadratic time on a file full of false page starts; it can be cancelled.

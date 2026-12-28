# Media containers

**Asked:** R59 of the media programme: read and write MP4 (fragments too), Matroska and WebM, MPEG transport streams and Ogg; IVF was added for the video decoders that follow.

**Branch:** `feat/imaging-media`, on `feat/imaging-ocr`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: `Darkraise.Media` is written from the specifications and decodes nothing. Packets have one form for each codec whatever the container.
- D2: it references only the BCL, `Darkraise.IO` and the file-format failures. `IO/Containers/IsoTrack` stays as it is, because a change there voids the AVIF fuzz campaigns; what it reads wrongly for QuickTime (`ctts` of version 0 is signed there) is read again in `Media/Mp4`.
- D3: headers that change within a track are told in `MediaPacket.CodecData`; MP4 in one piece, transport streams and Ogg with one track can write them.
- D4: `CopyFrom` returns the tracks the new file cannot hold.
- Limits are listed in `src/Darkraise/Media/README.md`.

## Checks

| Check | Result (2026-12-28, Linux x64) |
|---|---|
| 43 files FFmpeg writes, every packet against ffprobe | equal, but for the differences `media_generate.py` names |
| 177 copied tracks, decoded by FFmpeg and compared with their sources | 0 differ (at `de8b9a8505`; the writers' limits changed after) |
| unit tests, with analysers | 152, none failed |
| fuzz `media-read` | 25 minutes at `8497d74a9f`: 8,166,190 runs, no finding. `833c0febb1` changed the readers after, so a new campaign at the wave's end counts |
| Windows, macOS, Arm, the NativeAOT app | not run |

## Review

- Automated security reviews: 12 findings, fixed; the last four in `0b25e765a4`.
- One independent review: 19 findings, fixed in `46ae0ba563` or documented. The worst: copying an ordinary Matroska file to MP4 could fail partway, because decode times were found from the first pictures only.
- Fuzzing found one defect: a time near the end of its range in IVF gave a negative duration.

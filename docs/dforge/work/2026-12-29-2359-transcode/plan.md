# Transcoding

**Asked:** R67 of the media programme: one file becomes another one, or an HLS and DASH ladder that Chrome plays, and a poster. FFmpeg only measures.

**Branch:** `feat/imaging-transcode`, on `feat/imaging-hevc-encode`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: one folder, `src/Darkraise/Transcoding`, and not one each below Media, Video and Audio: it is the only module that names all three (`TranscodingLayeringTests`). The resampler for sound was there since the audio encoders.
- D2: one thread decodes and hands each picture to a queue of three for each encoder; each encoder, and each encoded track of sound, has a thread; all copied tracks share one reader. `TrackMixer` orders the packets and holds back whoever is 16 MB ahead.
- D3: all sizes are cut at the same pictures because each encoder is asked for a key at every multiple of the segment's length (`VideoEncoderOptions.KeyEvery`, internal).
- D4: a ladder goes through temporary MP4 files, because the playlists tell the bit rate before the first segment is asked for.
- D5: time is limited by `MaxTime`. There is no limit for memory by an estimate, as the plan had: queues are bounded, and `VideoLimits` bounds the pictures.
- D6: `MediaTrack.Color` was added, so that HDR survives: MP4, Matroska and HLS tell it, and VP9 has no other place for it.
- D7: a file that begins later than 0 begins at 0 afterwards.

## Checks

Linux x64, 2026-12-29. Those marked * were made before the changes of the review.

| Check | Result |
|---|---|
| Ladder of 720, 480 and 240 rows, 30 s, two languages and subtitles | H.264 19.7 s, VP9 45.5 s, AV1 110.3 s; bit rates within 2 percent of those asked for in the two larger sizes |
| Chrome 150 plays them over DASH, with another size in each segment, and over HLS | to the end |
| Ladder of 1080, 720, 480 and 240 rows, 239 pictures, 12 cores * | H.264 14 pictures a second, HEVC 9, VP9 7, AV1 3; 1.2 to 1.3 GB |
| FFmpeg's same ladder with x264 `veryfast` * | 85 pictures a second; 1.9 to 3.4 dB less PSNR at the same bits |
| Random sources, options, damage, cancelling and time limits | 4,409 after the review, none failed: no hang, no exception that is not documented, equal cuts in all sizes, no file left |
| HDR10, 4:4:4 with odd sizes, a transport stream from 1000 s, a turned MP4, late sound * | right; the poster of the turned file looks as FFmpeg's |
| A Matroska file that begins at 10 s | picture and sound stay 23 ms apart, as in the source |
| Tests | 806 of the modules, 1,227 of guards and conformance |
| Strict builds | .NET 10, and .NET 11 for six projects |
| Windows, macOS, Arm, the NativeAOT app, players other than Chrome | not run |

## Review

One review with 15 findings, all handled. The worst: sound moved away from the pictures by as much as a file begins late; a ladder of VP9 in transport streams came out without its video and without a word; two pictures of odd shapes could ask for gigabytes; sound of files over 2 GB was refused. Also: two keys in a row for each segment at 23.976 and 29.97 pictures a second, colour numbers of a container that could be anything, the centre of four AAC channels on the left alone, colours up to a pixel away in videos of odd size, and an old file emptied by a mistake in the options.

Random runs found one more thing, which stays and is in the README: when pictures follow each other unevenly, the playlists of two sizes can tell the end of the last segment differently by about a picture. The reader of MP4 knows how long it is until the next picture is decoded, and not how long the last one is shown.

## Open

- H.264 and HEVC would gain most from encoding pictures of the same layer at the same time.
- Fuzz campaigns of `media-read` and `video-decode` are void, as they were in this stack already.

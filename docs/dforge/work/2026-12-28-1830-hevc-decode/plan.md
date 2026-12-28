# HEVC video decoding

**Asked:** the second part of R61 of the media programme: HEVC with motion, for video files. H.264 was the first (`2026-12-28-1740-h264-decode`).

**Branch:** `feat/imaging-hevc`, on `feat/imaging-h264`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: the decoder of HEIC pictures decodes video too. Motion, weights, reference pictures and the order of output are written from the text of ITU-T H.265, not ported.
- D2: off by default because of the patents (programme decision 28). A host calls `VideoDecodeOptions.Default.WithHevc()`; the README tells distributors to clear their licences.
- D3: Main, Main 10 and Main Still Picture: 8 to 10 bits, 4:2:0 and gray. Of streams with several layers only the base is decoded.
- D4: in video, streams of these profiles may have extension bits in their parameter sets, which are ignored as decoders of version 1 do. Pictures in HEIC files with such bits are refused as before.
- D5: rows of blocks coded as wavefronts are decoded on several threads, and so are the filters. Several pictures at once are left out until a host needs it.
- D6: H.264 and HEVC share the packet decoder (`UnitPacketDecoder`).
- D7: decoding also begins at a picture with a recovery point message, with gray frames in place of the missing ones, as FFmpeg does. Streams that refresh without such a message begin at the next random access picture only.
- D8: no more pictures are held than the standard allows for their size (6, 8, 12 or 16).

## Refused

4:2:2, 4:4:4, more than 10 bits, screen content, and different depths for brightness and colours.

## Checks

| Check | Result (2026-12-28, Linux x64) |
|---|---|
| 188 raw JCT-VC streams against FFmpeg | 175 equal; 10 are 4:2:2 or 4:4:4, 1 has unequal depths, 2 are drafts that newer streams replace |
| 27 clips of the corpus, 12 more in MP4, Matroska and transport streams, against FFmpeg | equal |
| 40 seeks to random times in each of 5 clips | none wrong |
| 24,000 damaged packets | no exception that is not documented, slowest packet 0.07 s |
| speed at 1080p | 83 frames a second on one thread, 143 on two, 205 on four, about 190 on eight |
| tests of video, HEVC and HEIC in `Darkraise.Tests` | 5,625 before the review's fixes, none failed; the 84 of video after them, none failed |
| `Darkraise.Core.Tests` for video | 90 after the fixes, none failed |
| strict build with .NET 10 | clean after the fixes |
| strict build with .NET 11 | clean before the fixes, not repeated |
| antivirus scan of the corpus and the seeds | clean |
| Windows, macOS, Arm, the NativeAOT app | not run |

The 175 streams were compared again after the review's fixes. The committed corpus has no tiles with motion, dependent slices, long-term references or PCM blocks, because x265 makes none; they were compared with the JCT-VC streams, which are not committed.

## Fuzzing

Target `video-decode`, unseeded campaigns that are not in the ledger yet:

| State | Seconds | Runs | Findings |
|---|---|---|---|
| before the review's fixes | 1,197.7 | 183,654 | 0 |
| commit `10839c6a7b` | 598.4 | 126,779 | 0 |

## Review

One review, with no memory or threading error and nine findings, all fixed:

- a stream of a few kilobytes could make the decoder hold about 2 GB of pictures (calculated); D8 bounds it;
- after damage or a seek, parameter sets that a stream had replaced were kept; the track's own are read again, for H.264 too;
- a random access picture with other parameter sets and no end of sequence before it did not begin a new sequence;
- a stream without random access pictures never began (D7);
- an unsupported picture behind the first ended the decoding instead of counting as damage;
- buffers for motion were allocated for HEIC pictures too;
- lists of references were worked out for each slice again;
- a picture parameter set for a sequence set that had not come yet was refused;
- the region counter was cleared without its map.

## Found on the way

- A scaling list predicted from a default list took its own default list instead. HEIC pictures were decoded by the same code.

# Transcoding

`Darkraise.Transcoding` makes other media files of media files, from .NET alone, on any system: with another codec, size or container, or
as a stream of several sizes for HLS and DASH. It puts together [`Darkraise.Media`](../Media/README.md), [`Darkraise.Video`](../Video/README.md)
and [`Darkraise.Audio`](../Audio/README.md).

```csharp
MediaTranscoder.Convert("clip.mkv", "clip.mp4", new TranscodeOptions
{
    Video = new VideoConversion(new Vp9EncoderOptions { Quality = 70 }) { MaxHeight = 720 },
    Audio = new AudioConversion(new OpusEncoderOptions()) { MaxChannels = 2 },
});
```

What has no conversion is copied without being decoded. `TranscodeReport.LeftOut` has the tracks that were not taken: other videos than the
first, sound that nothing decodes or of which there are more than 32 tracks to encode, and what the container cannot hold.

## A ladder

```csharp
StreamPackage package = MediaTranscoder.WriteLadder("film.mkv", "wwwroot/film", new LadderOptions(
[
    new(new Vp9EncoderOptions { BitRate = 5_000_000 }) { MaxHeight = 1080 },
    new(new Vp9EncoderOptions { BitRate = 2_700_000 }) { MaxHeight = 720 },
    new(new Vp9EncoderOptions { BitRate = 1_500_000 }) { MaxHeight = 480 },
])
{
    Audio = new AudioConversion(new OpusEncoderOptions()),
});
```

- The source is decoded once, and all sizes are encoded beside each other. Their segments begin at the same pictures, so that a player can
  change between them at any.
- Videos larger than the source are left out when there is one of its size. When there is none, the smallest of the larger ones stays, in the
  size of the source.
- A codec that players cannot take in the format of the segments is refused before anything is encoded.
- All languages of the sound are there once for all sizes, and so are subtitles in WebVTT and SubRip.
- The encoded tracks are kept in `TemporaryFolder` until all are done, which takes as much room as the stream.

## A poster

`MediaTranscoder.ReadPoster(source, time, maxWidth: 640)` gives the picture that is seen at a time as a `PixelBuffer`, for any codec of
pictures.

## What happens to the video and the sound

- Pictures are made smaller with the Lanczos filter, never larger, keep their shape, and get even sizes. Those that the file wants turned are
  turned, and the new file wants nothing.
- The colours mean what they did. A file whose colours are not told gets those of the size of the source, so that a small copy of an HD video
  keeps its colours. `VideoEncoderOptions.Color` asks for others, to which they are converted. All colours have half the rows and columns afterwards.
- `MaxFrameRate` leaves pictures out, and the video lasts as long as before. A video whose size changes gets the size of its first picture.
- Sound is resampled only where the codec needs it. When channels are mixed to fewer, everything becomes softer, so that nothing is cut off.
- Tracks stay in time: silence stands where the sound has gaps or begins late, as long as that is within an hour. A file that begins at
  another time than 0, as pieces of something longer do, begins at 0 afterwards, with all its tracks.

## Codecs that need licences

H.264, HEVC and AAC are under patents in some countries. They are encoded only when a host names their options, and decoded only when it asks:

```csharp
new TranscodeOptions
{
    VideoDecoding = VideoDecodeOptions.Default.WithH264().WithHevc(),
    AudioDecoders = AudioDecoderRegistry.CreateDefault().WithAac(),
}
```

A source with such video or sound is refused when it should be encoded and nothing was asked for. Whoever distributes the program sees to the
licences.

## Time and memory

Ten seconds of film in 1920x1080 at 24 pictures a second became a ladder of 1080, 720, 480 and 240 rows with sound (AMD Ryzen 9 8945HX,
12 cores, `VideoEncodeEffort.Fast`):

| Codec | Pictures a second | Most memory |
|---|---|---|
| H.264 | 14 | 1.2 GB |
| HEVC | 9 | 1.2 GB |
| VP9 | 7 | 1.2 GB |
| AV1 | 3 | 1.3 GB |

FFmpeg with x264 `veryfast` makes the same ladder at 85 pictures a second. At the same bit rates its pictures have 2 to 3.5 dB less PSNR than
those of the H.264 ladder here.

- Memory does not grow with the length: a few pictures and at most 16 MB of packets wait for each track.
- `MaxTime` ends the work with a `TimeoutException`, and the cancellation token ends it too, both once the pictures that are being encoded
  are done; one of 1080p in AV1 can take some seconds. `VideoLimits` and `AudioLimits` bound what a source may ask for, except
  `AudioLimits.MaxInputBytes`, as files are mostly video.
- Encoders take as many threads as `VideoEncoderOptions.Threads` says. The result does not depend on them.

## Limits

- HDR stays HDR: nothing fits it to an ordinary screen, and it needs an encoder with `BitDepth = 10`. MP4 and Matroska files and HLS tell
  players of it, but the brightness of the screen it was made on is lost.
- Pixels that are not square are taken as square, and samples of the colours to stand at the left between two rows, as in most videos.
- When pictures follow each other unevenly, playlists can tell the end of the last segment wrong by about a picture.
- A part of a file cannot be chosen, nor can live sources be read. Subtitles are copied and not converted, so SubRip does not get into MP4
  files; chapters, tags and covers are lost ([`AudioTagFile`](../Audio/README.md) writes them).
- After an exception the new file, or files of the stream, can be there without being whole.

# Video

`Darkraise.Video` decodes VP8, VP9 and AV1, and H.264 once a host asks for it ([H.264](#h264)), from .NET alone, on any system. It takes
the video of the files that `Darkraise.Media` reads: WebM and Matroska, MP4, MPEG transport streams and IVF.

```csharp
using VideoReader reader = VideoReader.OpenFile("clip.webm");
reader.Seek(TimeSpan.FromSeconds(30));
while (reader.TryRead(out VideoFrame? frame))
{
    using (frame)
    using (PixelBuffer picture = frame.ToPixels())
        Show(picture, frame.Time);
}
```

| Codec | What is decoded |
|---|---|
| VP8 | all four profiles |
| VP9 | profiles 0 to 3: 8, 10 and 12 bits; 4:2:0, 4:2:2, 4:4:0, 4:4:4 and RGB; lossless; pictures that change their size |
| AV1 | every profile: 8, 10 and 12 bits; gray, 4:2:0, 4:2:2, 4:4:4 and RGB; lossless; film grain; pictures that change their size |
| H.264 | Baseline to High 4:4:4 Predictive: 8 to 14 bits; gray, 4:2:0, 4:2:2, 4:4:4 and RGB; lossless; fields, and rows of fields within frames |

The frames are those of libvpx, libaom and FFmpeg, bit for bit: test vectors and clips of every format are compared
(`tests/assets/verification/conformance/video`).

## Frames

- `VideoFrame.CopyPlane` gives the samples as they were decoded, `ToPixels` red, green and blue. Dispose a frame when it has been
  used; it stays good when the reader is gone.
- `Color` is what the pictures say of their colours. Where they say nothing, `ToPixels` takes BT.709 from 720 rows on and BT.601
  below. What the container says of the colours is not read, so HDR video comes out with its own curve.
- A frame is not turned; `VideoReader.Track.Rotation` tells how it should be.
- A frame may have another size than the one before.

## Seeking and damage

- After `Seek` the next frame is the one that is seen at that time. All pictures from the last key on are decoded for it.
- After a damaged packet the frames up to the next key are left out, and `DamagedPackets` counts the packets.
- `VideoLimits` bounds the pixels of a picture and the bytes of a packet; what passes it is an `ImageLimitExceededException`. A
  decoder of VP9 may hold ten pictures at once, one of AV1 about fifteen, with two bytes a sample.
- Of the layers of a video in several sizes the last is given. A packet of AV1 that shows several pictures without calling them layers
  gives them all, with the same time.
- Some streams of H.264 have no key pictures and are refreshed bit by bit. Decoding begins where they say that it can, and gives the
  first frame that is whole; `Seek` goes farther back when that is behind the time.

## Packets

`VideoPacketDecoder.TryCreate` makes a decoder for the packets of a `MediaTrack`, for a host that reads the file itself:

```csharp
using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track)!;
decoder.TryDecode(packet);
while (decoder.TryTake(out VideoFrame? frame))
    Show(frame);
```

After the last packet call `Finish` and take what is left: of codecs that show pictures in another order than they are decoded some still
wait.

`VideoDecodeOptions.Threads` is how many threads one picture may use: tiles (of VP9 columns of tiles) are decoded side by side, and the
filters behind them work row by row on several threads. A picture of one tile gains from the filters alone, and so does
H.264. VP8 uses one thread.

## H.264

Nothing decodes H.264 by default, because it is under patents in some countries: whoever distributes a program that decodes it has to see
to the licences. A host turns it on:

```csharp
VideoDecodeOptions options = VideoDecodeOptions.Default.WithH264();   // Darkraise.Video.H264
using VideoReader reader = VideoReader.OpenFile("clip.mp4", options);
```

Not supported, with an `UnsupportedFormatException`: slices divided into partitions, pictures for switching between streams, colours of
another depth than the brightness, and the three colours coded as separate pictures. Of streams with several layers or views only the base
is decoded. A field without its other one is shown with each of its rows twice. More than 10 bits are decoded after the standard but not
compared with another decoder, because no encoder at hand makes them.

## Where it comes from

The decoders of VP8 and VP9 follow [libvpx](https://chromium.googlesource.com/webm/libvpx) 1.15.0 (BSD-3-Clause, with a grant of
patents; see `THIRD-PARTY-NOTICES.md`). AV1 is decoded by the decoder of AVIF pictures (`src/Darkraise/Imaging/Codecs/Avif/Av1`), which
follows libaom and dav1d. H.264 is written from ITU-T H.264.

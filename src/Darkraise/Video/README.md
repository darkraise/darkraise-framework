# Video

`Darkraise.Video` decodes VP8 and VP9 from .NET alone, on any system. It takes the video of the files that `Darkraise.Media` reads:
WebM and Matroska, MP4 and IVF.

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

The frames are those of libvpx, bit for bit: its test vectors and clips of every format are compared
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
  decoder of VP9 may hold ten pictures at once, with two bytes a sample.
- A packet of VP9 gives one picture at most, as in libvpx: of the layers of a video in several sizes the last.

## Packets

`VideoPacketDecoder.TryCreate` makes a decoder for the packets of a `MediaTrack`, for a host that reads the file itself:

```csharp
using VideoPacketDecoder decoder = VideoPacketDecoder.TryCreate(track)!;
decoder.TryDecode(packet);
while (decoder.TryTake(out VideoFrame? frame))
    Show(frame);
```

`VideoDecodeOptions.Threads` is how many threads one picture of VP9 may use: columns of tiles are decoded side by side, and edges are
smoothed row by row on several threads. A narrow picture has one column, so that only its edges gain. VP8 uses one thread.

## Where it comes from

Both decoders follow [libvpx](https://chromium.googlesource.com/webm/libvpx) 1.15.0 (BSD-3-Clause, with a grant of patents; see
`THIRD-PARTY-NOTICES.md`).

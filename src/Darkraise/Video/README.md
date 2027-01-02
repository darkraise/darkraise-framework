# Video

`Darkraise.Video` decodes VP8, VP9 and AV1, and H.264 and HEVC once a host asks for them ([below](#h264-and-hevc)), from .NET alone, on any
system, and encodes VP9, AV1, H.264 and HEVC ([below](#encoding)). It takes the video of the files that `Darkraise.Media` reads: WebM
and Matroska, MP4, MPEG transport streams and IVF.

```csharp
using VideoReader reader = VideoReader.Open("clip.webm");
reader.Seek(TimeSpan.FromSeconds(30));
while (reader.TryRead(out VideoFrame? frame))
{
    using (frame)
    using (PixelBuffer picture = frame.ToPixels())
        Show(picture, frame.Time);
}
```

`VideoReader.Open` takes an `IByteSource`, which stays the caller's: the reader does not dispose it, also when the video cannot be
opened. The reader of `OpenFile` closes its file.

| Codec | What is decoded |
|---|---|
| VP8 | all four profiles |
| VP9 | profiles 0 to 3: 8, 10 and 12 bits; 4:2:0, 4:2:2, 4:4:0, 4:4:4 and RGB; lossless; pictures that change their size |
| AV1 | every profile: 8, 10 and 12 bits; gray, 4:2:0, 4:2:2, 4:4:4 and RGB; lossless; film grain; pictures that change their size |
| H.264 | Baseline to High 4:4:4 Predictive: 8 to 14 bits; gray, 4:2:0, 4:2:2, 4:4:4 and RGB; lossless; fields, and rows of fields within frames |
| HEVC (H.265) | Main, Main 10 and Main Still Picture: 8 to 10 bits; gray and 4:2:0; lossless |

The frames are those of libvpx, libaom and FFmpeg, bit for bit: test vectors and clips of every format are compared
(`tests/assets/verification/conformance/video`).

## Frames

- `VideoFrame.CopyPlane` gives the samples as they were decoded, `ToPixels` red, green and blue. Dispose a frame when it has been
  used; it stays good when the reader is gone.
- `Color` is what the pictures say of their colours. Where they say nothing, `ToPixels` takes BT.709 from 720 rows on and BT.601
  below. What they leave out is taken from what the container says (`MediaTrack.Color`). HDR video comes out with its own curve.
- A frame is not turned; `VideoReader.Track.Rotation` tells how it should be.
- A frame may have another size than the one before.

## Seeking and damage

- After `Seek` the next frame is the one that is seen at that time. All pictures from the last key on are decoded for it.
- After a damaged packet the frames up to the next key are left out, and `DamagedPackets` counts the packets.
- `VideoLimits` bounds the pixels of a picture and the bytes of a packet; what passes it is a `LimitExceededException`. A
  decoder of VP9 may hold ten pictures at once, one of AV1 about fifteen, one of HEVC six of the largest size and sixteen small ones,
  with two bytes a sample.
- Of the layers of a video in several sizes the last is given. A packet of AV1 that shows several pictures without calling them layers
  gives them all, with the same time.
- Some streams of H.264 and HEVC have no key pictures and are refreshed bit by bit. Decoding begins where they say that it can, and gives the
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

`VideoDecodeOptions.Threads` is how many threads one picture may use: tiles of AV1 and columns of tiles of VP9 are decoded side by side, and the
filters behind them work row by row on several threads. A picture of one tile gains from the filters alone, and so does
H.264. Pictures of HEVC whose rows of blocks were coded for it (wavefronts, which x265 writes unless told otherwise) are decoded
several rows at a time. VP8 uses one thread.

## H.264 and HEVC

Nothing decodes H.264 or HEVC video by default, because they are under patents in many countries: whoever distributes a program that
decodes them has to see to the licences, which are separate for the two. A host turns each on:

```csharp
VideoDecodeOptions options = VideoDecodeOptions.Default
    .WithH264()    // Darkraise.Video.H264
    .WithHevc();   // Darkraise.Video.Hevc
using VideoReader reader = VideoReader.Open("clip.mp4", options);
```

Of H.264 are not supported, with an `UnsupportedFormatException`: slices divided into partitions, pictures for switching between streams, colours of
another depth than the brightness, and the three colours coded as separate pictures. Of streams with several layers or views only the base
is decoded. A field without its other one is shown with each of its rows twice. More than 10 bits are decoded after the standard but not
compared with another decoder, because no encoder at hand makes them.

Of HEVC are not supported, with the same exception: 4:2:2, 4:4:4 and more than 10 bits (the range extensions), screen content, and
colours of another depth than the brightness. Of streams with several layers or views only the base is decoded. Pictures that wait to be
shown when a sequence ends in the middle of a stream are dropped where the standard says so, as FFmpeg does.

## Encoding

`Darkraise.Video.Encoders` makes the packets of a track of VP9 (`Vp9EncoderOptions`), which browsers and Android play, or of AV1
(`Av1EncoderOptions`), which newer browsers and devices play. Neither needs a licence. `Darkraise.Video.H264` adds H.264
(`H264EncoderOptions`), which almost everything plays, and `Darkraise.Video.Hevc` HEVC (`HevcEncoderOptions`), which most newer devices
play. Both are under patents in some countries, and whoever distributes an encoder has to see to the licences, which are separate for the
two:

```csharp
var encoder = VideoPacketEncoder.Create(new Vp9EncoderOptions { Quality = 70 }, 1280, 720);
using MediaWriter writer = MediaWriter.CreateFile("clip.webm");
writer.AddTrack(encoder.Track);
for (int i = 0; i < pictures.Count; i++)
{
    encoder.Write(pictures[i], TimeSpan.FromSeconds(i / 25.0));
    while (encoder.TryTake(out MediaPacket packet))
        writer.Write(packet);
}

encoder.Finish();
while (encoder.TryTake(out MediaPacket packet))
    writer.Write(packet);
writer.Finish();
```

- `Write` takes a `PixelBuffer` with its time, or a `VideoFrame` of a decoder. A picture is shown until the next one is.
- `Quality` says how good the pictures are, and the video takes the bits that needs. `BitRate` says instead how many bits a second there
  are on average: within about a tenth for a video of some seconds or more, unless it cannot be made so small. The encoder goes over
  the pictures once, so it does not know how hard those are that follow.
- For VP9 `Effort.Good` makes files a few percent smaller than libvpx with two passes and `cpu-used 1` for the same difference from the
  original, and `Fast` than with `cpu-used 4`. It needs three to four times as long as libvpx on one thread; more threads help, and the
  packets do not depend on how many there are.
- The sizes below are for the same difference from the original, on three clips of 1280 x 720 pixels: a crowd, a film with grain and an
  animation. Speeds are for 1920 x 1080 pixels with 16 threads on eight busy cores.
- For AV1 `Effort.Good` makes files between 3 percent smaller and 13 percent larger than libaom with two passes and `cpu-used 6`, but
  for the film with grain, where they are 36 percent larger; `Fast` makes them 4 to 20 percent larger, and 44 percent for the film.
  `Good` makes about 0.5 pictures a second and `Fast` 1.4.
- For H.264 `Effort.Good` makes files 3 to 28 percent smaller than x264's `medium`, and `Fast` 6 to 32 percent smaller than `veryfast`.
  x264 is far faster, 11 to 24 times on one thread: here `Good` makes about 5 pictures a second and `Fast` 7. It writes the High
  profile, without interlacing.
- For HEVC `Effort.Good` makes files 18 to 37 percent smaller than x265's `medium`, and `Fast` 14 to 30 percent smaller than `veryfast`.
  x265 is faster, 6 to 13 times and 4 to 9 times on one thread: here `Good` makes about 1.6 pictures a second and `Fast` 4. It writes
  the Main profile, or Main 10 with 10 bits.
- Pictures that are not made from one another are encoded at once, but for VP9. The packets do not depend on the number of threads.
- Colours have half the rows and columns (4:2:0), with 8 or 10 bits, and for H.264 with 8 only. Pictures of H.264 and HEVC have even
  sizes. Sixteen pictures wait to be encoded together (eight for H.264 where its level has no room for more, as at 1920 x 1080), so the
  packets come later than the pictures; it is not made for calls.
- Another scene begins with a picture that needs no other, and there is one in each `KeyInterval`.
- The packets of VP9 keep the matrix and the range of the colours, but neither primaries nor the curve of HDR. When `Color` is set the
  track has them (`MediaTrack.Color`), and MP4, Matroska and WebM files tell them to players. AV1 keeps all of them.
- A track of AV1 has its `CodecData` from the beginning when `Color` is set. Else it is empty, and `MediaWriter` takes it from the first
  packet. The level that it, H.264 and HEVC tell is for 60 pictures a second, whatever the video has, and for `BitRate` when that is set.
  With `Quality` nobody knows the bits before: with the highest ones a player that goes by the level can be too slow for grainy video.
  `BitRate` is a mean, and single scenes can take more than the level says, as can a single picture of much grain.
- A track of H.264 or HEVC has to tell what its colours mean before the first picture comes. When `Color` is not set, that is BT.709 for 720 rows
  or more and else BT.601, and frames with another matrix or range are converted. Primaries and the curve
  never are: set `Color` for video of BT.2020 or HDR, or it is shown with wrong colours.
- Pictures of H.264 and HEVC do not come in the order in which they are shown: a packet's `Time` says when it is shown, and `DecodeTime` when it
  is decoded, which for the first ones is before the video begins. MP4 files and transport streams keep both; Matroska
  files keep the first alone, from which readers find the other.
- About 500 MB are held for 1920 x 1080 pixels with many threads, and 2 GB for 3840 x 2160; half of that for VP9.

## Where it comes from

The decoders of VP8 and VP9 follow [libvpx](https://chromium.googlesource.com/webm/libvpx) 1.15.0 (BSD-3-Clause, with a grant of
patents; see `THIRD-PARTY-NOTICES.md`). The encoders of VP9 and AV1 choose in their own way; that of VP9 writes as libvpx does. AV1 is
decoded by the decoder of AVIF pictures (`src/Darkraise/Imaging/Codecs/Avif/Av1`), which follows libaom and dav1d, and the encoder shares
its tables, its contexts and what makes a picture from values. H.264 is decoded and encoded
as ITU-T H.264 says; its encoder chooses in its own way too, and so does that of HEVC, which shares the writing of values with the
encoder of HEIC pictures. HEVC is decoded by the decoder of HEIC pictures
(`src/Darkraise/Imaging/Codecs/Heic/Hevc`), which follows HM 18.0 (BSD-3-Clause); what pictures take from others is written from
ITU-T H.265.

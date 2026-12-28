# Media containers

`Darkraise.Media` reads and writes the files that hold video, sound and subtitles, from .NET alone, on any system. It finds the
tracks, reads their packets, seeks, and copies them from one container into another. It decodes nothing: a packet is what a
decoder takes. It references `Darkraise.IO` and the failures of files, and nothing else.

| Container | Files | Read | Written |
|---|---|---|---|
| MP4 | `.mp4`, `.m4a`, `.m4v`, `.mov`, `.3gp`, in one piece or in fragments | yes | yes, both ways |
| Matroska | `.mkv`, `.mka`, `.webm`, also live ones without lengths | yes | yes |
| MPEG transport stream | `.ts`, `.m2ts`, packets of 188, 192 or 204 bytes | yes | yes, 188 |
| Ogg | `.ogg`, `.oga`, `.opus`, chained ones too | sound | sound |
| IVF | `.ivf` | yes | yes |
| ADTS | `.aac` | yes | no |

```csharp
using MediaReader reader = MediaReader.OpenFile("film.mkv");
foreach (MediaTrack track in reader.Tracks)
    Console.WriteLine($"{track.Index}: {track.Codec} {track.Width}x{track.Height} {track.SampleRate} {track.Language}");

reader.Seek(TimeSpan.FromMinutes(5));
while (reader.TryRead(out MediaPacket packet))
    Console.WriteLine($"{reader.Tracks[packet.Track].TimeBase.ToTimeSpan(packet.Time)} {packet.Data.Length}");
```

Into another container, without a change of quality:

```csharp
using MediaReader reader = MediaReader.OpenFile("film.mkv");
using MediaWriter writer = MediaWriter.CreateFile("film.mp4");
IReadOnlyList<MediaTrack> left = writer.CopyFrom(reader);  // what MP4 cannot hold, such as SubRip
writer.Finish();                                           // without it the file is not whole
```

## Packets

A track says the same whatever container it is from, so a decoder or a writer need not know the container. `MediaCodecs` tells
for every codec what `MediaTrack.CodecData` and `MediaPacket.Data` are: H.264 and HEVC have lengths before their units and an
`avcC` or `hvcC` record, AAC has no ADTS header, Opus has its `OpusHead`, and so on. A codec that is not in the list has the name
that the file gives it, and its packets as they stand in the file.

- `Time` is when a packet is shown or heard, `DecodeTime` when it is decoded, both in `MediaTrack.TimeBase`. Packets come in the order
  of decoding. Matroska does not tell decode times; they are found from the order of the pictures and what the codec says of it.
- Sound can begin before 0: what an encoder adds at the start (`OpusHead` tells how much, MP4 has an edit list) is not heard. A last
  packet of which only a part is heard has a shorter `Duration` than its samples.
- `Duration` is 0 for video in transport streams, which do not tell it.
- Times begin at 0. `MediaReader.StartTime` is what a transport stream itself calls its start.
- `MediaPacket.CodecData` is set where the headers change within a track, as in a chained Ogg file or an MP4 file with several
  descriptions. MP4 files in one piece, transport streams and Ogg files with one track can tell it; the other writers refuse the
  packet with an `ArgumentException`.

`SelectTracks` leaves out tracks; do it before the first packet.

`Seek` goes to the last key picture at or before a time, and to what belongs to it in the other tracks. Without video, it goes to the
packet that is heard at the time. A decoder of sound needs a few packets before it is right again (80 ms for Opus, one packet for AAC,
MP3 and Vorbis, about a second for high-efficiency AAC), so seek that much earlier and leave out what comes before. A subtitle that began before the key picture is not
found. MP4 has a table of all packets, Matroska mostly one of its key pictures; in the others the place is searched.

## Writing

- `MediaWriter.CanHold` tells which container holds which codec.
- An MP4 file needs a stream that can seek, and its table stands at the end. `MediaWriteOptions.IsFragmented` writes it in pieces that
  can be played or sent while the rest is written, into any stream. Uncompressed sound is not written in fragments.
- A `.webm` file takes only the codecs that WebM allows; `CopyFrom` leaves out the others.
- Add all tracks first, and write packets of all tracks in the order of their times, or the file cannot be played without jumping.
- The writer checks times and what it has to understand, not that the pictures can be decoded.
- In MP4 a subtitle ends when the next begins. The mark of Dolby Atmos is not written; the sound itself is unchanged.

## Limits

`MediaLimits` bounds what a file may ask for: the number of tracks, the bytes of a packet (also when it is unpacked), and those of the
tables. More is an `ImageLimitExceededException`; a damaged file is a `MalformedFileException`, or ends early where what is
left can still be used.

Not done:

- Encrypted tracks are listed (`IsEncrypted`). Their packets stay encrypted; those of transport streams are left out.
- AVI, FLV, ASF, MXF, video in Ogg, program streams (`.mpg`, `.vob`) and QuickTime files with compressed tables are not read.
- Transport streams one behind the other in one file play on, but `Duration` and `Seek` go by the times in the file.
- H.264 and HEVC in IVF, and in Matroska as Windows names them, are listed as `h264_annexb` and `hevc_annexb` and are not copied.
- In transport streams AAC in LATM, DTS and TrueHD are only listed, a piece of video has to hold whole pictures, and streams that a
  later table adds are left out.
- ADTS headers with several packets of AAC behind one are refused in `.aac` files, as is a change of the sample rate; in transport streams
  such packets stay together, and only the first is decoded.
- Chapters, tags and covers are read by `Darkraise.Audio.Metadata` from the files that it knows.

## Where it comes from

Written for the framework from the specifications: ISO/IEC 14496-12, -14 and -15, the QuickTime file format, RFC 8794 and 9559
(Matroska), ISO/IEC 13818-1, RFC 3533, 7845 and 5334 (Ogg), the Opus, FLAC, VP9 and AV1 bindings of MP4, and ETSI TS 102 366 (AC-3).

The corpus is `tests/assets/verification/conformance/media`: FFmpeg wrote its files, and ffprobe says which packets they have.
Copies of all of them into every container were decoded by FFmpeg to the same pictures and sound
(`tools/conformance/media_generate.py --check`). The fuzz target is `media-read`.

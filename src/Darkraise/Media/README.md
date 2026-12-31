# Media containers

`Darkraise.Media` reads and writes the files that hold video, sound and subtitles, from .NET alone, on any system. It finds the
tracks, reads their packets, seeks, copies them from one container into another, and packages them for streaming. It decodes nothing: a packet is what a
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

`MediaReader.Open` takes an `IByteSource`, which the reader reads until it is disposed and does not dispose, also when the file cannot
be opened. The source stays the caller's, unlike that of a document (`PdfDocument`, `ArchiveFile`), which owns it from `Open` on. The
reader of `OpenFile` closes its file.

## Packets

A track says the same whatever container it is from, so a decoder or a writer need not know the container. `MediaCodecs` tells
for every codec what `MediaTrack.CodecData` and `MediaPacket.Data` are: H.264 and HEVC have lengths before their units and an
`avcC` or `hvcC` record, AAC has no ADTS header, Opus has its `OpusHead`, and so on. A codec that is not in the list has the name
that the file gives it, and its packets as they stand in the file.

- `Time` is when a packet is shown or heard, `DecodeTime` when it is decoded, both in `MediaTrack.TimeBase`. Packets come in the order
  of decoding. Matroska does not tell decode times; they are found from the order of the pictures and what the codec says of it.
- Sound can begin before 0: what an encoder adds at the start (`OpusHead` tells how much, MP4 has an edit list) is not heard. A last
  packet of which only a part is heard has a shorter `Duration` than its samples. The writers keep it so. A packet at the end of which
  nothing is heard, as an Ogg file or a Matroska file can tell, has a `Duration` of 0 and is left out of MP4 files and, unless it is
  Opus, of transport streams, which cannot tell that.
- `Duration` is 0 for video in transport streams, which do not tell it.
- Times begin at 0. `MediaReader.StartTime` is what a transport stream or an Ogg file itself calls its start. So it alone tells that
  the sound of an Ogg file begins late, also in one that `MediaWriter` wrote: add it to the times where that delay counts. Several
  tracks of a file stay as far apart as they are.
- A picture of an MP4 file lasts until the next one is shown. In a file in fragments a picture before a pause can have less, and one that
  is shown last but not decoded last has the shorter of the times that the file tells.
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
  can be played or sent while the rest is written, into any stream. Uncompressed sound is not written in fragments. The newest picture
  waits for the next one, because the samples of a fragment add up to the start of the next fragment.
- A `.webm` file takes only the codecs that WebM allows; `CopyFrom` leaves out the others.
- Add all tracks first, and write packets of all tracks in the order of their times, or the file cannot be played without jumping.
- The writer checks times and what it has to understand, not that the pictures can be decoded.
- In MP4 a subtitle ends when the next begins. The mark of Dolby Atmos is not written; the sound itself is unchanged.

## Streaming

`Darkraise.Media.Streaming` cuts files into the segments that players load over HTTP, and writes the playlists of HLS and the manifest of
DASH. Nothing is decoded or encoded again; any web server can send the files.

```csharp
using MediaReader large = MediaReader.OpenFile("film-1080.mp4"), small = MediaReader.OpenFile("film-360.mp4");
StreamPackage package = StreamPackager.Write([large, small], "wwwroot/film");
Console.WriteLine($"{package.HlsFile} {package.DashFile} {package.Duration}");  // main.m3u8 main.mpd
```

- The sources show the same with more or fewer bits, and a player changes between their videos, one of each. Sound is taken from the first
  source that has any, subtitles likewise, and both from all sources without a video. Encode the videos with a key picture at the same times.
- A segment ends at the first key picture behind each multiple of `SegmentDuration`, so it can only be as short as the keys allow.
- `Format` is MP4 for HLS and DASH, or transport streams for old players of HLS. `IsSingleFile` puts all segments of a track into one file, of
  which players ask for ranges of bytes.
- [`MediaTranscoder.WriteLadder`](../Transcoding/README.md) makes such videos from one file. HLS players are told of HDR (`VIDEO-RANGE`).
- A second overload of `Write` asks for a stream for each file, for one to put them into a store. The playlists come last.
- WebVTT and SubRip become one WebVTT file for each track, without the places of the cues.
- `LeftOut` has the tracks that were not taken: those that another source has too, and what players or the segments cannot take, such as VP8,
  Vorbis and uncompressed sound, and tracks without any packets.
- A recording that was cut out of a longer one keeps its times in some files. The package begins at 0 all the same: with the first of the
  video and the sound of all sources, and the others stay as far behind it as they are. An MP4 file in one piece says itself where it begins.
- `CodecStrings.Of` gives the name by which players know the codec of a track (`avc1.64001F`), as `MediaSource.isTypeSupported` asks for it.

What players make of it: Chrome plays MP3 only in transport streams, and cannot jump into H.264 whose groups of pictures are open. A player of
transport streams hears what an encoder of sound adds at the start. Live streams, encryption, and an endpoint for ASP.NET are not done.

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
(Matroska), ISO/IEC 13818-1 and 23009-1 (DASH), RFC 8216 (HLS) and 6381, RFC 3533, 7845 and 5334 (Ogg), the Opus, FLAC, VP9 and AV1 bindings of MP4, and ETSI TS 102 366 (AC-3).

The corpus is `tests/assets/verification/conformance/media`: FFmpeg wrote its files, and ffprobe says which packets they have.
Copies of all of them into every container were decoded by FFmpeg to the same pictures and sound
(`tools/conformance/media_generate.py --check`). The fuzz target is `media-read`.

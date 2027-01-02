# Audio

`Darkraise.Audio` decodes audio files to interleaved 32-bit floats. It references only .NET, `Darkraise.Imaging`
(the `FileFormatException` family), `Darkraise.IO` (`IByteSource`) and `Darkraise.Media` (the containers). On any system it
decodes WAV, FLAC, MP3 (and layers I and II), Vorbis and Opus, from their own files and from Ogg, MP4, Matroska, WebM and MPEG
transport streams, and AAC once a host asks for it ([AAC](#aac)). The tags of MP3, MP4, FLAC, Ogg Vorbis and Opus files are read and
written on any system ([Tags](#tags)).

## Decoding a file

```csharp
AudioDecoderRegistry decoders = AudioDecoderRegistry.CreateDefault();
using AudioStream stream = decoders.OpenFile(path);

var buffer = new float[4096 * stream.Info.Channels];
float peak = 0;
int frames;
while ((frames = stream.Read(buffer)) > 0)
{
    foreach (float sample in buffer.AsSpan(0, frames * stream.Info.Channels))
        peak = Math.Max(peak, Math.Abs(sample));
}
```

`OpenFile` picks the decoder by signature, then by extension, and closes the file when the stream is disposed. `Open`
takes an `IByteSource`, which the stream reads until it is disposed and does not dispose, also when opening fails. `AddAudio()` registers the
default registry as a singleton; `With(...)` returns a registry with more decoders asked after these. A new decoder implements `IAudioDecoder`;
[Adding a format](../../../docs/assets/adding-a-format.md) lists what it needs.

## The stream

- `Info` gives the codec's name, the sample rate, the channel count, the frame count (null when the file does not say),
  the bit rate and, for an uncompressed codec, the stored bits per sample.
- `Read` decodes up to `destination.Length / Channels` frames, interleaved, nominally in [-1, 1], and returns the frames
  written: 0 only at the end, or when the destination holds less than a frame. `Position` is the next frame it returns.
- `Seek(frame)` moves to a frame; past the end of a stream of known length it moves to the end. The samples after a seek
  are bit for bit those a sequential read gives there, with three exceptions. Opus carries its past along, so its samples are
  nearly equal (within 3e-7 for music, 0.0035 for voices). The noise that high-efficiency AAC adds is another one. Matroska and WebM round times, so Vorbis in them can be up to half
  a millisecond off its place, and `Info.FrameCount` a few frames more or less than reading from the start gives. A seek that
  fails or is cancelled leaves `Position` as it was, and the next `Read` goes on from there.
- Channels come in the order of WAVE files (left, right, centre, low, back, side), whatever order the format has.
- A stream is read by one caller at a time. Malformed data, wherever it is met, throws a `FileFormatException`; a read or
  seek takes a `CancellationToken`.

`AudioDecodeOptions.Limits` caps what a file can make a decoder allocate or do: the input size, channels, sample rate,
declared frames, packet size, Ogg pages and Vorbis codebook values. A file over a cap throws
`AudioLimitExceededException` before the allocation, even when it is well formed.

## Waveform peaks

`WaveformPeaks.Compute(stream, columns)` reads a stream from its position to its end and keeps, for each column, the
lowest and highest sample of the frames under it: a lane per channel for one or two channels, one lane of their
envelope for more (`Lanes`, `Minimum(lane)`, `Maximum(lane)`). Its memory is bounded by the columns, not the length: it
keeps blocks of frames whose size doubles as the stream goes on, so a column's edge falls within half a column. A
stream shorter than the columns repeats each frame under the columns it covers; an empty one is flat at 0.
`FrameCount` is the frames actually read, which is the length of a file that does not declare one. Compute off the UI
thread and pass a `CancellationToken`: it reads the whole file.

`Darkraise.Assets.AudioPreviewProvider` draws the peaks as a thumbnail (a mid grey on transparent, twice as wide as
high), through `ThumbnailServiceOptions.AudioDecoders`.

## WAV

`WavDecoder` reads little-endian RIFF WAVE files: integer PCM of 1 to 8 bytes a sample (8-bit unsigned, the rest
signed, with the extensible header's valid bits), 32- and 64-bit IEEE float, A-law and µ-law, in the plain or the
extensible format header. Chunks are walked to the end of the file, since the declared RIFF size is often wrong, and a
`data` chunk declaring more than the file holds is cut to what is there. Big-endian (`RIFX`) and 64-bit (`RF64`) files
are refused as unsupported.

## Ogg Vorbis

`VorbisDecoder` is written from the Vorbis I specification and matches libvorbis within 2^-15 on the conformance set
(`tests/assets/verification/conformance`, `vorbis`). It indexes the Ogg pages when it opens, so the frame count is
exact, and a seek restarts at the last page whose granule position is at or before the frame and decodes forward. Files put
behind each other (a chained file) are one sound when they have the same channels and sample rate; otherwise only the first is
heard. Floor type 0, which no libvorbis release since 2002 writes, is refused as unsupported.

## FLAC

`FlacDecoder` is written from RFC 9639 and gives FFmpeg's samples exactly, in all depths up to 32 bits. A damaged frame is silent
for as long as it was. When the head does not tell the length, the frames do.

## MP3

`MpegDecoder` decodes layers I, II and III of MPEG 1, 2 and 2.5, after minimp3. What an encoder says it added at the start and
the end (in a LAME or Xing frame) is left out. The frame count is the encoder's when that
fits the size of the file, and is otherwise found by reading the heads of all frames.

## Opus

Opus is decoded after libopus 1.5.2, always at 48 kHz: all twelve test vectors of RFC 8251 give its samples. The gain of the head
is applied, and the packets of up to 255 channels are taken apart. Ambisonics
come as their stored channels (mapping family 2), and those of family 3 are refused.

## AAC

No default registry decodes AAC, because AAC is under patents in some countries: whoever distributes a program that decodes it has to
see to the licences. A host turns it on:

```csharp
AudioDecoderRegistry decoders = AudioDecoderRegistry.CreateDefault().WithAac();   // Darkraise.Audio.Aac
```

It then plays the AAC in MP4, Matroska and transport streams, and `.aac` files. `AacAudio.CreatePacketDecoder(track)` is
`AudioPacketDecoder.TryCreate` for a track of AAC.

- Low complexity (AAC-LC) and high efficiency in both versions (HE-AAC, with high frequencies added, and HE-AAC v2, with a second channel
  made of one), up to 7.1 channels. The samples are FFmpeg's within 1e-4, but for noise that a file only describes.
- Where the head of a file does not say that high frequencies or a second channel are added, the first packets do.
- `UnsupportedFormatException`: the main, scalable, error-resilient, low-delay and extended (xHE-AAC) kinds, and packets of 960 samples.
- What an encoder adds at the start is left out only where the container says it: files that say it only in iTunes' own
  `iTunSMPB` tag begin with a little silence.

## The sound of media files

`MediaAudioDecoder` plays the first track of a media file that can be decoded, a default one before others. A gap in it is silent,
up to an hour in all. What a container cuts off at the start or the end is not heard, but of an MP4 edit list only the start
counts. A file cut out of a longer one, or recorded from a running stream, begins with its first packet; an MP4 file in one piece
begins where it says. Encrypted tracks are not decoded.

## Packets

`AudioPacketDecoder.TryCreate(track)` decodes the packets of one `MediaTrack`, for a host that reads the container itself. It
returns null for a codec it does not have. `Reset` belongs before the first packet after a seek, which goes `LeadFrames` further
back than the place wanted, and what `TryDecode` gives for those is thrown away.

```csharp
using MediaReader reader = MediaReader.Open(source);
MediaTrack track = reader.Tracks.First(one => one.Kind == MediaKind.Audio);
reader.SelectTracks(track.Index);
AudioPacketDecoder decoder = AudioPacketDecoder.TryCreate(track)
    ?? throw new NotSupportedException(track.Codec);
while (reader.TryRead(out MediaPacket packet))
{
    if (!packet.CodecData.IsEmpty)
        decoder = AudioPacketDecoder.TryCreate(track with { CodecData = packet.CodecData })!;
    if (decoder.TryDecode(packet.Data.Span, out ReadOnlySpan<float> samples))
        Play(packet.Time, samples);
}
```

The samples are all that a packet has. What comes before the time 0, and what goes beyond `packet.Duration`, is not to be heard.

The FLAC, MP3, Opus, AAC and media decoders are checked against FFmpeg and libopus
(`tests/assets/verification/conformance/audio` and `aac`) and fuzzed as `sound-decode`.

## MP3 through Media Foundation

The portable decoder comes first in the default registry, so this one is for a host that asks for it.

`Darkraise.Win32UI.Audio.MediaFoundationAudioDecoder` decodes MP3 with Media Foundation's source reader. Add it with
`AudioDecoderRegistry.CreateDefault().WithWindowsAudio()`, or register that registry with `AddWindowsAudio()`. Its
frame count is Media Foundation's duration, an estimate for a file without a Xing or VBRI header, so a stream may end
before it and never reads past it. A seek decodes forward to the frame, from the start of the file when the frame is
behind the position. Windows N editions without the Media Feature Pack have no Media Foundation: every file is refused
there as unsupported.

## Playing on Windows

`Darkraise.Win32UI.Audio.AudioPlayer` plays a stream it owns on the default render device through WASAPI in shared
mode, on a thread of its own, the only reader of the stream from then on. Windows converts the stream's rate and
channels to the device's. `IsPlaying` plays or pauses, `Seek(frame)` drops what was queued, `Volume` (0 to 1) scales
the samples sent and `Loop` starts over at the end; without loop the end pauses, and playing again from there starts
over. The player raises no events: a view polls `Position` and `State` (`Paused`, `Playing`, `NoDevice`, `Failed` with
`Error`). It follows a change of the default device within `DeviceCheckMilliseconds`, from the frame heard, and with
no device waits, paused, for one. `Dispose` stops the sound at once.

```csharp
AudioDecoderRegistry decoders = AudioDecoderRegistry.CreateDefault().WithWindowsAudio();
using (AudioStream stream = decoders.OpenFile(path))
    waveform.SetAudio(stream.Info, WaveformPeaks.Compute(stream, WaveformView.PeakColumns));   // off the UI thread

var player = new AudioPlayer(decoders.OpenFile(path)) { Volume = 0.8f };
waveform.Player = player;
```

`Darkraise.Win32UI.Controls.WaveformView` (`View.WaveformView()`) draws the peaks, the played part in the primary
colour, a playhead and a caption of the position, the length and the format. Given a `Player` it follows and seeks it;
without one the host sets `Position`. `Clear`, `SetReading`, `SetAudio` and `SetFailed` set what it shows. A click or a
drag seeks on release; focused, Space plays or pauses, Left and Right move five seconds, Home and End go to either end.
It does not own the player: the host disposes it. The demo's WaveformView page shows each state.

## Tags

`Darkraise.Audio.Metadata.AudioTagFile` reads and writes what an audio file says about itself: MP3 (and layers I and II) with
ID3v1 and ID3v2.2 to 2.4, MP4 (`m4a`, `m4b`), FLAC, and Vorbis and Opus in Ogg. Decoding the sound is not needed for it.

```csharp
AudioTagInfo info = AudioTagFile.Read("book.m4b");   // Format, Duration, Tags
AudioTags tags = info.Tags with
{
    Title = "A book",
    Artists = ["Its author"],
    Pictures = [AudioPicture.FrontCover(File.ReadAllBytes("cover.jpg"))],
    Chapters = [new(TimeSpan.Zero, "One"), new(TimeSpan.FromMinutes(12), "Two")],
};
AudioTagFile.Save("book.m4b", tags);
```

- **What a change touches.** `Save` and `Write` compare the given tags with those of the file and write only what differs. The
  sound is copied byte for byte (in Ogg, its pages get new numbers), and so are frames, boxes and fields that `AudioTags` has no
  place for. The same tags give the same file. `Save` writes beside the file and then replaces it.
- **`Other`** holds the texts without a property of their own, by the name they have in the file: `TXXX` descriptions and frame
  names such as `TBPM` in ID3, iTunes' types such as `tmpo` and its free names in MP4 (`space:name` when the space is not
  iTunes'), field names in FLAC and Ogg. Numbers of MP4 files are texts here. Where a FLAC or Ogg file has two names for one
  thing (`COMMENT` and `DESCRIPTION`), the one that does not count is here too; without a comment, both go.
- **Chapters** are ID3's `CHAP` and `CTOC` frames, `CHAPTER001` fields in FLAC and Ogg, and in MP4 both a track of texts, as
  Apple's programs read it, and Nero's list, which holds up to 255. Times are written in milliseconds.
- **ID3** is written as version 2.4 in UTF-8, whatever version the file had. Encrypted frames, those of 2.2 without a name in
  2.4, and `RVAD` and `EQUA` cannot come along. The old tag at the end of a file fills gaps when it is read, and is kept up to
  date but never added. An APE tag is neither read nor changed.
- **The place.** A new tag takes the place of the old one when it fits, and otherwise leaves 2 KiB free for the next change. In
  MP4 files the tables of places follow the sound, also in files in pieces.
- **Refused** with `UnsupportedFormatException`: FLAC in Ogg, raw AAC, WAV and WMA (with MPEG sound too), encrypted MP4 files
  and those with QuickTime's own form of tags (for writing), and Ogg files whose sound begins on a page of the headers (for
  writing).
- `AudioTagOptions` limits what a file can make the reader load and do. `Duration` is null when the file does not say it and it
  cannot be measured from its frames. Ogg files behind each other in one file, and one without a page of its sound in the last
  MiB, are read whole to find it; past `MaxTagBytes` they are not, and `Duration` is null too.

Checked against mutagen and FFmpeg (`tests/assets/verification/conformance/audio-tags`, fuzz target `audio-tags`).

## Clips, edits and loudness

`AudioClip` holds a whole sound in memory (its rate, its channels and interleaved floats); `AudioClip.Read(stream)`,
`AudioClip.Read(decoders, path)` and `new AudioClip(sampleRate, channels, samples)` make one, `OpenStream()` reads it back as an
`AudioStream` (for `AudioPlayer` or `WaveformPeaks`). A clip never changes: `AudioEdits` returns new ones, so a clip can be
an undo step.

- `Trim(clip, start, end)`, `SoundBounds(clip, thresholdDb, padding)` (the sound without the silence around it),
  `Fade(clip, inFrames, outFrames, curve)` (linear, equal power or exponential), `Amplify(clip, dB)`, `ToMono`.
- `Limit(clip, ceilingDb)`: a look-ahead limiter; the gain is the minimum needed within ±5 ms, averaged over the same
  reach, so no sample passes the ceiling and the gain moves smoothly.
- `Normalize(clip, targetLufs, ceilingDb = -1)`: gain to the target integrated loudness, then the limiter; the result
  says the loudness before and after and whether the limiter worked.
- `Loudness.Measure(clip)`: integrated loudness of ITU-R BS.1770-4 (K weighting designed for the clip's rate, 400 ms
  blocks, gates at -70 LUFS and -10 LU), the sample peak and the RMS level. A full-scale 1 kHz sine reads -3.0 LUFS. Clips of 5 to
  8 channels are weighed as 5.0, 5.1, 6.1 and 7.1: the channel for low effects does not count, the surround ones count 1.41 times.
- `Spectrogram.Compute(clip, columns, rows)`: Hann-windowed FFTs, levels in dB of full scale on logarithmic bands from
  20 Hz to half the rate, plus the whole clip's average spectrum. `Darkraise.Win32UI.Controls.SpectrogramView` draws it.

## Encoding

`AudioFileWriter` (`Darkraise.Audio.Encoders`) writes sound as FLAC, Opus, AAC or Vorbis. The options name the codec, and the name
of the file the container: `.flac`, `.ogg`, `.oga`, `.opus`, `.mka`, `.webm`, `.m4a`, `.mp4` or `.ts`, where it holds the codec.

```csharp
using AudioStream sound = AudioDecoderRegistry.CreateDefault().OpenFile(path);
AudioFileWriter.Encode(opusPath, sound, new OpusEncoderOptions { BitRate = 128_000 });

using var writer = AudioFileWriter.Create(flacPath, new FlacEncoderOptions(), sampleRate: 44_100, channels: 2);
writer.Write(new float[2 * 44_100]);
writer.Finish();
```

`AudioPacketEncoder.Create(options, sampleRate, channels)` gives packets instead, with a `Track` for a `MediaWriter`: that is how
sound comes beside a video. Channels come in WAVE order, and the length is exact wherever the container can tell it: MP4, Ogg and
Matroska for Opus, MP4 for AAC.

- **`FlacEncoderOptions`**: nothing is lost at 16 or 24 bits (`BitsPerSample`). Up to eight channels.
- **`OpusEncoderOptions`**: for music and all other sound (`BitRate`; 96,000 bits a second for two channels). It takes the same
  decisions as libopus 1.5.2 for music, bit for bit where that does not use its trained network. The part of Opus for voices is not
  used, so speech below about 32,000 bits a second and channel sounds better from libopus. Up to eight channels; every rate is
  converted to 48,000.
- **`AacEncoderOptions`** (`Darkraise.Audio.Aac`): low complexity (`BitRate`; 128,000 for two channels), with 1, 2, 3, 5, 6 or 8
  channels; a rate that AAC does not have is converted to the next higher one, at least 8,000 and at most
  96,000. The encoder is the framework's own. It shapes no noise
  in time, replaces none, and does not join channels at high frequencies, so below about 48,000 bits a second and channel others sound
  better. Whoever distributes an application that encodes AAC has to see to the patent licences, as with decoding.
- **`VorbisEncoderOptions`** (`Darkraise.Audio.Vorbis`): `Quality`, which must be 0 to 1, keeps the noise equally far below what is heard, and the bit
  rate follows (about 110,000 bits a second for two channels at 0.5). `VorbisEncoder.Write` and `Encode` make an Ogg file of a clip.

`AudioResampler` converts between sample rates, piece by piece: a windowed sine with 64 crossings on each side. What a lower rate
cannot hold is taken out, and in what it keeps the error is below 0.02 percent.

`WavEncoder.Write(stream, clip, format)` writes 16-bit, 24-bit or float WAV.

`SoundAnalysis` gives figures that tell sounds apart: `CentroidHz` (the mean frequency of the power), `DecaySeconds`
(from the loudest 5 ms to the last within 20 dB of it) and `ClippedSamples`.

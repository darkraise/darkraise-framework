# Audio

`Darkraise.Audio` decodes audio files to interleaved 32-bit floats. It references only .NET and `Darkraise.Imaging`
(the `FileFormatException` family) and `Darkraise.IO` (`IByteSource`). Core decodes WAV and Ogg Vorbis; MP3 decodes on
Windows through Media Foundation, in `Darkraise.Win32UI`.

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
takes an `IByteSource`, which the stream reads until it is disposed and does not dispose. `AddAudio()` registers the
default registry as a singleton; `With(...)` returns a registry with more decoders asked after these.

## The stream

- `Info` gives the codec's name, the sample rate, the channel count, the frame count (null when the file does not say),
  the bit rate and, for an uncompressed codec, the stored bits per sample.
- `Read` decodes up to `destination.Length / Channels` frames, interleaved, nominally in [-1, 1], and returns the frames
  written: 0 only at the end, or when the destination holds less than a frame. `Position` is the next frame it returns.
- `Seek(frame)` moves to a frame; past the end of a stream of known length it moves to the end. Every decoder seeks to
  the exact frame: the samples after a seek are bit for bit those a sequential read gives there.
- A stream is read by one caller at a time. Malformed data, wherever it is met, throws a `FileFormatException`; a read or
  seek takes a `CancellationToken`.

`AudioDecodeOptions.Limits` caps what a file can make a decoder allocate or do: the input size, channels, sample rate,
declared frames, packet size, Ogg pages and Vorbis codebook values. A file over a cap throws
`AudioLimitExceededException` before the allocation, even when it is well formed.

## WAV

`WavDecoder` reads little-endian RIFF WAVE files: integer PCM of 1 to 8 bytes a sample (8-bit unsigned, the rest
signed, with the extensible header's valid bits), 32- and 64-bit IEEE float, A-law and µ-law, in the plain or the
extensible format header. Chunks are walked to the end of the file, since the declared RIFF size is often wrong, and a
`data` chunk declaring more than the file holds is cut to what is there. Big-endian (`RIFX`) and 64-bit (`RF64`) files
are refused as unsupported.

## Ogg Vorbis

`VorbisDecoder` is written from the Vorbis I specification and matches libvorbis within 2^-15 on the conformance set
(`tests/assets/verification/conformance`, `vorbis`). It indexes the Ogg pages when it opens, so the frame count is
exact, and a seek restarts at the last page whose granule position is at or before the frame and decodes forward. A chained file decodes its first link; floor type 0, which no
libvorbis release since 2002 writes, is refused as unsupported.

## MP3 on Windows

`Darkraise.Win32UI.Audio.MediaFoundationAudioDecoder` decodes MP3 with Media Foundation's source reader. Add it with
`AudioDecoderRegistry.CreateDefault().WithWindowsAudio()`, or register that registry with `AddWindowsAudio()`. Its
frame count is Media Foundation's duration, an estimate for a file without a Xing or VBRI header, so a stream may end
before it and never reads past it. A seek decodes forward to the frame, from the start of the file when the frame is
behind the position. Windows N editions without the Media Feature Pack have no Media Foundation: every file is refused
there as unsupported.

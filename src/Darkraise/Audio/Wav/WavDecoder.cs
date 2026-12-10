using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Audio.Wav;

/// <summary>
/// Decodes WAV files: integer PCM stored in 1 to 8 bytes a sample, 32- and 64-bit IEEE float, A-law and µ-law, in the
/// plain or the extensible format header. Big-endian (RIFX) and 64-bit (RF64) files are refused as unsupported.
/// </summary>
public sealed class WavDecoder : IAudioDecoder
{
    private const uint Riff = 0x46464952;
    private const uint Rifx = 0x58464952;
    private const uint Rf64 = 0x34364652;
    private const uint Wave = 0x45564157;
    private const uint FmtId = 0x20746D66;
    private const uint DataId = 0x61746164;

    internal const int TagPcm = 1;
    internal const int TagFloat = 3;
    internal const int TagALaw = 6;
    internal const int TagMuLaw = 7;
    private const int TagExtensible = 0xFFFE;

    // The extensible header's sub-format GUID after its first two bytes, which hold the format tag.
    private static ReadOnlySpan<byte> GuidTail =>
        [0x00, 0x00, 0x00, 0x00, 0x10, 0x00, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71];

    /// <inheritdoc />
    public AudioFormatInfo Format { get; } = new("wav", "WAV", [".wav", ".wave"]);

    /// <inheritdoc />
    public bool CanDecode(ReadOnlySpan<byte> header, string? extension)
    {
        if (header.Length >= 12)
        {
            uint magic = BinaryPrimitives.ReadUInt32LittleEndian(header);
            if (magic is Riff or Rifx or Rf64 && BinaryPrimitives.ReadUInt32LittleEndian(header[8..]) == Wave)
                return true;
        }

        return extension is not null && Format.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public AudioStream Open(IByteSource source, AudioDecodeOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        AudioLimits limits = options.Limits;
        if (source.Length > limits.MaxInputBytes)
            throw new AudioLimitExceededException(
                $"the file holds {source.Length} bytes, over the MaxInputBytes cap of {limits.MaxInputBytes}."
            );

        Span<byte> header = stackalloc byte[12];
        int read = source.ReadAt(0, header);
        uint magic = read >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(header) : 0;
        if (magic is Rifx or Rf64)
            throw new UnsupportedFormatException(
                $"WAV container '{(magic == Rifx ? "RIFX" : "RF64")}': only little-endian 32-bit RIFF is read."
            );
        if (magic != Riff || read < 12 || BinaryPrimitives.ReadUInt32LittleEndian(header[8..]) != Wave)
            throw new MalformedFileException("the file is not a RIFF WAVE file.");

        WavFormat? format = null;
        long dataOffset = -1;
        long dataSize = 0;
        Span<byte> chunk = stackalloc byte[8];
        long position = 12;
        // The declared RIFF size is often wrong in the wild, so chunks are walked to the end of the file. Bytes too
        // few for a chunk header after the last chunk are ignored.
        while (position + 8 <= source.Length && (format is null || dataOffset < 0))
        {
            cancellationToken.ThrowIfCancellationRequested();
            source.ReadAt(position, chunk);
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(chunk);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            long offset = position + 8;
            if (id == FmtId && format is null)
            {
                format = ReadFormat(source, offset, Math.Min(size, source.Length - offset), limits);
            }
            else if (id == DataId && dataOffset < 0)
            {
                dataOffset = offset;
                // A data chunk declaring more than the file holds is cut to what is there.
                dataSize = Math.Min(size, source.Length - offset);
            }

            position = offset + size + (size & 1);
        }

        if (format is null)
            throw new MalformedFileException("the WAV file has no 'fmt ' chunk.");
        if (dataOffset < 0)
            throw new MalformedFileException("the WAV file has no 'data' chunk.");

        long frames = dataSize / format.BlockAlign;
        if (frames > limits.MaxFrames)
            throw new AudioLimitExceededException(
                $"the file declares {frames} frames, over the MaxFrames cap of {limits.MaxFrames}."
            );

        long bitRate = (long)format.SampleRate * format.BlockAlign * 8;
        var info = new AudioStreamInfo(
            format.Tag switch
            {
                TagPcm => "PCM",
                TagFloat => "IEEE float",
                TagALaw => "A-law",
                _ => "µ-law",
            },
            format.SampleRate,
            format.Channels,
            frames,
            bitRate <= int.MaxValue ? (int)bitRate : null,
            format.ValidBits
        );
        return new WavStream(info, source, format, dataOffset, frames);
    }

    private static WavFormat ReadFormat(IByteSource source, long offset, long size, AudioLimits limits)
    {
        if (size < 16)
            throw new MalformedFileException($"the 'fmt ' chunk at {offset - 8} holds {size} bytes, under 16.");
        Span<byte> fmt = stackalloc byte[40];
        fmt = fmt[..source.ReadAt(offset, fmt[..(int)Math.Min(size, 40)])];
        int tag = BinaryPrimitives.ReadUInt16LittleEndian(fmt);
        int channels = BinaryPrimitives.ReadUInt16LittleEndian(fmt[2..]);
        long rate = BinaryPrimitives.ReadUInt32LittleEndian(fmt[4..]);
        int blockAlign = BinaryPrimitives.ReadUInt16LittleEndian(fmt[12..]);
        int bits = BinaryPrimitives.ReadUInt16LittleEndian(fmt[14..]);
        int validBits = bits;
        if (tag == TagExtensible)
        {
            if (fmt.Length < 40)
                throw new MalformedFileException(
                    $"the extensible 'fmt ' chunk at {offset - 8} holds {fmt.Length} bytes, under 40."
                );
            int stated = BinaryPrimitives.ReadUInt16LittleEndian(fmt[18..]);
            if (stated != 0)
                validBits = stated;
            tag = BinaryPrimitives.ReadUInt16LittleEndian(fmt[24..]);
            if (!fmt[26..40].SequenceEqual(GuidTail))
                throw new UnsupportedFormatException("the WAV sub-format is not a standard format tag.");
        }

        if (tag is not (TagPcm or TagFloat or TagALaw or TagMuLaw))
            throw new UnsupportedFormatException($"WAV format tag 0x{tag:X4} is not supported.");
        if (channels == 0)
            throw new MalformedFileException("the WAV file declares 0 channels.");
        if (channels > limits.MaxChannels)
            throw new AudioLimitExceededException(
                $"the file declares {channels} channels, over the MaxChannels cap of {limits.MaxChannels}."
            );
        if (rate == 0)
            throw new MalformedFileException("the WAV file declares a sample rate of 0.");
        if (rate > limits.MaxSampleRate)
            throw new AudioLimitExceededException(
                $"the file declares {rate} frames a second, over the MaxSampleRate cap of {limits.MaxSampleRate}."
            );

        int sampleBytes = blockAlign > 0 && blockAlign % channels == 0 ? blockAlign / channels : (bits + 7) / 8;
        bool fits = tag switch
        {
            TagPcm => sampleBytes is >= 1 and <= 8,
            TagFloat => sampleBytes is 4 or 8,
            _ => sampleBytes == 1,
        };
        if (!fits)
            throw new MalformedFileException($"a WAV sample of format tag {tag} cannot be {sampleBytes} bytes.");
        if (validBits <= 0 || validBits > sampleBytes * 8)
            validBits = sampleBytes * 8;
        return new WavFormat(tag, channels, (int)rate, sampleBytes, sampleBytes * channels, validBits);
    }
}

internal sealed record WavFormat(int Tag, int Channels, int SampleRate, int SampleBytes, int BlockAlign, int ValidBits);

using System.Buffers.Binary;

namespace Darkraise.Audio.Wav;

/// <summary>How <see cref="WavEncoder"/> stores samples.</summary>
public enum WavSampleFormat
{
    /// <summary>16-bit signed integers, the format every engine and tool reads.</summary>
    Pcm16,

    /// <summary>24-bit signed integers.</summary>
    Pcm24,

    /// <summary>32-bit IEEE floats, which keep samples past full scale.</summary>
    Float32,
}

/// <summary>
/// Writes a clip as a little-endian RIFF WAVE file: integer PCM (samples past full scale are clipped, the rest rounded)
/// or IEEE float, with the plain format header for one or two channels and the extensible one for more.
/// </summary>
public static class WavEncoder
{
    /// <summary>Writes <paramref name="clip"/> to <paramref name="output"/>.</summary>
    /// <param name="output">Where the file goes; written from its position.</param>
    /// <param name="clip">The clip.</param>
    /// <param name="format">How samples are stored.</param>
    public static void Write(Stream output, AudioClip clip, WavSampleFormat format = WavSampleFormat.Pcm16)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(clip);
        int bytesPerSample = format switch
        {
            WavSampleFormat.Pcm24 => 3,
            WavSampleFormat.Float32 => 4,
            _ => 2,
        };
        int channels = clip.Channels;
        bool extensible = channels > 2;
        int blockAlign = channels * bytesPerSample;
        long dataBytes = (long)clip.FrameCount * blockAlign;
        if (dataBytes > uint.MaxValue - 100)
            throw new ArgumentException("The clip is too long for a WAV file (4 GB).", nameof(clip));
        int fmtBytes = extensible ? 40 : 16;
        ushort formatTag = format == WavSampleFormat.Float32 ? (ushort)3 : (ushort)1;

        Span<byte> header = stackalloc byte[12 + 8 + 40 + 8];
        int at = 0;
        void Text(Span<byte> h, string s)
        {
            foreach (char ch in s)
                h[at++] = (byte)ch;
        }

        void U32(Span<byte> h, uint v)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(h[at..], v);
            at += 4;
        }

        void U16(Span<byte> h, ushort v)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(h[at..], v);
            at += 2;
        }

        Text(header, "RIFF");
        U32(header, (uint)(4 + 8 + fmtBytes + 8 + dataBytes + (dataBytes & 1)));
        Text(header, "WAVE");
        Text(header, "fmt ");
        U32(header, (uint)fmtBytes);
        U16(header, extensible ? (ushort)0xFFFE : formatTag);
        U16(header, (ushort)channels);
        U32(header, (uint)clip.SampleRate);
        U32(header, (uint)(clip.SampleRate * blockAlign));
        U16(header, (ushort)blockAlign);
        U16(header, (ushort)(bytesPerSample * 8));
        if (extensible)
        {
            U16(header, 22);
            U16(header, (ushort)(bytesPerSample * 8));
            U32(header, 0); // no speaker positions
            // The sub-format GUID: the format tag, then 00000000-0010-8000-00AA00389B71.
            U32(header, formatTag);
            U16(header, 0x0000);
            U16(header, 0x0010);
            ReadOnlySpan<byte> tail = [0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71];
            tail.CopyTo(header[at..]);
            at += 8;
        }

        Text(header, "data");
        U32(header, (uint)dataBytes);
        output.Write(header[..at]);

        ReadOnlySpan<float> samples = clip.Samples;
        var buffer = new byte[Math.Min(samples.Length, 16384) * bytesPerSample];
        int done = 0;
        while (done < samples.Length)
        {
            int count = Math.Min(samples.Length - done, buffer.Length / bytesPerSample);
            for (int i = 0; i < count; i++)
            {
                float s = samples[done + i];
                int o = i * bytesPerSample;
                switch (format)
                {
                    case WavSampleFormat.Float32:
                        BinaryPrimitives.WriteSingleLittleEndian(buffer.AsSpan(o), s);
                        break;
                    case WavSampleFormat.Pcm24:
                        int v24 = (int)Math.Round(Math.Clamp(s, -1f, 1f) * 8388607f);
                        buffer[o] = (byte)v24;
                        buffer[o + 1] = (byte)(v24 >> 8);
                        buffer[o + 2] = (byte)(v24 >> 16);
                        break;
                    default:
                        BinaryPrimitives.WriteInt16LittleEndian(
                            buffer.AsSpan(o),
                            (short)Math.Round(Math.Clamp(s, -1f, 1f) * 32767f)
                        );
                        break;
                }
            }

            output.Write(buffer, 0, count * bytesPerSample);
            done += count;
        }

        if ((dataBytes & 1) != 0)
            output.WriteByte(0);
    }

    /// <summary>The file <see cref="Write"/> makes, as bytes.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="format">How samples are stored.</param>
    /// <returns>The WAV file.</returns>
    public static byte[] Encode(AudioClip clip, WavSampleFormat format = WavSampleFormat.Pcm16)
    {
        using var stream = new MemoryStream();
        Write(stream, clip, format);
        return stream.ToArray();
    }
}

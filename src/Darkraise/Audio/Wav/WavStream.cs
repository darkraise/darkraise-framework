using System.Buffers;
using System.Buffers.Binary;
using Darkraise.IO;

namespace Darkraise.Audio.Wav;

internal sealed class WavStream(AudioStreamInfo info, IByteSource source, WavFormat format, long dataOffset, long frames)
    : AudioStream(info)
{
    private const int ChunkBytes = 65_536;

    private static readonly float[] ALaw = BuildTable(DecodeALaw);
    private static readonly float[] MuLaw = BuildTable(DecodeMuLaw);

    private long _frame;

    protected override int ReadFrames(Span<float> destination, CancellationToken cancellationToken)
    {
        int channels = format.Channels;
        long wanted = Math.Min(destination.Length / channels, frames - _frame);
        if (wanted <= 0)
            return 0;

        int framesPerChunk = Math.Max(ChunkBytes / format.BlockAlign, 1);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(framesPerChunk * format.BlockAlign);
        try
        {
            int done = 0;
            while (done < wanted)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = (int)Math.Min(framesPerChunk, wanted - done);
                int bytes = count * format.BlockAlign;
                int read = source.ReadAt(dataOffset + ((_frame + done) * format.BlockAlign), buffer.AsSpan(0, bytes));
                // The file shrank under the stream: what was read is what there is.
                count = read / format.BlockAlign;
                Convert(buffer.AsSpan(0, count * format.BlockAlign), destination.Slice(done * channels, count * channels));
                done += count;
                if (read < bytes)
                    break;
            }

            _frame += done;
            return done;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    protected override long SeekFrames(long frame, CancellationToken cancellationToken)
    {
        _frame = frame;
        return frame;
    }

    private void Convert(ReadOnlySpan<byte> bytes, Span<float> samples)
    {
        int size = format.SampleBytes;
        switch (format.Tag)
        {
            case WavDecoder.TagFloat when size == 4:
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes[(i * 4)..]);
                break;
            case WavDecoder.TagFloat:
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = (float)BinaryPrimitives.ReadDoubleLittleEndian(bytes[(i * 8)..]);
                break;
            case WavDecoder.TagALaw:
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = ALaw[bytes[i]];
                break;
            case WavDecoder.TagMuLaw:
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = MuLaw[bytes[i]];
                break;
            case WavDecoder.TagPcm when size == 1:
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = (bytes[i] - 128) / 128f;
                break;
            case WavDecoder.TagPcm when size == 2:
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = BinaryPrimitives.ReadInt16LittleEndian(bytes[(i * 2)..]) / 32768f;
                break;
            default:
                // A sample of 3 to 8 bytes is a little-endian two's-complement integer filling its bytes; valid bits
                // below that width sit at the top, so the full width scales every one of them alike.
                double scale = Math.ScaleB(1.0, -(8 * size) + 1);
                for (int i = 0; i < samples.Length; i++)
                {
                    ReadOnlySpan<byte> sample = bytes.Slice(i * size, size);
                    long value = (sbyte)sample[size - 1];
                    for (int b = size - 2; b >= 0; b--)
                        value = (value << 8) | sample[b];
                    samples[i] = (float)(value * scale);
                }

                break;
        }
    }

    private static float[] BuildTable(Func<byte, int> decode)
    {
        var table = new float[256];
        for (int i = 0; i < 256; i++)
            table[i] = decode((byte)i) / 32768f;
        return table;
    }

    // ITU-T G.711.
    private static int DecodeALaw(byte code)
    {
        int value = code ^ 0x55;
        int exponent = (value >> 4) & 7;
        int mantissa = value & 15;
        int magnitude = exponent == 0 ? (mantissa << 4) + 8 : ((mantissa << 4) + 0x108) << (exponent - 1);
        return (value & 0x80) != 0 ? magnitude : -magnitude;
    }

    private static int DecodeMuLaw(byte code)
    {
        int value = ~code & 0xFF;
        int exponent = (value >> 4) & 7;
        int magnitude = ((((value & 15) << 3) + 0x84) << exponent) - 0x84;
        return (value & 0x80) != 0 ? -magnitude : magnitude;
    }
}

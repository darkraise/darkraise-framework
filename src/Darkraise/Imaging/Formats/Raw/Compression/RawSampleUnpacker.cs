using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Darkraise.Imaging.Formats.Raw.Compression;

/// <summary>Turns a row of stored bytes into the frame's samples.</summary>
internal static class RawSampleUnpacker
{
    /// <summary>The bytes that must be readable behind a row given to <see cref="Integers"/>.</summary>
    public const int Slack = 8;

    /// <summary>
    /// Integers of 8 to 16 bits: those of 16 in the given byte order, all others packed most significant bit first.
    /// </summary>
    /// <param name="row">The row, and <see cref="Slack"/> bytes of any value.</param>
    /// <param name="bits">The stored depth.</param>
    /// <param name="littleEndian">The byte order of 16-bit samples.</param>
    /// <param name="samples">Gets the samples.</param>
    public static void Integers(ReadOnlySpan<byte> row, int bits, bool littleEndian, Span<ushort> samples)
    {
        switch (bits)
        {
            case 8:
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = row[i];
                break;
            case 16:
                ReadOnlySpan<ushort> words = MemoryMarshal.Cast<byte, ushort>(row)[..samples.Length];
                if (littleEndian == BitConverter.IsLittleEndian)
                    words.CopyTo(samples);
                else
                    BinaryPrimitives.ReverseEndianness(words, samples);
                break;
            default:
                long position = 0;
                for (int i = 0; i < samples.Length; i++, position += bits)
                {
                    ulong next = BinaryPrimitives.ReadUInt64BigEndian(row[(int)(position >> 3)..]);
                    samples[i] = (ushort)(next << (int)(position & 7) >> (64 - bits));
                }

                break;
        }
    }

    /// <summary>
    /// Integers of 17 to 32 bits as floats, those of 32 in the given byte order and all others packed most significant bit
    /// first.
    /// </summary>
    /// <param name="row">The row, and <see cref="Slack"/> bytes of any value.</param>
    /// <param name="bits">The stored depth.</param>
    /// <param name="littleEndian">The byte order of 32-bit samples.</param>
    /// <param name="samples">Gets the samples, rounded to the 24 bits a float holds.</param>
    public static void DeepIntegers(ReadOnlySpan<byte> row, int bits, bool littleEndian, Span<float> samples)
    {
        if (bits == 32)
        {
            for (int i = 0; i < samples.Length; i++)
            {
                ReadOnlySpan<byte> at = row.Slice(i * 4, 4);
                samples[i] = littleEndian
                    ? BinaryPrimitives.ReadUInt32LittleEndian(at)
                    : BinaryPrimitives.ReadUInt32BigEndian(at);
            }

            return;
        }

        long position = 0;
        for (int i = 0; i < samples.Length; i++, position += bits)
        {
            ulong next = BinaryPrimitives.ReadUInt64BigEndian(row[(int)(position >> 3)..]);
            samples[i] = next << (int)(position & 7) >> (64 - bits);
        }
    }

    /// <summary>
    /// Floating-point samples of 16, 24 or 32 bits in the given byte order. The short formats have no infinity in the
    /// reference: they give their largest number, and 0 for what is not a number.
    /// </summary>
    public static void Floats(ReadOnlySpan<byte> row, int bits, bool littleEndian, Span<float> samples)
    {
        switch (bits)
        {
            case 16:
                for (int i = 0; i < samples.Length; i++)
                {
                    ReadOnlySpan<byte> at = row.Slice(i * 2, 2);
                    ushort half = littleEndian
                        ? BinaryPrimitives.ReadUInt16LittleEndian(at)
                        : BinaryPrimitives.ReadUInt16BigEndian(at);
                    samples[i] = FromHalf(half);
                }

                break;
            case 24:
                for (int i = 0; i < samples.Length; i++)
                {
                    ReadOnlySpan<byte> at = row.Slice(i * 3, 3);
                    samples[i] = From24(littleEndian ? at[2] << 16 | at[1] << 8 | at[0] : at[0] << 16 | at[1] << 8 | at[2]);
                }

                break;
            default:
                ReadOnlySpan<uint> words = MemoryMarshal.Cast<byte, uint>(row)[..samples.Length];
                Span<uint> target = MemoryMarshal.Cast<float, uint>(samples);
                if (littleEndian == BitConverter.IsLittleEndian)
                    words.CopyTo(target);
                else
                    BinaryPrimitives.ReverseEndianness(words, target);
                break;
        }
    }

    private static float FromHalf(ushort half)
    {
        if ((half & 0x7C00) != 0x7C00)
            return (float)BitConverter.UInt16BitsToHalf(half);
        return Largest(half, 0x8000, 0x3FF, 65504f);
    }

    // One sign bit, seven of exponent with bias 63 and 16 of mantissa.
    private static float From24(int value)
    {
        int exponent = value >> 16 & 0x7F;
        int mantissa = value & 0xFFFF;
        if (exponent == 0x7F)
            return Largest(value, 0x800000, 0xFFFF, 1.8446603E19f);
        uint sign = (uint)(value & 0x800000) << 8;
        return exponent == 0
            ? BitConverter.UInt32BitsToSingle(sign | BitConverter.SingleToUInt32Bits(mantissa * 3.308722450212111E-24f))
            : BitConverter.UInt32BitsToSingle(sign | (uint)(exponent - 63 + 127) << 23 | (uint)mantissa << 7);
    }

    private static float Largest(int value, int sign, int mantissa, float largest) =>
        (value & mantissa) != 0 ? 0
        : (value & sign) != 0 ? -largest
        : largest;
}

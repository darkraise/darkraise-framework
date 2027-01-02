using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Quantization;

/// <summary>
/// Reads the block types of GGUF files. In each of them a number of the weight is <c>scale * n + offset</c>: n has a few bits,
/// and a group of neighbouring columns shares the scale and the offset.
/// </summary>
internal static class BlockCodec
{
    /// <summary>The most columns of a block.</summary>
    internal const int MaxColumns = 256;

    /// <summary>The most groups of a block.</summary>
    internal const int MaxGroups = 16;

    private const int KGroups = 8;
    private const int KScalesAt = 2 * HalfBytes;
    private const int KScaleBytes = 12;
    private const int HalfBytes = 2;
    private const int SixBitsUpperAt = 128;
    private const int SixBitsScalesAt = SixBitsUpperAt + 64;
    private const int SixBitsFactorAt = SixBitsScalesAt + MaxGroups;

    /// <summary>The columns that share a scale.</summary>
    internal static int GroupColumns(TensorType type) => type == TensorType.Q6_K ? 16 : 32;

    /// <summary>Decodes whole blocks. Every number is exact but for one rounding, where an offset is added.</summary>
    /// <param name="type">One of the block types.</param>
    /// <param name="source">The blocks, one after the other.</param>
    /// <param name="target">Room for just their numbers.</param>
    internal static void Read(TensorType type, ReadOnlySpan<byte> source, Span<float> target)
    {
        int columns = type.BlockColumns(),
            bytes = type.BlockBytes(),
            groupColumns = GroupColumns(type);
        if (target.Length % columns != 0 || source.Length != type.RowBytes(target.Length))
            throw new ArgumentException($"{source.Length} bytes are not {target.Length} numbers of {type}.", nameof(source));

        Span<sbyte> numbers = stackalloc sbyte[MaxColumns];
        Span<float> scales = stackalloc float[MaxGroups],
            offsets = stackalloc float[MaxGroups];
        for (; !target.IsEmpty; target = target[columns..], source = source[bytes..])
        {
            ReadOnlySpan<byte> block = source[..bytes];
            ReadNumbers(type, block, numbers[..columns]);
            ReadScales(type, block, scales, offsets);
            for (int i = 0; i < columns; i++)
                target[i] = scales[i / groupColumns] * numbers[i] + offsets[i / groupColumns];
        }
    }

    /// <summary>Takes the small numbers out of a block, with their sign where the type has one.</summary>
    /// <param name="type">One of the block types.</param>
    /// <param name="block">The bytes of one block.</param>
    /// <param name="numbers">Room for just the columns of a block.</param>
    internal static void ReadNumbers(TensorType type, ReadOnlySpan<byte> block, Span<sbyte> numbers)
    {
        switch (type)
        {
            case TensorType.Q4_0:
                ReadHalfBytes(block.Slice(HalfBytes, 16), numbers, 8);
                break;
            case TensorType.Q5_0:
                ReadHalfBytes(block.Slice(HalfBytes + 4, 16), numbers, 16);
                AddFifthBits(block.Slice(HalfBytes, 4), numbers);
                break;
            case TensorType.Q5_1:
                ReadHalfBytes(block.Slice(2 * HalfBytes + 4, 16), numbers, 0);
                AddFifthBits(block.Slice(2 * HalfBytes, 4), numbers);
                break;
            case TensorType.Q8_0:
                MemoryMarshal.Cast<byte, sbyte>(block[HalfBytes..]).CopyTo(numbers);
                break;
            case TensorType.Q4_K:
                for (int pair = 0; pair < KGroups / 2; pair++)
                    ReadHalfBytes(block.Slice(KScalesAt + KScaleBytes + pair * 32, 32), numbers.Slice(pair * 64, 64), 0);
                break;
            case TensorType.Q5_K:
                ReadOnlySpan<byte> highest = block.Slice(KScalesAt + KScaleBytes, 32);
                for (int pair = 0; pair < KGroups / 2; pair++)
                    ReadHalfBytes(block.Slice(KScalesAt + KScaleBytes + 32 + pair * 32, 32), numbers.Slice(pair * 64, 64), 0);
                for (int i = 0; i < MaxColumns; i++)
                    numbers[i] += (sbyte)((highest[i % 32] >> i / 32 & 1) << 4);
                break;
            case TensorType.Q6_K:
                for (int half = 0; half < 2; half++)
                {
                    Span<sbyte> part = numbers.Slice(half * 128, 128);
                    ReadOnlySpan<byte> lower = block.Slice(half * 64, 64),
                        upper = block.Slice(SixBitsUpperAt + half * 32, 32);
                    for (int i = 0; i < part.Length; i++)
                    {
                        int four = i < 64 ? lower[i] & 15 : lower[i - 64] >> 4,
                            two = upper[i % 32] >> i / 32 * 2 & 3;
                        part[i] = (sbyte)((four | two << 4) - 32);
                    }
                }

                break;
            default:
                throw new ArgumentException($"{type} has no blocks.", nameof(type));
        }
    }

    /// <summary>Gives the scale and the offset of each group of a block. They are not finite in a damaged file.</summary>
    /// <param name="type">One of the block types.</param>
    /// <param name="block">The bytes of one block.</param>
    /// <param name="scales">One for each group.</param>
    /// <param name="offsets">One for each group.</param>
    internal static void ReadScales(TensorType type, ReadOnlySpan<byte> block, Span<float> scales, Span<float> offsets)
    {
        // Adding it keeps the sign of a zero.
        offsets.Fill(-0f);
        switch (type)
        {
            case TensorType.Q4_0 or TensorType.Q5_0 or TensorType.Q8_0:
                scales[0] = ReadHalf(block);
                break;
            case TensorType.Q5_1:
                scales[0] = ReadHalf(block);
                offsets[0] = ReadHalf(block[HalfBytes..]);
                break;
            case TensorType.Q4_K or TensorType.Q5_K:
                Span<byte> factors = stackalloc byte[KGroups],
                    floors = stackalloc byte[KGroups];
                ReadSixBitScales(block, factors, floors);
                float scale = ReadHalf(block),
                    floor = ReadHalf(block[HalfBytes..]);
                for (int group = 0; group < KGroups; group++)
                {
                    scales[group] = scale * factors[group];
                    offsets[group] = -(floor * floors[group]);
                }

                break;
            case TensorType.Q6_K:
                float factor = ReadHalf(block[SixBitsFactorAt..]);
                for (int group = 0; group < MaxGroups; group++)
                    scales[group] = factor * (sbyte)block[SixBitsScalesAt + group];
                break;
            default:
                throw new ArgumentException($"{type} has no blocks.", nameof(type));
        }
    }

    /// <summary>The whole numbers in the scales and offsets of a block of Q4_K or Q5_K, 6 bits for each group.</summary>
    /// <param name="block">The bytes of the block.</param>
    /// <param name="factors">What the first number of the block is multiplied with for the 8 scales.</param>
    /// <param name="floors">What the second one is multiplied with for the 8 offsets, which are subtracted.</param>
    internal static void ReadSixBitScales(ReadOnlySpan<byte> block, Span<byte> factors, Span<byte> floors)
    {
        ReadOnlySpan<byte> s = block.Slice(KScalesAt, KScaleBytes);
        for (int group = 0; group < 4; group++)
        {
            factors[group] = (byte)(s[group] & 63);
            floors[group] = (byte)(s[group + 4] & 63);
            factors[group + 4] = (byte)(s[group + 8] & 15 | s[group] >> 6 << 4);
            floors[group + 4] = (byte)(s[group + 8] >> 4 | s[group + 4] >> 6 << 4);
        }
    }

    /// <summary>The whole numbers in the 16 scales of a block of Q6_K.</summary>
    internal static ReadOnlySpan<sbyte> SixBitScales(ReadOnlySpan<byte> block) =>
        MemoryMarshal.Cast<byte, sbyte>(block.Slice(SixBitsScalesAt, MaxGroups));

    private static float ReadHalf(ReadOnlySpan<byte> source) => (float)BinaryPrimitives.ReadHalfLittleEndian(source);

    // The lower halves of all bytes, then the upper ones.
    private static void ReadHalfBytes(ReadOnlySpan<byte> bytes, Span<sbyte> numbers, int middle)
    {
        Span<sbyte> second = numbers[bytes.Length..];
        for (int i = 0; i < bytes.Length; i++)
        {
            numbers[i] = (sbyte)((bytes[i] & 15) - middle);
            second[i] = (sbyte)((bytes[i] >> 4) - middle);
        }
    }

    // One bit for each of 32 numbers, the first one in the lowest bit.
    private static void AddFifthBits(ReadOnlySpan<byte> bits, Span<sbyte> numbers)
    {
        for (int i = 0; i < numbers.Length; i++)
            numbers[i] += (sbyte)((bits[i / 8] >> i % 8 & 1) << 4);
    }
}

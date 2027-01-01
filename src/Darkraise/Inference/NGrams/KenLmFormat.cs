using System.Buffers.Binary;

namespace Darkraise.Inference.NGrams;

/// <summary>The layout of a KenLM binary, version 5, with probing tables. All numbers are little-endian.</summary>
internal static class KenLmFormat
{
    internal const int MinOrder = 2;
    internal const int MaxOrder = 16;

    internal const int OrderOffset = 88;
    internal const int MultiplierOffset = 92;
    internal const int ModelTypeOffset = 96;
    internal const int HasWordsOffset = 100;
    internal const int SearchVersionOffset = 104;
    internal const int CountsOffset = 108;

    /// <summary>The version of the vocabulary and the number of words, before the table of the words.</summary>
    internal const int VocabularyHeaderBytes = 8;
    internal const int WordStride = NgramTable.KeyBytes + sizeof(uint);
    internal const int UnigramStride = 2 * sizeof(float);
    internal const int MiddleStride = NgramTable.KeyBytes + (2 * sizeof(float));
    internal const int LongestStride = NgramTable.KeyBytes + sizeof(float);

    /// <summary>What KenLM itself uses: a third of each table is empty.</summary>
    internal const float DefaultMultiplier = 1.5f;

    /// <summary>The backoff of a sequence that no longer one begins with. An extended one without a backoff has a positive zero.</summary>
    internal const float NoExtension = -0f;

    private const float MostBuckets = 1L << 56;

    // After the name: the numbers 0, 1 and -0.5, then 1, the greatest one, 0 and 1.
    private static readonly byte[] MagicBytes =
    [
        .. Name,
        .. " 5\n\0\0\0\0\0"u8,
        .. Convert.FromHexString("000000000000803F000000BF01000000FFFFFFFF000000000100000000000000"),
    ];

    /// <summary>What every KenLM binary begins with, whatever its version.</summary>
    internal static ReadOnlySpan<byte> Name => "mmap lm http://kheafield.com/code format version"u8;

    /// <summary>The name with the version, then numbers by which a reader knows the byte order and the number formats.</summary>
    internal static ReadOnlySpan<byte> Magic => MagicBytes;

    internal static int HeaderBytes(int order) => (CountsOffset + (order * sizeof(ulong)) + 7) & ~7;

    /// <summary>The buckets of a table, or -1 when they are too many for any file.</summary>
    internal static long Buckets(long count, float multiplier)
    {
        // The product in single precision is a part of the format.
        float product = multiplier * (float)count;
        return product <= MostBuckets ? Math.Max(count + 1, (long)product) : -1;
    }

    internal static int StrideOf(int length, int order) => length < order ? MiddleStride : LongestStride;

    /// <summary>The key of a sequence, from that of its last words and the word before them. The key of one word is its number.</summary>
    internal static ulong Combine(ulong key, uint word) =>
        (key * 8978948897894561157) ^ ((1 + (ulong)word) * 17894857484156487943);

    internal static byte[] WriteHeader(int order, float multiplier, ReadOnlySpan<long> counts)
    {
        byte[] header = new byte[HeaderBytes(order)];
        Magic.CopyTo(header);
        header[OrderOffset] = (byte)order;
        BinaryPrimitives.WriteSingleLittleEndian(header.AsSpan(MultiplierOffset), multiplier);
        header[HasWordsOffset] = 1;
        for (int i = 0; i < order; i++)
            BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(CountsOffset + (i * sizeof(long))), counts[i]);
        return header;
    }
}

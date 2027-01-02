using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Darkraise.Imaging;

namespace Darkraise.Inference.NGrams;

/// <summary>Finds the tables of a KenLM binary, which are used where they are.</summary>
internal static unsafe class KenLmReader
{
    private static readonly string[] Types =
    [
        "probing tables",
        "probing tables with rest costs",
        "a trie",
        "a quantized trie",
        "a trie with compressed pointers",
        "a quantized trie with compressed pointers",
    ];

    /// <param name="start">The bytes of the file, which stay where they are until the owner is disposed.</param>
    /// <param name="length">Their number.</param>
    /// <param name="owner">What keeps the bytes. The store disposes it; the caller does when this fails.</param>
    /// <param name="limits">The sizes that are allowed.</param>
    /// <param name="cancellationToken">Ends the checks.</param>
    internal static NgramStore Read(
        byte* start,
        long length,
        IDisposable owner,
        InferenceLimits limits,
        CancellationToken cancellationToken
    )
    {
        if (length < KenLmFormat.CountsOffset)
            throw Damaged($"it ends after {length} bytes, inside its header");
        ReadOnlySpan<byte> header = new(start, KenLmFormat.CountsOffset);
        if (!header.StartsWith(KenLmFormat.Magic))
            throw new UnsupportedFormatException(
                "The KenLM file has another version than 5, or it was written on a computer with other number formats."
            );
        uint type = BinaryPrimitives.ReadUInt32LittleEndian(header[KenLmFormat.ModelTypeOffset..]);
        if (type != 0)
            throw new UnsupportedFormatException(
                $"The KenLM file holds {(type < Types.Length ? Types[type] : $"a model of the unknown type {type}")}, and only one with probing tables can be read."
            );
        uint search = BinaryPrimitives.ReadUInt32LittleEndian(header[KenLmFormat.SearchVersionOffset..]);
        if (search != 0)
            throw new UnsupportedFormatException(
                $"The KenLM file has tables of version {search}, and only version 0 can be read."
            );
        if (header[KenLmFormat.HasWordsOffset] != 1)
            throw new UnsupportedFormatException("The KenLM file was written without its list of words, which is needed.");

        int order = header[KenLmFormat.OrderOffset];
        if (order is < KenLmFormat.MinOrder or > KenLmFormat.MaxOrder)
            throw new UnsupportedFormatException(
                $"The KenLM file has the order {order}, and orders from {KenLmFormat.MinOrder} to {KenLmFormat.MaxOrder} can be read."
            );
        float multiplier = BinaryPrimitives.ReadSingleLittleEndian(header[KenLmFormat.MultiplierOffset..]);
        if (!(multiplier >= 1 && float.IsFinite(multiplier)))
            throw Damaged("the size of its tables is no number from 1");
        if (length < KenLmFormat.HeaderBytes(order))
            throw Damaged($"it ends after {length} bytes, inside its header");
        ReadOnlySpan<byte> declared = new(start + KenLmFormat.CountsOffset, order * sizeof(ulong));
        long[] counts = new long[order];
        for (int i = 0; i < order; i++)
        {
            ulong count = BinaryPrimitives.ReadUInt64LittleEndian(declared[(i * sizeof(ulong))..]);
            // Every entry of a table has 8 bytes at least.
            if (count > (ulong)length / 8)
                throw Damaged($"it declares {count} sequences of the length {i + 1}, and it has only {length} bytes");
            counts[i] = (long)count;
        }

        CheckLimits(counts, limits);
        return Attach(start, length, owner, limits, new NgramStore(multiplier, counts), cancellationToken);
    }

    /// <summary>Holds the declared numbers of sequences to the limits.</summary>
    internal static void CheckLimits(ReadOnlySpan<long> counts, InferenceLimits limits)
    {
        if (counts[0] > limits.MaxVocabulary)
            throw new InferenceLimitExceededException(
                $"The model has {counts[0]} words, and {limits.MaxVocabulary} are allowed."
            );
        Int128 all = 0;
        foreach (long count in counts)
            all += count;
        if (all > limits.MaxNgrams)
            throw new InferenceLimitExceededException($"The model has {all} n-grams, and {limits.MaxNgrams} are allowed.");
    }

    private static NgramStore Attach(
        byte* start,
        long length,
        IDisposable owner,
        InferenceLimits limits,
        NgramStore store,
        CancellationToken cancellationToken
    )
    {
        long position = KenLmFormat.HeaderBytes(store.Order);
        ulong vocabularyHeader = BinaryPrimitives.ReadUInt64LittleEndian(
            new ReadOnlySpan<byte>(Take(KenLmFormat.VocabularyHeaderBytes), KenLmFormat.VocabularyHeaderBytes)
        );
        if ((uint)vocabularyHeader != 0)
            throw new UnsupportedFormatException(
                $"The KenLM file has a vocabulary of version {(uint)vocabularyHeader}, and only version 0 can be read."
            );
        uint words = (uint)(vocabularyHeader >> 32);
        // A model without the unknown word gets it, and does not count it.
        if (words == 0 || words - store.Counts[0] is not (0 or 1))
            throw Damaged($"it has {words} words, and {store.Counts[0]} sequences of one word");

        NgramTable vocabulary = TakeTable(store.Counts[0], KenLmFormat.WordStride);
        CheckWords(vocabulary, words, cancellationToken);
        float* unigrams = (float*)Take((store.Counts[0] + 1) * KenLmFormat.UnigramStride);
        NgramTable[] tables = new NgramTable[store.Order - 1];
        for (int i = 0; i < tables.Length; i++)
        {
            tables[i] = TakeTable(store.Counts[i + 1], KenLmFormat.StrideOf(i + 2, store.Order));
            if (!tables[i].HasEmptyBucket(cancellationToken))
                throw Damaged($"its table of sequences of the length {i + 2} has no empty entry");
        }

        long wordBytes = length - position;
        if (wordBytes > Math.Min(limits.MaxHeaderBytes, int.MaxValue))
            throw new InferenceLimitExceededException(
                $"The words of the KenLM file have {wordBytes} bytes, and {Math.Min(limits.MaxHeaderBytes, int.MaxValue)} are allowed."
            );
        ReadOnlySpan<byte> list = new(start + position, (int)wordBytes);
        if (!list.StartsWith("<unk>\0"u8) || list[^1] != 0 || list.Count((byte)0) != words)
            throw Damaged($"its list of words does not have {words} words that begin with <unk>");
        store.Attach(owner, vocabulary, unigrams, tables, start + position, wordBytes, words);
        return store;

        NgramTable TakeTable(long count, int stride)
        {
            long buckets = KenLmFormat.Buckets(count, store.Multiplier);
            if (buckets < 0 || buckets > length / stride)
                throw Damaged($"its tables need more room than its {length} bytes");
            return new NgramTable(Take(buckets * stride), buckets, stride);
        }

        byte* Take(long bytes)
        {
            if (bytes > length - position)
                throw Damaged($"it ends at byte {length}, and a table needs {bytes} bytes from byte {position}");
            position += bytes;
            return start + position - bytes;
        }
    }

    // The numbers of the words are places in other tables.
    private static void CheckWords(NgramTable vocabulary, uint words, CancellationToken cancellationToken)
    {
        bool hasEmpty = false;
        for (long i = 0; i < vocabulary.Buckets; i++)
        {
            if ((i & 0xFFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            byte* entry = vocabulary.Start + (i * KenLmFormat.WordStride);
            uint word = Unsafe.ReadUnaligned<uint>(entry + NgramTable.KeyBytes);
            if (word >= words)
                throw Damaged($"a word has the number {word}, and there are {words}");
            hasEmpty |= Unsafe.ReadUnaligned<ulong>(entry) == 0;
        }

        if (!hasEmpty)
            throw Damaged("its table of words has no empty entry");
    }

    private static MalformedFileException Damaged(string why) => new($"The KenLM file is damaged: {why}.");
}

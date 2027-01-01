using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Darkraise.Inference.NGrams;

/// <summary>
/// The tables of a model, in memory or in the pages of a mapped file, both as a KenLM file holds them. Values are the logarithm
/// of a probability and, below the longest sequences, a backoff. A probability is negated where one more word can stand before
/// the sequence, so only its size counts.
/// </summary>
internal sealed unsafe class NgramStore : IDisposable
{
    private readonly NgramTable[] _tables;
    private readonly NgramMemory?[] _tableMemory;
    private readonly List<IDisposable> _owned = [];
    private NgramTable _vocabulary;
    private float* _unigrams;
    private byte* _words;
    private long _wordBytes;

    // Itself, until it is disposed, and every call that reads the tables.
    private int _uses = 1;
    private int _disposed;

    /// <param name="multiplier">The entries of a table for each sequence.</param>
    /// <param name="counts">The sequences of each length, by which the tables have their sizes. The store may raise them.</param>
    internal NgramStore(float multiplier, long[] counts)
    {
        Multiplier = multiplier;
        Counts = counts;
        _tables = new NgramTable[Order + 1];
        _tableMemory = new NgramMemory?[Order + 1];
    }

    internal int Order => Counts.Length;

    internal float Multiplier { get; }

    internal long[] Counts { get; }

    /// <summary>The words with the unknown one, which a file may leave out of its count.</summary>
    internal uint WordCount { get; private set; }

    internal ReadOnlySpan<byte> Words => new(_words, (int)_wordBytes);

    /// <summary>The number of a word by its hash; 0, the unknown word, for one that is not there.</summary>
    internal uint FindWord(ulong hash)
    {
        float* value = _vocabulary.Find(hash);
        return value is null ? 0 : Unsafe.ReadUnaligned<uint>(value);
    }

    /// <summary>The values of a sequence by its key, or null.</summary>
    internal float* Find(int length, ulong key) => length == 1 ? _unigrams + (2 * key) : _tables[length].Find(key);

    internal void CreateVocabulary()
    {
        NgramMemory table = Own(new NgramMemory(KenLmFormat.Buckets(Counts[0], Multiplier) * KenLmFormat.WordStride));
        _vocabulary = new NgramTable(table.Start, KenLmFormat.Buckets(Counts[0], Multiplier), KenLmFormat.WordStride);
        _unigrams = (float*)Own(new NgramMemory((Counts[0] + 1) * KenLmFormat.UnigramStride)).Start;
    }

    /// <summary>Gives a word its number, or returns false when it has one.</summary>
    internal bool AddWord(ulong hash, uint word)
    {
        float* value = _vocabulary.Add(hash, out bool isNew);
        if (isNew)
            Unsafe.WriteUnaligned(value, word);
        return isNew;
    }

    internal void SetWords(ReadOnlySpan<byte> words, uint count)
    {
        NgramMemory memory = Own(new NgramMemory(words.Length));
        words.CopyTo(new Span<byte>(memory.Start, words.Length));
        _words = memory.Start;
        (_wordBytes, WordCount) = (words.Length, count);
    }

    internal void CreateTable(int length)
    {
        int stride = KenLmFormat.StrideOf(length, Order);
        long buckets = KenLmFormat.Buckets(Counts[length - 1], Multiplier);
        NgramMemory memory = new(buckets * stride);
        _tableMemory[length] = memory;
        _tables[length] = new NgramTable(memory.Start, buckets, stride);
    }

    internal float* Add(int length, ulong key, out bool isNew) => _tables[length].Add(key, out isNew);

    internal long BucketsOf(int length) => _tables[length].Buckets;

    /// <summary>Gives a table room for twice as many sequences. Every pointer into it ends.</summary>
    /// <param name="length">The length of its sequences.</param>
    /// <param name="most">The most sequences that it needs room for, no fewer than it has.</param>
    /// <param name="cancellationToken">Ends the copying.</param>
    internal void Enlarge(int length, long most, CancellationToken cancellationToken)
    {
        NgramTable old = _tables[length];
        using NgramMemory? memory = _tableMemory[length];
        Counts[length - 1] = Math.Min(Math.Max(2 * Counts[length - 1], old.Buckets), most);
        CreateTable(length);
        old.CopyTo(_tables[length], cancellationToken);
    }

    /// <summary>Takes the tables of a whole file.</summary>
    internal void Attach(
        IDisposable owner,
        NgramTable vocabulary,
        float* unigrams,
        ReadOnlySpan<NgramTable> tables,
        byte* words,
        long wordBytes,
        uint wordCount
    )
    {
        Own(owner);
        _unigrams = unigrams;
        _words = words;
        (_vocabulary, _wordBytes, WordCount) = (vocabulary, wordBytes, wordCount);
        tables.CopyTo(_tables.AsSpan(2));
    }

    internal void WriteTo(Stream stream)
    {
        stream.Write(KenLmFormat.WriteHeader(Order, Multiplier, Counts));
        // The version of the vocabulary's table, 0, stands before the number of words.
        Span<byte> vocabulary = stackalloc byte[KenLmFormat.VocabularyHeaderBytes];
        BinaryPrimitives.WriteUInt64LittleEndian(vocabulary, (ulong)WordCount << 32);
        stream.Write(vocabulary);
        Write(stream, _vocabulary.Start, _vocabulary.Bytes);
        Write(stream, (byte*)_unigrams, (Counts[0] + 1) * KenLmFormat.UnigramStride);
        for (int length = 2; length <= Order; length++)
            Write(stream, _tables[length].Start, _tables[length].Bytes);
        Write(stream, _words, _wordBytes);
    }

    /// <summary>Keeps the memory until <see cref="Exit"/>, also when the store is disposed meanwhile.</summary>
    internal void Enter()
    {
        int uses = Volatile.Read(ref _uses);
        while (Volatile.Read(ref _disposed) == 0 && uses > 0)
        {
            int seen = Interlocked.CompareExchange(ref _uses, uses + 1, uses);
            if (seen == uses)
                return;
            uses = seen;
        }

        throw new ObjectDisposedException(typeof(NgramModel).FullName);
    }

    internal void Exit()
    {
        if (Interlocked.Decrement(ref _uses) != 0)
            return;
        foreach (NgramMemory? memory in _tableMemory)
            memory?.Dispose();
        foreach (IDisposable owned in _owned)
            owned.Dispose();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
            Exit();
    }

    private static void Write(Stream stream, byte* start, long bytes)
    {
        const int part = 1 << 24;
        for (long done = 0; done < bytes; done += part)
            stream.Write(new ReadOnlySpan<byte>(start + done, (int)Math.Min(part, bytes - done)));
    }

    private T Own<T>(T memory)
        where T : IDisposable
    {
        _owned.Add(memory);
        return memory;
    }
}

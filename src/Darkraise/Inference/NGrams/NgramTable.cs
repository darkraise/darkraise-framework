using System.Runtime.CompilerServices;

namespace Darkraise.Inference.NGrams;

/// <summary>
/// An open-addressed table as a KenLM file holds it: entries of a 64-bit key, 0 where the entry is empty, and the values that
/// follow it. One entry at least is empty, which ends every search.
/// </summary>
/// <param name="start">The first entry.</param>
/// <param name="buckets">The number of entries, empty ones included.</param>
/// <param name="stride">The bytes of one entry.</param>
internal readonly unsafe struct NgramTable(byte* start, long buckets, int stride)
{
    internal const int KeyBytes = sizeof(ulong);

    internal byte* Start => start;

    internal long Buckets => buckets;

    internal long Bytes => buckets * stride;

    /// <summary>The values of a key, or null.</summary>
    internal float* Find(ulong key)
    {
        byte* entry = Search(key);
        return key != 0 && Unsafe.ReadUnaligned<ulong>(entry) == key ? (float*)(entry + KeyBytes) : null;
    }

    /// <summary>The values of a key, which are 0 when it is new. The caller sees to it that an empty entry is left.</summary>
    internal float* Add(ulong key, out bool isNew)
    {
        byte* entry = Search(key);
        isNew = Unsafe.ReadUnaligned<ulong>(entry) != key;
        if (isNew)
            Unsafe.WriteUnaligned(entry, key);
        return (float*)(entry + KeyBytes);
    }

    /// <summary>Copies every entry into an empty table with entries of the same size.</summary>
    internal void CopyTo(NgramTable target, CancellationToken cancellationToken)
    {
        for (long i = 0; i < buckets; i++)
        {
            if ((i & 0xFFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            byte* entry = start + (i * stride);
            ulong key = Unsafe.ReadUnaligned<ulong>(entry);
            if (key != 0)
                Unsafe.CopyBlockUnaligned(target.Search(key), entry, (uint)stride);
        }
    }

    internal bool HasEmptyBucket(CancellationToken cancellationToken)
    {
        for (long i = 0; i < buckets; i++)
        {
            if ((i & 0xFFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (Unsafe.ReadUnaligned<ulong>(start + (i * stride)) == 0)
                return true;
        }

        return false;
    }

    // The entry of the key, or the empty one where it belongs.
    private byte* Search(ulong key)
    {
        byte* entry = start + ((long)(key % (ulong)buckets) * stride);
        byte* end = start + (buckets * stride);
        while (true)
        {
            ulong found = Unsafe.ReadUnaligned<ulong>(entry);
            if (found == key || found == 0)
                return entry;
            entry += stride;
            if (entry == end)
                entry = start;
        }
    }
}

using System.Numerics;
using Darkraise.IO;

namespace Darkraise.Inference.NGrams;

/// <summary>
/// The sequences of one length with their counts, numbered in the order in which they came. A sequence is known by the number of
/// the one without its last word, and that word.
/// </summary>
internal sealed class NgramCounts
{
    /// <summary>The most sequences of one length.</summary>
    internal const int Most = 1 << 29;

    private ulong[] _keys = new ulong[16];
    private int[] _ends = new int[16];
    private long[] _occurrences = new long[16];

    // The number of the sequence plus one, 0 where the slot is empty. Half of them are.
    private int[] _slots = new int[32];

    internal int Count { get; private set; }

    /// <summary>The number of the sequence without its last word, in the counts of that length.</summary>
    internal int ContextOf(int sequence) => (int)(_keys[sequence] >> 32);

    internal uint WordOf(int sequence) => (uint)_keys[sequence];

    /// <summary>The number of the sequence without its first word.</summary>
    internal int EndOf(int sequence) => _ends[sequence];

    internal long OccurrencesOf(int sequence) => _occurrences[sequence];

    /// <summary>Counts a sequence once more and returns its number.</summary>
    internal int Add(int context, uint word, int end)
    {
        ulong key = ((ulong)(uint)context << 32) | word;
        int slot = Search(key);
        int sequence = _slots[slot] - 1;
        if (sequence < 0)
        {
            if (Count == _keys.Length)
            {
                Grow();
                slot = Search(key);
            }

            sequence = Count++;
            _slots[slot] = Count;
            _keys[sequence] = key;
            _ends[sequence] = end;
        }

        _occurrences[sequence]++;
        return sequence;
    }

    private int Search(ulong key)
    {
        int slot = (int)((key * 0x9E3779B97F4A7C15) >> (64 - BitOperations.Log2((uint)_slots.Length)));
        while (_slots[slot] != 0 && _keys[_slots[slot] - 1] != key)
            slot = (slot + 1) & (_slots.Length - 1);
        return slot;
    }

    private void Grow()
    {
        int size = 2 * _keys.Length;
        _slots = AllocationHook.Allocate<int>(2L * size);
        Resize(ref _keys);
        Resize(ref _ends);
        Resize(ref _occurrences);
        for (int i = 0; i < Count; i++)
            _slots[Search(_keys[i])] = i + 1;

        void Resize<T>(ref T[] items)
            where T : unmanaged
        {
            T[] larger = AllocationHook.Allocate<T>(size);
            items.AsSpan(0, Count).CopyTo(larger);
            items = larger;
        }
    }
}

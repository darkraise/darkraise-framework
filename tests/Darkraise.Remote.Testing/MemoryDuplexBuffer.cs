using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Testing;

// Bytes that leave in the order they came, in an array that is used round and round. It grows for the most it ever held at
// once, and from there on it allocates nothing. One thread at a time.
[Experimental("DRREMOTE001")]
internal sealed class MemoryDuplexBuffer
{
    private const int SmallestSize = 4096;

    private byte[] _bytes = [];
    private int _start;

    public int Count { get; private set; }

    public void Append(ReadOnlySpan<byte> source)
    {
        if (source.IsEmpty)
        {
            return;
        }

        MakeRoom(source.Length);
        int end = (_start + Count) % _bytes.Length;
        int first = Math.Min(source.Length, _bytes.Length - end);
        source[..first].CopyTo(_bytes.AsSpan(end));
        source[first..].CopyTo(_bytes);
        Count += source.Length;
    }

    // Takes what is there, at most what the destination holds, and returns how much that is.
    public int Take(Span<byte> destination)
    {
        int count = Math.Min(destination.Length, Count);
        if (count == 0)
        {
            return 0;
        }

        int first = Math.Min(count, _bytes.Length - _start);
        _bytes.AsSpan(_start, first).CopyTo(destination);
        _bytes.AsSpan(0, count - first).CopyTo(destination[first..]);
        Count -= count;
        _start = Count == 0 ? 0 : (_start + count) % _bytes.Length;
        return count;
    }

    public void Clear()
    {
        Count = 0;
        _start = 0;
    }

    private void MakeRoom(int added)
    {
        int needed = checked(Count + added);
        if (needed <= _bytes.Length)
        {
            return;
        }

        byte[] larger = new byte[(int)Math.Min(Math.Max(Math.Max(needed, 2L * _bytes.Length), SmallestSize), Array.MaxLength)];
        int count = Take(larger);
        _bytes = larger;
        _start = 0;
        Count = count;
    }
}

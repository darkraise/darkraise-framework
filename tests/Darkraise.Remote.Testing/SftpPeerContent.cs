using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Testing;

// The bytes of a file: blocks that were written, over ranges of the pattern of SftpPeerFiles, over zeros. The blocks alone take
// memory, so a file may have holes and a length of many gigabytes.
[Experimental("DRREMOTE001")]
internal sealed class SftpPeerContent
{
    private const int BlockLength = 4096;

    private readonly Dictionary<long, byte[]> _blocks = [];

    // In their order, and none touches the next.
    private readonly List<(long Start, long End)> _pattern = [];

    public long Length { get; private set; }

    // The count of bytes there are, 0 at the end and behind it.
    public int Read(long offset, Span<byte> into)
    {
        if (offset >= Length)
        {
            return 0;
        }

        int count = (int)Math.Min(into.Length, Length - offset);
        Span<byte> rest = into[..count];
        while (!rest.IsEmpty)
        {
            int start = (int)(offset % BlockLength);
            Span<byte> part = rest[..Math.Min(rest.Length, BlockLength - start)];
            if (_blocks.TryGetValue(offset / BlockLength, out byte[]? block))
            {
                block.AsSpan(start, part.Length).CopyTo(part);
            }
            else
            {
                FillBelow(offset, part);
            }

            offset += part.Length;
            rest = rest[part.Length..];
        }

        return count;
    }

    public void Write(long offset, ReadOnlySpan<byte> data)
    {
        while (!data.IsEmpty)
        {
            int start = (int)(offset % BlockLength);
            ReadOnlySpan<byte> part = data[..Math.Min(data.Length, BlockLength - start)];
            part.CopyTo(BlockAt(offset / BlockLength).AsSpan(start));
            offset += part.Length;
            data = data[part.Length..];
            Length = Math.Max(Length, offset);
        }
    }

    // As if the pattern were written there.
    public void WritePattern(long start, long end)
    {
        foreach (long index in _blocks.Keys.Where(index => index >= start / BlockLength && index * BlockLength < end))
        {
            long from = Math.Max(start, index * BlockLength);
            long to = Math.Min(end, (index + 1) * BlockLength);
            SftpPeerFiles.FillPattern(from, _blocks[index].AsSpan((int)(from % BlockLength), (int)(to - from)));
        }

        Length = Math.Max(Length, end);
        int first = _pattern.FindIndex(range => range.End >= start);
        first = first < 0 ? _pattern.Count : first;
        int next = _pattern.FindIndex(first, range => range.Start > end);
        next = next < 0 ? _pattern.Count : next;
        if (first < next)
        {
            start = Math.Min(start, _pattern[first].Start);
            end = Math.Max(end, _pattern[next - 1].End);
            _pattern.RemoveRange(first, next - first);
        }

        _pattern.Insert(first, (start, end));
    }

    // What is cut off is gone: when the file grows again there are zeros.
    public void SetLength(long length)
    {
        if (length < Length)
        {
            foreach (long index in _blocks.Keys.Where(index => index * BlockLength >= length).ToArray())
            {
                _blocks.Remove(index);
            }

            if (_blocks.TryGetValue(length / BlockLength, out byte[]? last))
            {
                last.AsSpan((int)(length % BlockLength)).Clear();
            }

            _pattern.RemoveAll(range => range.Start >= length);
            if (_pattern.Count > 0 && _pattern[^1].End > length)
            {
                _pattern[^1] = (_pattern[^1].Start, length);
            }
        }

        Length = length;
    }

    private byte[] BlockAt(long index)
    {
        if (!_blocks.TryGetValue(index, out byte[]? block))
        {
            block = new byte[BlockLength];
            FillBelow(index * BlockLength, block);
            _blocks.Add(index, block);
        }

        return block;
    }

    // What is there without a block.
    private void FillBelow(long offset, Span<byte> into)
    {
        into.Clear();
        foreach ((long start, long end) in _pattern)
        {
            long from = Math.Max(start, offset);
            long to = Math.Min(end, offset + into.Length);
            if (from < to)
            {
                SftpPeerFiles.FillPattern(from, into.Slice((int)(from - offset), (int)(to - from)));
            }
        }
    }
}

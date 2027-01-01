using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Documents.Kindle.Mobi;

/// <summary>The records of a Palm database, the container of Kindle books before KFX.</summary>
internal sealed class PalmDatabase
{
    private const int HeaderBytes = 78;

    private readonly IByteSource _source;
    private readonly long[] _starts;

    internal PalmDatabase(IByteSource source, CancellationToken cancellationToken = default)
    {
        (_source, Opening) = (source, cancellationToken);
        byte[] header = Read(0, HeaderBytes);
        Name = Encoding.Latin1.GetString(header, 0, 32).Split('\0')[0];
        Kind = Encoding.Latin1.GetString(header, 60, 8);
        Count = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(76));
        byte[] list = Read(HeaderBytes, Count * 8);
        _starts = new long[Count + 1];
        for (int i = 0; i < Count; i++)
            _starts[i] = BinaryPrimitives.ReadUInt32BigEndian(list.AsSpan(i * 8));
        _starts[Count] = source.Length;
    }

    internal string Name { get; }

    /// <summary>The type and the creator, four letters each.</summary>
    internal string Kind { get; }

    internal int Count { get; }

    /// <summary>What ends the opening of the book. The files that a caller asks for later have none.</summary>
    internal CancellationToken Opening { get; set; }

    internal static MalformedFileException Damaged(string what) => new($"The Kindle book is damaged: {what}.");

    internal byte[] Record(int index)
    {
        (long start, int length) = PlaceOf(index);
        return Read(start, length);
    }

    /// <summary>The first bytes of a record; fewer where it is shorter, and none where it is damaged.</summary>
    internal byte[] StartOf(int index, int count)
    {
        Opening.ThrowIfCancellationRequested();
        long start = _starts[index],
            length = Math.Clamp(_starts[index + 1] - start, 0, count);
        byte[] bytes = new byte[length];
        return start <= _source.Length && _source.ReadAt(start, bytes) == length ? bytes : [];
    }

    internal long LengthOf(int index) => Math.Max(_starts[index + 1] - _starts[index], 0);

    private (long Start, int Length) PlaceOf(int index)
    {
        if (index < 0 || index >= Count)
            throw Damaged($"it has no record {index}");
        long length = _starts[index + 1] - _starts[index];
        return length is >= 0 and <= int.MaxValue ? (_starts[index], (int)length) : throw Damaged($"record {index} has no end");
    }

    private byte[] Read(long start, int length)
    {
        Opening.ThrowIfCancellationRequested();
        if (start > _source.Length - length)
            throw Damaged("it is not whole");
        byte[] bytes = new byte[length];
        return _source.ReadAt(start, bytes) == length ? bytes : throw Damaged("it is not whole");
    }
}

using Darkraise.Imaging;

namespace Darkraise.Archives.Compression;

/// <summary>
/// The bytes a decoder reads. A decoder asks once for as many as its next step may take and then reads the buffer
/// itself; behind the end of the data there are zeros, and taking one of them is an error at the next call.
/// </summary>
internal sealed class ByteFeed(Stream stream)
{
    private const int Size = 1 << 16;
    private const int Reserve = 64;

    private int _dataEnd;
    private bool _isEnded;

    internal byte[] Buffer { get; } = new byte[Size + Reserve];

    internal int Position { get; set; }

    internal int End { get; private set; }

    internal bool IsAtEnd
    {
        get
        {
            Ensure(1);
            return Position >= _dataEnd && _isEnded;
        }
    }

    /// <summary>Makes sure that the buffer holds a number of bytes from the position on, at most 64.</summary>
    internal void Ensure(int count)
    {
        if (End - Position >= count && Position <= _dataEnd)
            return;
        if (Position > _dataEnd)
            throw Truncated();
        int left = _dataEnd - Position;
        if (!_isEnded && left < count)
        {
            Buffer.AsSpan(Position, left).CopyTo(Buffer);
            Position = 0;
            _dataEnd = left;
            while (_dataEnd < Size && !_isEnded)
            {
                int read = stream.Read(Buffer.AsSpan(_dataEnd, Size - _dataEnd));
                _isEnded = read == 0;
                _dataEnd += read;
            }
        }

        End = _dataEnd;
        if (_isEnded)
        {
            Buffer.AsSpan(_dataEnd, Reserve).Clear();
            End += Reserve;
        }
    }

    internal byte Next()
    {
        if (Position >= _dataEnd)
        {
            Ensure(1);
            if (Position >= _dataEnd)
                throw Truncated();
        }

        return Buffer[Position++];
    }

    /// <summary>Throws when more was taken than there is.</summary>
    internal void Check()
    {
        if (Position > _dataEnd)
            throw Truncated();
    }

    internal static MalformedFileException Truncated() => new("The compressed data ends too early.");
}

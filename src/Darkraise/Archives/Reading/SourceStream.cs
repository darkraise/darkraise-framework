using Darkraise.Archives.Compression;
using Darkraise.IO;

namespace Darkraise.Archives.Reading;

/// <summary>A part of a source as a stream.</summary>
/// <param name="source">The source.</param>
/// <param name="offset">Where the part begins.</param>
/// <param name="length">How long it is.</param>
/// <param name="work">
/// What ends the work. It is asked here because every decoder comes by, also one that takes much and gives nothing.
/// </param>
internal sealed class SourceStream(IByteSource source, long offset, long length, WorkBudget? work = null) : DecodingStream
{
    private long _offset = offset;
    private long _left = length;

    public override int Read(Span<byte> buffer)
    {
        int count = (int)Math.Min(buffer.Length, _left);
        if (count == 0)
            return 0;
        work?.ThrowIfCancelled();
        int read = source.ReadAt(_offset, buffer[..count]);
        if (read == 0)
            throw ByteFeed.Truncated();
        _offset += read;
        _left -= read;
        return read;
    }
}

/// <summary>Streams behind each other.</summary>
internal sealed class JoinedStream(IEnumerable<Stream> parts) : DecodingStream
{
    private readonly IEnumerator<Stream> _parts = parts.GetEnumerator();
    private Stream? _part;

    public override int Read(Span<byte> buffer)
    {
        while (!buffer.IsEmpty)
        {
            if (_part?.Read(buffer) is int read and > 0)
                return read;
            if (!_parts.MoveNext())
                return 0;
            _part = _parts.Current;
        }

        return 0;
    }
}

/// <summary>Exactly so many bytes of a stream; it is an error when there are fewer.</summary>
internal sealed class ExactStream(Stream input, long length) : DecodingStream
{
    private long _left = length;

    public override int Read(Span<byte> buffer)
    {
        int count = (int)Math.Min(buffer.Length, _left);
        if (count == 0)
            return 0;
        int read = input.Read(buffer[..count]);
        if (read == 0)
            throw ByteFeed.Truncated();
        _left -= read;
        return read;
    }
}

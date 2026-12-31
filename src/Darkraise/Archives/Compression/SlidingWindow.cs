using Darkraise.Imaging;

namespace Darkraise.Archives.Compression;

/// <summary>The last bytes a decoder wrote: what its matches copy from, and where the reader takes its output.</summary>
internal sealed class SlidingWindow
{
    private int _read;
    private bool _isFull;

    internal SlidingWindow(long size) => Buffer = GC.AllocateUninitializedArray<byte>((int)Math.Max(size, 1 << 12));

    internal byte[] Buffer { get; }

    internal int Position { get; private set; }

    internal int Pending => Position - _read;

    /// <summary>How far back a match may reach.</summary>
    internal int Reach => _isFull ? Buffer.Length : Position;

    /// <summary>Where a decoder that writes at most so many bytes has to stop.</summary>
    internal int LimitFor(long count) => (int)Math.Min(Buffer.Length, Position + count);

    /// <summary>Tells how far a decoder has written.</summary>
    internal void Advance(int position) => Position = position;

    /// <summary>Forgets what was written; nothing may be pending.</summary>
    internal void Reset()
    {
        Position = _read = 0;
        _isFull = false;
    }

    internal int Take(Span<byte> target)
    {
        int count = Math.Min(target.Length, Pending);
        Buffer.AsSpan(_read, count).CopyTo(target);
        _read += count;
        if (_read == Buffer.Length)
        {
            _isFull = true;
            _read = Position = 0;
        }

        return count;
    }

    /// <summary>Copies a match up to a limit and gives the position behind it.</summary>
    internal static int Copy(byte[] window, int position, int distance, int length)
    {
        int from = position - distance;
        if (from < 0)
            from += window.Length;
        if (distance >= length && from + length <= window.Length)
        {
            window.AsSpan(from, length).CopyTo(window.AsSpan(position));
            return position + length;
        }

        for (int end = position + length; position < end; position++)
        {
            window[position] = window[from];
            if (++from == window.Length)
                from = 0;
        }

        return position;
    }

    internal static MalformedFileException TooFar() => new("The compressed data refers to bytes before its start.");
}

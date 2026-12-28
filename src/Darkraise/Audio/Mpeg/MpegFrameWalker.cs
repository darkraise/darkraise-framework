using Darkraise.IO;

namespace Darkraise.Audio.Mpeg;

/// <summary>Goes from frame to frame of a file.</summary>
/// <param name="source">The file.</param>
/// <param name="end">Where its sound ends at the latest.</param>
internal sealed class MpegFrameWalker(IByteSource source, long end)
{
    /// <summary>The most bytes a frame has.</summary>
    internal const int MostLength = 2304;

    private readonly SourceWindow _window = new(source);
    private MpegHeader? _first;
    private int _freeLength;

    internal long End => end;

    /// <summary>Finds the first frame, which all others have to be like; false when there is none near.</summary>
    internal bool TryBegin(ref long at, out MpegHeader header)
    {
        const int MostBefore = 1 << 18;
        if (!TryFind(ref at, Math.Min(end, at + MostBefore), out header, CancellationToken.None))
            return false;
        _first = header;
        return true;
    }

    /// <summary>Reads the frame at a place, or the next behind it when there is none.</summary>
    /// <param name="at">The place, which moves to the frame.</param>
    /// <param name="header">Gets its header.</param>
    /// <param name="cancellationToken">Ends the search.</param>
    /// <returns>False behind the last.</returns>
    internal bool TryRead(ref long at, out MpegHeader header, CancellationToken cancellationToken) =>
        TryReadHeader(at, out header) && at + LengthOf(header) <= end || TryFind(ref at, end, out header, cancellationToken);

    /// <summary>The bytes of a frame with its header.</summary>
    internal int LengthOf(in MpegHeader header) => header.BitRate > 0 ? header.Length : _freeLength + header.Padding;

    /// <summary>The bytes at a place, at least as many as asked for when the file has them.</summary>
    internal ReadOnlySpan<byte> BytesAt(long at, int count) => _window.At(at, count);

    private bool TryReadHeader(long at, out MpegHeader header)
    {
        header = default;
        if (at + MpegHeader.Size > end || MpegHeader.Read(_window.At(at, MpegHeader.Size)) is not { } read)
            return false;
        header = read;
        return _first is not { } first || read.IsLike(first);
    }

    private bool TryFind(ref long at, long to, out MpegHeader header, CancellationToken cancellationToken)
    {
        for (; at + MpegHeader.Size <= to; at++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> data = _window.At(at, MpegHeader.Size);
            // The file has become shorter.
            if (data.IsEmpty)
                break;
            int next = data.IndexOf((byte)0xFF);
            if (next < 0)
            {
                at += data.Length - 1;
                continue;
            }

            at += next;
            if (TryReadHeader(at, out header) && IsFollowed(at, header))
                return true;
        }

        header = default;
        return false;
    }

    // Whether frames stand where the first says that they do; what looks like one frame may be anything.
    private bool IsFollowed(long at, MpegHeader first)
    {
        const int Wanted = 4;
        if (first.BitRate == 0 && _first is null)
            _freeLength = FindFreeLength(at, first);
        MpegHeader header = first;
        for (int i = 0; i < Wanted; i++)
        {
            int length = LengthOf(header);
            if (length <= MpegHeader.Size || at + length > end)
                return i > 1;
            at += length;
            if (end - at < MpegHeader.Size)
                return i > 0 || at == end;
            if (MpegHeader.Read(_window.At(at, MpegHeader.Size)) is not { } next || !next.IsLike(first))
                return false;
            header = next;
        }

        return true;
    }

    // Two more frames tell how long one is that does not say it.
    private int FindFreeLength(long at, in MpegHeader first)
    {
        ReadOnlySpan<byte> data = _window.At(at, (int)Math.Min(2 * MostLength + 2 * MpegHeader.Size, end - at));
        for (int length = MpegHeader.Size; length < MostLength && length + MpegHeader.Size <= data.Length; length++)
        {
            if (data[length] != 0xFF || MpegHeader.Read(data[length..]) is not { } second || !second.IsLike(first))
                continue;
            int plain = length - first.Padding,
                third = length + plain + second.Padding;
            if (third + MpegHeader.Size <= data.Length && MpegHeader.Read(data[third..]) is { } other && other.IsLike(first))
                return plain;
        }

        return 0;
    }
}

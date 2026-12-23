// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/j2k.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// The packet headers of the main header's PPM segments, one piece a tile-part in file order.
internal sealed class CodestreamPackedHeaders
{
    private readonly SortedDictionary<int, ReadOnlyMemory<byte>> _segments = [];
    private byte[] _joined = [];
    private int _position;

    // index: Zppm. data: the rest of the segment, which this keeps.
    internal void Add(int index, byte[] data)
    {
        if (!_segments.TryAdd(index, data))
            throw CodestreamSegments.Malformed($"main header holds PPM segment {index} twice");
    }

    // After the last Add. A piece and its length may be cut anywhere between two segments, so they are joined first;
    // OpenJPEG refuses a cut inside the length.
    internal void Join()
    {
        _joined = Concatenate(_segments.Values);
        _segments.Clear();
        for (_position = 0; _position < _joined.Length; )
            _ = Next();
        _position = 0;
    }

    // The headers of the next tile-part; none when the segments hold fewer pieces than the file has tile-parts.
    internal ReadOnlyMemory<byte> Next()
    {
        ReadOnlySpan<byte> rest = _joined.AsSpan(_position);
        if (rest.IsEmpty)
            return default;
        if (rest.Length < 4 || BinaryPrimitives.ReadUInt32BigEndian(rest) > (uint)(rest.Length - 4))
            throw CodestreamSegments.Malformed("main header's PPM segments end inside a tile-part's packet headers");
        int length = (int)BinaryPrimitives.ReadUInt32BigEndian(rest);
        _position += 4 + length;
        return _joined.AsMemory(_position - length, length);
    }

    internal static byte[] Concatenate(IReadOnlyCollection<ReadOnlyMemory<byte>> segments)
    {
        byte[] joined = AllocationHook.Allocate<byte>(segments.Sum(segment => (long)segment.Length));
        int end = 0;
        foreach (ReadOnlyMemory<byte> segment in segments)
        {
            segment.Span.CopyTo(joined.AsSpan(end));
            end += segment.Length;
        }
        return joined;
    }
}

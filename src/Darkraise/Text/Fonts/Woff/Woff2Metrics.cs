// Origin: https://github.com/google/woff2/blob/v1.0.3/src/woff2_dec.cc
// Version: woff2 1.0.3, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Text.Fonts.Woff;

// The hmtx table rebuilt from its transformed form, which leaves out side bearings that equal their glyph's left edge.
internal static class Woff2Metrics
{
    private const int BearingsAreEdges = 0x01;
    private const int LastBearingsAreEdges = 0x02;

    public static byte[] Rebuild(ReadOnlySpan<byte> data, int metrics, ReadOnlySpan<short> leftEdges, LoadContext context)
    {
        var reader = new FontReader(data, "transformed hmtx table");
        int flags = reader.ReadByte();
        // One that leaves nothing out was not transformed.
        if (flags is 0 or > (BearingsAreEdges | LastBearingsAreEdges) || metrics > leftEdges.Length)
        {
            throw new MalformedFileException(
                $"The transformed hmtx table has the flags 0x{flags:X2} and {metrics} metrics for {leftEdges.Length} glyphs."
            );
        }

        int others = leftEdges.Length - metrics;
        ReadOnlySpan<byte> advances = reader.ReadBytes(2 * metrics);
        ReadOnlySpan<byte> bearings = (flags & BearingsAreEdges) == 0 ? reader.ReadBytes(2 * metrics) : default;
        ReadOnlySpan<byte> lastBearings = (flags & LastBearingsAreEdges) == 0 ? reader.ReadBytes(2 * others) : default;

        long length = (4L * metrics) + (2L * others);
        context.Charge(length, "hmtx table");
        byte[] table = AllocationHook.Allocate<byte>(length);
        for (int i = 0; i < metrics; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            advances.Slice(2 * i, 2).CopyTo(table.AsSpan(4 * i));
            Write(table.AsSpan((4 * i) + 2), bearings, i, leftEdges[i]);
        }

        for (int i = 0; i < others; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            Write(table.AsSpan((4 * metrics) + (2 * i)), lastBearings, i, leftEdges[metrics + i]);
        }

        return table;
    }

    private static void Write(Span<byte> target, ReadOnlySpan<byte> bearings, int index, short leftEdge)
    {
        if (bearings.IsEmpty)
        {
            BinaryPrimitives.WriteInt16BigEndian(target, leftEdge);
        }
        else
        {
            bearings.Slice(2 * index, 2).CopyTo(target);
        }
    }
}

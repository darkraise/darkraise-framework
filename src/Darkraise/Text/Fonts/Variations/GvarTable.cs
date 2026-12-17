// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/gvar.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts.TrueType;

namespace Darkraise.Text.Fonts.Variations;

// How the points of each TrueType glyph move. Every glyph's range was checked at load; what it holds is read when the
// glyph is.
internal sealed class GvarTable
{
    private const int HeaderBytes = 20;
    private const int LongOffsets = 0x0001;
    private const int EntriesPerTokenCheck = 1_024;

    private readonly ReadOnlyMemory<byte> _offsets;
    private readonly bool _isLong;
    private readonly int _glyphCount;
    private readonly ReadOnlyMemory<byte> _sharedPeaks;
    private readonly ReadOnlyMemory<byte> _variations;

    private GvarTable(
        int axisCount,
        ReadOnlyMemory<byte> offsets,
        bool isLong,
        int glyphCount,
        ReadOnlyMemory<byte> sharedPeaks,
        ReadOnlyMemory<byte> variations
    )
    {
        AxisCount = axisCount;
        _offsets = offsets;
        _isLong = isLong;
        _glyphCount = glyphCount;
        _sharedPeaks = sharedPeaks;
        _variations = variations;
    }

    public int AxisCount { get; }

    public static GvarTable Parse(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        var reader = new FontReader(data.Span, "gvar table");
        uint version = reader.ReadUInt32();
        if (version != 0x00010000)
        {
            throw new MalformedFileException($"The gvar table has the version 0x{version:X8}.");
        }

        int axisCount = reader.ReadUInt16();
        int peakCount = reader.ReadUInt16();
        uint peaksOffset = reader.ReadUInt32();
        int glyphCount = reader.ReadUInt16();
        bool isLong = (reader.ReadUInt16() & LongOffsets) != 0;
        uint variationsOffset = reader.ReadUInt32();
        long offsetBytes = (glyphCount + 1L) * (isLong ? 4 : 2);
        long peakBytes = (long)peakCount * axisCount * F2Dot14.Bytes;
        if (offsetBytes > reader.Remaining || peaksOffset + peakBytes > data.Length || variationsOffset > data.Length)
        {
            throw new MalformedFileException(
                $"The gvar table has {data.Length} bytes, too few for {glyphCount} glyphs at {variationsOffset} and "
                    + $"{peakCount} shared peaks at {peaksOffset}."
            );
        }

        var table = new GvarTable(
            axisCount,
            data.Slice(HeaderBytes, (int)offsetBytes),
            isLong,
            glyphCount,
            data.Slice((int)peaksOffset, (int)peakBytes),
            data[(int)variationsOffset..]
        );
        table.CheckOffsets(cancellationToken);
        return table;
    }

    // How far each point of a glyph moves at a location, its four phantom points last; empty when none does. A composite
    // glyph has one point per component and no contours.
    public ReadOnlySpan<PointDelta> GetDeltas(int glyphId, TrueTypeGlyph glyph, ReadOnlySpan<float> location, GlyphWork work)
    {
        if (glyphId >= _glyphCount)
        {
            return [];
        }

        ReadOnlySpan<byte> data = _variations.Span[(int)Offset(glyphId)..(int)Offset(glyphId + 1)];
        if (data.IsEmpty)
        {
            return [];
        }

        int count = glyph.Points.Length + glyph.Components.Length + PhantomPoints.Count;
        PointDelta[] moves = [];
        PointDelta[] given = [];
        bool[] isGiven = [];
        float[] values = [];
        var tuples = new TupleVariationReader(data, _sharedPeaks.Span, location, work);
        while (tuples.MoveNext())
        {
            int held = tuples.HoldsAllPoints ? count : tuples.Points.Length;
            GlyphWork.Reserve(ref moves, 0, count);
            GlyphWork.Reserve(ref values, 0, 2 * held);
            Span<float> xs = values.AsSpan(0, held);
            Span<float> ys = values.AsSpan(held, held);
            tuples.ReadDeltas(xs);
            tuples.ReadDeltas(ys);
            if (tuples.HoldsAllPoints)
            {
                for (int i = 0; i < count; i++)
                {
                    moves[i] += new PointDelta(xs[i], ys[i]) * tuples.Scale;
                }

                continue;
            }

            work.Charge(count + glyph.ContourEnds.Length);
            GlyphWork.Reserve(ref given, 0, count);
            GlyphWork.Reserve(ref isGiven, 0, count);
            Array.Clear(given);
            Array.Clear(isGiven);
            for (int i = 0; i < held; i++)
            {
                int point = tuples.Points[i];
                if (point < count)
                {
                    given[point] += new PointDelta(xs[i], ys[i]);
                    isGiven[point] = true;
                }
            }

            InferredDeltas.Fill(glyph.Points, glyph.ContourEnds, isGiven, given);
            for (int i = 0; i < count; i++)
            {
                moves[i] += given[i] * tuples.Scale;
            }
        }

        return moves;
    }

    private void CheckOffsets(CancellationToken cancellationToken)
    {
        long previous = 0;
        for (int i = 0; i <= _glyphCount; i++)
        {
            if (i % EntriesPerTokenCheck == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            long offset = Offset(i);
            if (offset < previous || offset > _variations.Length)
            {
                throw new MalformedFileException(
                    $"The gvar table's offset {i} is {offset}, outside {previous} to the {_variations.Length} bytes it holds."
                );
            }

            previous = offset;
        }
    }

    private long Offset(int index) =>
        _isLong
            ? BinaryPrimitives.ReadUInt32BigEndian(_offsets.Span[(4 * index)..])
            : 2L * BinaryPrimitives.ReadUInt16BigEndian(_offsets.Span[(2 * index)..]);
}

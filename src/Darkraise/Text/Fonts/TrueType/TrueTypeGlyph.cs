// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/glyf.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts.Variations;

namespace Darkraise.Text.Fonts.TrueType;

internal readonly record struct TrueTypePoint(float X, float Y, bool IsOnCurve);

// One part of a composite glyph. The transform is x' = XX·x + YX·y and y' = XY·x + YY·y. The part is moved by its offset,
// or, when it matches points, so that its ChildPoint lands on ParentPoint of the parts before it.
internal readonly record struct TrueTypeComponent(
    ushort GlyphId,
    float XX,
    float XY,
    float YX,
    float YY,
    float OffsetX,
    float OffsetY,
    bool ScalesOffset,
    bool MatchesPoints,
    int ParentPoint,
    int ChildPoint,
    bool GivesMetrics,
    bool RoundsOffset
)
{
    // A part that matches points stays where they are: its offset is not used.
    public TrueTypeComponent Move(PointDelta delta) => this with { OffsetX = OffsetX + delta.X, OffsetY = OffsetY + delta.Y };
}

// One entry of the glyf table as it is written: contours, or the parts of a composite, never both.
internal sealed class TrueTypeGlyph
{
    private const int OnCurve = 0x01;
    private const int XShort = 0x02;
    private const int YShort = 0x04;
    private const int Repeat = 0x08;
    private const int XSameOrPositive = 0x10;
    private const int YSameOrPositive = 0x20;

    private const int ArgumentsAreWords = 0x0001;
    private const int ArgumentsAreOffsets = 0x0002;
    private const int RoundsOffset = 0x0004;
    private const int HasScale = 0x0008;
    private const int HasMoreComponents = 0x0020;
    private const int HasXAndYScale = 0x0040;
    private const int HasTwoByTwo = 0x0080;
    private const int HasInstructions = 0x0100;
    private const int UseMyMetrics = 0x0200;
    private const int ScaledOffset = 0x0800;
    private const int UnscaledOffset = 0x1000;

    private const string Structure = "glyph";

    private static readonly TrueTypeGlyph Empty = new();

    private TrueTypeGlyph() { }

    // The box the glyph declares, or null for one with no data, such as a space.
    public FontBounds? Bounds { get; private init; }

    public TrueTypePoint[] Points { get; private init; } = [];

    // The index of each contour's last point. A contour that ends where the one before it does is empty.
    public ushort[] ContourEnds { get; private init; } = [];

    public TrueTypeComponent[] Components { get; private init; } = [];

    public ReadOnlyMemory<byte> Instructions { get; private init; }

    // Whether the instructions of a composite glyph are run, which is up to its last component.
    public bool RunsInstructions { get; private init; }

    public static FontBounds? ParseBounds(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return null;
        }

        var reader = new FontReader(data, Structure);
        reader.Skip(2);
        return new FontBounds(reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt16());
    }

    public static TrueTypeGlyph Parse(ReadOnlyMemory<byte> data, GlyphWork work)
    {
        work.Charge(1);
        FontBounds? bounds = ParseBounds(data.Span);
        if (bounds is null)
        {
            return Empty;
        }

        var reader = new FontReader(data.Span, Structure);
        int contours = reader.ReadInt16();
        reader.Skip(8);
        return contours switch
        {
            0 => new TrueTypeGlyph { Bounds = bounds },
            > 0 => ParseContours(data, reader, contours, bounds, work),
            _ => ParseComponents(data, reader, bounds, work),
        };
    }

    private static TrueTypeGlyph ParseContours(
        ReadOnlyMemory<byte> data,
        FontReader reader,
        int contours,
        FontBounds? bounds,
        GlyphWork work
    )
    {
        if (reader.Remaining / 2 < contours)
        {
            throw new MalformedFileException($"The glyph declares {contours} contours and ends after {data.Length} bytes.");
        }

        work.Charge(contours);
        ushort[] ends = AllocationHook.Allocate<ushort>(contours);
        for (int i = 0; i < ends.Length; i++)
        {
            ends[i] = reader.ReadUInt16();
            if (i > 0 && ends[i] < ends[i - 1])
            {
                throw new MalformedFileException($"Contour {i} ends at point {ends[i]}, before the one ahead of it.");
            }
        }

        int points = ends[^1] + 1;
        work.CheckPoints(points);
        work.Charge(points);
        ReadOnlyMemory<byte> instructions = ReadInstructions(data, ref reader);
        return new TrueTypeGlyph
        {
            Bounds = bounds,
            ContourEnds = ends,
            Instructions = instructions,
            Points = ReadPoints(data.Span, reader, points),
        };
    }

    // The flags come first, packed, then every x and every y, so the flags are walked once to find the coordinates, which
    // also proves the data holds the points before they are allocated, and once to read them.
    private static TrueTypePoint[] ReadPoints(ReadOnlySpan<byte> data, FontReader flags, int count)
    {
        FontReader scan = flags;
        int xBytes = 0;
        int yBytes = 0;
        for (int left = count; left > 0; )
        {
            int flag = scan.ReadByte();
            int run = ReadRun(flag, ref scan);
            if (run > left)
            {
                throw new MalformedFileException($"The glyph has flags for {run - left} points past its {count}.");
            }

            xBytes += run * CoordinateBytes(flag, XShort, XSameOrPositive);
            yBytes += run * CoordinateBytes(flag, YShort, YSameOrPositive);
            left -= run;
        }

        FontReader xs = scan;
        scan.Skip(xBytes);
        FontReader ys = scan;
        scan.Skip(yBytes);

        TrueTypePoint[] points = AllocationHook.Allocate<TrueTypePoint>(count);
        int x = 0;
        int y = 0;
        for (int i = 0; i < points.Length; )
        {
            int flag = flags.ReadByte();
            for (int run = ReadRun(flag, ref flags); run > 0; run--)
            {
                x += ReadDelta(flag, XShort, XSameOrPositive, ref xs);
                y += ReadDelta(flag, YShort, YSameOrPositive, ref ys);
                points[i++] = new TrueTypePoint(x, y, (flag & OnCurve) != 0);
            }
        }

        return points;
    }

    private static int ReadRun(int flag, ref FontReader flags) => (flag & Repeat) != 0 ? flags.ReadByte() + 1 : 1;

    private static int CoordinateBytes(int flag, int isShort, int isSameOrPositive) =>
        (flag & isShort) != 0 ? 1
        : (flag & isSameOrPositive) != 0 ? 0
        : 2;

    private static int ReadDelta(int flag, int isShort, int isSameOrPositive, ref FontReader coordinates)
    {
        if ((flag & isShort) != 0)
        {
            int size = coordinates.ReadByte();
            return (flag & isSameOrPositive) != 0 ? size : -size;
        }

        return (flag & isSameOrPositive) != 0 ? 0 : coordinates.ReadInt16();
    }

    private static TrueTypeGlyph ParseComponents(ReadOnlyMemory<byte> data, FontReader reader, FontBounds? bounds, GlyphWork work)
    {
        int count = CountComponents(reader, work);
        TrueTypeComponent[] components = AllocationHook.Allocate<TrueTypeComponent>(count);
        int allFlags = 0;
        int flags = 0;
        for (int i = 0; i < components.Length; i++)
        {
            flags = reader.ReadUInt16();
            components[i] = ReadComponent(flags, ref reader);
            allFlags |= flags;
        }

        return new TrueTypeGlyph
        {
            Bounds = bounds,
            Components = components,
            Instructions = (allFlags & HasInstructions) != 0 ? ReadInstructions(data, ref reader) : default,
            RunsInstructions = (flags & HasInstructions) != 0,
        };
    }

    private static int CountComponents(FontReader reader, GlyphWork work)
    {
        int count = 0;
        int flags;
        do
        {
            work.Charge(1);
            flags = reader.ReadUInt16();
            reader.Skip(2 + ((flags & ArgumentsAreWords) != 0 ? 4 : 2) + TransformBytes(flags));
            count++;
        } while ((flags & HasMoreComponents) != 0);

        return count;
    }

    private static int TransformBytes(int flags) =>
        (flags & HasScale) != 0 ? 2
        : (flags & HasXAndYScale) != 0 ? 4
        : (flags & HasTwoByTwo) != 0 ? 8
        : 0;

    private static TrueTypeComponent ReadComponent(int flags, ref FontReader reader)
    {
        ushort glyphId = reader.ReadUInt16();
        bool matches = (flags & ArgumentsAreOffsets) == 0;
        bool words = (flags & ArgumentsAreWords) != 0;
        int first = ReadArgument(words, !matches, ref reader);
        int second = ReadArgument(words, !matches, ref reader);
        (float xx, float xy, float yx, float yy) = (1f, 0f, 0f, 1f);
        switch (TransformBytes(flags))
        {
            case 2:
                xx = yy = ReadFraction(ref reader);
                break;
            case 4:
                xx = ReadFraction(ref reader);
                yy = ReadFraction(ref reader);
                break;
            case 8:
                xx = ReadFraction(ref reader);
                xy = ReadFraction(ref reader);
                yx = ReadFraction(ref reader);
                yy = ReadFraction(ref reader);
                break;
        }

        return new TrueTypeComponent(
            glyphId,
            xx,
            xy,
            yx,
            yy,
            matches ? 0 : first,
            matches ? 0 : second,
            (flags & (ScaledOffset | UnscaledOffset)) == ScaledOffset,
            matches,
            matches ? first : 0,
            matches ? second : 0,
            (flags & UseMyMetrics) != 0,
            (flags & RoundsOffset) != 0
        );
    }

    // Point numbers are unsigned and offsets signed.
    private static int ReadArgument(bool isWord, bool isSigned, ref FontReader reader)
    {
        if (isWord)
        {
            return isSigned ? reader.ReadInt16() : reader.ReadUInt16();
        }

        return isSigned ? (sbyte)reader.ReadByte() : reader.ReadByte();
    }

    // A signed number with 14 fraction bits.
    private static float ReadFraction(ref FontReader reader) => reader.ReadInt16() / 16_384f;

    private static ReadOnlyMemory<byte> ReadInstructions(ReadOnlyMemory<byte> data, ref FontReader reader)
    {
        int length = reader.ReadUInt16();
        int start = reader.Position;
        reader.Skip(length);
        return data.Slice(start, length);
    }
}

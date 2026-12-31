using System.Numerics;

namespace Darkraise.Imaging.Formats.Raw.Correction;

/// <summary>
/// FixBadPixelsConstant and FixBadPixelsList: a bad sample of a Bayer picture gets the mean of the nearest good samples of its
/// colour. A sample with none within <see cref="Reach"/> keeps its value.
/// </summary>
/// <remarks>
/// The picture's own colour filter pattern says which samples are green. The opcode's phase does so only without a Bayer
/// pattern, because writers number the phases in two ways: Leica's as the specification does, LG's as Adobe's reader takes them.
/// </remarks>
/// <param name="bayerPhase">
/// The colour of the picture's top-left sample as the opcode gives it: 0 red, 1 green beside red, 2 green beside blue, 3 blue.
/// </param>
/// <param name="directional">
/// Whether a bad sample alone in its 5x5 samples takes only those neighbours along which the picture changes least.
/// </param>
internal abstract class BadPixelCorrection(uint bayerPhase, bool directional) : RawCorrection
{
    private const int Reach = BadPixelMap.Reach;

    // Every second sample of a BadPixelMap window, from its first or its second one; the middle one is of the first kind.
    private const uint EvenColumns = 0x15555;
    private const uint OddColumns = 0x0AAAA;

    private static readonly Direction[] s_greenDirections = Directions(green: true);
    private static readonly Direction[] s_otherDirections = Directions(green: false);

    private int _patternX;
    private int _patternY;

    /// <summary>This correction for a picture whose colour filter pattern starts at the position given, not at its corner.</summary>
    public BadPixelCorrection WithPatternAt(int x, int y)
    {
        var correction = (BadPixelCorrection)MemberwiseClone();
        (correction._patternX, correction._patternY) = (x, y);
        return correction;
    }

    /// <summary>Marks the bad samples.</summary>
    protected abstract void Mark(RawPicture picture, BadPixelMap bad, RawDecodeContext context);

    public override long ExtraBytes(int width, int height, int channels) => BadPixelMap.Bytes(width, height);

    public override RawPicture Apply(RawPicture picture, RawDecodeContext context)
    {
        using var bad = new BadPixelMap(picture.Width, picture.Height);
        Mark(picture, bad, context);
        bool startsGreen = picture.Mosaic is { IsBayer: true } mosaic
            ? mosaic.ColorAt(-_patternX, -_patternY) == 1
            : bayerPhase is 1 or 2;

        // Only bad samples are written and only good ones read, so rows need no order.
        CorrectionRows.Run(
            picture.Height,
            context,
            y =>
            {
                for (int x = bad.NextBad(0, y); x >= 0; x = bad.NextBad(x + 1, y))
                    Fix(picture, bad, x, y, ((x + y) & 1) == 0 == startsGreen);
            }
        );
        return picture;
    }

    private void Fix(RawPicture picture, BadPixelMap bad, int x, int y, bool green)
    {
        (int sum, int count) =
            directional && IsAlone(bad, x, y)
                ? AlongLeastChange(picture, x, y, green ? s_greenDirections : s_otherDirections)
                : Nearest(picture, bad, x, y, green);
        if (count != 0)
            picture.Row(y)[x] = (ushort)((sum + count / 2) / count);
    }

    private static bool IsAlone(BadPixelMap bad, int x, int y)
    {
        for (int down = -2; down <= 2; down++)
        {
            uint around = down == 0 ? 0b11011u : 0b11111u;
            if (((bad.GoodAround(x, y + down) >> (Reach - 2)) & around) != around)
                return false;
        }

        return true;
    }

    // Row by row from the sample's own outwards, until a row is further away than the nearest sample found.
    private static (int Sum, int Count) Nearest(RawPicture picture, BadPixelMap bad, int x, int y, bool green)
    {
        (int sum, int count, int nearest) = (0, 0, Reach * Reach);
        for (int step = 0; step <= 2 * Reach; step++)
        {
            int down = (step & 1) == 0 ? step / 2 : -(step + 1) / 2;
            if (down * down > nearest)
                break;

            uint sameColor =
                (down & 1) == 0 ? EvenColumns
                : green ? OddColumns
                : 0;
            uint good = bad.GoodAround(x, y + down) & sameColor;
            if (good == 0)
                continue;

            int left = BitOperations.LeadingZeroCount(good << (31 - Reach));
            int right = BitOperations.TrailingZeroCount(good >> Reach);
            int across = Math.Min(left, right);
            int distance = across * across + down * down;
            if (distance > nearest)
                continue;
            if (distance < nearest)
                (sum, count, nearest) = (0, 0, distance);

            ReadOnlySpan<ushort> row = picture.Row(y + down);
            if (left == across)
            {
                sum += row[x - across];
                count++;
            }

            if (right == across && across != 0)
            {
                sum += row[x + across];
                count++;
            }
        }

        return (sum, count);
    }

    // The mean of the directions that change at most one and a half times as much as the calmest one.
    private static (int Sum, int Count) AlongLeastChange(RawPicture picture, int x, int y, Direction[] directions)
    {
        Span<int> changes = stackalloc int[directions.Length];
        int least = int.MaxValue;
        for (int i = 0; i < directions.Length; i++)
        {
            foreach ((int fromX, int fromY, int toX, int toY) in directions[i].Pairs)
                changes[i] += Math.Abs(picture.Row(y + fromY)[x + fromX] - picture.Row(y + toY)[x + toX]);
            least = Math.Min(least, changes[i]);
        }

        (int sum, int count) = (0, 0);
        for (int i = 0; i < directions.Length; i++)
        {
            if (2 * changes[i] > 3 * least)
                continue;

            (int endX, int endY) = (directions[i].EndX, directions[i].EndY);
            sum += picture.Row(y + endY)[x + endX] + picture.Row(y - endY)[x - endX];
            count += 2;
        }

        return (sum, count);
    }

    // Each direction compares samples of one colour: those two steps apart beside the line through the bad sample, and the two
    // ends of the line itself. The direct neighbours of a green sample are of two colours, so its own lines leave them out.
    private static Direction[] Directions(bool green)
    {
        List<(int, int, int, int)> level =
        [
            (-2, -1, 0, -1),
            (-1, -1, 1, -1),
            (0, -1, 2, -1),
            (-2, 0, 2, 0),
            (-2, 1, 0, 1),
            (-1, 1, 1, 1),
            (0, 1, 2, 1),
        ];
        List<(int, int, int, int)> falling =
        [
            (-1, -2, 1, 0),
            (0, -2, 2, 0),
            (-2, -1, 0, 1),
            (-1, -1, 1, 1),
            (0, -1, 2, 1),
            (-2, 0, 0, 2),
            (-1, 0, 1, 2),
        ];
        if (!green)
        {
            level.Add((-1, 0, 1, 0));
            falling.Add((-2, -2, 2, 2));
        }

        int end = green ? 1 : 2;
        return
        [
            new Direction([.. falling], end, end),
            new Direction([.. falling.Select(pair => (-pair.Item1, pair.Item2, -pair.Item3, pair.Item4))], -end, end),
            new Direction([.. level], 2, 0),
            new Direction([.. level.Select(pair => (pair.Item2, pair.Item1, pair.Item4, pair.Item3))], 0, 2),
        ];
    }

    private sealed record Direction((int FromX, int FromY, int ToX, int ToY)[] Pairs, int EndX, int EndY);
}

/// <summary>FixBadPixelsConstant: the samples that hold one value are bad.</summary>
internal sealed class ConstantBadPixelCorrection(uint constant, uint bayerPhase)
    : BadPixelCorrection(bayerPhase, directional: false)
{
    protected override void Mark(RawPicture picture, BadPixelMap bad, RawDecodeContext context)
    {
        if (constant > ushort.MaxValue)
            return;

        CorrectionRows.Run(
            picture.Height,
            context,
            y =>
            {
                Span<ushort> row = picture.Row(y);
                int x = 0;
                while (row[x..].IndexOf((ushort)constant) is >= 0 and int skipped)
                {
                    bad.Mark(x + skipped, y);
                    x += skipped + 1;
                }
            }
        );
    }
}

/// <summary>FixBadPixelsList: the listed samples and rectangles are bad; what lies outside the picture is ignored.</summary>
/// <param name="bayerPhase">The colour of the top-left sample as the opcode gives it, 0-3.</param>
/// <param name="points">The row and the column of each point.</param>
/// <param name="rectangles">The top, left, bottom and right of each rectangle; the last two are outside it.</param>
internal sealed class ListedBadPixelCorrection(uint bayerPhase, uint[] points, uint[] rectangles)
    : BadPixelCorrection(bayerPhase, directional: true)
{
    protected override void Mark(RawPicture picture, BadPixelMap bad, RawDecodeContext context)
    {
        for (int i = 0; i < points.Length; i += 2)
        {
            if (points[i] < bad.Height && points[i + 1] < bad.Width)
                bad.Mark((int)points[i + 1], (int)points[i]);
        }

        for (int i = 0; i < rectangles.Length; i += 4)
        {
            RawArea.Span inside = Rectangle(i, picture);
            for (int y = inside.Top; y < inside.Top + inside.Rows; y++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                bad.Mark(inside.Left, inside.Left + inside.Columns, y);
            }
        }
    }

    /// <summary>The samples of the rectangles inside a picture; one that lies in several counts in each.</summary>
    public long SamplesOfRectangles(RawPicture picture)
    {
        long samples = 0;
        for (int i = 0; i < rectangles.Length; i += 4)
            samples += Rectangle(i, picture).Samples;
        return samples;
    }

    private RawArea.Span Rectangle(int index, RawPicture picture) =>
        new RawArea(
            rectangles[index],
            rectangles[index + 1],
            rectangles[index + 2],
            rectangles[index + 3],
            Plane: 0,
            Planes: 1,
            RowPitch: 1,
            ColumnPitch: 1
        ).Inside(picture);
}

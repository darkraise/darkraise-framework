namespace Darkraise.Video.Encoders;

/// <summary>A picture of a group: when it is shown, and between which two it is made.</summary>
/// <param name="Number">Its place in the video.</param>
/// <param name="Layer">How many halvings of the group come before it.</param>
/// <param name="Before">The picture before it that was encoded already.</param>
/// <param name="Behind">That behind it, or -1.</param>
/// <param name="IsShown">Whether it is shown as soon as it is encoded.</param>
internal readonly record struct GroupPicture(long Number, int Layer, long Before, long Behind, bool IsShown);

/// <summary>What is known of a picture before it is encoded, for each square of 16 x 16 pixels.</summary>
internal sealed class PictureAnalysis
{
    internal PictureAnalysis(int columns, int rows)
    {
        (Columns, Rows) = (columns, rows);
        (Alone, Best, Used) = (new float[columns * rows], new float[columns * rows], new float[columns * rows]);
        Vectors = [new Vector[columns * rows], new Vector[columns * rows]];
        Errors = [new float[columns * rows], new float[columns * rows]];
    }

    internal int Columns { get; }

    internal int Rows { get; }

    /// <summary>About what is left of each square when it is made from what is around it.</summary>
    internal float[] Alone { get; }

    /// <summary>The same when it is made in the best way.</summary>
    internal float[] Best { get; }

    /// <summary>How much of other pictures is made from it.</summary>
    internal float[] Used { get; }

    /// <summary>From where it comes in the picture before it, and in that behind it, in pixels.</summary>
    internal Vector[][] Vectors { get; }

    /// <summary>What is left with these.</summary>
    internal float[][] Errors { get; }

    /// <summary>How much is left of a pixel, on average.</summary>
    internal double Need
    {
        get
        {
            double sum = 0;
            foreach (float best in Best)
                sum += best;
            return sum / Best.Length / 256;
        }
    }

    /// <summary>Tells how much more often than once a square counts, as a power of two.</summary>
    internal double WeightOf(int square) => Math.Log2(1 + Used[square] / (Alone[square] + 1));

    /// <summary>The mean of that.</summary>
    internal double Weight
    {
        get
        {
            double sum = 0;
            for (int i = 0; i < Used.Length; i++)
                sum += WeightOf(i);
            return sum / Used.Length;
        }
    }
}

/// <summary>Finds out how much the pictures of a group are made from each other, at half their size.</summary>
/// <remarks>The idea is that of x264's macroblock tree: what others are made from is worth more bits.</remarks>
internal static class GroupAnalysis
{
    private const int Side = 8,
        // How much worse a vector may be, for each step it differs from those around it.
        PerStep = 2;

    /// <summary>Makes the brightness of a picture at half its size.</summary>
    internal static PaddedPlane Halve(ReadOnlySpan<ushort> samples, int stride, int rows, int width, int height)
    {
        // The planes of a source go on beyond the picture, for most codecs up to whole squares.
        var plane = new PaddedPlane((width + 15) / 16 * Side, (height + 15) / 16 * Side);
        int columns = Math.Min(plane.Width, stride / 2);
        for (int y = 0; y < plane.Height; y++)
        {
            int row = Math.Min(2 * y, rows - 2);
            ReadOnlySpan<ushort> first = samples.Slice(row * stride, 2 * columns),
                second = samples.Slice((row + 1) * stride, 2 * columns);
            Span<ushort> to = plane.Samples.AsSpan(plane.PlaceOf(0, y), plane.Width);
            for (int x = 0; x < columns; x++)
                to[x] = (ushort)(first[2 * x] + first[2 * x + 1] + second[2 * x] + second[2 * x + 1] + 2 >> 2);
            to[columns..].Fill(to[columns - 1]);
        }

        plane.Pad();
        return plane;
    }

    /// <summary>Compares a picture with those before and behind it.</summary>
    internal static PictureAnalysis Compare(PaddedPlane picture, PaddedPlane? before, PaddedPlane? behind)
    {
        var analysis = new PictureAnalysis(picture.Width / Side, picture.Height / Side);
        for (int row = 0; row < analysis.Rows; row++)
        {
            for (int column = 0; column < analysis.Columns; column++)
            {
                int square = row * analysis.Columns + column;
                float least = analysis.Alone[square] = EstimateAlone(picture, Side * column, Side * row);
                for (int i = 0; i < 2; i++)
                {
                    if ((i == 0 ? before : behind) is not { } other)
                        continue;
                    Vector vector = Find(picture, other, analysis, i, row, column, out float error);
                    (analysis.Vectors[i][square], analysis.Errors[i][square]) = (vector, error);
                    least = Math.Min(least, error);
                }

                analysis.Best[square] = least;
            }
        }

        return analysis;
    }

    /// <summary>Tells how much of a picture is not in another, as a part of what is in it at all.</summary>
    internal static double Differ(PaddedPlane picture, PaddedPlane before, int depth)
    {
        PictureAnalysis analysis = Compare(picture, before, null);
        double alone = 0,
            moved = 0;
        for (int i = 0; i < analysis.Alone.Length; i++)
        {
            alone += analysis.Alone[i];
            moved += Math.Min(analysis.Errors[0][i], 1.5f * analysis.Alone[i]);
        }

        // It costs nothing to begin anew with a plain picture, nor to go on.
        return alone > (double)picture.Width * picture.Height * (1 << depth - 8) ? moved / alone : 0;
    }

    /// <summary>Hands on, from the last encoded picture to the first, how much is made from each square.</summary>
    /// <param name="group">The pictures, in the order in which they are encoded.</param>
    /// <param name="analyses">What is known of each.</param>
    /// <param name="horizon">For how many groups more the last picture is used, if it goes on as it did.</param>
    internal static void Trace(
        IReadOnlyList<GroupPicture> group,
        IReadOnlyDictionary<long, PictureAnalysis> analyses,
        double horizon
    )
    {
        PictureAnalysis last = analyses[group.Max(picture => picture.Number)];
        for (int square = 0; square < last.Alone.Length && group.Count > 1; square++)
        {
            float saved = Math.Max(last.Alone[square] - last.Best[square], 0);
            last.Used[square] = (float)horizon * group.Count * saved * saved / (last.Alone[square] + 1);
        }

        for (int i = group.Count - 1; i >= 0; i--)
        {
            GroupPicture picture = group[i];
            PictureAnalysis own = analyses[picture.Number];
            analyses.TryGetValue(picture.Before, out PictureAnalysis? before);
            analyses.TryGetValue(picture.Behind, out PictureAnalysis? behind);
            for (int square = 0; square < own.Alone.Length; square++)
            {
                float alone = own.Alone[square],
                    saved = alone - own.Best[square];
                if (saved <= 0)
                    continue;
                float amount = (alone + own.Used[square]) * (saved / alone),
                    first = own.Errors[0][square],
                    second = own.Errors[1][square];
                if (picture.Behind < 0)
                    Give(before, own.Vectors[0][square], amount);
                else if (Math.Abs(first - second) <= 0.25f * Math.Min(first, second))
                {
                    Give(before, own.Vectors[0][square], amount / 2);
                    Give(behind, own.Vectors[1][square], amount / 2);
                }
                else if (first < second)
                    Give(before, own.Vectors[0][square], amount);
                else
                    Give(behind, own.Vectors[1][square], amount);

                void Give(PictureAnalysis? to, Vector vector, float amount)
                {
                    if (to is null)
                        return;
                    int x = square % own.Columns * 16 + vector.X,
                        y = square / own.Columns * 16 + vector.Y,
                        column = x >> 4,
                        row = y >> 4;
                    float right = (x & 15) / 16f,
                        lower = (y & 15) / 16f;
                    Add(row, column, (1 - right) * (1 - lower));
                    Add(row, column + 1, right * (1 - lower));
                    Add(row + 1, column, (1 - right) * lower);
                    Add(row + 1, column + 1, right * lower);

                    void Add(int row, int column, float share)
                    {
                        if (row >= 0 && column >= 0 && row < to.Rows && column < to.Columns)
                            to.Used[row * to.Columns + column] += share * amount;
                    }
                }
            }
        }
    }

    private static float EstimateAlone(PaddedPlane plane, int x, int y)
    {
        Span<ushort> made = stackalloc ushort[Side * Side + 16];
        int at = plane.PlaceOf(x, y),
            stride = plane.Stride,
            sum = Side;
        ReadOnlySpan<ushort> samples = plane.Samples,
            above = samples.Slice(at - stride, Side);
        for (int i = 0; i < Side; i++)
            sum += above[i] + samples[at + i * stride - 1];
        made.Fill((ushort)(sum / (2 * Side)));
        float least = Compare(made);
        for (int i = 0; i < Side; i++)
            above.CopyTo(made[(i * Side)..]);
        least = Math.Min(least, Compare(made));
        for (int i = 0; i < Side; i++)
            made.Slice(i * Side, Side).Fill(samples[at + i * stride - 1]);
        return Math.Min(least, Compare(made));

        float Compare(ReadOnlySpan<ushort> made) =>
            SampleMatch.Patterns(plane.Samples.AsSpan(at), stride, made, Side, Side, Side);
    }

    private static Vector Find(
        PaddedPlane picture,
        PaddedPlane other,
        PictureAnalysis analysis,
        int which,
        int row,
        int column,
        out float error
    )
    {
        int square = row * analysis.Columns + column,
            at = picture.PlaceOf(Side * column, Side * row);
        Vector[] found = analysis.Vectors[which];
        Vector left = column > 0 ? found[square - 1] : default,
            above = row > 0 ? found[square - analysis.Columns] : default,
            right = row > 0 && column + 1 < analysis.Columns ? found[square - analysis.Columns + 1] : default;
        int bestX = 0,
            bestY = 0,
            // Staying where it is costs nothing more, so that flat squares do.
            least = Differ(0, 0);
        int nearX = Middle(left.X, above.X, right.X) / 2,
            nearY = Middle(left.Y, above.Y, right.Y) / 2;
        Try(nearX, nearY);
        Try(left.X / 2, left.Y / 2);
        Try(above.X / 2, above.Y / 2);
        Try(right.X / 2, right.Y / 2);
        for (int step = least > Side * Side ? 16 : 1; step > 0; step /= 2)
        {
            for (int round = 0; round < 8; round++)
            {
                (int x, int y) = (bestX, bestY);
                Try(x - step, y);
                Try(x + step, y);
                Try(x, y - step);
                Try(x, y + step);
                if ((x, y) == (bestX, bestY))
                    break;
            }
        }

        error = SampleMatch.Patterns(
            picture.Samples.AsSpan(at),
            picture.Stride,
            other.Samples.AsSpan(other.PlaceOf(Side * column + bestX, Side * row + bestY)),
            other.Stride,
            Side,
            Side
        );
        return new Vector((short)(2 * bestX), (short)(2 * bestY));

        void Try(int x, int y)
        {
            const int Beyond = 32;
            if (
                Side * column + x < -Beyond
                || Side * row + y < -Beyond
                || Side * column + x > other.Width + Beyond - Side
                || Side * row + y > other.Height + Beyond - Side
            )
                return;
            int cost = Differ(x, y) + PerStep * Math.Min(Math.Abs(x - nearX) + Math.Abs(y - nearY), 16);
            if (cost < least)
                (least, bestX, bestY) = (cost, x, y);
        }

        int Differ(int x, int y) =>
            SampleMatch.Differences(
                picture.Samples.AsSpan(at),
                picture.Stride,
                other.Samples.AsSpan(other.PlaceOf(Side * column + x, Side * row + y)),
                other.Stride,
                Side,
                Side
            );
    }

    private static int Middle(int first, int second, int third) =>
        Math.Max(Math.Min(first, second), Math.Min(Math.Max(first, second), third));
}

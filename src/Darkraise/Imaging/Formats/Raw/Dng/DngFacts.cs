using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw.Dng;

/// <summary>Reads what the tags say of the raw picture beside how it is stored.</summary>
internal static class DngFacts
{
    private const int MaxPatternSide = 8;
    private const int LongestTable = 65536;

    /// <summary>The facts without the corrections.</summary>
    public static RawFrameFacts Read(DngFile file, DngDirectory raw, in DngPicture picture)
    {
        RectI active = ActiveArea(raw, picture);
        return new RawFrameFacts
        {
            Mosaic = picture.IsMosaic ? Mosaic(raw) : null,
            ActiveArea = active,
            Crop = Crop(raw, picture, active),
            Levels = Levels(raw, picture, active),
            Color = DngColor.Read(file.First, picture.HasColor),
            Orientation = file.First.Integer(DngTags.Orientation) is >= 1 and <= 8 and var turn ? (int)turn : 1,
        };
    }

    private static RectI ActiveArea(DngDirectory raw, in DngPicture picture)
    {
        if (!raw.Has(DngTags.ActiveArea))
            return new RectI(0, 0, picture.Width, picture.Height);

        long[] sides = raw.Integers(DngTags.ActiveArea, 4);
        if (
            sides is not [var top, var left, var bottom, var right]
            || top < 0
            || left < 0
            || bottom <= top
            || right <= left
            || bottom > picture.Height
            || right > picture.Width
        )
        {
            throw new MalformedFileException(
                $"The active area {string.Join(", ", sides)} is not inside the {picture.Width}x{picture.Height} picture."
            );
        }

        return new RectI((int)left, (int)top, (int)(right - left), (int)(bottom - top));
    }

    // The default size is that of the stored picture, so a crop may reach past the active area; it is cut to it.
    private static RectI Crop(DngDirectory raw, in DngPicture picture, RectI active)
    {
        (double x, double y) = Pair(raw, DngTags.DefaultCropOrigin, 0, 0);
        (double width, double height) = Pair(raw, DngTags.DefaultCropSize, picture.Width, picture.Height);
        int left = (int)Math.Clamp(x, 0, active.Width);
        int top = (int)Math.Clamp(y, 0, active.Height);
        int right = (int)Math.Clamp(x + width, 0, active.Width);
        int bottom = (int)Math.Clamp(y + height, 0, active.Height);
        return left < right && top < bottom
            ? new RectI(left, top, right - left, bottom - top)
            : throw new MalformedFileException(
                $"The default crop of {width}x{height} at {x}, {y} holds nothing of the {active.Width}x{active.Height} active area."
            );
    }

    // Halves round up, as dng_validate rounds the final size.
    private static (double Horizontal, double Vertical) Pair(DngDirectory raw, ushort tag, double horizontal, double vertical)
    {
        if (!raw.Has(tag))
            return (horizontal, vertical);

        return raw.Numbers(tag, 2) is [var h, var v] && double.IsFinite(h) && double.IsFinite(v)
            ? (Math.Floor(h + 0.5), Math.Floor(v + 0.5))
            : throw new MalformedFileException($"Tag {tag} of the default crop does not hold two numbers.");
    }

    private static RawMosaic Mosaic(DngDirectory raw)
    {
        long layout = raw.Integer(DngTags.CfaLayout) ?? 1;
        if (layout != 1)
            throw new UnsupportedFormatException($"CFALayout {layout}, a staggered sensor, is not supported.");
        if (raw.Has(DngTags.CfaPlaneColor))
        {
            long[] planes = raw.Integers(DngTags.CfaPlaneColor, 8);
            if (planes is not [0, 1, 2])
            {
                throw new UnsupportedFormatException(
                    $"A sensor of the colours {string.Join(", ", planes)} is not supported, only red, green and blue."
                );
            }
        }

        (int rows, int columns) = PatternSize(raw, DngTags.CfaRepeatPatternDim, "colour filter");
        long[] colors = raw.Integers(DngTags.CfaPattern, rows * columns);
        if (colors.Length != rows * columns)
            throw new MalformedFileException($"The {rows}x{columns} colour filter pattern has {colors.Length} entries.");
        if (
            colors.AsSpan().IndexOfAnyExceptInRange(0, 2) >= 0
            || !colors.Contains(0)
            || !colors.Contains(1)
            || !colors.Contains(2)
        )
        {
            throw new MalformedFileException(
                $"The colour filter pattern {string.Join(", ", colors)} is not one of red, green and blue."
            );
        }

        return new RawMosaic(columns, rows, Array.ConvertAll(colors, color => (byte)color));
    }

    // 1x1 when the tag is absent.
    private static (int Rows, int Columns) PatternSize(DngDirectory raw, ushort tag, string name)
    {
        if (!raw.Has(tag))
            return (1, 1);
        if (raw.Integers(tag, 2) is not [>= 1 and var rows, >= 1 and var columns])
            throw new MalformedFileException($"The size of the {name} pattern in tag {tag} is not two numbers above 0.");

        return rows <= MaxPatternSide && columns <= MaxPatternSide
            ? ((int)rows, (int)columns)
            : throw new UnsupportedFormatException(
                $"A {name} pattern of {rows}x{columns} is not supported, only up to {MaxPatternSide}x{MaxPatternSide}."
            );
    }

    private static RawLevels Levels(DngDirectory raw, in DngPicture picture, RectI active)
    {
        int channels = picture.Channels;
        (int rows, int columns) = PatternSize(raw, DngTags.BlackLevelRepeatDim, "black level");
        double[] black = PerCell(raw, DngTags.BlackLevel, rows * columns * channels, 0);
        double[] white = PerCell(raw, DngTags.WhiteLevel, channels, picture.IsFloat ? 1 : (1L << picture.Bits) - 1);
        double[]? deltaColumns = Deltas(raw, DngTags.BlackLevelDeltaH, active.Width);
        double[]? deltaRows = Deltas(raw, DngTags.BlackLevelDeltaV, active.Height);

        var levels = new RawLevels
        {
            Table = Table(raw, picture),
            BlackColumns = columns,
            BlackRows = rows,
            Black = black,
            BlackDeltaColumns = deltaColumns,
            BlackDeltaRows = deltaRows,
            White = white,
        };
        for (int channel = 0; channel < channels; channel++)
        {
            double blackest = LargestBlack(levels, active, channels, channel);
            if (!(white[channel] > blackest))
                throw new MalformedFileException($"The white level {white[channel]} is not above the black level {blackest}.");
        }

        return levels;
    }

    // A cell of the pattern meets only the deltas of its own columns and rows, so the largest of each need not add up.
    private static double LargestBlack(RawLevels levels, RectI active, int channels, int channel)
    {
        double largest = double.NegativeInfinity;
        for (int row = 0; row < Math.Min(levels.BlackRows, active.Height); row++)
        {
            double rowDelta = LargestDelta(levels.BlackDeltaRows, row, levels.BlackRows);
            for (int column = 0; column < Math.Min(levels.BlackColumns, active.Width); column++)
            {
                double cell = levels.Black[(row * levels.BlackColumns + column) * channels + channel];
                largest = Math.Max(
                    largest,
                    cell + rowDelta + LargestDelta(levels.BlackDeltaColumns, column, levels.BlackColumns)
                );
            }
        }

        return largest;
    }

    private static double LargestDelta(double[]? deltas, int first, int step)
    {
        if (deltas is null)
            return 0;

        double largest = double.NegativeInfinity;
        for (int i = first; i < deltas.Length; i += step)
            largest = Math.Max(largest, deltas[i]);
        return largest;
    }

    // A single value stands for every cell: writers state one level for all channels, and LibRaw reads it so.
    private static double[] PerCell(DngDirectory raw, ushort tag, int cells, double missing)
    {
        double[] values = raw.Numbers(tag, cells);
        if (values.Length == cells)
        {
            CheckFinite(values, tag);
            return values;
        }

        if (values.Length > 1)
            throw new MalformedFileException($"Tag {tag} has {values.Length} values where the raw picture needs {cells}.");
        if (values.Length == 0)
            values = [missing];

        CheckFinite(values, tag);
        double[] all = new double[cells];
        Array.Fill(all, values[0]);
        return all;
    }

    private static double[]? Deltas(DngDirectory raw, ushort tag, int count)
    {
        if (!raw.Has(tag))
            return null;
        if (raw.Count(tag) != (ulong)count)
        {
            throw new MalformedFileException(
                $"The black level deltas in tag {tag} are {raw.Count(tag)}; the active area needs {count}."
            );
        }

        double[] values = raw.Numbers(tag, count);
        CheckFinite(values, tag);
        return values;
    }

    private static void CheckFinite(double[] values, ushort tag)
    {
        if (!Array.TrueForAll(values, double.IsFinite))
            throw new MalformedFileException($"A level in tag {tag} is not a finite number.");
    }

    private static ushort[]? Table(DngDirectory raw, in DngPicture picture)
    {
        if (!raw.Has(DngTags.LinearizationTable))
            return null;
        if (picture.IsFloat || picture.Bits > 16)
        {
            throw new UnsupportedFormatException(
                $"A linearisation table on {(picture.IsFloat ? "floating-point" : $"{picture.Bits}-bit")} samples is not supported."
            );
        }

        return raw.Shorts(DngTags.LinearizationTable, LongestTable);
    }
}

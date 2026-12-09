using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Assets;

/// <summary>
/// A sprite sheet's grid: the cell size, the margin kept on every side of the sheet and the spacing between cells, in
/// pixels.
/// </summary>
public readonly record struct SpriteGrid(int CellWidth, int CellHeight)
{
    /// <summary>The pixels left uncut at the sheet's left and right edges.</summary>
    public int MarginX { get; init; }

    /// <summary>The pixels left uncut at the sheet's top and bottom edges.</summary>
    public int MarginY { get; init; }

    /// <summary>The pixels between two cells of a row.</summary>
    public int SpacingX { get; init; }

    /// <summary>The pixels between two rows.</summary>
    public int SpacingY { get; init; }
}

/// <summary>Where a sprite sheet is cut: rectangles in the sheet's pixels, in reading order.</summary>
public static class SpriteSlicing
{
    /// <summary>The whole cells of <paramref name="grid"/>'s size that fit inside the margins, row by row.</summary>
    public static IReadOnlyList<RectI> ByCellSize(int width, int height, SpriteGrid grid)
    {
        int columns = Fit(width, grid.CellWidth, grid.MarginX, grid.SpacingX);
        int rows = Fit(height, grid.CellHeight, grid.MarginY, grid.SpacingY);
        return Cells(columns, rows, grid);
    }

    /// <summary>
    /// <paramref name="columns"/> by <paramref name="rows"/> cells sharing the space inside the margins; the cell size is
    /// rounded down, and nothing is cut when a cell would be empty. The grid's cell size is ignored.
    /// </summary>
    public static IReadOnlyList<RectI> ByCellCount(int width, int height, int columns, int rows, SpriteGrid grid)
    {
        if (columns < 1 || rows < 1)
            return [];

        int cellWidth = Share(width, columns, grid.MarginX, grid.SpacingX);
        int cellHeight = Share(height, rows, grid.MarginY, grid.SpacingY);
        if (cellWidth < 1 || cellHeight < 1)
            return [];

        return Cells(columns, rows, grid with { CellWidth = cellWidth, CellHeight = cellHeight });
    }

    /// <summary>
    /// The bounds of each region of pixels whose alpha is above 0, a pixel joining its eight neighbours. Regions whose
    /// bounds overlap are merged; a region narrower and shorter than <paramref name="minimumSize"/> is dropped. The
    /// regions come in rows (a region joins a row when its top is above the row's bottom), each row left to right.
    /// </summary>
    /// <exception cref="ArgumentException">The sheet is not 8-bit with its alpha after three colour channels.</exception>
    public static IReadOnlyList<RectI> ByGaps(PixelBuffer sheet, int minimumSize)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        CheckAlpha(sheet);
        int width = sheet.Width;
        int height = sheet.Height;
        var seen = new bool[width * height];
        var boxes = new List<RectI>();
        var pending = new Stack<int>();
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (seen[(y * width) + x] || Alpha(sheet, x, y) == 0)
                    continue;

                boxes.Add(Region(sheet, x, y, seen, pending));
            }
        }

        Merge(boxes);
        boxes.RemoveAll(box => box.Width < minimumSize && box.Height < minimumSize);
        return InRows(boxes);
    }

    /// <summary>The cuts that hold at least one pixel whose alpha is above 0.</summary>
    /// <exception cref="ArgumentException">The sheet is not 8-bit with its alpha after three colour channels.</exception>
    public static IReadOnlyList<RectI> SkipEmpty(PixelBuffer sheet, IReadOnlyList<RectI> cuts)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(cuts);
        CheckAlpha(sheet);
        return [.. cuts.Where(cut => HasOpaquePixel(sheet, cut))];
    }

    /// <summary>
    /// <c>name_n.png</c> for the slice at <paramref name="index"/> of <paramref name="count"/>, its number padded to the
    /// digits of the last number so the files sort in order.
    /// </summary>
    public static string SliceFileName(string name, int index, int count)
    {
        ArgumentNullException.ThrowIfNull(name);
        int digits = Math.Max(count - 1, 0).ToString(System.Globalization.CultureInfo.InvariantCulture).Length;
        return $"{name}_{index.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(digits, '0')}.png";
    }

    private static int Fit(int length, int cell, int margin, int spacing)
    {
        if (cell < 1)
            return 0;

        int inside = length - (2 * margin);
        return inside < cell ? 0 : 1 + ((inside - cell) / (cell + spacing));
    }

    private static int Share(int length, int count, int margin, int spacing) =>
        (length - (2 * margin) - ((count - 1) * spacing)) / count;

    private static List<RectI> Cells(int columns, int rows, SpriteGrid grid)
    {
        var cells = new List<RectI>(columns * rows);
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                cells.Add(
                    new RectI(
                        grid.MarginX + (column * (grid.CellWidth + grid.SpacingX)),
                        grid.MarginY + (row * (grid.CellHeight + grid.SpacingY)),
                        grid.CellWidth,
                        grid.CellHeight
                    )
                );
            }
        }

        return cells;
    }

    private static void CheckAlpha(PixelBuffer sheet)
    {
        PixelFormat format = sheet.Format;
        if (
            format.SampleType != SampleType.UInt8
            || format.AlphaMode == AlphaMode.None
            || format.AlphaFirst
            || format.Layout != PixelLayout.Interleaved
            || format.ChannelCount != 4
        )
            throw new ArgumentException("The sheet must be 8-bit with its alpha after three colour channels.", nameof(sheet));
    }

    private static byte Alpha(PixelBuffer sheet, int x, int y) => sheet.GetRow(0, y)[(x * 4) + 3];

    private static RectI Region(PixelBuffer sheet, int startX, int startY, bool[] seen, Stack<int> pending)
    {
        int width = sheet.Width;
        int height = sheet.Height;
        int left = startX,
            top = startY,
            right = startX,
            bottom = startY;
        seen[(startY * width) + startX] = true;
        pending.Push((startY * width) + startX);
        while (pending.Count > 0)
        {
            int place = pending.Pop();
            int x = place % width;
            int y = place / width;
            (left, right) = (Math.Min(left, x), Math.Max(right, x));
            (top, bottom) = (Math.Min(top, y), Math.Max(bottom, y));
            for (int ny = Math.Max(y - 1, 0); ny <= Math.Min(y + 1, height - 1); ny++)
            {
                ReadOnlySpan<byte> row = sheet.GetRow(0, ny);
                for (int nx = Math.Max(x - 1, 0); nx <= Math.Min(x + 1, width - 1); nx++)
                {
                    int next = (ny * width) + nx;
                    if (seen[next] || row[(nx * 4) + 3] == 0)
                        continue;

                    seen[next] = true;
                    pending.Push(next);
                }
            }
        }

        return new RectI(left, top, right - left + 1, bottom - top + 1);
    }

    // A sweep along x: a sheet of tens of thousands of sprites compares each box with its horizontal neighbours only.
    // A union can reach boxes already passed, so the sweep repeats until nothing merges.
    private static void Merge(List<RectI> boxes)
    {
        bool merged;
        do
        {
            merged = false;
            boxes.Sort((a, b) => a.X.CompareTo(b.X));
            for (int i = 0; i < boxes.Count; i++)
            {
                for (int j = i + 1; j < boxes.Count && boxes[j].X < boxes[i].X + boxes[i].Width; j++)
                {
                    if (!Overlap(boxes[i], boxes[j]))
                        continue;

                    boxes[i] = Union(boxes[i], boxes[j]);
                    boxes.RemoveAt(j);
                    merged = true;
                    j = i;
                }
            }
        } while (merged);
    }

    private static bool Overlap(RectI a, RectI b) =>
        a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

    private static RectI Union(RectI a, RectI b)
    {
        int left = Math.Min(a.X, b.X);
        int top = Math.Min(a.Y, b.Y);
        int right = Math.Max(a.X + a.Width, b.X + b.Width);
        int bottom = Math.Max(a.Y + a.Height, b.Y + b.Height);
        return new RectI(left, top, right - left, bottom - top);
    }

    private static List<RectI> InRows(List<RectI> boxes)
    {
        boxes.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
        var ordered = new List<RectI>(boxes.Count);
        int start = 0;
        while (start < boxes.Count)
        {
            int rowBottom = boxes[start].Y + boxes[start].Height;
            int end = start + 1;
            while (end < boxes.Count && boxes[end].Y < rowBottom)
            {
                rowBottom = Math.Max(rowBottom, boxes[end].Y + boxes[end].Height);
                end++;
            }

            ordered.AddRange(boxes.GetRange(start, end - start).OrderBy(box => box.X));
            start = end;
        }

        return ordered;
    }

    private static bool HasOpaquePixel(PixelBuffer sheet, RectI cut)
    {
        for (int y = cut.Y; y < cut.Y + cut.Height; y++)
        {
            ReadOnlySpan<byte> row = sheet.GetRow(0, y);
            for (int x = cut.X; x < cut.X + cut.Width; x++)
            {
                if (row[(x * 4) + 3] != 0)
                    return true;
            }
        }

        return false;
    }
}

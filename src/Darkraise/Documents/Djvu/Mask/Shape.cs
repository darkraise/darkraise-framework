namespace Darkraise.Documents.Djvu.Mask;

/// <summary>A letter or another small picture in one colour: a byte for each pixel, 1 where there is ink, from the top.</summary>
internal sealed record Shape(int Width, int Height, byte[] Pixels)
{
    /// <summary>The shape without the empty rows and columns around it, as dictionaries keep it.</summary>
    internal Shape Crop()
    {
        int left = Width,
            right = -1,
            top = -1,
            bottom = -1;
        for (int y = 0; y < Height; y++)
        {
            ReadOnlySpan<byte> row = Pixels.AsSpan(y * Width, Width);
            int first = row.IndexOf((byte)1);
            if (first < 0)
                continue;
            top = top < 0 ? y : top;
            bottom = y;
            left = Math.Min(left, first);
            right = Math.Max(right, row.LastIndexOf((byte)1));
        }

        if (top < 0)
            return new Shape(0, 0, []);
        (int width, int height) = (right - left + 1, bottom - top + 1);
        if (width == Width && height == Height)
            return this;
        byte[] pixels = new byte[width * height];
        for (int y = 0; y < height; y++)
            Pixels.AsSpan(((top + y) * Width) + left, width).CopyTo(pixels.AsSpan(y * width));
        return new Shape(width, height, pixels);
    }
}

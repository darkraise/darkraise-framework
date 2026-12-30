using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Textures;

/// <summary>An atlas made by <see cref="TextureAtlas.Pack"/>: the image, and where each input sits in it.</summary>
/// <param name="Atlas">The atlas, <see cref="PixelFormat.Rgba8"/>; the caller disposes it.</param>
/// <param name="Rects">The rectangle of each input image in the atlas, in input order, without its padding.</param>
public sealed record TextureAtlasResult(PixelBuffer Atlas, IReadOnlyList<RectI> Rects);

/// <summary>Packs images into one atlas texture.</summary>
public static class TextureAtlas
{
    private const int MaxSide = 16384;

    /// <summary>
    /// Packs <paramref name="images"/> into one roughly square atlas with a shelf packer: tallest first, in rows.
    /// Images are not rotated or scaled. Each image is surrounded by <paramref name="padding"/> pixels on every side,
    /// filled with its own edge pixels so that filtering and mip levels do not bleed a neighbour in; the rest of the
    /// atlas is transparent black.
    /// </summary>
    /// <param name="images">The images, in any interleaved gray or RGB format.</param>
    /// <param name="padding">The margin around each image, in pixels; 0 for none.</param>
    /// <param name="powerOfTwo">Whether the atlas's width and height are rounded up to powers of two.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The atlas and each image's rectangle in it.</returns>
    /// <exception cref="ArgumentException">There is no image, one is null, or the atlas would pass 16384 pixels a side.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="padding"/> is negative or above 1024.</exception>
    public static TextureAtlasResult Pack(
        IReadOnlyList<PixelBuffer> images,
        int padding = 0,
        bool powerOfTwo = false,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(images);
        ArgumentOutOfRangeException.ThrowIfNegative(padding);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(padding, 1024);
        if (images.Count == 0)
            throw new ArgumentException("There is no image to pack.", nameof(images));

        int count = images.Count;
        long area = 0;
        int widest = 0;
        for (int i = 0; i < count; i++)
        {
            PixelBuffer image = images[i] ?? throw new ArgumentException($"Image {i} is null.", nameof(images));
            TexturePixels.CheckReadable(image, nameof(images));
            int cellWidth = image.Width + (2 * padding);
            int cellHeight = image.Height + (2 * padding);
            if (cellWidth > MaxSide || cellHeight > MaxSide)
                throw new ArgumentException($"Image {i} does not fit an atlas of {MaxSide} pixels a side.", nameof(images));
            area += (long)cellWidth * cellHeight;
            widest = Math.Max(widest, cellWidth);
        }

        int[] order = [.. Enumerable.Range(0, count)];
        Array.Sort(
            order,
            (a, b) =>
            {
                int byHeight = images[b].Height.CompareTo(images[a].Height);
                if (byHeight != 0)
                    return byHeight;
                int byWidth = images[b].Width.CompareTo(images[a].Width);
                return byWidth != 0 ? byWidth : a.CompareTo(b);
            }
        );

        // The narrowest width, from the square root of the area up, whose shelves are no taller than it is wide.
        int width = Math.Max(widest, (int)Math.Ceiling(Math.Sqrt(area)));
        if (powerOfTwo)
            width = RoundUp(width);
        var rects = new RectI[count];
        int height;
        while (true)
        {
            if (width > MaxSide)
                throw new ArgumentException($"The images do not fit an atlas of {MaxSide} pixels a side.", nameof(images));
            height = Place(images, order, padding, width, rects);
            if (powerOfTwo)
                height = RoundUp(height);
            if (height <= width || width == MaxSide)
                break;
            width = powerOfTwo ? width * 2 : Math.Min(MaxSide, width + Math.Max(1, width / 8));
        }
        if (height > MaxSide)
            throw new ArgumentException($"The images do not fit an atlas of {MaxSide} pixels a side.", nameof(images));

        PixelBuffer atlas = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        try
        {
            for (int i = 0; i < count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Blit(images[i], atlas, rects[i], padding);
            }
            return new TextureAtlasResult(atlas, rects);
        }
        catch
        {
            atlas.Dispose();
            throw;
        }
    }

    // Lays the images out in shelves of the given width and returns the height used.
    private static int Place(IReadOnlyList<PixelBuffer> images, int[] order, int padding, int width, RectI[] rects)
    {
        int x = 0;
        int y = 0;
        int shelf = 0;
        foreach (int index in order)
        {
            PixelBuffer image = images[index];
            int cellWidth = image.Width + (2 * padding);
            int cellHeight = image.Height + (2 * padding);
            if (x > 0 && x + cellWidth > width)
            {
                x = 0;
                y += shelf;
                shelf = 0;
            }
            rects[index] = new RectI(x + padding, y + padding, image.Width, image.Height);
            x += cellWidth;
            shelf = Math.Max(shelf, cellHeight);
        }
        return y + shelf;
    }

    private static void Blit(PixelBuffer image, PixelBuffer atlas, RectI rect, int padding)
    {
        int width = image.Width;
        int height = image.Height;
        byte[] line = new byte[width * 4];
        for (int y = -padding; y < height + padding; y++)
        {
            int sourceY = Math.Clamp(y, 0, height - 1);
            if (y <= 0 || y < height)
            {
                ReadOnlySpan<byte> row = image.GetRow(0, sourceY);
                PixelConverter.ConvertRows(image.Format, row, row.Length, PixelFormat.Rgba8, line, line.Length, width, 1);
            }
            Span<byte> target = atlas.GetRow(0, rect.Y + y).Slice((rect.X - padding) * 4, (width + (2 * padding)) * 4);
            line.CopyTo(target[(padding * 4)..]);
            for (int p = 0; p < padding; p++)
            {
                line.AsSpan(0, 4).CopyTo(target[(p * 4)..]);
                line.AsSpan((width - 1) * 4, 4).CopyTo(target[((padding + width + p) * 4)..]);
            }
        }
    }

    private static int RoundUp(int value)
    {
        int power = 1;
        while (power < value)
            power *= 2;
        return power;
    }
}

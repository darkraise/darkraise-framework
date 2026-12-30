using Darkraise.Imaging;

namespace Darkraise.Documents.Djvu.Mask;

/// <summary>Which pixels of a page show the foreground: a byte for each, from the top, 1 where they do.</summary>
internal sealed class PageMask
{
    /// <summary>What <see cref="Colours"/> has where no colour was given.</summary>
    internal const ushort NoColour = ushort.MaxValue;

    // How many pixels all shapes together may cover.
    private const long MaxCovered = 1L << 29;

    private long _covered;

    internal PageMask(int width, int height, bool hasColours)
    {
        (Width, Height) = (width, height);
        Pixels = new byte[(long)width * height];
        Colours = hasColours ? new ushort[Pixels.Length] : null;
    }

    internal int Width { get; }

    internal int Height { get; }

    internal byte[] Pixels { get; }

    /// <summary>The place in the palette of each pixel that shows the foreground; null when the page has no palette.</summary>
    internal ushort[]? Colours { get; }

    /// <summary>Puts a shape on the page; what lies outside is left out.</summary>
    internal void Add(Shape shape, long left, long top, ushort colour)
    {
        _covered += (long)shape.Width * shape.Height;
        if (_covered > MaxCovered)
            throw new ImageLimitExceededException("The shapes of a page cover too many pixels.");
        long from = Math.Max(left, 0),
            to = Math.Min(left + shape.Width, Width);
        if (from >= to)
            return;
        int count = (int)(to - from);
        for (int y = (int)Math.Clamp(-top, 0, shape.Height); y < shape.Height && top + y < Height; y++)
        {
            ReadOnlySpan<byte> source = shape.Pixels.AsSpan((y * shape.Width) + (int)(from - left), count);
            int place = (int)(((top + y) * Width) + from);
            Span<byte> target = Pixels.AsSpan(place, count);
            if (Colours is null)
            {
                for (int x = 0; x < target.Length; x++)
                    target[x] |= source[x];
                continue;
            }

            Span<ushort> colours = Colours.AsSpan(place, count);
            for (int x = 0; x < target.Length; x++)
            {
                if (source[x] != 0)
                    (target[x], colours[x]) = (1, colour);
            }
        }
    }
}

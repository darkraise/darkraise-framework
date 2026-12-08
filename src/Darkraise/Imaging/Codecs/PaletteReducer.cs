using System.Buffers;
using Darkraise.Imaging.Codecs.Gif;

namespace Darkraise.Imaging.Codecs;

/// <summary>An image reduced to a palette and one index per pixel.</summary>
/// <param name="Palette">Red, green and blue per entry.</param>
/// <param name="Count">The number of entries.</param>
/// <param name="Indices">One palette index per pixel, row by row.</param>
/// <param name="Exact">True when every colour of the image is an entry: nothing was quantized or dithered.</param>
internal sealed record PaletteResult(byte[] Palette, int Count, byte[] Indices, bool Exact);

/// <summary>Reduces an opaque image to a palette for the encoders of palette formats.</summary>
internal static class PaletteReducer
{
    private const int CheckRows = 256;

    /// <summary>Reduces an image to at most <paramref name="maxColors"/> colours.</summary>
    /// <param name="rgb">The pixels row by row, <c>0x00RRGGBB</c>; the top byte is ignored.</param>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <param name="maxColors">The most palette entries, 2 to 256. No entry is reserved.</param>
    /// <param name="quantizer">How the palette is chosen when the image has more colours.</param>
    /// <param name="dither">How the pixels are mapped when the image has more colours.</param>
    /// <param name="cancellationToken">Checked once per 256 rows and by the quantizer.</param>
    /// <returns>The image's own colours in order of first appearance when they fit, a quantized palette otherwise.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A size is not positive, <paramref name="maxColors"/> is outside 2 to
    /// 256, or <paramref name="quantizer"/> or <paramref name="dither"/> is not a defined value.</exception>
    /// <exception cref="ArgumentException"><paramref name="rgb"/> does not hold width times height pixels.</exception>
    internal static PaletteResult Reduce(
        ReadOnlySpan<uint> rgb,
        int width,
        int height,
        int maxColors,
        PaletteQuantizer quantizer,
        PaletteDither dither,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxColors, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxColors, 256);
        if (quantizer is not (PaletteQuantizer.MedianCut or PaletteQuantizer.Wu))
            throw new ArgumentOutOfRangeException(nameof(quantizer), quantizer, null);
        if (dither is not (PaletteDither.None or PaletteDither.FloydSteinberg or PaletteDither.Ordered))
            throw new ArgumentOutOfRangeException(nameof(dither), dither, null);
        if (rgb.Length != (long)width * height)
            throw new ArgumentException("The pixel span does not hold width times height pixels.", nameof(rgb));

        // The distinct colours in order of first appearance. A slot is the pixel's index while the colours fit.
        var indices = new byte[rgb.Length];
        var slotOf = new Dictionary<uint, int>();
        var colours = new List<uint>();
        var counts = new List<long>();
        for (int y = 0; y < height; y++)
        {
            if (y % CheckRows == 0)
                cancellationToken.ThrowIfCancellationRequested();
            for (int i = y * width; i < (y + 1) * width; i++)
            {
                uint colour = rgb[i] & 0xFF_FF_FF;
                if (!slotOf.TryGetValue(colour, out int slot))
                {
                    slot = colours.Count;
                    slotOf.Add(colour, slot);
                    colours.Add(colour);
                    counts.Add(0);
                }
                counts[slot]++;
                indices[i] = (byte)slot;
            }
        }

        if (colours.Count <= maxColors)
        {
            var exact = new byte[colours.Count * 3];
            for (int c = 0; c < colours.Count; c++)
            {
                exact[c * 3] = (byte)(colours[c] >> 16);
                exact[(c * 3) + 1] = (byte)(colours[c] >> 8);
                exact[(c * 3) + 2] = (byte)colours[c];
            }
            return new PaletteResult(exact, colours.Count, indices, Exact: true);
        }

        var histogram = new GifColorCount[colours.Count];
        for (int c = 0; c < histogram.Length; c++)
            histogram[c] = new GifColorCount(colours[c], counts[c]);
        GifReduction reduction =
            quantizer == PaletteQuantizer.Wu
                ? GifWuQuantizer.Reduce(histogram, maxColors, cancellationToken)
                : GifQuantizer.Reduce(histogram, maxColors, cancellationToken);

        if (dither == PaletteDither.None)
        {
            var entryOf = new byte[colours.Count];
            for (int c = 0; c < entryOf.Length; c++)
                entryOf[c] = (byte)GifQuantizer.Nearest(reduction.Palette, reduction.Count, (int)colours[c]);
            for (int y = 0; y < height; y++)
            {
                if (y % CheckRows == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                for (int i = y * width; i < (y + 1) * width; i++)
                    indices[i] = entryOf[slotOf[rgb[i] & 0xFF_FF_FF]];
            }
        }
        else
        {
            Dither(rgb, width, height, reduction, dither, indices, cancellationToken);
        }
        return new PaletteResult(reduction.Palette, reduction.Count, indices, Exact: false);
    }

    // The GIF mappers skip a pixel that is zero or not drawn, as transparent: every pixel is drawn here and given an
    // opaque top byte, so black is a colour like any other and the transparent index is never written.
    private static void Dither(
        ReadOnlySpan<uint> rgb,
        int width,
        int height,
        GifReduction reduction,
        PaletteDither dither,
        byte[] indices,
        CancellationToken cancellationToken
    )
    {
        uint[] opaque = ArrayPool<uint>.Shared.Rent(rgb.Length);
        bool[] draw = ArrayPool<bool>.Shared.Rent(rgb.Length);
        try
        {
            for (int i = 0; i < rgb.Length; i++)
                opaque[i] = rgb[i] | 0xFF_00_00_00;
            draw.AsSpan(0, rgb.Length).Fill(true);
            ReadOnlySpan<uint> pixels = opaque.AsSpan(0, rgb.Length);
            ReadOnlySpan<bool> drawn = draw.AsSpan(0, rgb.Length);
            if (dither == PaletteDither.FloydSteinberg)
            {
                GifQuantizer.Diffuse(
                    pixels,
                    width,
                    height,
                    drawn,
                    reduction.Palette,
                    reduction.Count,
                    0,
                    indices,
                    cancellationToken
                );
            }
            else
            {
                GifOrderedDither.Map(
                    pixels,
                    width,
                    height,
                    drawn,
                    reduction.Palette,
                    reduction.Count,
                    0,
                    0,
                    0,
                    indices,
                    cancellationToken
                );
            }
        }
        finally
        {
            ArrayPool<uint>.Shared.Return(opaque);
            ArrayPool<bool>.Shared.Return(draw);
        }
    }
}

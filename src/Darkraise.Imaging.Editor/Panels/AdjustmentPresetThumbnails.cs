using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>
/// Preset thumbnails for the Adjustments panel (spec §6.4): a layer thumbnail with one preset's adjustment
/// applied on the CPU, through the same compiled adjustment the engine composites with. No canvas preview
/// and no engine round trip (R9).
/// </summary>
public static class AdjustmentPresetThumbnails
{
    /// <summary>
    /// <paramref name="source"/> with <paramref name="parameters"/> applied. A thumbnail with no content (a
    /// glyph) comes back as it is. <see cref="ThumbnailBitmap.Bgra"/> is straight alpha and the compiled
    /// adjustment works on premultiplied rows, as the compositor feeds it, so each row is premultiplied
    /// first and un-premultiplied after.
    /// </summary>
    public static ThumbnailBitmap Render(ThumbnailBitmap source, AdjustmentParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(parameters);
        if (!source.HasContent || source.Width == 0 || source.Height == 0)
            return source;

        var adjustment = CompiledAdjustment.Compile(parameters, PixelDepth.Unorm8);
        int stride = source.Width * 4;
        var row = new byte[stride];
        var pixels = new byte[stride * source.Height];
        var src = source.Bgra.Span;
        for (int y = 0; y < source.Height; y++)
        {
            Premultiply(src.Slice(y * stride, stride), row);
            var output = pixels.AsSpan(y * stride, stride);
            adjustment.ProcessRow(row, output);
            Unpremultiply(output);
        }
        return new ThumbnailBitmap
        {
            Width = source.Width,
            Height = source.Height,
            Bgra = pixels,
            HasContent = true,
        };
    }

    private static void Premultiply(ReadOnlySpan<byte> straight, Span<byte> premultiplied)
    {
        for (int i = 0; i + 3 < straight.Length; i += 4)
        {
            int a = straight[i + 3];
            premultiplied[i] = (byte)((straight[i] * a + 127) / 255);
            premultiplied[i + 1] = (byte)((straight[i + 1] * a + 127) / 255);
            premultiplied[i + 2] = (byte)((straight[i + 2] * a + 127) / 255);
            premultiplied[i + 3] = (byte)a;
        }
    }

    private static void Unpremultiply(Span<byte> pixels)
    {
        for (int i = 0; i + 3 < pixels.Length; i += 4)
        {
            int a = pixels[i + 3];
            if (a == 255)
                continue;
            if (a == 0)
            {
                pixels[i] = 0;
                pixels[i + 1] = 0;
                pixels[i + 2] = 0;
                continue;
            }
            pixels[i] = (byte)Math.Min(255, (pixels[i] * 255 + a / 2) / a);
            pixels[i + 1] = (byte)Math.Min(255, (pixels[i + 1] * 255 + a / 2) / a);
            pixels[i + 2] = (byte)Math.Min(255, (pixels[i + 2] * 255 + a / 2) / a);
        }
    }
}

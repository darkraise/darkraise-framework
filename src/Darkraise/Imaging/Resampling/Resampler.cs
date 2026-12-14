using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Resampling;

/// <summary>Resizes pixel buffers.</summary>
public static class Resampler
{
    /// <summary>
    /// Resizes <paramref name="source"/>, or the region of it <see cref="ResampleOptions.SourceRegion"/> names, to
    /// <paramref name="size"/>. Each axis is filtered on its own with pixel centres aligned, and taps past an edge read
    /// the edge pixel. Colour is weighted by alpha, so a transparent pixel's colour never reaches its neighbours. When
    /// the size is the source's own, the pixels are copied and no filter runs.
    /// </summary>
    /// <param name="source">The pixels to resize, in a format <see cref="Supports"/> accepts.</param>
    /// <param name="size">The size to resize to, at least 1 by 1.</param>
    /// <param name="options">The filter, linear light and the source region; the defaults when null.</param>
    /// <param name="cancellationToken">Checked once per resized row.</param>
    /// <returns>A new buffer with the source's format, ICC profile and orientation, which the caller disposes.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A side of <paramref name="size"/> is below 1, the filter is not a defined one, or
    /// <see cref="ResampleOptions.SourceRegion"/> is empty or starts before the origin.
    /// </exception>
    /// <exception cref="NotSupportedException">The source's format is not one <see cref="Supports"/> accepts.</exception>
    /// <exception cref="ArgumentException">
    /// Linear light was asked for a format that is neither gray nor RGB, or
    /// <see cref="ResampleOptions.SourceRegion"/> does not lie inside the source.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static PixelBuffer Resize(
        PixelBuffer source,
        SizeI size,
        ResampleOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        options ??= new ResampleOptions();
        CheckArguments(size, options);
        PixelFormat format = source.Format;
        if (!Supports(format))
        {
            throw new NotSupportedException(Refusal(format, new SizeI(source.Width, source.Height), options));
        }

        if (Refusal(format, new SizeI(source.Width, source.Height), options) is { } refusal)
        {
            throw new ArgumentException(refusal, nameof(options));
        }

        using var buffer = new BufferSink();
        using var sink = new ResamplingSink(buffer, size, options, cancellationToken);
        var extent = new RectI(0, 0, source.Width, source.Height);
        sink.Begin(
            new ImageHeader(new SizeI(source.Width, source.Height), format, source.Orientation, source.IccProfile, extent)
        );
        sink.WriteRows(0, 0, source.Height, source.GetPlane(0).Span, source.GetStride(0));
        return buffer.TakeBuffer();
    }

    /// <summary>
    /// Whether pixels of <paramref name="format"/> can be resized: every interleaved gray, RGB, CMYK and Lab format,
    /// at any sample type, channel order and alpha mode. A planar format cannot.
    /// </summary>
    /// <param name="format">The pixel format.</param>
    public static bool Supports(PixelFormat format) => ResamplePixels.Supports(format);

    // What does not depend on the image.
    internal static void CheckArguments(SizeI size, ResampleOptions options)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size.Width, 1, nameof(size));
        ArgumentOutOfRangeException.ThrowIfLessThan(size.Height, 1, nameof(size));
        if (!Enum.IsDefined(options.Filter))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.Filter, "The filter is not a defined one.");
        }

        if (options.SourceRegion is { } region && (region.X < 0 || region.Y < 0 || region.Width < 1 || region.Height < 1))
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                region,
                "The source region is empty or starts before the origin."
            );
        }
    }

    // Why these pixels cannot be resized as asked, or null when they can.
    internal static string? Refusal(PixelFormat format, SizeI source, ResampleOptions options)
    {
        if (!Supports(format))
        {
            return $"No resampling of {format} pixels: only interleaved gray, RGB, CMYK and Lab formats are resized.";
        }

        if (options.LinearLight && !ResamplePixels.HasLinearLight(format))
        {
            return $"No linear light for {format} pixels: the sRGB transfer function describes gray and RGB only.";
        }

        if (source.Width < 1 || source.Height < 1)
        {
            return $"A source of {source.Width} by {source.Height} pixels has nothing to resize.";
        }

        if (
            options.SourceRegion is { } region
            && ((long)region.X + region.Width > source.Width || (long)region.Y + region.Height > source.Height)
        )
        {
            return $"The source region {region} does not lie inside the {source.Width} by {source.Height} source.";
        }

        return null;
    }
}

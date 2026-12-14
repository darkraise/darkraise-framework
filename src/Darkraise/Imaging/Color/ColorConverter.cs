using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Color;

/// <summary>Converts a buffer of pixels to a colour profile.</summary>
public static class ColorConverter
{
    /// <summary>
    /// Converts <paramref name="source"/> to <paramref name="target"/>, reading the source's profile from
    /// <see cref="PixelBuffer.IccProfile"/> as <see cref="ColorConvertingSink"/> does for a decode.
    /// </summary>
    /// <param name="source">The pixels to convert; it is not changed.</param>
    /// <param name="target">The profile to convert to.</param>
    /// <param name="options">The intent, target format and profile handling; the defaults when null.</param>
    /// <param name="cancellationToken">Checked once per band of at most 256 rows.</param>
    /// <returns>
    /// A new buffer, which the caller owns, in the target format with the source's size and orientation, carrying the
    /// target's profile (none for sRGB).
    /// </returns>
    /// <exception cref="NotSupportedException">The source is planar.</exception>
    /// <exception cref="FileFormatException">
    /// What <see cref="ColorConvertingSink.Begin"/> throws for the source's format and profile.
    /// </exception>
    public static PixelBuffer Convert(
        PixelBuffer source,
        ColorProfile target,
        ColorConversionOptions? options = null,
        CancellationToken cancellationToken = default
    ) => Convert(source, target, out _, options, cancellationToken);

    /// <summary>
    /// Converts <paramref name="source"/> to <paramref name="target"/> and reports what was done with the source's
    /// profile.
    /// </summary>
    /// <param name="source">The pixels to convert; it is not changed.</param>
    /// <param name="target">The profile to convert to.</param>
    /// <param name="outcome">What the conversion did with the source's profile.</param>
    /// <param name="options">The intent, target format and profile handling; the defaults when null.</param>
    /// <param name="cancellationToken">Checked once per band of at most 256 rows.</param>
    /// <returns>
    /// A new buffer, which the caller owns, in the target format with the source's size and orientation, carrying the
    /// target's profile (none for sRGB).
    /// </returns>
    /// <exception cref="NotSupportedException">The source is planar.</exception>
    /// <exception cref="FileFormatException">
    /// What <see cref="ColorConvertingSink.Begin"/> throws for the source's format and profile.
    /// </exception>
    public static PixelBuffer Convert(
        PixelBuffer source,
        ColorProfile target,
        out ColorConversionOutcome outcome,
        ColorConversionOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        PixelFormat format = source.Format;
        if (format.Layout != Pixels.PixelLayout.Interleaved)
            throw new NotSupportedException($"A {format} buffer is planar and cannot be colour converted.");
        cancellationToken.ThrowIfCancellationRequested();

        using var buffer = new BufferSink();
        var sink = new ColorConvertingSink(buffer, target, options, cancellationToken);
        var size = new SizeI(source.Width, source.Height);
        sink.Begin(
            new ImageHeader(size, format, source.Orientation, source.IccProfile, new RectI(0, 0, size.Width, size.Height))
        );
        sink.WriteRows(0, 0, size.Height, source.GetPlane(0).Span, source.GetStride(0));
        outcome = sink.Outcome;
        return buffer.TakeBuffer();
    }
}

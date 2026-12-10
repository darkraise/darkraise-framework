using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Svg;

/// <summary>
/// Draws SVG documents into pixels. The engine has no SVG renderer of its own: a host supplies one, such as the
/// Direct2D rasteriser of <c>Darkraise.Win32UI.Imaging</c>. Implementations are safe to call concurrently.
/// </summary>
public interface ISvgRasterizer
{
    /// <summary>
    /// The local names of the SVG elements this rasteriser draws, or ignores without loss (<c>title</c>,
    /// <c>desc</c>, <c>metadata</c>). A document holding any other element may be drawn incompletely.
    /// </summary>
    IReadOnlySet<string> SupportedElements { get; }

    /// <summary>
    /// Draws <paramref name="request"/>'s region of the document into a buffer of its size in
    /// <see cref="SvgDocument.PixelFormat"/>, transparent where the document draws nothing.
    /// </summary>
    /// <param name="document">The document's bytes.</param>
    /// <param name="info">What <see cref="SvgDocument.Read"/> found in those bytes.</param>
    /// <param name="request">The region and the pixel size, checked by <see cref="SvgRasterRequest.Validate"/>.</param>
    /// <param name="cancellationToken">Cancels the render.</param>
    /// <returns>The pixels, which the caller owns.</returns>
    /// <exception cref="FileFormatException">The rasteriser cannot read the document.</exception>
    PixelBuffer Rasterize(
        ReadOnlyMemory<byte> document,
        SvgDocumentInfo info,
        SvgRasterRequest request,
        CancellationToken cancellationToken = default
    );
}

/// <summary>Which part of a document to draw, and into how many pixels.</summary>
/// <param name="Region">The part of the document, in its intrinsic pixels (<see cref="SvgDocumentInfo.Width"/> by
/// <see cref="SvgDocumentInfo.Height"/>); it may reach past the document's edges.</param>
/// <param name="Width">The width of the result in pixels.</param>
/// <param name="Height">The height of the result in pixels.</param>
public readonly record struct SvgRasterRequest(RectD Region, int Width, int Height)
{
    /// <summary>The longest side a request may have: 16,384 pixels.</summary>
    public const int MaxSide = 16_384;

    /// <summary>The most pixels a request may have: 8,192 x 8,192 (256 MB).</summary>
    public const long MaxPixels = 8_192L * 8_192;

    /// <summary>A request that draws the whole document scaled to fit <paramref name="maxDimension"/>, never enlarged.</summary>
    public static SvgRasterRequest Whole(SvgDocumentInfo info, int maxDimension)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDimension);
        double scale = Math.Min(1d, maxDimension / Math.Max(info.Width, info.Height));
        int width = Math.Clamp((int)Math.Round(info.Width * scale), 1, maxDimension);
        int height = Math.Clamp((int)Math.Round(info.Height * scale), 1, maxDimension);
        return new SvgRasterRequest(new RectD(0, 0, info.Width, info.Height), width, height);
    }

    /// <summary>Throws when the request has no area or passes <see cref="MaxSide"/> or <see cref="MaxPixels"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The request is empty or too large.</exception>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Width, nameof(Width));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Height, nameof(Height));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Width, MaxSide, nameof(Width));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Height, MaxSide, nameof(Height));
        ArgumentOutOfRangeException.ThrowIfGreaterThan((long)Width * Height, MaxPixels, nameof(Width));
        bool finite =
            double.IsFinite(Region.X)
            && double.IsFinite(Region.Y)
            && double.IsFinite(Region.Width)
            && double.IsFinite(Region.Height);
        if (!finite || Region.Width <= 0 || Region.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(Region), Region, "The region has no area.");
    }
}

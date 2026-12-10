using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Resampling;

/// <summary>How an image is resized.</summary>
public sealed record ResampleOptions
{
    /// <summary>Creates the default options, changed with an object initializer.</summary>
    public ResampleOptions() { }

    /// <summary>The reconstruction filter. The default is <see cref="ResampleFilter.Lanczos3"/>.</summary>
    public ResampleFilter Filter { get; init; } = ResampleFilter.Lanczos3;

    /// <summary>
    /// Whether colour is filtered in linear light. The default is false: the stored values are filtered as they are.
    /// When true, each colour channel, never alpha, goes through the inverse sRGB transfer function before the filter
    /// and back through it afterwards, so the pixels are assumed to be sRGB-encoded whatever profile the image
    /// carries. For a premultiplied format the stored, premultiplied values are the ones decoded. Formats that are
    /// not gray or RGB (CMYK, Lab) are refused when this is true.
    /// </summary>
    public bool LinearLight { get; init; }

    /// <summary>
    /// The rectangle of the source that is resized, counted in pixels from the top left corner of the pixels given: a
    /// buffer's, or the rows a <see cref="ResamplingSink"/> receives. Null, the default, takes the whole source. Taps
    /// that fall outside the rectangle read its nearest edge pixel, never a pixel outside it.
    /// </summary>
    public RectI? SourceRegion { get; init; }
}

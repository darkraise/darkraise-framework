using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Pixels;

/// <summary>Colour model of a pixel format: which channels a pixel carries, before alpha.</summary>
public enum ColorModel
{
    /// <summary>One luminance channel.</summary>
    Gray,

    /// <summary>Red, green and blue, in the format's <see cref="ChannelOrder"/>.</summary>
    Rgb,

    /// <summary>Cyan, magenta, yellow and black, in that order.</summary>
    Cmyk,

    /// <summary>Luma and two chroma channels (Y, Cb, Cr), in that order.</summary>
    YCbCr,

    /// <summary>CIE L*a*b* (L, a, b), in that order.</summary>
    Lab,
}

/// <summary>Storage type of one sample.</summary>
public enum SampleType
{
    /// <summary>Unsigned 8-bit integer, 0-255.</summary>
    UInt8,

    /// <summary>Unsigned 16-bit integer over the full 0-65535 range, host byte order.</summary>
    UInt16,

    /// <summary>IEEE 754 half-precision float, host byte order.</summary>
    Float16,

    /// <summary>IEEE 754 single-precision float, host byte order.</summary>
    Float32,
}

/// <summary>Whether a pixel carries alpha and how the colour channels relate to it.</summary>
public enum AlphaMode
{
    /// <summary>No alpha channel.</summary>
    None,

    /// <summary>Alpha channel with colour values independent of it.</summary>
    Straight,

    /// <summary>Alpha channel with colour values already multiplied by it.</summary>
    Premultiplied,
}

/// <summary>Order of the colour channels of an <see cref="ColorModel.Rgb"/> format.</summary>
public enum ChannelOrder
{
    /// <summary>The model's one fixed order; every model except <see cref="ColorModel.Rgb"/>.</summary>
    None,

    /// <summary>Red, green, blue.</summary>
    Rgb,

    /// <summary>Blue, green, red.</summary>
    Bgr,
}

/// <summary>Whether a pixel's channels are stored together or one plane per channel.</summary>
public enum PixelLayout
{
    /// <summary>All channels of a pixel are adjacent in one plane.</summary>
    Interleaved,

    /// <summary>One plane per channel.</summary>
    Planar,
}

/// <summary>
/// Describes how pixels are laid out in memory: colour model, sample type, alpha, channel order and planes.
/// The constructor refuses combinations that mean nothing.
/// </summary>
public readonly record struct PixelFormat
{
    /// <summary>8-bit gray.</summary>
    public static readonly PixelFormat Gray8 = new(ColorModel.Gray, SampleType.UInt8);

    /// <summary>16-bit gray.</summary>
    public static readonly PixelFormat Gray16 = new(ColorModel.Gray, SampleType.UInt16);

    /// <summary>8-bit gray with straight alpha last.</summary>
    public static readonly PixelFormat GrayAlpha8 = new(ColorModel.Gray, SampleType.UInt8, AlphaMode.Straight);

    /// <summary>16-bit gray with straight alpha last.</summary>
    public static readonly PixelFormat GrayAlpha16 = new(ColorModel.Gray, SampleType.UInt16, AlphaMode.Straight);

    /// <summary>8-bit red, green, blue.</summary>
    public static readonly PixelFormat Rgb8 = new(ColorModel.Rgb, SampleType.UInt8, channelOrder: ChannelOrder.Rgb);

    /// <summary>16-bit red, green, blue.</summary>
    public static readonly PixelFormat Rgb16 = new(ColorModel.Rgb, SampleType.UInt16, channelOrder: ChannelOrder.Rgb);

    /// <summary>8-bit red, green, blue, straight alpha.</summary>
    public static readonly PixelFormat Rgba8 = new(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Straight, ChannelOrder.Rgb);

    /// <summary>16-bit red, green, blue, straight alpha.</summary>
    public static readonly PixelFormat Rgba16 = new(ColorModel.Rgb, SampleType.UInt16, AlphaMode.Straight, ChannelOrder.Rgb);

    /// <summary>8-bit blue, green, red, straight alpha.</summary>
    public static readonly PixelFormat Bgra8 = new(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Straight, ChannelOrder.Bgr);

    /// <summary>16-bit blue, green, red, straight alpha.</summary>
    public static readonly PixelFormat Bgra16 = new(ColorModel.Rgb, SampleType.UInt16, AlphaMode.Straight, ChannelOrder.Bgr);

    /// <summary>Half-float red, green, blue, straight alpha.</summary>
    public static readonly PixelFormat RgbaHalf = new(ColorModel.Rgb, SampleType.Float16, AlphaMode.Straight, ChannelOrder.Rgb);

    /// <summary>Single-float red, green, blue, straight alpha.</summary>
    public static readonly PixelFormat RgbaFloat = new(ColorModel.Rgb, SampleType.Float32, AlphaMode.Straight, ChannelOrder.Rgb);

    /// <summary>8-bit cyan, magenta, yellow, black, not inverted.</summary>
    public static readonly PixelFormat Cmyk8 = new(ColorModel.Cmyk, SampleType.UInt8);

    /// <summary>16-bit cyan, magenta, yellow, black, not inverted.</summary>
    public static readonly PixelFormat Cmyk16 = new(ColorModel.Cmyk, SampleType.UInt16);

    /// <summary>8-bit planar Y, Cb, Cr with full-resolution chroma.</summary>
    public static readonly PixelFormat YCbCr444Planar8 = Planar(ChromaSubsampling.Y444);

    /// <summary>8-bit planar Y, Cb, Cr with chroma halved horizontally.</summary>
    public static readonly PixelFormat YCbCr422Planar8 = Planar(ChromaSubsampling.Y422);

    /// <summary>8-bit planar Y, Cb, Cr with chroma halved in both directions.</summary>
    public static readonly PixelFormat YCbCr420Planar8 = Planar(ChromaSubsampling.Y420);

    private static readonly (PixelFormat Format, string Name)[] WellKnown =
    [
        (Gray8, nameof(Gray8)),
        (Gray16, nameof(Gray16)),
        (GrayAlpha8, nameof(GrayAlpha8)),
        (GrayAlpha16, nameof(GrayAlpha16)),
        (Rgb8, nameof(Rgb8)),
        (Rgb16, nameof(Rgb16)),
        (Rgba8, nameof(Rgba8)),
        (Rgba16, nameof(Rgba16)),
        (Bgra8, nameof(Bgra8)),
        (Bgra16, nameof(Bgra16)),
        (RgbaHalf, nameof(RgbaHalf)),
        (RgbaFloat, nameof(RgbaFloat)),
        (Cmyk8, nameof(Cmyk8)),
        (Cmyk16, nameof(Cmyk16)),
        (YCbCr444Planar8, nameof(YCbCr444Planar8)),
        (YCbCr422Planar8, nameof(YCbCr422Planar8)),
        (YCbCr420Planar8, nameof(YCbCr420Planar8)),
    ];

    /// <summary>Creates a format, refusing combinations that mean nothing with <see cref="ArgumentException"/>.</summary>
    /// <param name="colorModel">The colour channels a pixel carries.</param>
    /// <param name="sampleType">The storage type of every sample.</param>
    /// <param name="alphaMode">Whether a pixel carries alpha, and how.</param>
    /// <param name="channelOrder">The colour channel order; required for <see cref="ColorModel.Rgb"/>, refused otherwise.</param>
    /// <param name="alphaFirst">Alpha precedes the colour channels; only for <see cref="ColorModel.Rgb"/> with alpha.</param>
    /// <param name="layout">Interleaved, or planar (planar <see cref="ColorModel.YCbCr"/> only).</param>
    /// <param name="subsampling">The chroma subsampling; required for planar <see cref="ColorModel.YCbCr"/>, refused otherwise.</param>
    /// <param name="inverted">Adobe-style inverted stored values; only for <see cref="ColorModel.Cmyk"/>.</param>
    public PixelFormat(
        ColorModel colorModel,
        SampleType sampleType,
        AlphaMode alphaMode = AlphaMode.None,
        ChannelOrder channelOrder = ChannelOrder.None,
        bool alphaFirst = false,
        PixelLayout layout = PixelLayout.Interleaved,
        ChromaSubsampling? subsampling = null,
        bool inverted = false
    )
    {
        if (colorModel == ColorModel.Rgb && channelOrder == ChannelOrder.None)
        {
            throw new ArgumentException("An Rgb format needs a channel order (Rgb or Bgr).", nameof(channelOrder));
        }

        if (colorModel != ColorModel.Rgb && channelOrder != ChannelOrder.None)
        {
            throw new ArgumentException($"A {colorModel} format has one fixed channel order.", nameof(channelOrder));
        }

        if (alphaFirst && alphaMode == AlphaMode.None)
        {
            throw new ArgumentException("Alpha first needs an alpha channel.", nameof(alphaFirst));
        }

        if (alphaFirst && colorModel != ColorModel.Rgb)
        {
            throw new ArgumentException($"A {colorModel} format stores alpha last.", nameof(alphaFirst));
        }

        if (subsampling is not null && colorModel != ColorModel.YCbCr)
        {
            throw new ArgumentException($"Chroma subsampling has no meaning for {colorModel}.", nameof(subsampling));
        }

        if (subsampling is not null && layout == PixelLayout.Interleaved)
        {
            throw new ArgumentException("Chroma subsampling needs a planar layout.", nameof(subsampling));
        }

        if (layout == PixelLayout.Planar && colorModel != ColorModel.YCbCr)
        {
            throw new ArgumentException($"A planar layout is supported only for YCbCr, not {colorModel}.", nameof(layout));
        }

        if (layout == PixelLayout.Planar && subsampling is null)
        {
            throw new ArgumentException("A planar YCbCr format needs a chroma subsampling.", nameof(subsampling));
        }

        if (layout == PixelLayout.Planar && alphaMode != AlphaMode.None)
        {
            throw new ArgumentException("Alpha on a planar YCbCr format is not supported.", nameof(alphaMode));
        }

        if (inverted && colorModel != ColorModel.Cmyk)
        {
            throw new ArgumentException($"Inverted values have no meaning for {colorModel}.", nameof(inverted));
        }

        ColorModel = colorModel;
        SampleType = sampleType;
        AlphaMode = alphaMode;
        ChannelOrder = channelOrder;
        AlphaFirst = alphaFirst;
        Layout = layout;
        Subsampling = subsampling;
        Inverted = inverted;
    }

    /// <summary>The colour channels a pixel carries, before alpha.</summary>
    public ColorModel ColorModel { get; }

    /// <summary>The storage type of every sample.</summary>
    public SampleType SampleType { get; }

    /// <summary>Whether a pixel carries alpha, and how.</summary>
    public AlphaMode AlphaMode { get; }

    /// <summary>The colour channel order of an Rgb format; <see cref="ChannelOrder.None"/> for every other model.</summary>
    public ChannelOrder ChannelOrder { get; }

    /// <summary>Whether alpha precedes the colour channels.</summary>
    public bool AlphaFirst { get; }

    /// <summary>Interleaved, or planar.</summary>
    public PixelLayout Layout { get; }

    /// <summary>The chroma subsampling of a planar YCbCr format; null otherwise.</summary>
    public ChromaSubsampling? Subsampling { get; }

    /// <summary>Whether CMYK values are stored inverted, Adobe-style.</summary>
    public bool Inverted { get; }

    /// <summary>The number of channels a pixel carries, alpha included.</summary>
    public int ChannelCount =>
        ColorModel switch
        {
            ColorModel.Gray => 1,
            ColorModel.Cmyk => 4,
            _ => 3,
        } + (AlphaMode == AlphaMode.None ? 0 : 1);

    /// <summary>The number of planes: one per channel for a planar format, else one.</summary>
    public int PlaneCount => Layout == PixelLayout.Planar ? ChannelCount : 1;

    private int SampleBytes =>
        SampleType switch
        {
            SampleType.UInt8 => 1,
            SampleType.Float32 => 4,
            _ => 2,
        };

    /// <summary>The size of a plane of an image of the given size; chroma planes round up on odd sizes.</summary>
    /// <param name="plane">The plane index.</param>
    /// <param name="width">The image width in pixels.</param>
    /// <param name="height">The image height in pixels.</param>
    public SizeI PlaneSize(int plane, int width, int height)
    {
        CheckPlane(plane);
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        if (plane == 0)
        {
            return new SizeI(width, height);
        }

        return Subsampling switch
        {
            ChromaSubsampling.Y422 => new SizeI(HalfUp(width), height),
            ChromaSubsampling.Y420 => new SizeI(HalfUp(width), HalfUp(height)),
            _ => new SizeI(width, height),
        };
    }

    /// <summary>The bytes one pixel occupies in the given plane.</summary>
    /// <param name="plane">The plane index.</param>
    public int BytesPerPixel(int plane)
    {
        CheckPlane(plane);
        return Layout == PixelLayout.Planar ? SampleBytes : ChannelCount * SampleBytes;
    }

    /// <summary>The smallest row stride, in bytes, of the given plane for an image of the given width.</summary>
    /// <param name="plane">The plane index.</param>
    /// <param name="width">The image width in pixels.</param>
    public int MinStride(int plane, int width) => checked(PlaneSize(plane, width, 0).Width * BytesPerPixel(plane));

    /// <summary>The well-known name (for example <c>Rgba8</c>) for a well-known format, else a description.</summary>
    public override string ToString()
    {
        foreach ((PixelFormat format, string name) in WellKnown)
        {
            if (format == this)
            {
                return name;
            }
        }

        string text = $"{ColorModel}/{SampleType}/{AlphaMode}";
        if (ChannelOrder != ChannelOrder.None)
        {
            text += $"/{ChannelOrder}";
        }

        if (AlphaFirst)
        {
            text += "/AlphaFirst";
        }

        if (Layout == PixelLayout.Planar)
        {
            text += $"/Planar/{Subsampling}";
        }

        if (Inverted)
        {
            text += "/Inverted";
        }

        return text;
    }

    private static PixelFormat Planar(ChromaSubsampling subsampling) =>
        new(ColorModel.YCbCr, SampleType.UInt8, layout: PixelLayout.Planar, subsampling: subsampling);

    private static int HalfUp(int value) => (value / 2) + (value & 1);

    private void CheckPlane(int plane)
    {
        if ((uint)plane >= (uint)PlaneCount)
        {
            throw new ArgumentOutOfRangeException(nameof(plane), plane, $"{this} has {PlaneCount} plane(s).");
        }
    }
}

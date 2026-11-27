using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Pixels;

public sealed class PixelFormatTests
{
    private const int Width = 5;
    private const int Height = 3;

    private static readonly Dictionary<string, PixelFormat> WellKnown = new()
    {
        ["Gray8"] = PixelFormat.Gray8,
        ["Gray16"] = PixelFormat.Gray16,
        ["GrayAlpha8"] = PixelFormat.GrayAlpha8,
        ["GrayAlpha16"] = PixelFormat.GrayAlpha16,
        ["Rgb8"] = PixelFormat.Rgb8,
        ["Rgb16"] = PixelFormat.Rgb16,
        ["Rgba8"] = PixelFormat.Rgba8,
        ["Rgba16"] = PixelFormat.Rgba16,
        ["Bgra8"] = PixelFormat.Bgra8,
        ["Bgra16"] = PixelFormat.Bgra16,
        ["RgbaHalf"] = PixelFormat.RgbaHalf,
        ["RgbaFloat"] = PixelFormat.RgbaFloat,
        ["Cmyk8"] = PixelFormat.Cmyk8,
        ["Cmyk16"] = PixelFormat.Cmyk16,
        ["YCbCr444Planar8"] = PixelFormat.YCbCr444Planar8,
        ["YCbCr422Planar8"] = PixelFormat.YCbCr422Planar8,
        ["YCbCr420Planar8"] = PixelFormat.YCbCr420Planar8,
    };

    // Chroma columns are 0 for single-plane formats.
    [Theory]
    [InlineData("Gray8", 1, 1, 1, 5, 0, 0, 0, 0)]
    [InlineData("Gray16", 1, 1, 2, 10, 0, 0, 0, 0)]
    [InlineData("GrayAlpha8", 2, 1, 2, 10, 0, 0, 0, 0)]
    [InlineData("GrayAlpha16", 2, 1, 4, 20, 0, 0, 0, 0)]
    [InlineData("Rgb8", 3, 1, 3, 15, 0, 0, 0, 0)]
    [InlineData("Rgb16", 3, 1, 6, 30, 0, 0, 0, 0)]
    [InlineData("Rgba8", 4, 1, 4, 20, 0, 0, 0, 0)]
    [InlineData("Rgba16", 4, 1, 8, 40, 0, 0, 0, 0)]
    [InlineData("Bgra8", 4, 1, 4, 20, 0, 0, 0, 0)]
    [InlineData("Bgra16", 4, 1, 8, 40, 0, 0, 0, 0)]
    [InlineData("RgbaHalf", 4, 1, 8, 40, 0, 0, 0, 0)]
    [InlineData("RgbaFloat", 4, 1, 16, 80, 0, 0, 0, 0)]
    [InlineData("Cmyk8", 4, 1, 4, 20, 0, 0, 0, 0)]
    [InlineData("Cmyk16", 4, 1, 8, 40, 0, 0, 0, 0)]
    [InlineData("YCbCr444Planar8", 3, 3, 1, 5, 5, 3, 1, 5)]
    [InlineData("YCbCr422Planar8", 3, 3, 1, 5, 3, 3, 1, 3)]
    [InlineData("YCbCr420Planar8", 3, 3, 1, 5, 3, 2, 1, 3)]
    public void WellKnownFormats_ReportTheirGeometry(
        string name,
        int channels,
        int planes,
        int bytesPerPixel,
        int stride,
        int chromaWidth,
        int chromaHeight,
        int chromaBytesPerPixel,
        int chromaStride
    )
    {
        PixelFormat format = WellKnown[name];

        Assert.Equal(channels, format.ChannelCount);
        Assert.Equal(planes, format.PlaneCount);
        Assert.Equal(new SizeI(Width, Height), format.PlaneSize(0, Width, Height));
        Assert.Equal(bytesPerPixel, format.BytesPerPixel(0));
        Assert.Equal(stride, format.MinStride(0, Width));
        for (int plane = 1; plane < planes; plane++)
        {
            Assert.Equal(new SizeI(chromaWidth, chromaHeight), format.PlaneSize(plane, Width, Height));
            Assert.Equal(chromaBytesPerPixel, format.BytesPerPixel(plane));
            Assert.Equal(chromaStride, format.MinStride(plane, Width));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => format.PlaneSize(planes, Width, Height));
        Assert.Throws<ArgumentOutOfRangeException>(() => format.BytesPerPixel(-1));
    }

    [Theory]
    // A channel order on gray.
    [InlineData(ColorModel.Gray, AlphaMode.None, ChannelOrder.Rgb, false, PixelLayout.Interleaved, null, false)]
    // No channel order on Rgb.
    [InlineData(ColorModel.Rgb, AlphaMode.None, ChannelOrder.None, false, PixelLayout.Interleaved, null, false)]
    // Alpha first without alpha.
    [InlineData(ColorModel.Rgb, AlphaMode.None, ChannelOrder.Rgb, true, PixelLayout.Interleaved, null, false)]
    // Alpha first on gray.
    [InlineData(ColorModel.Gray, AlphaMode.Straight, ChannelOrder.None, true, PixelLayout.Interleaved, null, false)]
    // Subsampling on an interleaved layout.
    [InlineData(
        ColorModel.YCbCr,
        AlphaMode.None,
        ChannelOrder.None,
        false,
        PixelLayout.Interleaved,
        ChromaSubsampling.Y420,
        false
    )]
    // Planar YCbCr without subsampling.
    [InlineData(ColorModel.YCbCr, AlphaMode.None, ChannelOrder.None, false, PixelLayout.Planar, null, false)]
    // Subsampling on a model other than YCbCr.
    [InlineData(ColorModel.Cmyk, AlphaMode.None, ChannelOrder.None, false, PixelLayout.Planar, ChromaSubsampling.Y444, false)]
    // Alpha on planar YCbCr.
    [InlineData(
        ColorModel.YCbCr,
        AlphaMode.Straight,
        ChannelOrder.None,
        false,
        PixelLayout.Planar,
        ChromaSubsampling.Y420,
        false
    )]
    // Inverted on a model other than CMYK.
    [InlineData(ColorModel.Rgb, AlphaMode.None, ChannelOrder.Rgb, false, PixelLayout.Interleaved, null, true)]
    public void MeaninglessCombinations_Throw(
        ColorModel model,
        AlphaMode alpha,
        ChannelOrder order,
        bool alphaFirst,
        PixelLayout layout,
        ChromaSubsampling? subsampling,
        bool inverted
    )
    {
        Assert.Throws<ArgumentException>(() =>
            new PixelFormat(model, SampleType.UInt8, alpha, order, alphaFirst, layout, subsampling, inverted)
        );
    }

    [Fact]
    public void MeaningfulCombinations_AreAccepted()
    {
        var argb = new PixelFormat(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Premultiplied, ChannelOrder.Bgr, alphaFirst: true);
        var adobeCmyk = new PixelFormat(ColorModel.Cmyk, SampleType.UInt8, inverted: true);
        var lab = new PixelFormat(ColorModel.Lab, SampleType.Float32, AlphaMode.Straight);

        Assert.True(argb.AlphaFirst);
        Assert.True(adobeCmyk.Inverted);
        Assert.Equal(4, lab.ChannelCount);
        Assert.Equal(16, lab.BytesPerPixel(0));
    }

    [Fact]
    public void ToString_NamesAWellKnownFormat()
    {
        Assert.Equal("Bgra16", PixelFormat.Bgra16.ToString());
        Assert.Equal(PixelFormat.Bgra8, new PixelFormat(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Straight, ChannelOrder.Bgr));
        Assert.Equal("Bgra8", new PixelFormat(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Straight, ChannelOrder.Bgr).ToString());
        foreach ((string name, PixelFormat format) in WellKnown)
        {
            Assert.Equal(name, format.ToString());
        }

        string lab = new PixelFormat(ColorModel.Lab, SampleType.Float32).ToString();
        Assert.False(WellKnown.ContainsKey(lab));
        Assert.Contains("Lab", lab, StringComparison.Ordinal);
    }

    [Fact]
    public void ChromaSubsampling_KeepsItsJsonNames()
    {
        string[] expected = ["Y420", "Y422", "Y444"];
        Assert.Equal(expected, Enum.GetNames<ChromaSubsampling>());
    }
}

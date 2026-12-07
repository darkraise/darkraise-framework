using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Gif;

public sealed class GifEncoderOptionsTests
{
    [Fact]
    public void Defaults()
    {
        var options = new GifEncoderOptions();

        Assert.Equal(PaletteQuantizer.MedianCut, options.Quantizer);
        Assert.Equal(PaletteDither.None, options.Dither);
        Assert.Equal(256, options.MaxColors);
        Assert.Equal(0, options.LoopCount);
        Assert.Equal(GifPaletteMode.Local, options.Palette);
    }

    public static TheoryData<string> OutOfRange() =>
        ["MaxColors 1", "MaxColors 257", "LoopCount -1", "LoopCount 65537", "Quantizer 2", "Dither 3", "Palette 2"];

    [Theory]
    [MemberData(nameof(OutOfRange))]
    public void Out_of_range_values_throw(string value)
    {
        Func<GifEncoderOptions> create = value switch
        {
            "MaxColors 1" => () => new GifEncoderOptions { MaxColors = 1 },
            "MaxColors 257" => () => new GifEncoderOptions { MaxColors = 257 },
            "LoopCount -1" => () => new GifEncoderOptions { LoopCount = -1 },
            "LoopCount 65537" => () => new GifEncoderOptions { LoopCount = 65_537 },
            "Quantizer 2" => () => new GifEncoderOptions { Quantizer = (PaletteQuantizer)2 },
            "Dither 3" => () => new GifEncoderOptions { Dither = (PaletteDither)3 },
            _ => () => new GifEncoderOptions { Palette = (GifPaletteMode)2 },
        };

        Assert.Throws<ArgumentOutOfRangeException>(() => create());
    }

    [Fact]
    public void Boundary_values_are_kept()
    {
        var low = new GifEncoderOptions { MaxColors = 2, LoopCount = 0 };
        var high = new GifEncoderOptions
        {
            MaxColors = 256,
            LoopCount = 65_536,
            Quantizer = PaletteQuantizer.Wu,
            Dither = PaletteDither.Ordered,
            Palette = GifPaletteMode.Global,
        };

        Assert.Equal((2, 0), (low.MaxColors, low.LoopCount));
        Assert.Equal(
            (256, 65_536, PaletteQuantizer.Wu, PaletteDither.Ordered, GifPaletteMode.Global),
            (high.MaxColors, high.LoopCount, high.Quantizer, high.Dither, high.Palette)
        );
    }
}

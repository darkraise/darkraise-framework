using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Psd;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// Asserts against the real corpus file rather than a synthesised one: a fixture we wrote would only
// prove the parser reads what we wrote. Expected values were established by decoding the file's
// bytes independently before any of this code existed.
public sealed class PsdReaderTests
{
    private static byte[] Corpus()
    {
        string path = Path.Combine(
            AppContext.BaseDirectory,
            "assets/verification/corpus/psd/layered-adjustment-rgb8.psd"
        );
        if (!File.Exists(path))
        {
            // Walk up to the repo root when the corpus is not copied beside the test binary.
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "assets")))
            {
                dir = dir.Parent;
            }
            path = Path.Combine(
                dir!.FullName,
                "assets/verification/corpus/psd/layered-adjustment-rgb8.psd"
            );
        }
        return File.ReadAllBytes(path);
    }

    [Fact]
    public void ReadStructure_ReportsTheHeader()
    {
        var psd = PsdReader.ReadStructure(Corpus());

        Assert.Equal(new SizeI(876, 434), psd.Size);
        Assert.Equal(4, psd.Channels);
        Assert.Equal(8, psd.Depth);
        Assert.Equal(PsdColorMode.Rgb, psd.ColorMode);
        Assert.True(psd.FirstAlphaIsTransparency); // the file's layer count is negative
    }

    [Fact]
    public void ReadStructure_ReadsBothLayersInFileOrder()
    {
        var psd = PsdReader.ReadStructure(Corpus());

        Assert.Equal(2, psd.Layers.Length);
        Assert.Equal("Layer 1", psd.Layers[0].Name);
        Assert.Equal("Hue/Saturation 1", psd.Layers[1].Name);
    }

    [Fact]
    public void ReadStructure_ReadsTheRasterLayersOffsetBounds()
    {
        // Bounds smaller than the canvas are the point: a layer at the origin filling the document
        // would hide an offset bug entirely.
        var layer = PsdReader.ReadStructure(Corpus()).Layers[0];

        Assert.Equal(new RectI(91, 62, 785 - 91, 372 - 62), layer.Bounds);
        Assert.False(layer.IsZeroArea);
        Assert.False(layer.HasUserMask);
        Assert.Equal(BlendMode.Normal, layer.Blend);
        Assert.True(layer.BlendRecognized);
        Assert.Equal(255, layer.Opacity);
        Assert.False(layer.Clipping);
    }

    [Fact]
    public void ReadStructure_MarksTheAdjustmentLayerAsZeroAreaWithAUserMask()
    {
        // This is what the tier-2 degradation path keys off: no pixels of its own, plus a mask.
        var layer = PsdReader.ReadStructure(Corpus()).Layers[1];

        Assert.True(layer.IsZeroArea);
        Assert.True(layer.HasUserMask);
        Assert.Contains(layer.Channels, c => c.Id == -2);
    }

    [Fact]
    public void ReadStructure_RejectsANonPsd()
    {
        Assert.Throws<MalformedFileException>(() => PsdReader.ReadStructure(new byte[64]));
    }

    [Fact]
    public void ReadStructure_RejectsPsb()
    {
        // Version 2 is PSB, whose section lengths are 64-bit. Parsing it as PSD would misread every
        // offset and produce plausible nonsense instead of failing.
        byte[] psb = [.. "8BPS"u8, 0x00, 0x02, .. new byte[32]];

        Assert.Throws<UnsupportedFormatException>(() => PsdReader.ReadStructure(psb));
    }

    [Theory]
    [InlineData("norm", BlendMode.Normal)]
    [InlineData("mul ", BlendMode.Multiply)]
    [InlineData("scrn", BlendMode.Screen)]
    [InlineData("lum ", BlendMode.Luminosity)]
    [InlineData("pass", BlendMode.PassThrough)]
    public void BlendKeys_MapToTheEngineModes(string key, BlendMode expected)
    {
        Assert.True(
            PsdBlendKeyTable.TryMap(System.Text.Encoding.ASCII.GetBytes(key), out var mode)
        );
        Assert.Equal(expected, mode);
    }

    [Fact]
    public void AnUnknownBlendKey_IsReportedRatherThanCoercedSilently()
    {
        // A blend the engine cannot honour must be visible to the caller so it can warn. Silently
        // substituting Normal changes how the image looks with nothing to show for it.
        Assert.False(PsdBlendKeyTable.TryMap("zzzz"u8, out _));
    }
}

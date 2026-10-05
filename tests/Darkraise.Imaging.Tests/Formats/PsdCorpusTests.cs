using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Psd;
using Darkraise.Imaging;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// Runs the structure parser across every corpus PSD. Each file was chosen for a feature the others
// lack, so this doubles as the regression net for the whole PSD surface.
public sealed class PsdCorpusTests
{
    private static string CorpusDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "assets")))
        {
            dir = dir.Parent;
        }
        return Path.Combine(dir!.FullName, "assets/verification/corpus/psd");
    }

    private static PsdStructure Read(string name) =>
        PsdReader.ReadStructure(File.ReadAllBytes(Path.Combine(CorpusDir(), name)));

    [Theory]
    [InlineData("layered-adjustment-rgb8.psd")]
    [InlineData("smartobject-rgb8-2500.psd")]
    [InlineData("groups-adjustments-text-rgb8.psd")]
    [InlineData("blendmodes-rgb8.psd")]
    [InlineData("clipping-effects-rgb8.psd")]
    [InlineData("cmyk8-vectormask.psd")]
    [InlineData("rgb16-vectormask.psd")]
    [InlineData("lab8.psd")]
    [InlineData("indexed8-palette.psd")]
    [InlineData("duotone8-inkcurves.psd")]
    [InlineData("gray32-lr32.psd")]
    public void EveryCorpusFile_ParsesWithoutThrowing(string name)
    {
        var psd = Read(name);

        Assert.True(psd.Size.Width > 0 && psd.Size.Height > 0);
    }

    [Fact]
    public void GroupFoldersAndDividersAreDistinguishedFromLayers()
    {
        // Counts come from an independent decode: 3 folders and 3 end dividers among 34 records.
        // A divider is NOT a layer -- it carries the literal name "</Layer group>" and emitting it
        // as one is the classic PSD import bug. It is only visible in a file that has groups.
        var psd = Read("groups-adjustments-text-rgb8.psd");

        Assert.Equal(34, psd.Layers.Length);
        Assert.Equal(3, psd.Layers.Count(l => l.IsGroupStart));
        Assert.Equal(3, psd.Layers.Count(l => l.Section == PsdSectionKind.Divider));
        Assert.All(
            psd.Layers.Where(l => l.Section == PsdSectionKind.Divider),
            l => Assert.Equal("</Layer group>", l.Name)
        );
    }

    [Fact]
    public void AFileWithoutGroups_ReportsEveryRecordAsAPlainLayer()
    {
        // Guards the counts above from passing for the wrong reason.
        var psd = Read("blendmodes-rgb8.psd");

        Assert.All(psd.Layers, l => Assert.Equal(PsdSectionKind.Layer, l.Section));
    }

    [Fact]
    public void CmykIsReported_RatherThanMistakenForRgb()
    {
        // 5 channels, not 4: CMYK plus alpha. Treating the extra channel as RGB would misread every
        // subsequent layer record.
        var psd = Read("cmyk8-vectormask.psd");

        Assert.Equal(PsdColorMode.Cmyk, psd.ColorMode);
        Assert.Equal(5, psd.Channels);
        Assert.Equal(8, psd.Depth);
    }

    [Fact]
    public void SixteenBitDepthIsReported()
    {
        var psd = Read("rgb16-vectormask.psd");

        Assert.Equal(16, psd.Depth);
        Assert.Equal(PsdColorMode.Rgb, psd.ColorMode);
    }

    [Fact]
    public void CreativeBlendModes_MapFromRealPhotoshopBytes()
    {
        // Until this file arrived the blend table was validated only by unit tests over strings we
        // wrote ourselves. These keys come out of Photoshop's own output.
        var psd = Read("blendmodes-rgb8.psd");
        var blends = psd.Layers.Select(l => l.Blend).ToHashSet();

        Assert.Contains(BlendMode.Multiply, blends);
        Assert.Contains(BlendMode.Screen, blends);
        Assert.Contains(BlendMode.Overlay, blends);
        Assert.Contains(BlendMode.ColorDodge, blends); // 'div '
        Assert.All(psd.Layers, l => Assert.True(l.BlendRecognized));
    }

    [Fact]
    public void ClippingLayersAreReported()
    {
        var psd = Read("clipping-effects-rgb8.psd");

        Assert.Equal(3, psd.Layers.Count(l => l.Clipping));
    }

    [Theory]
    [InlineData("lab8.psd", PsdColorMode.Lab, 8, 4)]
    [InlineData("indexed8-palette.psd", PsdColorMode.Indexed, 8, 1)]
    [InlineData("duotone8-inkcurves.psd", PsdColorMode.Duotone, 8, 2)]
    [InlineData("gray32-lr32.psd", PsdColorMode.Grayscale, 32, 2)]
    public void EveryColourMode_IsReportedWithItsChannelCountAndDepth(
        string name,
        PsdColorMode mode,
        int depth,
        int channels
    )
    {
        var psd = Read(name);

        Assert.Equal(mode, psd.ColorMode);
        Assert.Equal(depth, psd.Depth);
        Assert.Equal(channels, psd.Channels);
    }

    [Theory]
    [InlineData("indexed8-palette.psd")] // 768 B: a 256-entry RGB palette
    [InlineData("duotone8-inkcurves.psd")] // 524 B: the duotone ink curves
    [InlineData("gray32-lr32.psd")] // 110 B
    public void ANonEmptyColourModeDataSection_IsSkippedWithoutLosingAlignment(string name)
    {
        // Every other corpus file has a zero-length colour-mode-data section, so the reader's skip
        // over it was never exercised with real content. If that skip were wrong by even one byte
        // the image-resources length read immediately after would be garbage and the parse would
        // throw or report nonsense. Reaching a sane header at all is the assertion.
        var psd = Read(name);

        Assert.Equal(800, psd.Size.Width);
        Assert.Equal(600, psd.Size.Height);
    }

    [Fact]
    public void ARealPsb_IsRefusedAtTheVersionByte()
    {
        // Stronger than the synthetic-header test beside it: this is a genuine Photoshop PSB, so it
        // proves the refusal fires on real output rather than on bytes we crafted.
        //
        // Why refusing matters, measured from this very file: its layer-and-mask section length is
        // 7512 when read as the 64-bit field PSB actually uses, but 0 when read as PSD's 32-bit
        // field. A parser that ploughed on would therefore conclude "no layer section, flattened
        // document" about a file that has layers — a confident wrong answer, not an error.
        byte[] psb = File.ReadAllBytes(Path.Combine(CorpusDir(), "large-rgb16.psb"));

        var ex = Assert.Throws<UnsupportedFormatException>(() => PsdReader.ReadStructure(psb));
        Assert.Contains("PSB", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ThirtyTwoBitLayerRecords_AreReadFromTheirLr32Block()
    {
        // The 32-bit sibling: same relocation, different key, so the reader must accept both.
        var psd = Read("gray32-lr32.psd");

        Assert.Equal(4, psd.Layers.Length);
        Assert.Equal(
            ["Layer 1", "Rectangle 2", "Rectangle 1", "Rectangle 3"],
            psd.Layers.Select(l => l.Name)
        );
    }

    [Fact]
    public void SixteenBitLayerRecords_AreReadFromTheirLr16Block()
    {
        // A 16-bit PSD writes its layer records into an 8BIM/Lr16 block and leaves the ordinary
        // layer-info length at zero. Reading only the ordinary section reports no layers at all for
        // a document that plainly has them, which is why this asserts a non-empty list.
        // Names and count come from an independent decode of the Lr16 block, so "non-empty" cannot
        // pass on garbage that merely looks like layer records.
        var psd = Read("rgb16-vectormask.psd");

        Assert.Equal(2, psd.Layers.Length);
        Assert.Equal(["Rectangle 1", "Rectangle 2"], psd.Layers.Select(l => l.Name));
        Assert.All(psd.Layers, l => Assert.True(l.BlendRecognized));
    }

    [Theory]
    [InlineData("rgb16-vectormask.psd")]
    [InlineData("gray32-lr32.psd")]
    public void DeepColourFiles_ReportTransparency_FromTheMergedTransparencyKey(string name)
    {
        // Both relocate their layer records and write a POSITIVE count there, so the spec's sign rule
        // alone reports "no transparency" for two documents that plainly have it. Photoshop marks the
        // relocated case with a zero-length 'Mtrn'/'Mt16'/'Mt32' block ("Saving Merged Transparency")
        // instead. Corroborated without the sign and without the codec: gray32-lr32 is Grayscale with
        // two channels, and none of its four layers covers the canvas, so its second plane can only be
        // the merged transparency — one colour channel plus one leaves no room for a user channel.
        var psd = Read(name);

        Assert.True(psd.FirstAlphaIsTransparency);
    }

    [Fact]
    public void AFileWithNeitherLayersNorTheMergedTransparencyKey_ReportsNoTransparency()
    {
        // The control for the case above: this walks the same additional-information blocks and finds
        // neither, so an implementation that answered "true" once it started walking fails here.
        Assert.False(Read("indexed8-palette.psd").FirstAlphaIsTransparency);
    }
}

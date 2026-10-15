using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class AdjustmentPresetsTests
{
    public static TheoryData<AdjustmentKind> Tier1 => [.. AdjustmentDefaults.Tier1];

    [Theory]
    [MemberData(nameof(Tier1))]
    public void EveryKindStartsWithItsDefault(AdjustmentKind kind)
    {
        var presets = AdjustmentDefaults.PresetsFor(kind);

        Assert.Equal("Default", presets[0].Name);
        Assert.Equal(AdjustmentDefaults.For(kind), presets[0].Parameters);
        Assert.Equal(kind == AdjustmentKind.Invert ? 1 : 4, presets.Length);
    }

    [Theory]
    [MemberData(nameof(Tier1))]
    public void EveryPresetIsItsOwnKindValidatesAndCompiles(AdjustmentKind kind)
    {
        foreach (var preset in AdjustmentDefaults.PresetsFor(kind))
        {
            Assert.Equal(kind, preset.Parameters.Kind);
            preset.Parameters.Validate();
            var compiled = CompiledAdjustment.Compile(preset.Parameters, PixelDepth.Unorm8);
            Assert.NotNull(compiled);
        }
    }

    [Theory]
    [MemberData(nameof(Tier1))]
    public void EveryLookIsNamedOnceAndDiffersFromTheDefault(AdjustmentKind kind)
    {
        var presets = AdjustmentDefaults.PresetsFor(kind);

        Assert.Equal(presets.Length, presets.Select(p => p.Name).Distinct(StringComparer.Ordinal).Count());
        foreach (var look in presets.Skip(1))
            Assert.NotEqual(presets[0].Parameters, look.Parameters);
    }

    /// <summary>A look that renders the same pixels as the Default would be a dead tile, so every look must
    /// move a colourful ramp when it is rendered, not only differ as a record.</summary>
    [Theory]
    [MemberData(nameof(Tier1))]
    public void EveryLookChangesAColourfulPicture(AdjustmentKind kind)
    {
        var presets = AdjustmentDefaults.PresetsFor(kind);
        var source = Ramp();
        var defaultPixels = AdjustmentPresetThumbnails.Render(source, presets[0].Parameters).Bgra.ToArray();

        foreach (var look in presets.Skip(1))
        {
            var pixels = AdjustmentPresetThumbnails.Render(source, look.Parameters).Bgra.ToArray();
            Assert.False(pixels.AsSpan().SequenceEqual(defaultPixels), $"{kind} / {look.Name} renders like the Default");
        }
    }

    [Theory]
    [MemberData(nameof(Tier1))]
    public void EveryKindsDefaultLeavesAnOpaquePictureAlone(AdjustmentKind kind)
    {
        if (kind is AdjustmentKind.BlackAndWhite or AdjustmentKind.Invert)
            return;
        var source = Ramp();

        var thumb = AdjustmentPresetThumbnails.Render(source, AdjustmentDefaults.PresetsFor(kind)[0].Parameters);

        var expected = source.Bgra.ToArray();
        var actual = thumb.Bgra.ToArray();
        for (int i = 0; i < expected.Length; i++)
            Assert.InRange(actual[i], Math.Max(0, expected[i] - 1), Math.Min(255, expected[i] + 1));
    }

    [Fact]
    public void AKindOutsideTier1HasNoPresets() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => AdjustmentDefaults.PresetsFor(AdjustmentKind.PhotoFilter));

    private static ThumbnailBitmap Bitmap(int width, int height, params byte[] bgra) =>
        new()
        {
            Width = width,
            Height = height,
            Bgra = bgra,
            HasContent = true,
        };

    private static ThumbnailBitmap Ramp()
    {
        const int w = 16;
        const int h = 4;
        var bgra = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int i = (y * w + x) * 4;
            bgra[i] = (byte)(x * 16 + 8);
            bgra[i + 1] = (byte)(255 - x * 16 - 8 + y * 8);
            bgra[i + 2] = (byte)((x * 37 + 20) % 256);
            bgra[i + 3] = 255;
        }
        return Bitmap(w, h, bgra);
    }

    /// <summary>Opaque pixels are where premultiplication is the identity, so the render must equal the
    /// compiled adjustment run straight over the source row.</summary>
    [Fact]
    public void AnOpaqueThumbnail_IsTheAdjustmentRunOverItsRow()
    {
        var source = Bitmap(2, 1, 0x40, 0x40, 0x40, 0xFF, 0x80, 0x20, 0x10, 0xFF);
        var exposure = AdjustmentDefaults.PresetsFor(AdjustmentKind.Exposure)[1].Parameters;
        var expected = new byte[8];
        CompiledAdjustment.Compile(exposure, PixelDepth.Unorm8).ProcessRow(source.Bgra.Span, expected);

        var thumb = AdjustmentPresetThumbnails.Render(source, exposure);

        Assert.Equal(expected, thumb.Bgra.ToArray());
        Assert.NotEqual(source.Bgra.ToArray(), thumb.Bgra.ToArray());
        Assert.Equal(2, thumb.Width);
        Assert.Equal(1, thumb.Height);
        Assert.True(thumb.HasContent);
    }

    /// <summary>The premultiplication proof: a fully transparent pixel is zero once premultiplied, Invert
    /// turns that zero into 255, and un-premultiplying at alpha zero gives zero again. Run on the straight
    /// row instead, Invert would leave 55 in every channel of a pixel nobody can see.</summary>
    [Fact]
    public void ATransparentPixelStaysTransparentBlack()
    {
        var source = Bitmap(1, 1, 200, 200, 200, 0);

        var thumb = AdjustmentPresetThumbnails.Render(source, new InvertParameters());

        Assert.Equal(new byte[] { 0, 0, 0, 0 }, thumb.Bgra.ToArray());
    }

    /// <summary>A half-transparent pixel through an identity adjustment must come back as the straight colour
    /// it went in with: skipping the un-premultiply would hand back colours about half as bright.</summary>
    [Fact]
    public void AHalfTransparentPixelRoundTripsThroughAnIdentityAdjustment()
    {
        var source = Bitmap(1, 1, 200, 100, 50, 128);

        var thumb = AdjustmentPresetThumbnails.Render(source, AdjustmentDefaults.For(AdjustmentKind.Exposure));

        var pixel = thumb.Bgra.ToArray();
        Assert.InRange(pixel[0], 198, 202);
        Assert.InRange(pixel[1], 98, 102);
        Assert.InRange(pixel[2], 48, 52);
        Assert.Equal(128, pixel[3]);
    }

    [Fact]
    public void AlphaIsKept()
    {
        var source = Bitmap(1, 1, 200, 100, 50, 128);

        var thumb = AdjustmentPresetThumbnails.Render(
            source,
            AdjustmentDefaults.PresetsFor(AdjustmentKind.Vibrance)[2].Parameters
        );

        Assert.Equal(128, thumb.Bgra.Span[3]);
    }

    [Fact]
    public void AGlyphHasNothingToAdjust() =>
        Assert.Same(ThumbnailBitmap.Glyph, AdjustmentPresetThumbnails.Render(ThumbnailBitmap.Glyph, new InvertParameters()));
}

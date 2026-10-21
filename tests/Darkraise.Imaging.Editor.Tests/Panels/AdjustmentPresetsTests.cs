using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class AdjustmentPresetsTests
{
    public static TheoryData<AdjustmentKind> Tier1 => [.. AdjustmentDefaults.Tier1];

    // Black and White desaturates and Invert inverts at their defaults; every other tier-1 default is the identity.
    public static TheoryData<AdjustmentKind> Tier1IdentityDefaults =>
        [.. AdjustmentDefaults.Tier1.Where(kind => kind is not (AdjustmentKind.BlackAndWhite or AdjustmentKind.Invert))];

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
    [MemberData(nameof(Tier1IdentityDefaults))]
    public void EveryKindsDefaultLeavesAnOpaquePictureAlone(AdjustmentKind kind)
    {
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

    /// <summary>A fully transparent pixel is zero once premultiplied, Invert turns that zero into 255, and
    /// un-premultiplying at alpha zero gives zero again. Run on the straight row instead, Invert would leave 55 in
    /// every channel of a pixel nobody can see. The round trip itself is proven by
    /// <see cref="AHalfTransparentPixelRoundTripsThroughAnIdentityAdjustment"/>.</summary>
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

    /// <summary>Exact values through the identity curve, one rounding step deciding each row: 253 at alpha 128 is lost
    /// to a truncating premultiply (251), 100 at alpha 128 to a truncating un-premultiply (99), and 200 at alpha 254
    /// to an opaque shortcut taken below 255 (199).</summary>
    [Theory]
    [InlineData(253, 128, 253)]
    [InlineData(100, 128, 100)]
    [InlineData(200, 254, 200)]
    public void AnIdentityCurve_RoundsBothConversionsToTheNearest(int straight, int alpha, int expected)
    {
        var source = Bitmap(1, 1, (byte)straight, (byte)straight, (byte)straight, (byte)alpha);

        var thumb = AdjustmentPresetThumbnails.Render(source, new CurvesParameters(null, null, null, null));

        Assert.Equal(new[] { (byte)expected, (byte)expected, (byte)expected, (byte)alpha }, thumb.Bgra.ToArray());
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

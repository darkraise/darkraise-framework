using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// FlattenToRgba8 (modder-adoption spec §3.2): the composite, colour and depth steps an export runs, then a
// channel swap — never a resize. The documents are one opaque colour with four distinct channel values,
// so a swapped, dropped or unconverted channel changes the answer.
public sealed class FlattenToRgba8Tests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly byte[] Pixel8 = [0x10, 0x20, 0x30, 0xFF]; // B G R A
    private static readonly byte[] Pixel16 = [0x00, 0x10, 0x00, 0x20, 0x00, 0x30, 0xFF, 0xFF]; // B G R A, little-endian

    private static ExportService NewService(ColorEngine color) =>
        new(TestEngines.Codecs, new WicEncoder(new WicFactory()), color, TestEngines.Text);

    private static (TileStore Store, DocumentRevision Revision) OneColour(
        SizeI size,
        bool wide,
        ColorProfileId profile,
        byte alpha = 0xFF
    )
    {
        var store = TileStore.CreateForTests(1L << 30);
        var format = wide ? TileFormat.Bgra16 : TileFormat.Bgra8;
        byte[] pixel = [.. wide ? Pixel16 : Pixel8];
        if (wide)
            pixel[6] = pixel[7] = alpha;
        else
            pixel[3] = alpha;
        var baseSurface = TileSurface.CreateUniform(size, format, 0ul, store);
        using var writer = new SurfaceWriter(baseSurface, store);
        int tilesX = (size.Width + 255) / 256;
        int tilesY = (size.Height + 255) / 256;
        for (int ty = 0; ty < tilesY; ty++)
        {
            for (int tx = 0; tx < tilesX; tx++)
            {
                var span = writer.GetTileSpan(new TileIndex(tx, ty));
                for (int o = 0; o < span.Length; o += pixel.Length)
                    pixel.CopyTo(span[o..]);
            }
        }
        var surface = writer.Complete(out var delta);
        var layer = new RasterLayer(TestDocs.Common(1, "A"), surface, new PointI(0, 0));
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(layer));
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72.0,
            wide ? ColorDepth.Bpc16 : ColorDepth.Bpc8,
            profile,
            root
        );
        delta.ReleaseAfters();
        delta.Dispose();
        return (store, revision);
    }

    private static int CountMismatches(FlattenedImage image, byte[] expectedRgba)
    {
        int mismatches = 0;
        for (int o = 0; o < image.Rgba.Length; o += 4)
            if (!image.Rgba.AsSpan(o, 4).SequenceEqual(expectedRgba))
                mismatches++;
        return mismatches;
    }

    [Fact]
    public void AnEightBitSRgbDocument_FlattensToItsPixels_InRgbaOrder()
    {
        var size = new SizeI(300, 200);
        var (_, revision) = OneColour(size, wide: false, ColorProfileId.SRgb);
        try
        {
            var image = NewService(new ColorEngine()).FlattenToRgba8(revision, Ct);

            Assert.Equal(size, image.Size);
            Assert.Equal(300 * 200 * 4, image.Rgba.Length);
            Assert.Equal(0, CountMismatches(image, [0x30, 0x20, 0x10, 0xFF]));
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public void ASixteenBitDocument_FlattensToEightBits()
    {
        var size = new SizeI(64, 64);
        var (_, revision) = OneColour(size, wide: true, ColorProfileId.SRgb);
        try
        {
            var image = NewService(new ColorEngine()).FlattenToRgba8(revision, Ct);

            byte[] expected = [DepthMath.Reduce16To8(0x3000), DepthMath.Reduce16To8(0x2000), DepthMath.Reduce16To8(0x1000), 0xFF];
            Assert.Equal(64 * 64 * 4, image.Rgba.Length);
            Assert.Equal(0, CountMismatches(image, expected));
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public void ANonSRgbDocument_IsConvertedToSRgb()
    {
        var size = new SizeI(32, 32);
        var color = new ColorEngine();
        var (_, revision) = OneColour(size, wide: false, ColorProfile.AdobeRgbCompatible.Id);
        try
        {
            var transform = color.GetTransform(
                new ColorTransformKey(ColorProfile.AdobeRgbCompatible.Id, ColorProfile.SRgb.Id, PixelLayout.Bgra8Straight)
            );
            Assert.False(transform.IsIdentity);
            byte[] converted = new byte[4];
            transform.Transform(Pixel8, converted, 1);
            byte[] expected = [converted[2], converted[1], converted[0], converted[3]];

            var image = NewService(color).FlattenToRgba8(revision, Ct);

            Assert.Equal(0, CountMismatches(image, expected));
            Assert.NotEqual(0, CountMismatches(image, [0x30, 0x20, 0x10, 0xFF]));
        }
        finally
        {
            revision.Release();
        }
    }

    private static async Task AssertAgreesWithAnExportAsync(bool wide, ColorProfileId profile, byte alpha)
    {
        var size = new SizeI(300, 200);
        var (_, revision) = OneColour(size, wide, profile, alpha);
        var service = NewService(new ColorEngine());
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        try
        {
            var image = service.FlattenToRgba8(revision, Ct);
            await service.ExportAsync(
                revision,
                path,
                new ExportSettings(
                    FileFormat.Png,
                    new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
                    Resize: null,
                    MetadataPolicy.StripAll,
                    ExportColorMode.ConvertToSRgb
                ),
                null,
                Ct
            );
            var exported = Testing.Png.Decode(path);

            Assert.Equal(size.Width, exported.Width);
            Assert.Equal(size.Height, exported.Height);
            Assert.Equal(BitDepth.Eight, exported.Depth);
            int mismatches = 0;
            for (int y = 0; y < exported.Height; y++)
            {
                for (int x = 0; x < exported.Width; x++)
                {
                    for (int c = 0; c < 4; c++)
                    {
                        byte want =
                            c < exported.Channels
                                ? exported.Data[(y * exported.Stride) + (x * exported.Channels) + c]
                                : (byte)0xFF;
                        if (want != image.Rgba[(((y * exported.Width) + x) * 4) + c])
                            mismatches++;
                    }
                }
            }
            Assert.Equal(0, mismatches);
        }
        finally
        {
            File.Delete(path);
            revision.Release();
        }
    }

    [Fact]
    public Task TheFlattenedPixels_AreTheOnesAnExportWrites() =>
        AssertAgreesWithAnExportAsync(wide: false, ColorProfile.AdobeRgbCompatible.Id, alpha: 0xFF);

    [Fact]
    public Task ATranslucentDocument_FlattensToStraightAlpha_LikeAnExport() =>
        AssertAgreesWithAnExportAsync(wide: false, ColorProfile.AdobeRgbCompatible.Id, alpha: 0x80);

    [Fact]
    public Task ASixteenBitNonSRgbDocument_ConvertsThenReduces_LikeAnExport() =>
        AssertAgreesWithAnExportAsync(wide: true, ColorProfile.AdobeRgbCompatible.Id, alpha: 0x80);

    [Fact]
    public void ACancelledToken_IsHonoured()
    {
        var (_, revision) = OneColour(new SizeI(16, 16), wide: false, ColorProfileId.SRgb);
        try
        {
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() =>
                NewService(new ColorEngine()).FlattenToRgba8(revision, cancelled.Token)
            );
        }
        finally
        {
            revision.Release();
        }
    }
}

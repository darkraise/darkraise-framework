using System.Collections.Generic;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class OpenAsyncTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static async Task<string> WriteTempAsync(string extension, byte[] bytes)
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}{extension}");
        await File.WriteAllBytesAsync(path, bytes, Ct);
        return path;
    }

    // ── OpenAsync: PNG round-trip (size + single raster layer + no warnings) ──────────────────────

    [Fact]
    public async Task OpenAsync_Png_ProducesSingleRasterLayerDocument()
    {
        await using var engine = NewEngine();
        var size = new SizeI(64, 48);
        byte[] png = PngBuilder.FromBgra8(SyntheticImage.Bgra8(64, 48, seed: 3), size);
        string path = await WriteTempAsync(".png", png);
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);
            Assert.Equal(size, result.Document.CurrentRevision.CanvasSize);
            Assert.Single(result.Document.CurrentRevision.Root.Children); // one raster layer
            Assert.IsType<RasterLayer>(result.Document.CurrentRevision.Root.Children[0]);
            Assert.Equal(ColorDepth.Bpc8, result.Document.CurrentRevision.Depth);
            Assert.Empty(result.Warnings);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task OpenAsync_Png_RoundTripsPixels()
    {
        await using var engine = NewEngine();
        var size = new SizeI(40, 24);
        byte[] pixels = SyntheticImage.Bgra8(size.Width, size.Height, seed: 42);
        string path = await WriteTempAsync(".png", PngBuilder.FromBgra8(pixels, size));
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);
            var layer = (RasterLayer)result.Document.CurrentRevision.Root.Children[0];
            using var lease = layer.Surface.ReadTile(new TileIndex(0, 0));
            for (int i = 0; i < 4; i++)
                Assert.Equal(pixels[i], lease.Pixels[i]); // top-left BGRA round-trips (R != B)
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task OpenAsync_Png16Bit_ProducesBpc16Document()
    {
        await using var engine = NewEngine();
        var size = new SizeI(20, 10);
        byte[] pixels = SyntheticImage.Bgra16(size.Width, size.Height, seed: 11);
        string path = await WriteTempAsync(".png", PngBuilder.FromBgra16(pixels, size));
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);
            Assert.Equal(ColorDepth.Bpc16, result.Document.CurrentRevision.Depth);
            Assert.Equal(TileFormat.Bgra16, result.Document.CurrentRevision.Format);
            var layer = (RasterLayer)result.Document.CurrentRevision.Root.Children[0];
            using var lease = layer.Surface.ReadTile(new TileIndex(0, 0));
            for (int i = 0; i < 8; i++)
                Assert.Equal(pixels[i], lease.Pixels[i]); // BGRA16 top-left round-trips
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ── OpenAsync: colour policy (M1 slice, doc 03 §Import policy) ─────────────────────────────────

    [Fact]
    public async Task OpenAsync_UntaggedSource_TagsSRgbWithNoProfileWarning()
    {
        // M1 import-colour slice (doc 03 §Import policy, "Untagged RGB → assume sRGB, tag sRGB,
        // no conversion"): the synthetic PNG carries no ICC, so the document is tagged sRGB and no
        // ProfileDiscarded warning is raised.
        await using var engine = NewEngine();
        var size = new SizeI(16, 16);
        string path = await WriteTempAsync(".png", PngBuilder.FromBgra8(SyntheticImage.Bgra8(16, 16, seed: 1), size));
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);
            Assert.Equal(ColorProfileId.SRgb, result.Document.CurrentRevision.Profile);
            Assert.DoesNotContain(result.Warnings, w => w.Kind == ImportWarningKind.ProfileDiscarded);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ── OpenAsync: hostile input flows through the hardening boundary (NFR-10) ─────────────────────

    [Fact]
    public async Task OpenAsync_OversizedDeclaredPng_ThrowsLimitExceededException()
    {
        await using var engine = NewEngine();
        // Header lies about a 40k x 40k image (> DocumentLimits.MaxAxisPixels); rejected before allocation.
        string path = await WriteTempAsync(".png", MalformedImages.PngWithDeclaredDims(40_000, 40_000));
        try
        {
            await Assert.ThrowsAsync<LimitExceededException>(async () => await engine.Documents.OpenAsync(path, ct: Ct));
            Assert.Equal(0, engine.Store.Pool.ResidentBytes); // nothing allocated on the reject path
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ── OpenAsync: pool balance across open → close (Stage-5 delta-ownership canon) ────────────────

    [Fact]
    public async Task OpenAsync_ThenClose_ReturnsPoolToBaseline()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        Assert.Equal(0, pool.ResidentBytes); // fresh engine

        var size = new SizeI(300, 300); // 2x2 tiles of non-uniform pixels
        string path = await WriteTempAsync(".png", PngBuilder.FromBgra8(SyntheticImage.Bgra8(300, 300, seed: 7), size));
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);
            Assert.True(pool.ResidentBytes > 0); // decoded tiles are resident

            await engine.Documents.CloseAsync(result.Document.Id);
            Assert.Equal(0, pool.ResidentBytes); // writer refs handed off; revision released on close
        }
        finally
        {
            File.Delete(path);
        }
    }
}

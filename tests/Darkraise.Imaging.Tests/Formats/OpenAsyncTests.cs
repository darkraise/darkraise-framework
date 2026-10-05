using System.Collections.Generic;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class OpenAsyncTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static async Task<string> WriteTempAsync(string extension, byte[] bytes)
    {
        string path = Path.Combine(Path.GetTempPath(), $"df-{Guid.NewGuid():N}{extension}");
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
        string path = await WriteTempAsync(
            ".png",
            PngBuilder.FromBgra8(SyntheticImage.Bgra8(16, 16, seed: 1), size)
        );
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);
            Assert.Equal(ColorProfileId.SRgb, result.Document.CurrentRevision.Profile);
            Assert.DoesNotContain(
                result.Warnings,
                w => w.Kind == ImportWarningKind.ProfileDiscarded
            );
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ── OpenAsync: multi-frame source warns and uses frame 0 (FR-FILE-14) ─────────────────────────

    [Fact]
    public async Task OpenAsync_MultiFrameGif_WarnsFirstFrameOnly()
    {
        await using var engine = NewEngine();
        string path = await WriteTempAsync(".gif", GifBuilder.TwoFrame1x1());
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);
            Assert.Single(result.Warnings);
            Assert.Equal(ImportWarningKind.FirstFrameOnly, result.Warnings[0].Kind);
            Assert.Single(result.Document.CurrentRevision.Root.Children); // frame 0 => one layer
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ── OpenAsync: hostile input flows through the hardening boundary (NFR-10) ─────────────────────

    [Fact]
    public async Task OpenAsync_OversizedDeclaredPng_ThrowsMalformedFileException()
    {
        await using var engine = NewEngine();
        // Header lies about a 40k x 40k image (> DocumentLimits.MaxAxisPixels); rejected before allocation.
        string path = await WriteTempAsync(
            ".png",
            MalformedImages.PngWithDeclaredDims(40_000, 40_000)
        );
        try
        {
            await Assert.ThrowsAsync<MalformedFileException>(async () =>
                await engine.Documents.OpenAsync(path, ct: Ct)
            );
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
        string path = await WriteTempAsync(
            ".png",
            PngBuilder.FromBgra8(SyntheticImage.Bgra8(300, 300, seed: 7), size)
        );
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

    // ── ProbeAsync: signature sniff, never the extension (doc 10 §Probe funnel) ────────────────────

    [Fact]
    public async Task ProbeAsync_SniffsSignature_NotExtension()
    {
        var codecs = new CodecRegistry();
        // PNG bytes deliberately written to a .jpg file: content must govern, not the extension.
        string path = await WriteTempAsync(
            ".jpg",
            PngBuilder.FromBgra8(SyntheticImage.Bgra8(8, 8, seed: 1), new SizeI(8, 8))
        );
        try
        {
            var probe = await codecs.ProbeAsync(path, Ct);
            Assert.Equal(FileFormat.Png, probe.Format); // PNG signature wins over .jpg extension
        }
        finally
        {
            File.Delete(path);
        }
    }

    public static IEnumerable<object[]> SignatureCases()
    {
        yield return
        [
            FileFormat.Png,
            new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A },
        ];
        yield return [FileFormat.Jpeg, new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }];
        yield return [FileFormat.Gif, "GIF89a"u8.ToArray()];
        yield return [FileFormat.Bmp, "BM\0\0\0\0"u8.ToArray()];
        yield return [FileFormat.Tiff, new byte[] { 0x49, 0x49, 0x2A, 0x00 }]; // little-endian
        yield return [FileFormat.Tiff, new byte[] { 0x4D, 0x4D, 0x00, 0x2A }]; // big-endian
        yield return [FileFormat.Psd, "8BPS\0\0"u8.ToArray()];
        yield return [FileFormat.Dfp, new byte[] { 0x50, 0x4B, 0x03, 0x04 }]; // ZIP local header
        yield return
        [
            FileFormat.WebP,
            new byte[] { 0x52, 0x49, 0x46, 0x46, 0x00, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50 },
        ];
    }

    [Theory]
    [MemberData(nameof(SignatureCases))]
    public async Task ProbeAsync_IdentifiesFormatBySignature(FileFormat expected, byte[] magic)
    {
        var codecs = new CodecRegistry();
        string path = await WriteTempAsync(".bin", magic);
        try
        {
            var probe = await codecs.ProbeAsync(path, Ct);
            Assert.Equal(expected, probe.Format);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ProbeAsync_UnknownMagic_ThrowsUnsupportedFormatException()
    {
        var codecs = new CodecRegistry();
        string path = await WriteTempAsync(".bin", [0x7A, 0x7A, 0x7A, 0x7A, 0x00, 0x01]);
        try
        {
            await Assert.ThrowsAsync<UnsupportedFormatException>(async () =>
                await codecs.ProbeAsync(path, Ct)
            );
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ── CodecRegistry: capability table + Store-codec status ───────────────────────────────────────

    [Fact]
    public void CodecRegistry_All_ExposesExpectedCapabilities()
    {
        var codecs = new CodecRegistry();

        var gif = Single(codecs, FileFormat.Gif);
        Assert.True(gif.CanDecode);
        Assert.False(gif.CanEncode); // animated GIF write is Stage 9
        Assert.Contains(".gif", gif.Extensions);

        var png = Single(codecs, FileFormat.Png);
        Assert.True(png.CanDecode && png.CanEncode);
        Assert.Equal(CodecSource.WicInbox, png.Source);

        var dfp = Single(codecs, FileFormat.Dfp);
        Assert.True(dfp.CanDecode && dfp.CanEncode);
        Assert.Equal(CodecSource.BuiltIn, dfp.Source);

        var psd = Single(codecs, FileFormat.Psd);
        Assert.True(psd.CanDecode);
        Assert.False(psd.CanEncode); // there is no PSD writer anywhere in this build
        Assert.Equal(CodecSource.BuiltIn, psd.Source);
        Assert.Contains(".psd", psd.Extensions);

        foreach (var fmt in new[] { FileFormat.Jpeg, FileFormat.Tiff, FileFormat.Bmp })
            Assert.True(Single(codecs, fmt).CanDecode);

        static CodecDescriptor Single(CodecRegistry r, FileFormat f)
        {
            foreach (var d in r.All)
                if (d.Format == f)
                    return d;
            throw new Xunit.Sdk.XunitException($"no descriptor for {f}");
        }
    }

    [Fact]
    public void CodecRegistry_QueryStoreCodecs_ReportsHeicAvifJxl()
    {
        var codecs = new CodecRegistry();
        var statuses = codecs.QueryStoreCodecs();

        Assert.Contains(statuses, s => s.Format == FileFormat.Heic);
        Assert.Contains(statuses, s => s.Format == FileFormat.Avif);
        var jxl = SingleStore(statuses, FileFormat.JpegXl);
        Assert.False(jxl.Installed); // no in-box JPEG XL decoder
        Assert.NotNull(jxl.Requirement);

        static StoreCodecStatus SingleStore(IReadOnlyList<StoreCodecStatus> list, FileFormat f)
        {
            foreach (var s in list)
                if (s.Format == f)
                    return s;
            throw new Xunit.Sdk.XunitException($"no store status for {f}");
        }
    }
}

// Minimal two-frame GIF89a (two 1x1 image blocks) — WIC reports GetFrameCount == 2, exercising the
// FR-FILE-14 first-frame-only import warning. Each frame's LZW payload is the canonical single-pixel
// (Clear, index 0, End) sequence.
internal static class GifBuilder
{
    public static byte[] TwoFrame1x1()
    {
        var s = new List<byte>();
        s.AddRange("GIF89a"u8.ToArray());
        s.AddRange([0x01, 0x00, 0x01, 0x00]); // logical screen 1x1
        s.Add(0x80); // global colour table present, 2 entries
        s.Add(0x00); // background colour index
        s.Add(0x00); // pixel aspect ratio
        s.AddRange([0xFF, 0xFF, 0xFF, 0x00, 0x00, 0x00]); // 2-entry global colour table
        s.AddRange([0x21, 0xFF, 0x0B]); // application extension
        s.AddRange("NETSCAPE2.0"u8.ToArray());
        s.AddRange([0x03, 0x01, 0x00, 0x00, 0x00]); // loop forever
        AddFrame(s);
        AddFrame(s);
        s.Add(0x3B); // trailer
        return s.ToArray();

        static void AddFrame(List<byte> s)
        {
            s.AddRange([0x21, 0xF9, 0x04, 0x00, 0x0A, 0x00, 0x00, 0x00]); // graphic control ext, delay 10
            s.AddRange([0x2C, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00]); // 1x1 image descriptor
            s.Add(0x02); // LZW minimum code size
            s.AddRange([0x02, 0x44, 0x01]); // sub-block: Clear, index 0, End
            s.Add(0x00); // block terminator
        }
    }
}

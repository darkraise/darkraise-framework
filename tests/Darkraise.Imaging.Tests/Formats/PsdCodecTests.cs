using System.Buffers.Binary;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// The merged-composite half of PSD import (FR-FILE-06), over the real corpus. Every expected pixel
// below came from an independent decode of the corpus bytes rather than from observing this codec, so
// a symmetric misreading cannot make the reader agree with itself.
public sealed class PsdCodecTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static string CorpusDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "assets")))
        {
            dir = dir.Parent;
        }
        return Path.Combine(dir!.FullName, "assets/verification/corpus/psd");
    }

    private static string Corpus(string name) => Path.Combine(CorpusDir(), name);

    private static async Task<string> WriteTempAsync(byte[] bytes)
    {
        string path = Path.Combine(Path.GetTempPath(), $"df-{Guid.NewGuid():N}.psd");
        await File.WriteAllBytesAsync(path, bytes, Ct);
        return path;
    }

    // Walks to the merged image-data section the same way the spec describes it — the fixed 26-byte
    // header, then three length-prefixed sections — so the mutation cases below can reach the
    // composite without asking the codec under test where it is.
    private static int CompositeOffset(byte[] psd)
    {
        int offset = 26;
        for (int i = 0; i < 3; i++)
        {
            offset += 4 + (int)BinaryPrimitives.ReadUInt32BigEndian(psd.AsSpan(offset, 4));
        }
        return offset;
    }

    // The layer count sits two length-prefixed sections in — colour mode data, then image resources —
    // past the layer-and-mask section's length and the layer-info length.
    private static int LayerCountOffset(byte[] psd)
    {
        int offset = 26;
        for (int i = 0; i < 2; i++)
        {
            offset += 4 + (int)BinaryPrimitives.ReadUInt32BigEndian(psd.AsSpan(offset, 4));
        }
        return offset + 8;
    }

    private static TileSurface SurfaceOf(OpenResult result) =>
        ((RasterLayer)result.Document.CurrentRevision.Root.Children[0]).Surface;

    // Tiles are 256 wide regardless of image width, so the index is (x/256, y/256) and the offset
    // inside the tile is ((y%256)*256 + x%256) * bytesPerPixel.
    private static byte[] PixelAt(TileSurface surface, int x, int y)
    {
        int bpp = surface.Format.BytesPerPixel;
        using var lease = surface.ReadTile(new TileIndex(x / 256, y / 256));
        return lease.Pixels.Slice((((y % 256) * 256) + (x % 256)) * bpp, bpp).ToArray();
    }

    private static ushort[] Pixel16At(TileSurface surface, int x, int y)
    {
        byte[] px = PixelAt(surface, x, y);
        return
        [
            BinaryPrimitives.ReadUInt16LittleEndian(px.AsSpan(0)),
            BinaryPrimitives.ReadUInt16LittleEndian(px.AsSpan(2)),
            BinaryPrimitives.ReadUInt16LittleEndian(px.AsSpan(4)),
            BinaryPrimitives.ReadUInt16LittleEndian(px.AsSpan(6)),
        ];
    }

    [Fact]
    public async Task OpenPsdFlattened_Rgb8Psd_ProducesSingleRasterLayerDocument()
    {
        await using var engine = NewEngine();

        var result = await engine.Documents.OpenPsdFlattenedAsync(
            Corpus("layered-adjustment-rgb8.psd"),
            ct: Ct
        );

        Assert.Equal(new SizeI(876, 434), result.Document.CurrentRevision.CanvasSize);
        Assert.Single(result.Document.CurrentRevision.Root.Children);
        Assert.IsType<RasterLayer>(result.Document.CurrentRevision.Root.Children[0]);
        Assert.Equal(ColorDepth.Bpc8, result.Document.CurrentRevision.Depth);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task OpenPsdFlattened_Rgb8Psd_ReadsChannelsPlanar_NotInterleaved()
    {
        // PSD stores the whole red plane, then the whole green plane, then blue. Reading the composite
        // as interleaved RGBA produces a plausible-looking wrong image, so this pins a pixel whose three
        // colour channels all differ: an independent decode puts R=136, G=45, B=255, A=255 at (200,150).
        // Row 150 sits inside the FIRST 256-row band on purpose — a per-band offset bug evaluates to a
        // zero offset there, so it cannot be what makes this test fail.
        await using var engine = NewEngine();

        var result = await engine.Documents.OpenPsdFlattenedAsync(
            Corpus("layered-adjustment-rgb8.psd"),
            ct: Ct
        );

        Assert.Equal<byte[]>([255, 45, 136, 255], PixelAt(SurfaceOf(result), 200, 150));
    }

    [Fact]
    public async Task OpenPsdFlattened_TallPsd_IngestsTheSecondAndThirdBandsAtTheirOwnOffsets()
    {
        // 2500 rows, so the ingest loop runs ten times rather than once. A per-band offset bug is
        // invisible in band 0 (its offset is zero) and only shows from band 1 on, which is why both
        // assertions here are past row 256. Neighbouring rows in this column differ from each other,
        // so a shift of any size lands on a different colour rather than the same one.
        await using var engine = NewEngine();

        var result = await engine.Documents.OpenPsdFlattenedAsync(
            Corpus("smartobject-rgb8-2500.psd"),
            ct: Ct
        );
        var surface = SurfaceOf(result);

        Assert.Equal(new SizeI(2500, 2500), result.Document.CurrentRevision.CanvasSize);
        Assert.Equal<byte[]>([162, 105, 50, 255], PixelAt(surface, 1250, 300)); // band 1
        Assert.Equal<byte[]>([102, 67, 27, 255], PixelAt(surface, 1250, 600)); // band 2
    }

    [Fact]
    public async Task OpenPsdFlattened_Rgb16Psd_DecodesTheRawCompositeAtSixteenBitsPerChannel()
    {
        // This file's composite is uncompressed (method 0) where every 8-bit fixture is RLE, so it is
        // the only case that exercises the raw branch. Its samples are big-endian in the file and
        // little-endian in a tile, and an independent decode puts R=8, G=40, B=26 at (500,200) — three
        // distinct channels, so neither the byte order nor the channel order can pass by accident.
        await using var engine = NewEngine();

        var result = await engine.Documents.OpenPsdFlattenedAsync(
            Corpus("rgb16-vectormask.psd"),
            ct: Ct
        );

        Assert.Equal(ColorDepth.Bpc16, result.Document.CurrentRevision.Depth);
        Assert.Equal(TileFormat.Bgra16, SurfaceOf(result).Format);
        Assert.Equal<ushort[]>([26, 40, 8, 65535], Pixel16At(SurfaceOf(result), 500, 200));
    }

    [Fact]
    public async Task OpenPsdFlattened_Rgb16Psd_WritesTheLaterBands_NotOnlyTheFirst()
    {
        // This file's only coloured content sits in rows 110-232, all inside band 0, so the previous
        // test cannot tell whether the raw branch read past the first band at all. Rows 300 and 570 are
        // opaque-white-on-zero-alpha in the file and the surface starts life uniformly zero, so
        // "65535,65535,65535,0" is reachable only by actually writing those bands.
        await using var engine = NewEngine();

        var result = await engine.Documents.OpenPsdFlattenedAsync(
            Corpus("rgb16-vectormask.psd"),
            ct: Ct
        );
        var surface = SurfaceOf(result);

        Assert.Equal<ushort[]>([65535, 65535, 65535, 0], Pixel16At(surface, 400, 300)); // band 1
        Assert.Equal<ushort[]>([65535, 65535, 65535, 0], Pixel16At(surface, 400, 570)); // band 2
    }

    [Fact]
    public async Task OpenPsdFlattened_FourthPlaneThatIsNotTransparency_IsSkipped_AndTheImageIsOpaque()
    {
        // PSD decides the fourth plane's meaning with the sign of the layer count: negative means the
        // plane carries the document's transparency, positive means it is a saved user channel and the
        // composite is opaque. Only that sign is flipped here, so every pixel byte is untouched and the
        // flag is the single thing under test. The two readings disagree at (0,0) — transparent white
        // in the real file — and the last assertion pins that from the unmodified corpus copy, so
        // neither answering "always alpha" nor "always opaque" can satisfy this.
        byte[] psd = await File.ReadAllBytesAsync(Corpus("layered-adjustment-rgb8.psd"), Ct);
        Assert.Equal(-2, BinaryPrimitives.ReadInt16BigEndian(psd.AsSpan(LayerCountOffset(psd))));
        BinaryPrimitives.WriteInt16BigEndian(psd.AsSpan(LayerCountOffset(psd)), 2);
        string path = await WriteTempAsync(psd);
        await using var engine = NewEngine();
        try
        {
            var patched = await engine.Documents.OpenPsdFlattenedAsync(path, ct: Ct);
            Assert.Equal<byte[]>([255, 255, 255, 255], PixelAt(SurfaceOf(patched), 0, 0));
            Assert.Equal<byte[]>([255, 45, 136, 255], PixelAt(SurfaceOf(patched), 200, 150));

            var real = await engine.Documents.OpenPsdFlattenedAsync(
                Corpus("layered-adjustment-rgb8.psd"),
                ct: Ct
            );
            Assert.Equal<byte[]>([255, 255, 255, 0], PixelAt(SurfaceOf(real), 0, 0));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task OpenPsdFlattened_ThreeChannelPsd_FillsTheAlphaSlotOpaque()
    {
        // Every corpus RGB file stores four planes, so nothing exercised the three-plane path at all.
        // Only the header's channel count changes: a raw composite's first three planes are byte for
        // byte what a genuine three-channel file carries, and the fourth becomes trailing bytes. The
        // four-plane reading of (400,300) is transparent white and is pinned above, so opaque white
        // here can only come from the alpha slot being filled rather than read.
        byte[] psd = await File.ReadAllBytesAsync(Corpus("rgb16-vectormask.psd"), Ct);
        BinaryPrimitives.WriteUInt16BigEndian(psd.AsSpan(12), 3);
        string path = await WriteTempAsync(psd);
        await using var engine = NewEngine();
        try
        {
            var surface = SurfaceOf(await engine.Documents.OpenPsdFlattenedAsync(path, ct: Ct));

            Assert.Equal<ushort[]>([26, 40, 8, 65535], Pixel16At(surface, 500, 200));
            Assert.Equal<ushort[]>([65535, 65535, 65535, 65535], Pixel16At(surface, 400, 300));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task OpenPsdFlattened_TruncatedRawComposite_ReportsMalformed_AndLeavesThePoolAtBaseline()
    {
        // An RLE composite is caught walking its scanline table; a raw one has no table, so this length
        // check is the only thing between a short file and a read past the end of the buffer. Asserting
        // the wording keeps the case from passing on SafeBinaryReader's generic overrun instead, which
        // is a different guard entirely.
        byte[] full = await File.ReadAllBytesAsync(Corpus("rgb16-vectormask.psd"), Ct);
        int composite = CompositeOffset(full);
        string path = await WriteTempAsync(full[..(composite + (full.Length - composite) / 5)]);
        await using var engine = NewEngine();
        try
        {
            var ex = await Assert.ThrowsAsync<MalformedFileException>(() =>
                engine.Documents.OpenPsdFlattenedAsync(path, ct: Ct)
            );

            Assert.Contains("uncompressed", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(0, engine.Store.Pool.ResidentBytes);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Probe_ReportsPsdAsBuiltIn_AndTheOpenPathHonoursIt()
    {
        // The anti-lie test: until this task the probe advertised 8BPS as a BuiltIn codec and OpenAsync
        // then threw CodecUnavailableException, so the advertisement and the behaviour are asserted
        // together rather than one at a time.
        await using var engine = NewEngine();
        string path = Corpus("blendmodes-rgb8.psd");

        var probe = await engine.Documents.Codecs.ProbeAsync(path, Ct);
        Assert.Equal(FileFormat.Psd, probe.Format);
        Assert.Equal(CodecSource.BuiltIn, probe.Source);

        var result = await engine.Documents.OpenAsync(path, ct: Ct);
        Assert.Equal(new SizeI(800, 600), result.Document.CurrentRevision.CanvasSize);
    }

    [Theory]
    [InlineData("cmyk8-vectormask.psd", "Cmyk")]
    [InlineData("lab8.psd", "Lab")]
    [InlineData("indexed8-palette.psd", "Indexed")]
    [InlineData("duotone8-inkcurves.psd", "Duotone")]
    [InlineData("gray32-lr32.psd", "Grayscale")]
    public async Task OpenAsync_EveryUnsupportedColourMode_IsRefusedRatherThanDecodedWrong(
        string name,
        string mode
    )
    {
        // Every one of these is a well-formed Photoshop file this build cannot render faithfully, so the
        // refusal is UnsupportedFormat, not Malformed. Asserting the mode name in the message is what
        // keeps the case from passing on some unrelated refusal.
        await using var engine = NewEngine();

        var ex = await Assert.ThrowsAsync<UnsupportedFormatException>(() =>
            engine.Documents.OpenAsync(Corpus(name), ct: Ct)
        );

        Assert.Contains(mode, ex.Message, StringComparison.Ordinal);
        Assert.Equal(0, engine.Store.Pool.ResidentBytes);
    }

    [Fact]
    public async Task OpenAsync_UnsupportedBitDepth_IsRefused()
    {
        // Same file as the 16-bit case with only the depth field changed, so colour mode stays RGB and
        // the depth guard is the single thing under test.
        byte[] psd = await File.ReadAllBytesAsync(Corpus("rgb16-vectormask.psd"), Ct);
        BinaryPrimitives.WriteUInt16BigEndian(psd.AsSpan(22), 32);
        string path = await WriteTempAsync(psd);
        await using var engine = NewEngine();
        try
        {
            var ex = await Assert.ThrowsAsync<UnsupportedFormatException>(() =>
                engine.Documents.OpenAsync(path, ct: Ct)
            );

            Assert.Contains("depth", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(0, engine.Store.Pool.ResidentBytes);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task OpenAsync_Psb_IsRefusedAtTheVersionByte()
    {
        // A PSB starts with the same 8BPS signature, so the probe routes it here. Its section lengths
        // are 64-bit: parsed as PSD it reads as a flattened document rather than failing, which is a
        // confident wrong answer.
        await using var engine = NewEngine();

        var ex = await Assert.ThrowsAsync<UnsupportedFormatException>(() =>
            engine.Documents.OpenAsync(Corpus("large-rgb16.psb"), ct: Ct)
        );

        Assert.Contains("PSB", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenPsdFlattened_TruncatedComposite_ReportsMalformed_AndLeavesThePoolAtBaseline()
    {
        // The header and the whole layer section survive the cut, so the file still parses as a PSD and
        // only the composite is short. An RLE composite declares every scanline's compressed length up
        // front, and those lengths still sum to the original file, so the shortfall is caught walking
        // that table — before a single pixel is allocated. The pool assertion pins that ordering.
        byte[] full = await File.ReadAllBytesAsync(Corpus("layered-adjustment-rgb8.psd"), Ct);
        int composite = CompositeOffset(full);
        string path = await WriteTempAsync(full[..(composite + (full.Length - composite) / 5)]);
        await using var engine = NewEngine();
        try
        {
            await Assert.ThrowsAsync<MalformedFileException>(() =>
                engine.Documents.OpenPsdFlattenedAsync(path, ct: Ct)
            );

            Assert.Equal(0, engine.Store.Pool.ResidentBytes);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task OpenPsdFlattened_LyingScanlineLength_ReportsMalformed_AndLeavesThePoolAtBaseline()
    {
        // An RLE composite is preceded by one two-byte compressed length per scanline per channel. This
        // shrinks the very LAST of them to a single byte, which cannot encode a row of 876 pixels, so a
        // reader that keeps consuming past a scanline's declared length would sail straight through it.
        //
        // It must be the last one. Shrinking an early scanline shifts every offset after it, and the
        // whole first band then fails while it is still being assembled — before one tile has been
        // rented, which leaves the ownership half of this test proving nothing. Corrupting the final
        // scanline instead lets band 0 ingest for real and puts the failure in band 1, with the
        // writer's clones outstanding. That is the only arrangement where the pool assertion has teeth.
        byte[] psd = await File.ReadAllBytesAsync(Corpus("layered-adjustment-rgb8.psd"), Ct);
        int channels = BinaryPrimitives.ReadUInt16BigEndian(psd.AsSpan(12));
        int height = (int)BinaryPrimitives.ReadUInt32BigEndian(psd.AsSpan(14));
        int counts = CompositeOffset(psd) + 2;
        BinaryPrimitives.WriteUInt16BigEndian(
            psd.AsSpan(counts + (((channels * height) - 1) * 2)),
            1
        );
        string path = await WriteTempAsync(psd);
        await using var engine = NewEngine();
        try
        {
            await Assert.ThrowsAsync<MalformedFileException>(() =>
                engine.Documents.OpenPsdFlattenedAsync(path, ct: Ct)
            );

            Assert.Equal(0, engine.Store.Pool.ResidentBytes);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task OpenAsync_HostileDeclaredDimensions_RejectedBeforeAllocation()
    {
        // 40000x40000 is past both the per-axis and the total-pixel cap. "dimensions" pins
        // DocumentLimits.CheckDimensions' own wording, so an out-of-memory failure from actually trying
        // to size a 6 GB surface would not satisfy it (NFR-10).
        byte[] psd = await File.ReadAllBytesAsync(Corpus("layered-adjustment-rgb8.psd"), Ct);
        BinaryPrimitives.WriteUInt32BigEndian(psd.AsSpan(14), 40_000); // height
        BinaryPrimitives.WriteUInt32BigEndian(psd.AsSpan(18), 40_000); // width
        string path = await WriteTempAsync(psd);
        await using var engine = NewEngine();
        try
        {
            var ex = await Assert.ThrowsAsync<MalformedFileException>(() =>
                engine.Documents.OpenAsync(path, ct: Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct)
            );

            Assert.Contains("dimensions", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(0, engine.Store.Pool.ResidentBytes);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

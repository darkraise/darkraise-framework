using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// The probe funnel's plug-in tail (modder-adoption spec §3.1): the built-in table and the WebP check run
// first, exactly as before, then each FileFormat.Plugin plug-in in registration order.
public sealed class PluginProbeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly byte[] GiMagic = [(byte)'g', (byte)'i', 0, 0];
    private static readonly byte[] KtexMagic = "KTEX"u8.ToArray();
    private static readonly byte[] PngMagic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static EngineRuntime NewEngine(params IImageCodecPlugin[] codecs) =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Codecs = codecs,
            }
        );

    private static async Task<string> WriteAsync(string extension, byte[] bytes)
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}{extension}");
        await File.WriteAllBytesAsync(path, bytes, Ct);
        return path;
    }

    private static byte[] Picture(byte[] magic, SizeI size) =>
        FixturePluginFormat.Encode(magic, SyntheticImage.Gradient(size.Width, size.Height), size);

    // A plug-in that would claim anything with its extension: proves the built-in table runs first.
    private static FixturePluginCodec Greedy(string extension) => new("any", [], extension);

    private sealed class ProbingWebPPlugin : IImageCodecPlugin
    {
        public int ProbeCalls { get; private set; }
        public FileFormat Format => FileFormat.WebP;
        public ImmutableArray<string> Extensions { get; } = [".webp"];
        public bool AdvertisesEncode => false;

        public bool Probe(ReadOnlySpan<byte> header, string extension)
        {
            ProbeCalls++;
            return true;
        }

        public void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact]
    public async Task APlugin_IsAskedOnlyAfterEveryBuiltInSignatureMissed()
    {
        var greedy = Greedy(".png");
        await using var engine = NewEngine(greedy);
        string path = await WriteAsync(".png", [.. PngMagic, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R']);
        try
        {
            var probe = await engine.Documents.Codecs.ProbeAsync(path, Ct);

            Assert.Equal(FileFormat.Png, probe.Format);
            Assert.Null(probe.PluginId);
            Assert.Equal(0, greedy.ProbeCalls);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AnUnknownHeader_ReachesPluginsInRegistrationOrder_AndTheFirstMatchWins()
    {
        var first = new FixturePluginCodec("gi", GiMagic, ".gi");
        var second = new FixturePluginCodec("gi2", GiMagic, ".gi");
        string path = await WriteAsync(".gi", Picture(GiMagic, new SizeI(4, 4)));
        try
        {
            await using (var engine = NewEngine(first, second))
            {
                var probe = await engine.Documents.Codecs.ProbeAsync(path, Ct);
                Assert.Equal(FileFormat.Plugin, probe.Format);
                Assert.Equal("gi", probe.PluginId);
                Assert.Equal(CodecSource.Plugin, probe.Source);
                Assert.False(probe.NeedsDevelop);
                Assert.Equal(1, first.ProbeCalls);
                Assert.Equal(0, second.ProbeCalls);
            }
            await using (var reversed = NewEngine(second, first))
            {
                Assert.Equal("gi2", (await reversed.Documents.Codecs.ProbeAsync(path, Ct)).PluginId);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AWeakHeader_IsRefusedOnTheWrongExtension_AndTheExtensionArrivesLowerCaseWithItsDot()
    {
        var gi = new FixturePluginCodec("gi", GiMagic, ".gi");
        await using var engine = NewEngine(gi);
        string wrong = await WriteAsync(".bin", Picture(GiMagic, new SizeI(4, 4)));
        string upper = await WriteAsync(".GI", Picture(GiMagic, new SizeI(4, 4)));
        string none = await WriteAsync("", Picture(GiMagic, new SizeI(4, 4)));
        try
        {
            await Assert.ThrowsAsync<UnsupportedFormatException>(() => engine.Documents.Codecs.ProbeAsync(wrong, Ct));
            Assert.Equal(".bin", gi.LastExtension);

            Assert.Equal("gi", (await engine.Documents.Codecs.ProbeAsync(upper, Ct)).PluginId);
            Assert.Equal(".gi", gi.LastExtension);

            await Assert.ThrowsAsync<UnsupportedFormatException>(() => engine.Documents.Codecs.ProbeAsync(none, Ct));
            Assert.Equal("", gi.LastExtension);
            Assert.Equal(3, gi.ProbeCalls);
        }
        finally
        {
            File.Delete(wrong);
            File.Delete(upper);
            File.Delete(none);
        }
    }

    [Fact]
    public async Task AWebPFile_WithNoWebPPlugin_StillThrowsCodecUnavailable_EvenWithAGreedyPlugin()
    {
        var greedy = Greedy(".webp");
        await using var engine = NewEngine(greedy);
        var size = new SizeI(8, 8);
        string path = await WriteAsync(".webp", FixtureWebP.Encode(SyntheticImage.Gradient(size.Width, size.Height), size));
        try
        {
            await Assert.ThrowsAsync<CodecUnavailableException>(() => engine.Documents.OpenAsync(path, ct: Ct));
            Assert.Equal(0, greedy.ProbeCalls);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ANamedFormatPlugin_IsNeverAskedToProbe()
    {
        var webp = new ProbingWebPPlugin();
        await using var engine = NewEngine(webp);
        string path = await WriteAsync(".webp", Picture(GiMagic, new SizeI(4, 4)));
        try
        {
            await Assert.ThrowsAsync<UnsupportedFormatException>(() => engine.Documents.Codecs.ProbeAsync(path, Ct));
            Assert.Equal(0, webp.ProbeCalls);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AFileTooShortForTheMagic_IsRefused_NotRead()
    {
        var gi = new FixturePluginCodec("gi", GiMagic, ".gi");
        await using var engine = NewEngine(gi);
        string path = await WriteAsync(".gi", [(byte)'g', (byte)'i']);
        try
        {
            await Assert.ThrowsAsync<UnsupportedFormatException>(() => engine.Documents.Codecs.ProbeAsync(path, Ct));
            Assert.Equal(1, gi.ProbeCalls);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task TheOpenPath_DecodesThroughThePluginTheProbeNamed()
    {
        var gi = new FixturePluginCodec("gi", GiMagic, ".gi");
        var ktex = new FixturePluginCodec("ktex", KtexMagic, ".tex");
        await using var engine = NewEngine(gi, ktex);
        var size = new SizeI(40, 24);
        byte[] pixels = SyntheticImage.Gradient(size.Width, size.Height);
        string path = await WriteAsync(".tex", FixturePluginFormat.Encode(KtexMagic, pixels, size));
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);

            Assert.Equal(1, ktex.DecodeCalls);
            Assert.Equal(0, gi.DecodeCalls);
            Assert.Equal(size, result.Document.CurrentRevision.CanvasSize);
            Assert.Empty(result.Warnings);
            var layer = Assert.IsType<RasterLayer>(result.Document.CurrentRevision.Root.Children[0]);
            using var lease = layer.Surface.ReadTile(new TileIndex(0, 0));
            for (int i = 0; i < 8; i++)
                Assert.Equal(pixels[i], lease.Pixels[i]);
            Assert.Same(ktex, engine.Documents.Codecs.PluginFor(FileFormat.Plugin, "ktex"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ATruncatedPluginFile_ReportsMalformed_NotCodecUnavailable()
    {
        var gi = new FixturePluginCodec("gi", GiMagic, ".gi");
        await using var engine = NewEngine(gi);
        byte[] full = Picture(GiMagic, new SizeI(16, 16));
        string path = await WriteAsync(".gi", full[..(full.Length / 2)]);
        try
        {
            await Assert.ThrowsAsync<MalformedFileException>(() => engine.Documents.OpenAsync(path, ct: Ct));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task TheCatalogue_ListsEachPluginFormatRow_ByItsId()
    {
        await using var engine = NewEngine(
            new FixturePluginCodec("gi", GiMagic, ".gi"),
            new FixturePluginCodec("ktex", KtexMagic, ".tex")
        );

        var rows = engine.Documents.Codecs.All.Where(d => d.Format == FileFormat.Plugin).ToList();

        Assert.Equal(new[] { "gi", "ktex" }, rows.Select(d => d.PluginId));
        Assert.Equal(new[] { ".tex" }, rows[1].Extensions);
        Assert.All(rows, d => Assert.True(d.CanDecode));
    }

    // DocumentManager.Open.cs fills HardenedDecode.MetadataBlocks and Blocks (from SystemDecodeResult.MetadataCarrier
    // and Blocks, or PngDecodeResult.Blocks) only on the system-codec and built-in arms of DecodeToSurfaceAsync.
    // A plug-in decode returns from the plug-in arm first with both left default, so neither member can ever
    // describe a FileFormat.Plugin file.
    [Fact]
    public async Task APluginDecode_TakesThePluginArm_AndCarriesNoSourceMetadata()
    {
        var gi = new FixturePluginCodec("gi", GiMagic, ".gi");
        await using var engine = NewEngine(gi);
        string path = await WriteAsync(".gi", Picture(GiMagic, new SizeI(8, 8)));
        try
        {
            var probe = await engine.Documents.Codecs.ProbeAsync(path, Ct);
            var decoded = await engine.Documents.DecodeToSurfaceAsync(path, probe, null, Ct);
            try
            {
                Assert.Equal(1, gi.DecodeCalls);
                Assert.Equal(1, decoded.FrameCount);
                Assert.True(decoded.MetadataBlocks.IsEmpty);
                Assert.True(decoded.Blocks.IsEmpty);
                Assert.Equal(new SizeI(8, 8), decoded.Image.Surface.Size);
            }
            finally
            {
                decoded.Delta.ReleaseAfters();
                decoded.Delta.Dispose();
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class FaultyPlugin(bool probeThrows) : IImageCodecPlugin
    {
        public FileFormat Format => FileFormat.Plugin;
        public string FormatId => "faulty";
        public ImmutableArray<string> Extensions { get; } = [".gi"];
        public bool AdvertisesEncode => false;

        public bool Probe(ReadOnlySpan<byte> header, string extension) =>
            probeThrows ? throw new InvalidOperationException("probe bug") : header.StartsWith(GiMagic);

        public void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct) =>
            throw new InvalidOperationException("decode bug");
    }

    [Fact]
    public async Task AProbeThatThrows_FailsTheProbeAsAFormatError_AndSkipsLaterPlugins()
    {
        var gi = new FixturePluginCodec("gi", GiMagic, ".gi");
        await using var engine = NewEngine(new FaultyPlugin(probeThrows: true), gi);
        string path = await WriteAsync(".gi", Picture(GiMagic, new SizeI(4, 4)));
        try
        {
            var ex = await Assert.ThrowsAsync<FileFormatException>(() => engine.Documents.Codecs.ProbeAsync(path, Ct));

            Assert.IsType<InvalidOperationException>(ex.InnerException);
            Assert.Contains("faulty", ex.Message, StringComparison.Ordinal);
            Assert.Equal(0, gi.ProbeCalls);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ADecodeThatThrows_FailsTheOpenAsAFormatError()
    {
        await using var engine = NewEngine(new FaultyPlugin(probeThrows: false));
        string path = await WriteAsync(".gi", Picture(GiMagic, new SizeI(4, 4)));
        try
        {
            var ex = await Assert.ThrowsAsync<FileFormatException>(() => engine.Documents.OpenAsync(path, ct: Ct));

            Assert.IsType<InvalidOperationException>(ex.InnerException);
            Assert.Contains("faulty", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

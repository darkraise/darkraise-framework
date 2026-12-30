using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Xunit;
using CodecPriority = Darkraise.Imaging.Codecs.CodecPriority;
using CodecRegistry = Darkraise.Imaging.Codecs.CodecRegistry;

namespace Darkraise.Imaging.Tests.Formats;

// Open and place go through EngineOptions.Codecs for every format the document sniffer leaves to it, so a codec the
// host adds is reached by both, and camera raw and the app's own containers are decided before the registry is asked.
public sealed class RegistryOpenPortableTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine(CodecRegistry? codecs = null) =>
        TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Codecs = codecs,
            }
        );

    private static async Task<string> WriteTempAsync(string extension, byte[] bytes)
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}{extension}");
        await File.WriteAllBytesAsync(path, bytes, Ct);
        return path;
    }

    [Fact]
    public async Task Open_AHostCodecsFormat()
    {
        await using var engine = NewEngine(
            CodecRegistry.CreateDefault().ToBuilder().Add(new FixtureWebPCodec(), CodecPriority.Default + 1).Build()
        );
        var size = new SizeI(20, 300);
        byte[] pixels = SyntheticImage.Bgra8(size.Width, size.Height, seed: 23);
        string path = await WriteTempAsync(".webp", FixtureWebP.Encode(pixels, size));
        try
        {
            var opened = await engine.Documents.OpenAsync(path, ct: Ct);
            var layer = Assert.IsType<RasterLayer>(Assert.Single(opened.Document.CurrentRevision.Root.Children));
            Assert.Equal(pixels, ReadBgra(layer.Surface));

            using var placed = await engine.Documents.PlacedSources.LoadAsync(path, null, Ct);
            Assert.Equal(pixels, ReadBgra(placed.Surface));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task RawAndRenamedTiff_AreRoutedBeforeTheRegistry()
    {
        await using var engine = NewEngine();
        (string Extension, ushort Tag)[] raws = [(".cr2", 0x010F), (".nef", 0x010F), (".dng", 0xC612)];
        foreach (var (extension, tag) in raws)
        {
            string raw = await WriteTempAsync(extension, DocumentFormatSnifferTests.MinimalTiff(tag));
            try
            {
                await Assert.ThrowsAsync<NeedsDevelopException>(() => engine.Documents.OpenAsync(raw, ct: Ct));
                await Assert.ThrowsAsync<NeedsDevelopException>(() => engine.Documents.PlacedSources.LoadAsync(raw, null, Ct));
            }
            finally
            {
                File.Delete(raw);
            }
        }

        string renamed = await WriteTempAsync(".nef", DocumentFormatSnifferTests.MinimalTiff());
        try
        {
            // The TIFF codec reads it and finds no pixels in it to decode.
            var ex = await Assert.ThrowsAsync<MalformedFileException>(() => engine.Documents.OpenAsync(renamed, ct: Ct));
            Assert.StartsWith("TIFF page 0", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(renamed);
        }
    }

    private static byte[] ReadBgra(TileSurface surface)
    {
        const int T = TileFormat.TileSize;
        var size = surface.Size;
        var data = new byte[size.Width * size.Height * 4];
        for (int ty = 0; ty < surface.TilesY; ty++)
        for (int tx = 0; tx < surface.TilesX; tx++)
        {
            using var lease = surface.ReadTile(new TileIndex(tx, ty));
            for (int py = 0; py < T && (ty * T) + py < size.Height; py++)
            {
                int width = Math.Min(T, size.Width - (tx * T));
                lease.Pixels.Slice(py * T * 4, width * 4).CopyTo(data.AsSpan(((((ty * T) + py) * size.Width) + (tx * T)) * 4));
            }
        }
        return data;
    }
}

using System.Collections.Immutable;
using System.IO.Compression;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Darkraise.IO;
using Xunit;
using EngineCrc32 = Darkraise.IO.Crc32;

namespace Darkraise.Imaging.Tests.Formats;

// What reading the tile chunks of a .dfp may cost, taken from the tile map: a chunk holds nothing but its tiles, so
// bytes no tile names are not inflated, and one chunk is not inflated without end.
public sealed class DfpChunkWorkTests
{
    private static readonly int TileBytes = TileFormat.Bgra8.BytesPerTile;

    [Fact]
    public async Task A_chunk_that_inflates_past_its_tiles_is_refused()
    {
        byte[] tile = new byte[TileBytes];
        DfpManifest manifest = Manifest((0, 256, 256), [Tile(0, 0, 0, chunk: 0, slice: 0, tile)]);

        await Open(manifest, [tile]);
        await Open(manifest, [new byte[TileBytes + (64 * 1024)]]); // the slack
        var thrown = await Assert.ThrowsAsync<MalformedFileException>(() =>
            Open(manifest, [new byte[TileBytes + (64 * 1024) + 1]])
        );
        Assert.Contains("000001.bin", thrown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_surface_takes_each_chunk_once_however_its_tiles_are_listed()
    {
        // Eight tiles in two chunks, the map alternating between them.
        byte[] tile = new byte[TileBytes];
        byte[] chunk = new byte[4 * TileBytes];
        DfpTileEntry[] entries =
        [
            .. Enumerable.Range(0, 8).Select(i => Tile(0, i % 4, i / 4, chunk: i % 2, slice: 3 - (i / 2), tile)),
        ];
        DfpManifest manifest = Manifest((0, 1024, 512), entries);

        await Open(manifest, [chunk, chunk], FormatReadLimits.Default with { MaxDecodedBytes = 8 * TileBytes });
        await Assert.ThrowsAsync<LimitExceededException>(() =>
            Open(manifest, [chunk, chunk], FormatReadLimits.Default with { MaxDecodedBytes = (8 * TileBytes) - 1 })
        );
    }

    // Two chunks of 31 tiles, all named by surface 0, and further surfaces that each take a tile of both. Every one of
    // them inflates 15.5 MiB for two tiles; the map accounts for 64 MiB and twice those bytes, 95 MiB together.
    [Theory]
    [InlineData(5, false)]
    [InlineData(6, true)]
    public async Task Chunks_read_again_and_again_are_refused(int surfaces, bool refused)
    {
        const int PerChunk = 31;
        byte[] tile = new byte[TileBytes];
        byte[] chunk = new byte[PerChunk * TileBytes];
        var entries = new List<DfpTileEntry>();
        for (int i = 0; i < 2 * PerChunk; i++)
            entries.Add(Tile(0, i % 8, i / 8, i / PerChunk, i % PerChunk, tile));
        for (int s = 1; s <= surfaces; s++)
        {
            entries.Add(Tile(s, 0, 0, chunk: 0, slice: 0, tile));
            entries.Add(Tile(s, 1, 0, chunk: 1, slice: 0, tile));
        }
        (int, int, int)[] sizes = [(0, 2048, 2048), .. Enumerable.Range(1, surfaces).Select(s => (s, 512, 256))];
        DfpManifest manifest = Manifest(sizes, entries);

        if (!refused)
        {
            await Open(manifest, [chunk, chunk]);
            return;
        }
        var thrown = await Assert.ThrowsAsync<MalformedFileException>(() => Open(manifest, [chunk, chunk]));
        Assert.Contains("the tile map accounts for", thrown.Message, StringComparison.Ordinal);
    }

    // The reader asks for surfaces in the order the writer took them, so a file it wrote inflates each chunk once: half
    // of what the bound allows on top of its 64 MiB.
    [Fact]
    public async Task A_written_file_inflates_each_chunk_once()
    {
        TileStore store = TileStore.CreateForTests(1L << 28);
        var deltas = new List<TileDeltaSet>();
        var canvas = new SizeI(1024, 768);
        var layers = Enumerable
            .Range(1, 3)
            .Select(i =>
            {
                var mask = new LayerMask(
                    MaskSurface.FromSurface(Noise(store, canvas, TileFormat.Alpha8, deltas)),
                    0,
                    default,
                    true,
                    true
                );
                return (LayerNode)
                    new RasterLayer(
                        TestDocs.Common((uint)i, $"r{i}") with
                        {
                            Mask = mask,
                        },
                        Noise(store, canvas, TileFormat.Bgra8, deltas),
                        default
                    );
            });
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            canvas,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(canvas).WithChildren([.. layers])
        );
        foreach (TileDeltaSet delta in deltas)
        {
            delta.ReleaseAfters();
            delta.Dispose();
        }
        using var file = new MemoryStream();
        new DfpWriter(store, new ColorEngine(), TestEngines.Text).Write(
            file,
            revision,
            new DfpSaveOptions(),
            null,
            null,
            TestContext.Current.CancellationToken
        );
        revision.Release();
        long[] chunks;
        using (var zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true))
            chunks = [.. zip.Entries.Where(e => e.FullName.StartsWith("tiles/", StringComparison.Ordinal)).Select(e => e.Length)];
        Assert.Equal(2, chunks.Length);

        await Read(file, FormatReadLimits.Default with { MaxDecodedBytes = chunks.Sum() });
    }

    private static TileSurface Noise(TileStore store, SizeI size, TileFormat format, List<TileDeltaSet> deltas)
    {
        var random = new Random(deltas.Count);
        using var writer = new SurfaceWriter(TileSurface.CreateUniform(size, format, 0ul, store), store);
        for (int y = 0; y < size.Height / TileFormat.TileSize; y++)
        for (int x = 0; x < size.Width / TileFormat.TileSize; x++)
            random.NextBytes(writer.GetTileSpan(new TileIndex(x, y)));
        TileSurface surface = writer.Complete(out TileDeltaSet delta);
        deltas.Add(delta);
        return surface;
    }

    [Fact]
    public async Task A_tile_longer_than_any_encoded_tile_is_refused()
    {
        byte[] stored = new byte[TileBytes + (TileBytes / 1000) + 65];
        DfpManifest manifest = Manifest((0, 256, 256), [Tile(0, 0, 0, chunk: 0, slice: 0, stored)]);

        var thrown = await Assert.ThrowsAsync<MalformedFileException>(() => Open(manifest, [stored]));
        Assert.Contains("an encoded tile has at most", thrown.Message, StringComparison.Ordinal);
    }

    private static DfpTileEntry Tile(int surface, int x, int y, int chunk, int slice, byte[] stored) =>
        new(surface, x, y, "Raw", chunk, (long)slice * TileBytes, stored.Length, EngineCrc32.Compute(stored), 0);

    private static DfpManifest Manifest((int Id, int Width, int Height) surface, IEnumerable<DfpTileEntry> tiles) =>
        Manifest([surface], tiles);

    // One raster layer a surface, on a canvas of 256x256.
    private static DfpManifest Manifest((int Id, int Width, int Height)[] surfaces, IEnumerable<DfpTileEntry> tiles) =>
        new()
        {
            Canvas = new DfpCanvas(256, 256, 72, "Bpc8", "Rgb", "U8", "sRGB"),
            Root = new DfpGroupDto
            {
                Id = 0,
                Name = "Root",
                BlendMode = "PassThrough",
                Children =
                [
                    .. surfaces.Select(s => new DfpRasterDto
                    {
                        Id = (uint)(s.Id + 1),
                        Name = $"r{s.Id}",
                        BlendMode = "Normal",
                        SurfaceId = s.Id,
                    }),
                ],
            },
            Surfaces = [.. surfaces.Select(s => new DfpSurfaceDto(s.Id, s.Width, s.Height, "Bgra8"))],
            TileMap = new DfpTileMap([.. tiles]),
        };

    private static async Task Open(DfpManifest manifest, byte[][] chunks, FormatReadLimits? limits = null)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (Stream e = zip.CreateEntry("mimetype", CompressionLevel.NoCompression).Open())
                e.Write("application/x-darkfoto"u8);
            using (Stream m = zip.CreateEntry("manifest.json", CompressionLevel.Optimal).Open())
                System.Text.Json.JsonSerializer.Serialize(m, manifest, DfpJsonContext.Default.DfpManifest);
            for (int i = 0; i < chunks.Length; i++)
            {
                using Stream c = zip.CreateEntry($"tiles/{i + 1:D6}.bin", CompressionLevel.Fastest).Open();
                c.Write(chunks[i]);
            }
        }
        await Read(ms, limits);
    }

    private static async Task Read(MemoryStream file, FormatReadLimits? limits)
    {
        file.Position = 0;
        await using EngineRuntime engine = TestEngines.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off });
        await new DfpReader(new DeflateTileCodec(), 2, limits).ReadAsync(
            file,
            engine,
            null,
            TestContext.Current.CancellationToken
        );
    }
}

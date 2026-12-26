using System.Collections.Immutable;
using System.IO.Compression;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Psd;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.Imaging.Tests.Formats.Psd;
using Darkraise.Imaging.Tiles;
using Xunit;
using EngineCrc32 = Darkraise.IO.Crc32;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Fuzzing;

// The targets of the document formats' readers: psd-read, dfp-read and dcp-read.
public sealed class FormatReadTargetTests
{
    // A replay's deadline is what a campaign's own inputs are held to.
    private static readonly TimeSpan Worst = FuzzOracle.ReplayDeadline;

    [Theory]
    [InlineData("psd-read", "src/Darkraise/Imaging/Formats/Psd", "PsdReadTarget.cs")]
    [InlineData("dfp-read", "src/Darkraise/Imaging/Formats/Dfp", "DfpReadTarget.cs")]
    [InlineData("dcp-read", "src/Darkraise/Imaging/Formats/Dcp/DcpReader.cs", "DcpReadTarget.cs")]
    public void The_target_is_registered_with_its_sources_and_dictionary(string id, string reader, string file)
    {
        FuzzTarget target = Target(id);

        Assert.Equal(id + ".dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Null(target.Expected);
        Assert.Contains(reader, target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/" + file, target.SourcePaths);
        Assert.True(File.Exists(Path.Combine(Store(id), id + ".dict")));
    }

    // With DARKRAISE_WRITE_FUZZ_SEEDS set the committed seeds are written again; their deflate streams follow the
    // runtime's zlib, so they are not compared byte for byte.
    [Theory]
    [InlineData("psd-read")]
    [InlineData("dfp-read")]
    [InlineData("dcp-read")]
    public async Task Every_seed_is_read_and_none_is_refused_that_should_open(string id)
    {
        string folder = Path.Combine(Store(id), "seeds");
        Dictionary<string, byte[]> built = Seeds(id);
        if (Environment.GetEnvironmentVariable("DARKRAISE_WRITE_FUZZ_SEEDS") is { Length: > 0 })
        {
            Directory.CreateDirectory(folder);
            foreach ((string name, byte[] bytes) in built)
                File.WriteAllBytes(Path.Combine(folder, name), bytes);
        }

        string[] files = Directory.GetFiles(folder);
        Assert.Equal(
            built.Keys.Order(StringComparer.Ordinal),
            files.Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)
        );
        foreach (string file in files)
        {
            FuzzVerdict verdict = Evaluate(id, File.ReadAllBytes(file), Worst);
            string name = Path.GetFileName(file);
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{name}: {verdict.Kind} {verdict.Message}");
            Assert.True(await Opens(id, File.ReadAllBytes(file)) != name.StartsWith("bad-", StringComparison.Ordinal), name);
        }
    }

    [Fact]
    public void The_slowest_psd_the_limits_admit_passes_within_its_budgets()
    {
        // 64 layers of one megapixel, each with one deflated plane: 64 MiB of planes, and 64 surfaces to fill.
        var bounds = new RectI(0, 0, 1024, 1024);
        byte[] samples = new byte[1024 * 1024];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = (byte)(i / 1024 % 2);
        PsdFixture.Channel[] plane = [new(0, PsdFixture.Plane(3, 1024, samples))];
        PsdFixture.Layer[] layers = [.. Enumerable.Range(0, 64).Select(i => new PsdFixture.Layer($"l{i}", bounds, plane))];
        byte[] composite = [0, 1, .. Enumerable.Repeat<byte[]>([0, 16], 3 * 1024).SelectMany(b => b), .. Rows()];
        byte[] file = PsdFixture.Document(new SizeI(1024, 1024), 8, layers, composite: composite);
        Assert.True(file.Length <= PsdReadTarget.MaxFileBytes, $"the file is {file.Length} bytes");

        AssertPasses("psd-read", file);

        static byte[] Rows() =>
            [
                .. Enumerable
                    .Repeat<byte[]>([.. Enumerable.Repeat<byte[]>([129, 7], 8).SelectMany(b => b)], 3 * 1024)
                    .SelectMany(b => b),
            ];
    }

    [Fact]
    public void The_slowest_dfp_the_limits_admit_passes_within_its_budgets()
    {
        // 256 tiles over 16 surfaces, 64 MiB decoded, every one of them the same few hundred stored bytes.
        byte[] tile = new byte[TileFormat.Bgra8.BytesPerTile];
        for (int i = 0; i < tile.Length; i++)
            tile[i] = (byte)(i % 7);
        byte[] encoded = new byte[new DeflateTileCodec().MaxEncodedLength(TileFormat.Bgra8)];
        TileEncoding encoding = new DeflateTileCodec().Encode(tile, encoded, out int length);
        Assert.Equal(TileEncoding.Deflate, encoding);
        byte[] stored = encoded[..length];
        uint crc = EngineCrc32.Compute(stored);
        IEnumerable<DfpTileEntry> tiles =
            from s in Enumerable.Range(0, 16)
            from t in Enumerable.Range(0, 16)
            select new DfpTileEntry(s, t % 4, t / 4, "Deflate", 0, 0, stored.Length, crc, 0);
        byte[] file = Dfp(
            Manifest([.. Enumerable.Range(0, 16).Select(s => new DfpSurfaceDto(s, 1024, 1024, "Bgra8"))], tiles),
            stored
        );

        AssertPasses("dfp-read", file);
    }

    // Before a tag was read once, each of these entries copied the table.
    [Fact]
    public void A_dcp_that_repeats_a_table_4000_times_reads_it_once()
    {
        byte[] file = RepeatedTable(entries: 4000, tableBytes: 900_000);

        FuzzVerdict verdict = AssertPasses("dcp-read", file);

        Assert.True(verdict.HeapBytes < 8_000_000, $"the profile allocated {verdict.HeapBytes} bytes");
    }

    [Theory]
    [InlineData("psd-read")]
    [InlineData("dfp-read")]
    [InlineData("dcp-read")]
    public void A_cut_or_foreign_file_passes(string id)
    {
        byte[] whole = Seeds(id).First(seed => !seed.Key.StartsWith("bad-", StringComparison.Ordinal)).Value;
        AssertPasses(id, []);
        AssertPasses(id, "not a document"u8.ToArray());
        foreach (int length in new[] { 1, 8, whole.Length / 2, whole.Length - 1 })
            AssertPasses(id, whole[..length]);
    }

    // The targets of a PSD and a .dfp catch a refusal to look at the store after it, so this asks the readers.
    private static async Task<bool> Opens(string id, byte[] file)
    {
        try
        {
            switch (id)
            {
                case "psd-read":
                    PsdLayerImporter.BuildRevision(file, TileStore.CreateForTests(1L << 28), 72, _ => { }, default).Release();
                    break;
                case "dfp-read":
                    await using (EngineRuntime engine = TestEngines.Create(new EngineOptions { WorkerThreads = 1 }))
                        await new DfpReader().ReadAsync(new MemoryStream(file), engine, null, default);
                    break;
                default:
                    DcpReader.Read(file);
                    break;
            }
            return true;
        }
        catch (FileFormatException)
        {
            return false;
        }
    }

    private static FuzzVerdict AssertPasses(string id, byte[] input)
    {
        FuzzVerdict verdict = Evaluate(id, input, Worst);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        return verdict;
    }

    private static FuzzVerdict Evaluate(string id, byte[] input, TimeSpan deadline)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(Target(id), input, deadline);
    }

    private static FuzzTarget Target(string id) => FuzzTargets.Find(id) ?? throw new InvalidOperationException($"no {id}");

    private static string Store(string id) => VerificationAssets.Path(Path.Combine("fuzz", id));

    // A file whose name starts with bad- is one the reader refuses.
    private static Dictionary<string, byte[]> Seeds(string id) =>
        id switch
        {
            "psd-read" => PsdSeeds(),
            "dfp-read" => DfpSeeds(),
            _ => DcpSeeds(),
        };

    private static Dictionary<string, byte[]> PsdSeeds()
    {
        var seeds = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var canvas = new SizeI(12, 9);
        var bounds = new RectI(-1, 2, 5, 4);
        foreach (int depth in new[] { 8, 16 })
        {
            for (int method = 0; method <= 3; method++)
                seeds[$"depth{depth}-method{method}.psd"] = PsdFixture.Document(
                    canvas,
                    depth,
                    [new("layer", bounds, Channels(method, depth, 5, 4, -1, 0, 1, 2))],
                    relocated: depth == 16
                );
        }
        var mask = new RectI(1, 1, 3, 3);
        var empty = new RectI(0, 0, 0, 0);
        PsdFixture.Channel[] none = Channels(0, 8, 0, 1, -1, 0, 1, 2);
        seeds["groups-mask-blend.psd"] = PsdFixture.Document(
            canvas,
            8,
            [
                new("</Layer group>", empty, none) { Section = 3 },
                new("masked", bounds, [.. Channels(1, 8, 5, 4, 0, 1, 2), .. Channels(2, 8, 3, 3, -2)])
                {
                    Mask = mask,
                    BlendKey = "mul ",
                },
                new("unknown blend", bounds, Channels(1, 8, 5, 4, 0, 1, 2)) { BlendKey = "zzzz" },
                new("group", empty, none) { Section = 1, BlendKey = "pass" },
            ]
        );
        return seeds;

        static PsdFixture.Channel[] Channels(int method, int depth, int width, int height, params short[] ids) =>
            [
                .. ids.Select(id => new PsdFixture.Channel(
                    id,
                    PsdFixture.Plane(
                        method,
                        height,
                        [.. Enumerable.Range(0, width * height * depth / 8).Select(i => (byte)((i * 37) + id))]
                    )
                )),
            ];
    }

    private static Dictionary<string, byte[]> DfpSeeds()
    {
        var seeds = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (ColorDepth depth in new[] { ColorDepth.Bpc8, ColorDepth.Bpc16 })
        {
            var (store, revision) = TestDocs.KitchenSink(depth);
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
            seeds[$"every-kind-{depth}.dfp"] = file.ToArray();
        }
        byte[] raw = new byte[TileFormat.Bgra8.BytesPerTile];
        raw[5] = 1;
        seeds["raw-and-uniform.dfp"] = Dfp(
            Manifest(
                [new DfpSurfaceDto(0, 300, 200, "Bgra8")],
                [
                    new DfpTileEntry(0, 0, 0, "Raw", 0, 0, raw.Length, EngineCrc32.Compute(raw), 0),
                    new DfpTileEntry(0, 1, 0, "Uniform", 0, 0, 0, 0, 0xFF10_2030),
                ]
            ),
            raw
        );
        seeds["bad-newer.dfp"] = TestDocs.DfpBytesWithMinReader(9).ToArray();
        seeds["bad-crc.dfp"] = Dfp(
            Manifest([new DfpSurfaceDto(0, 16, 16, "Bgra8")], [new DfpTileEntry(0, 0, 0, "Deflate", 0, 0, 4, 1, 0)]),
            [1, 2, 3, 4]
        );
        return seeds;
    }

    private static Dictionary<string, byte[]> DcpSeeds() =>
        new(StringComparer.Ordinal)
        {
            ["minimal.dcp"] = DcpTestFixtures.WellFormedMinimal(),
            ["names.dcp"] = DcpTestFixtures.WithNames("A profile", "A camera"),
            ["curve.dcp"] = DcpTestFixtures.WithToneCurve(5),
            ["one-map.dcp"] = DcpTestFixtures.WithSingleHueSatMap(),
            ["look-table.dcp"] = DcpTestFixtures.WithLookTableEncoding(1),
            ["encodings.dcp"] = DcpTestFixtures.WithSplitTableEncodings(),
            ["bad-truncated.dcp"] = DcpTestFixtures.Truncated(),
            ["bad-two-only.dcp"] = DcpTestFixtures.WithHueSatMapTwoOnly(),
        };

    // One raster layer a surface.
    private static DfpManifest Manifest(DfpSurfaceDto[] surfaces, IEnumerable<DfpTileEntry> tiles) =>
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
                        Id = (uint)(s.SurfaceId + 1),
                        Name = $"r{s.SurfaceId}",
                        BlendMode = "Normal",
                        SurfaceId = s.SurfaceId,
                    }),
                ],
            },
            Surfaces = [.. surfaces],
            TileMap = new DfpTileMap([.. tiles]),
        };

    private static byte[] Dfp(DfpManifest manifest, byte[] chunk)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write("mimetype", "application/x-darkfoto"u8);
            Write(
                "manifest.json",
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(manifest, DfpJsonContext.Default.DfpManifest)
            );
            Write("tiles/000001.bin", chunk);

            void Write(string name, ReadOnlySpan<byte> bytes)
            {
                using Stream entry = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
                entry.Write(bytes);
            }
        }
        return stream.ToArray();
    }

    // A profile whose directory names one float table again and again.
    private static byte[] RepeatedTable(int entries, int tableBytes)
    {
        int table = 8 + 2 + (12 * entries) + 4;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("IIRC"u8);
        writer.Write(8);
        writer.Write((ushort)entries);
        for (int i = 0; i < entries; i++)
        {
            writer.Write((ushort)0xC6FA);
            writer.Write((ushort)11);
            writer.Write(tableBytes / 4);
            writer.Write(table);
        }
        writer.Write(0);
        writer.Write(new byte[tableBytes]);
        return stream.ToArray();
    }
}

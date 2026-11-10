using System.Text.Json;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class DfpSliceManifestTests
{
    private const string WithoutSlices = """
        {"version":1,"minReader":1,"canvas":{"width":8,"height":8,"ppi":72,"colorDepth":"Bpc8",
          "colorType":"Rgb","pixelDepth":"U8","profileRef":"sRGB"},
         "root":{"kind":"group","id":0,"children":[]},
         "tileMap":{"entries":[]}}
        """;

    private const string WithSlices = """
        {"version":1,"minReader":1,"canvas":{"width":8,"height":8,"ppi":72,"colorDepth":"Bpc8",
          "colorType":"Rgb","pixelDepth":"U8","profileRef":"sRGB"},
         "root":{"kind":"group","id":0,"children":[]},
         "slices":[{"id":4,"name":"hat.tex","x":-3,"y":10,"width":64,"height":32,"futureSliceField":"keep"}],
         "tileMap":{"entries":[]}}
        """;

    [Fact]
    public void AManifestWithoutSlices_ReadsAsNone_AndIsWrittenBackWithoutASlicesMember()
    {
        var manifest = JsonSerializer.Deserialize(WithoutSlices, DfpJsonContext.Default.DfpManifest)!;

        Assert.True(manifest.Slices is null or { Length: 0 });
        string written = JsonSerializer.Serialize(manifest, DfpJsonContext.Default.DfpManifest);
        using var doc = JsonDocument.Parse(written);
        Assert.False(doc.RootElement.TryGetProperty("slices", out _));
    }

    [Fact]
    public void ASliceEntry_KeepsEveryFieldAndAnUnknownMember()
    {
        var manifest = JsonSerializer.Deserialize(WithSlices, DfpJsonContext.Default.DfpManifest)!;

        var slice = Assert.Single(manifest.Slices!);
        Assert.Equal(new DfpSliceDto(4, "hat.tex", -3, 10, 64, 32), slice with { Unknown = null });
        Assert.True(slice.Unknown!.ContainsKey("futureSliceField"));
        string written = JsonSerializer.Serialize(manifest, DfpJsonContext.Default.DfpManifest);
        using var doc = JsonDocument.Parse(written);
        Assert.True(doc.RootElement.GetProperty("slices")[0].TryGetProperty("futureSliceField", out _));
    }

    [Fact]
    public void FromManifest_BuildsTheRevisionsSlices_AndReadsAbsentSlicesAsEmpty()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 512);
        try
        {
            var collector = new SurfaceCollector();
            var manifest = new DfpDocumentSerializer().ToManifest(revision, collector);
            Assert.Null(manifest.Slices);
            var warnings = new List<ImportWarning>();
            using var resolver = new InMemoryTileResolver(manifest.TileMap, collector, store);

            var plain = new DfpDocumentSerializer().FromManifest(manifest, resolver, warnings.Add, out _);
            Assert.False(plain.Slices.IsDefault);
            Assert.Empty(plain.Slices);
            plain.Release();

            var withSlices = manifest with
            {
                Slices = [new DfpSliceDto(5, "a b", 1, 2, 3, 4), new DfpSliceDto(9, "a b", -7, 0, 5, 6)],
            };
            using var resolverWithSlices = new InMemoryTileResolver(withSlices.TileMap, collector, store);
            var rebuilt = new DfpDocumentSerializer().FromManifest(withSlices, resolverWithSlices, warnings.Add, out _);
            try
            {
                Assert.Equal(
                    new[]
                    {
                        new Slice(new SliceId(5), "a b", new RectI(1, 2, 3, 4)),
                        new Slice(new SliceId(9), "a b", new RectI(-7, 0, 5, 6)),
                    },
                    rebuilt.Slices.ToArray()
                );
            }
            finally
            {
                rebuilt.Release();
            }
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public void FromManifest_DroppedSliceWarning_KeepsAnUntrustedNameShortAndOnOneLine()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 512);
        try
        {
            var collector = new SurfaceCollector();
            var manifest = new DfpDocumentSerializer().ToManifest(revision, collector);
            var damaged = manifest with { Slices = [new DfpSliceDto(1, "a\r\nb" + new string('x', 5000), 0, 0, -1, 8)] };
            var warnings = new List<ImportWarning>();
            using var resolver = new InMemoryTileResolver(damaged.TileMap, collector, store);

            var rebuilt = new DfpDocumentSerializer().FromManifest(damaged, resolver, warnings.Add, out _);
            try
            {
                string message = Assert.Single(warnings).Message;
                Assert.Equal($"Slice 1 \"a  b{new string('x', 60)}…\" was dropped: its size is negative.", message);
            }
            finally
            {
                rebuilt.Release();
            }
        }
        finally
        {
            revision.Release();
        }
    }

    private static string DroppedSliceWarning(string name)
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 512);
        try
        {
            var collector = new SurfaceCollector();
            var manifest = new DfpDocumentSerializer().ToManifest(revision, collector);
            var damaged = manifest with { Slices = [new DfpSliceDto(3, name, 0, 0, -1, 8)] };
            var warnings = new List<ImportWarning>();
            using var resolver = new InMemoryTileResolver(damaged.TileMap, collector, store);

            new DfpDocumentSerializer().FromManifest(damaged, resolver, warnings.Add, out _).Release();

            return Assert.Single(warnings).Message;
        }
        finally
        {
            revision.Release();
        }
    }

    [Theory]
    [InlineData(0x000A)]
    [InlineData(0x2028)]
    [InlineData(0x2029)]
    [InlineData(0x202E)]
    [InlineData(0x2066)]
    public void ADroppedSlicesName_LosesCharactersThatBreakALineBasedLog(int codePoint)
    {
        string name = "a" + char.ConvertFromUtf32(codePoint) + "b";

        Assert.Equal("Slice 3 \"a b\" was dropped: its size is negative.", DroppedSliceWarning(name));
    }

    [Fact]
    public void ADroppedSlicesLongName_IsNotCutBetweenASurrogatePair()
    {
        string letters = new('a', 63);
        string name = letters + char.ConvertFromUtf32(0x1F600) + "b";

        Assert.Equal($"Slice 3 \"{letters}…\" was dropped: its size is negative.", DroppedSliceWarning(name));
    }

    [Fact]
    public void FromManifest_DropsInvalidSlicesWithOneWarningEach_AndKeepsTheRest()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 512);
        try
        {
            var collector = new SurfaceCollector();
            var manifest = new DfpDocumentSerializer().ToManifest(revision, collector);
            var damaged = manifest with
            {
                Slices =
                [
                    new DfpSliceDto(1, "keep", 0, 0, 8, 8),
                    null!,
                    new DfpSliceDto(2, null!, 0, 0, 8, 8),
                    new DfpSliceDto(3, "negative-width", 0, 0, -1, 8),
                    new DfpSliceDto(4, "negative-height", 0, 0, 8, -1),
                    new DfpSliceDto(5, "overflow-x", int.MaxValue - 3, 0, 8, 8),
                    new DfpSliceDto(6, "overflow-y", 0, int.MaxValue, 8, 1),
                    new DfpSliceDto(7, "zero", 4, 4, 0, 0),
                    new DfpSliceDto(1, "repeat", 20, 20, 2, 2),
                    new DfpSliceDto(8, "fits-exactly", int.MaxValue - 8, 0, 8, 8),
                    new DfpSliceDto(9, "bad-first", 0, 0, -1, 1),
                    new DfpSliceDto(9, "good-second", 1, 1, 2, 2),
                    new DfpSliceDto(10, "outside", -50, -50, 8, 8),
                ],
            };
            var warnings = new List<ImportWarning>();
            using var resolver = new InMemoryTileResolver(damaged.TileMap, collector, store);

            var rebuilt = new DfpDocumentSerializer().FromManifest(damaged, resolver, warnings.Add, out _);
            try
            {
                Assert.Equal(
                    new[]
                    {
                        new Slice(new SliceId(1), "keep", new RectI(0, 0, 8, 8)),
                        new Slice(new SliceId(7), "zero", new RectI(4, 4, 0, 0)),
                        new Slice(new SliceId(8), "fits-exactly", new RectI(int.MaxValue - 8, 0, 8, 8)),
                        new Slice(new SliceId(9), "good-second", new RectI(1, 1, 2, 2)),
                        new Slice(new SliceId(10), "outside", new RectI(-50, -50, 8, 8)),
                    },
                    rebuilt.Slices.ToArray()
                );
                Assert.All(warnings, w => Assert.Equal(ImportWarningKind.SliceDropped, w.Kind));
                Assert.Equal(
                    new[]
                    {
                        "An empty slice entry was dropped.",
                        "Slice 2 was dropped: it has no name.",
                        "Slice 3 \"negative-width\" was dropped: its size is negative.",
                        "Slice 4 \"negative-height\" was dropped: its size is negative.",
                        "Slice 5 \"overflow-x\" was dropped: it reaches past the largest coordinate.",
                        "Slice 6 \"overflow-y\" was dropped: it reaches past the largest coordinate.",
                        "Slice 1 \"repeat\" was dropped: its id repeats an earlier slice.",
                        "Slice 9 \"bad-first\" was dropped: its size is negative.",
                    },
                    warnings.Select(w => w.Message).ToArray()
                );
            }
            finally
            {
                rebuilt.Release();
            }
        }
        finally
        {
            revision.Release();
        }
    }
}

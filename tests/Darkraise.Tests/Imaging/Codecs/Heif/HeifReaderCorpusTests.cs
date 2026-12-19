using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Codecs.Avif;
using Darkraise.IO;
using Darkraise.IO.Containers;
using Xunit;
using RectI = Darkraise.Imaging.Primitives.RectI;
using SizeI = Darkraise.Imaging.Primitives.SizeI;

namespace Darkraise.Imaging.Tests.Codecs.Heif;

// The layer's reading of every avif-decode case whose source is the primary item, against the container facts libavif
// parsed: size, crop, orientation, alpha, ICC, nclx and grid layout; Identify runs over an av1C-only header reader, so
// depth and the layer's identify-time refusals are held too. Cases ruled by the layer's own points (C8-C10, C13) or by
// its container checks must fail with their expected type.
public sealed class HeifReaderCorpusTests
{
    private static readonly IReadOnlySet<string> AvifProperties = new HashSet<string>(StringComparer.Ordinal)
    {
        "av1C",
        "a1op",
        "lsel",
        "a1lx",
    };

    private static readonly string[] LayerRefusals =
    [
        "an av01 item without av1C",
        "an image item without ispe",
        "pitm names no item",
        "the container does not parse",
    ];

    public static TheoryData<string> Cases()
    {
        using var corpus = AvifCorpus.Load("avif-decode");
        return [.. corpus.Cases.Where(c => IsItemCase(c) || IsLayerRefusal(c)).Select(c => c.GetProperty("id").GetString()!)];
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Reads_the_case_as_libavif_does(string id)
    {
        using var corpus = AvifCorpus.Load("avif-decode");
        JsonElement row = corpus.Cases.Single(c => c.GetProperty("id").GetString() == id);
        byte[] file = File.ReadAllBytes(
            VerificationAssets.Path($"conformance/avif-decode/{row.GetProperty("file").GetString()}")
        );
        if (IsLayerRefusal(row))
        {
            string expected = row.GetProperty("expected").GetProperty("exception").GetString()!;
            Exception error = Assert.ThrowsAny<Exception>(() => Identify(file));
            Assert.Equal(expected, error.GetType().Name);
            return;
        }

        (HeifImageDescription description, ImageInfo info) = Identify(file);
        // A file libavif refuses and the ruling decodes has its refusal for facts: reading it is the ruling's verdict.
        if (
            !row.TryGetProperty("facts", out JsonElement facts)
            || facts.ValueKind != JsonValueKind.Object
            || facts.TryGetProperty("error", out _)
        )
        {
            return;
        }

        Assert.Equal(
            new SizeI(facts.GetProperty("width").GetInt32(), facts.GetProperty("height").GetInt32()),
            description.Primary.Size
        );
        Assert.Equal(facts.GetProperty("depth").GetInt32(), info.BitsPerSample);
        RectI? crop =
            facts.TryGetProperty("crop", out JsonElement c) && c.ValueKind == JsonValueKind.Array
                ? new RectI(c[0].GetInt32(), c[1].GetInt32(), c[2].GetInt32(), c[3].GetInt32())
                : null;
        Assert.Equal(crop, description.Transforms.CleanAperture);
        Assert.Equal(
            ExifOrientation(facts.GetProperty("irot").GetInt32(), facts.GetProperty("imir").GetInt32()),
            info.Orientation
        );
        Assert.Equal(facts.GetProperty("alpha").GetBoolean(), description.Alpha is not null);
        Assert.Equal(facts.GetProperty("premultiplied").GetBoolean(), description.Alpha?.Premultiplied ?? false);
        Assert.Equal(facts.GetProperty("icc").GetInt32(), description.IccProfile?.Length ?? 0);
        if (description.Nclx is { } nclx)
        {
            JsonElement cicp = facts.GetProperty("cicp");
            Assert.Equal(
                (cicp[0].GetInt32(), cicp[1].GetInt32(), cicp[2].GetInt32(), facts.GetProperty("range").GetString() == "full"),
                (nclx.Primaries, nclx.Transfer, nclx.Matrix, nclx.FullRange)
            );
        }

        JsonElement? grids = row.TryGetProperty("grids", out JsonElement g) && g.ValueKind == JsonValueKind.Object ? g : null;
        if (description.Primary is HeifGridNode)
        {
            Assert.True(grids?.TryGetProperty($"{description.Primary.ItemId}", out _), $"{id}: the primary grid has no facts");
        }

        foreach (HeifGridNode node in Grids(description.Primary).Concat(Grids(description.Alpha?.Image)))
        {
            if (grids is not { } all || !all.TryGetProperty($"{node.ItemId}", out JsonElement expected))
            {
                continue;
            }

            Assert.Equal(
                (
                    expected.GetProperty("rows").GetInt32(),
                    expected.GetProperty("columns").GetInt32(),
                    expected.GetProperty("outputWidth").GetInt64(),
                    expected.GetProperty("outputHeight").GetInt64()
                ),
                (node.Grid.Rows, node.Grid.Columns, (long)node.Grid.OutputWidth, (long)node.Grid.OutputHeight)
            );
            Assert.Equal(
                expected.GetProperty("tiles").EnumerateArray().Select(t => t.GetUInt32()),
                node.Tiles.Select(t => t.ItemId)
            );
        }
    }

    // D9: a primary item is the source when the case's ruling says so (not a track, not decision 1's fallback).
    private static bool IsItemCase(JsonElement row) =>
        row.GetProperty("expected").GetProperty("outcome").GetString() == "decode"
        && row.GetProperty("ruling").GetString() == "the primary item decodes";

    private static bool IsLayerRefusal(JsonElement row)
    {
        if (row.GetProperty("expected").GetProperty("outcome").GetString() != "exception")
        {
            return false;
        }

        string ruling = row.GetProperty("ruling").GetString()!;
        return ruling.StartsWith("C8:", StringComparison.Ordinal)
            || ruling.StartsWith("C9:", StringComparison.Ordinal)
            || ruling.StartsWith("C10:", StringComparison.Ordinal)
            || ruling.StartsWith("C13:", StringComparison.Ordinal)
            || LayerRefusals.Any(r => ruling.StartsWith(r, StringComparison.Ordinal));
    }

    private static (HeifImageDescription Description, ImageInfo Info) Identify(byte[] file)
    {
        var budget = new HeifDecodeBudget(DecodeLimits.Default);
        HeifImageDescription description = HeifImageReader.Read(
            ByteSource.FromMemory(file),
            budget,
            AvifProperties,
            CancellationToken.None
        );
        var composer = new HeifImageComposer("avif", description, new Av1cHeaders(), budget);
        return (description, composer.Identify(CancellationToken.None));
    }

    private static IEnumerable<HeifGridNode> Grids(HeifImageNode? node) =>
        node switch
        {
            HeifGridNode grid => [grid, .. grid.Tiles.SelectMany(Grids)],
            HeifIdentityNode identity => Grids(identity.Source),
            _ => [],
        };

    // EXIF orientation for libavif's irot angle (quarter turns anticlockwise) and imir axis (0 exchanges top and bottom),
    // -1 for an absent property: the 0th row and column of the stored image as the viewer sees them.
    private static int ExifOrientation(int irot, int imir) =>
        (Math.Max(irot, 0), imir) switch
        {
            (0, -1) => 1,
            (0, 0) => 4,
            (0, _) => 2,
            (1, -1) => 8,
            (1, 0) => 5,
            (1, _) => 7,
            (2, -1) => 3,
            (2, 0) => 2,
            (2, _) => 4,
            (_, -1) => 6,
            (_, 0) => 7,
            _ => 5,
        };

    // A header from av1C's fields and ispe alone: enough for Identify, never for samples.
    private sealed class Av1cHeaders : IHeifCodedImageDecoder
    {
        public YuvHeader ReadHeader(
            HeifItem item,
            ReadOnlyMemory<byte> data,
            ReadOnlyMemory<byte> configuration,
            IReadOnlyList<HeifPropertyAssociation> properties,
            HeifDecodeBudget budget,
            CancellationToken cancellationToken
        )
        {
            byte flags = configuration.Span[2];
            bool high = (flags & 0x40) != 0;
            bool twelve = (flags & 0x20) != 0;
            bool mono = (flags & 0x10) != 0;
            bool x = (flags & 0x08) != 0;
            bool y = (flags & 0x04) != 0;
            int depth = high ? (twelve ? 12 : 10) : 8;
            YuvLayout layout =
                mono ? YuvLayout.Mono
                : x && y ? YuvLayout.Y420
                : x ? YuvLayout.Y422
                : YuvLayout.Y444;
            HeifIspe ispe = properties.Select(p => p.Property).OfType<HeifIspe>().First();
            return new YuvHeader((int)ispe.Width, (int)ispe.Height, layout, depth, depth, null, false);
        }

        public YuvPlanes Decode(
            HeifItem item,
            ReadOnlyMemory<byte> data,
            ReadOnlyMemory<byte> configuration,
            IReadOnlyList<HeifPropertyAssociation> properties,
            HeifDecodeBudget budget,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException("The corpus reader test decodes no samples.");
    }
}

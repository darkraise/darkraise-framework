using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.IO.Containers;
using Xunit;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Codecs.Heic;

// A3: a region of a grid decodes only the tiles it touches and gives the full decode's pixels there.
public sealed class HeicRegionTests
{
    public static TheoryData<int, int, int, int, int> Regions() =>
        new()
        {
            // The grid is 2x2 tiles of 64x64 cropped to 120x100.
            { 0, 0, 32, 32, 1 },
            { 60, 10, 8, 8, 2 },
            { 70, 70, 50, 30, 1 },
            { 50, 50, 20, 20, 4 },
        };

    [Theory]
    [MemberData(nameof(Regions))]
    public void A_region_decodes_only_the_tiles_it_touches(int x, int y, int width, int height, int tiles)
    {
        JsonElement row = HeicCorpus.Row("grid-partial");
        byte[] file = HeicCorpus.File(row);
        var counting = new CountingDecoder();
        HeicCorpus.Opened opened = HeicCorpus.Open(file, counting);
        var region = new RectI(x, y, width, height);
        var part = new MemoryPixelSink();
        opened.Composer.Compose(new DecodeRequest { Region = region }, part, CancellationToken.None);

        Assert.Equal(tiles, counting.Decoded.Count);

        var full = new MemoryPixelSink();
        new HeicCodec().Decode(ByteSource.FromMemory(file), new DecodeRequest(), full, CancellationToken.None);
        int pixel = full.Header!.Format.MinStride(0, 1);
        int fullStride = full.Header.Format.MinStride(0, full.Size.Width);
        int partStride = part.Header!.Format.MinStride(0, width);
        Assert.Equal(region, part.Header.Extent);
        for (int r = 0; r < height; r++)
        {
            Assert.Equal(
                full.Pixels.AsSpan(((y + r) * fullStride) + (x * pixel), width * pixel).ToArray(),
                part.Pixels.AsSpan(r * partStride, partStride).ToArray()
            );
        }
    }

    private sealed class CountingDecoder : IHeifCodedImageDecoder
    {
        private readonly HevcCodedImageDecoder _inner = new();

        public HashSet<uint> Decoded { get; } = [];

        public YuvHeader ReadHeader(
            HeifItem item,
            ReadOnlyMemory<byte> data,
            ReadOnlyMemory<byte> configuration,
            IReadOnlyList<HeifPropertyAssociation> properties,
            HeifDecodeBudget budget,
            CancellationToken cancellationToken
        ) => _inner.ReadHeader(item, data, configuration, properties, budget, cancellationToken);

        public YuvPlanes Decode(
            HeifItem item,
            ReadOnlyMemory<byte> data,
            ReadOnlyMemory<byte> configuration,
            IReadOnlyList<HeifPropertyAssociation> properties,
            HeifDecodeBudget budget,
            CancellationToken cancellationToken
        )
        {
            Decoded.Add(item.Id);
            return _inner.Decode(item, data, configuration, properties, budget, cancellationToken);
        }
    }
}

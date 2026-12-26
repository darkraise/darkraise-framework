using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// A3: a region decode of a grid reads only the tiles the region touches, and gives the pixels of the whole decode
// there. gen-grid is a 192x128 4:2:0 grid of 2x2 tiles of 96x64. The composer widens a region by the chroma
// upsampler's reach (two pixels each way), so a region flush with a tile's edge also reads the tiles past it.
public sealed class AvifGridTests
{
    [Theory]
    [InlineData(0, 0, 94, 62, new long[] { 0 })]
    [InlineData(0, 0, 96, 64, new long[] { 0, 1, 2, 3 })]
    [InlineData(100, 70, 20, 20, new long[] { 3 })]
    [InlineData(90, 10, 20, 10, new long[] { 0, 1 })]
    [InlineData(10, 60, 10, 10, new long[] { 0, 2 })]
    [InlineData(90, 60, 10, 10, new long[] { 0, 1, 2, 3 })]
    [InlineData(0, 0, 192, 128, new long[] { 0, 1, 2, 3 })]
    public void A_region_decodes_only_the_tiles_it_touches(int x, int y, int width, int height, long[] tiles)
    {
        byte[] file = GridFile();
        var codec = new AvifCodec();
        using PixelBuffer whole = Decode(codec, file, null, out _);

        var region = new RectI(x, y, width, height);
        using PixelBuffer part = Decode(codec, file, region, out List<long> decoded);

        Assert.Equal(tiles, decoded);
        Assert.Equal((width, height, whole.Format), (part.Width, part.Height, part.Format));
        int pixelBytes = whole.GetRow(0, 0).Length / whole.Width;
        for (int row = 0; row < height; row++)
        {
            Assert.Equal(
                whole.GetRow(0, y + row).Slice(x * pixelBytes, width * pixelBytes).ToArray(),
                part.GetRow(0, row).ToArray()
            );
        }
    }

    private static PixelBuffer Decode(AvifCodec codec, byte[] file, RectI? region, out List<long> tiles)
    {
        var seen = new List<long>();
        CodecCheckpoints.Hook = (id, position) =>
        {
            if (id == CodecCheckpoints.HeifGridTile)
                seen.Add(position);
        };
        try
        {
            using var sink = new BufferSink();
            codec.Decode(ByteSource.FromMemory(file), new DecodeRequest { Region = region }, sink, CancellationToken.None);
            tiles = seen;
            return sink.TakeBuffer();
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }
    }

    private static byte[] GridFile()
    {
        using var corpus = AvifCorpus.Load("avif-decode");
        var row = corpus.Cases.Single(c => c.GetProperty("id").GetString() == "gen-grid");
        return File.ReadAllBytes(Path.Combine(corpus.Directory, row.GetProperty("file").GetString()!));
    }
}

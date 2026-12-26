using System.IO.Compression;
using Darkraise.Imaging.Formats.Psd;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Psd;

public sealed class PsdCancellationTests
{
    private static readonly CancellationToken Cancelled = new(canceled: true);

    private static byte[] Corpus() => File.ReadAllBytes(VerificationAssets.Path("fuzz/psd-read/seeds/groups-mask-blend.psd"));

    [Fact]
    public void Every_reader_stops_on_a_cancelled_token()
    {
        byte[] file = Corpus();
        TileStore store = TileStore.CreateForTests(1L << 28);

        Assert.Throws<OperationCanceledException>(() => PsdReader.ReadStructure(file, Cancelled));
        Assert.Throws<OperationCanceledException>(() => PsdComposite.DecodeBgra8(file, out _, out _, Cancelled));
        Assert.Throws<OperationCanceledException>(() => PsdCodec.DecodeToSurface(file, store, out _, Cancelled));
        Assert.Throws<OperationCanceledException>(() => PsdLayerImporter.BuildRevision(file, store, 72, _ => { }, Cancelled));
        Assert.Equal(0, store.Pool.ResidentBytes);
    }

    // A layer's planes are decoded whole, so the check inside one channel is what bounds the wait.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void One_channel_stops_on_a_cancelled_token(byte compression)
    {
        // Two rows of three zeros: each a repeat of three under run-length coding, and a zlib stream otherwise.
        byte[] channel = [0, compression, 0, 2, 0, 2, 254, 0, 254, 0];
        if (compression != 1)
        {
            using var stream = new MemoryStream();
            stream.Write([0, compression]);
            using (var zlib = new ZLibStream(stream, CompressionLevel.Optimal, leaveOpen: true))
                zlib.Write(new byte[6]);
            channel = stream.ToArray();
        }
        PsdChannelData.Decode(channel, 3, 2, 8, new byte[6]);

        Assert.Throws<OperationCanceledException>(() => PsdChannelData.Decode(channel, 3, 2, 8, new byte[6], Cancelled));
    }
}

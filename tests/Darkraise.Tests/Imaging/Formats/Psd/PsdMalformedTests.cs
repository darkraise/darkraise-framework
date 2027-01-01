using System.Buffers.Binary;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Psd;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Psd;

public sealed class PsdMalformedTests
{
    private static readonly SizeI Canvas = new(16, 16);

    // One layer of 7x5 pixels at (3, 2), with the channels -1, 0, 1 and 2.
    private static byte[] File()
    {
        using var ms = new MemoryStream();
        PsdWriter.Write(
            ms,
            new PsdDocument(
                Canvas,
                [new PsdLayer("one", new RectI(3, 2, 7, 5), new byte[7 * 5 * 4])],
                new byte[Canvas.Width * Canvas.Height * 4]
            )
        );
        return ms.ToArray();
    }

    private static int ChannelTable(byte[] file)
    {
        byte[] record = [0, 0, 0, 2, 0, 0, 0, 3, 0, 0, 0, 7, 0, 0, 0, 10, 0, 4];
        int at = file.AsSpan().IndexOf(record);
        Assert.True(at > 0);
        return at + record.Length;
    }

    private static void Import(byte[] file, FormatReadLimits? limits = null)
    {
        TileStore store = TileStore.CreateForTests(1L << 28);
        long before = store.Pool.ResidentBytes;
        try
        {
            PsdLayerImporter.BuildRevision(file, store, 72, _ => { }, default, limits).Release();
        }
        finally
        {
            Assert.Equal(before, store.Pool.ResidentBytes);
        }
    }

    // The one count whose absolute value a short cannot hold.
    [Fact]
    public void A_layer_count_of_minus_32768_is_refused()
    {
        byte[] file = File();
        BinaryPrimitives.WriteInt16BigEndian(file.AsSpan(ChannelTable(file) - 20), short.MinValue);

        Assert.Throws<MalformedFileException>(() => Import(file));
    }

    [Fact]
    public void A_repeated_channel_is_refused()
    {
        byte[] file = File();
        Import(file);

        BinaryPrimitives.WriteInt16BigEndian(file.AsSpan(ChannelTable(file) + 6), -1);

        var thrown = Assert.Throws<MalformedFileException>(() => Import(file));
        Assert.Contains("channel -1 twice", thrown.Message, StringComparison.Ordinal);
    }

    // The four channels become spot channels, which are not colour: the layer is opaque black, and holds no tile.
    [Fact]
    public void A_layer_without_a_colour_channel_costs_no_pixels()
    {
        byte[] file = File();
        int table = ChannelTable(file);
        for (int i = 0; i < 4; i++)
            BinaryPrimitives.WriteInt16BigEndian(file.AsSpan(table + (6 * i)), (short)(10 + i));
        TileStore store = TileStore.CreateForTests(1L << 28);

        DocumentRevision revision = PsdLayerImporter.BuildRevision(file, store, 72, _ => { }, default);

        var layer = Assert.IsType<RasterLayer>(revision.Root.Children[0]);
        Assert.Equal(new SizeI(7, 5), layer.Surface.Size);
        Assert.True(layer.Surface.TryGetUniform(new TileIndex(0, 0), out ulong value));
        Assert.Equal(0xFF00_0000ul, value);
        Assert.Equal(0, store.Pool.ResidentBytes);
        revision.Release();
    }

    [Theory]
    [InlineData(26)] // colour mode data
    [InlineData(30)] // image resources
    [InlineData(34)] // layer and mask information
    public void A_length_no_buffer_can_hold_is_refused_by_name(int at)
    {
        byte[] file = File();
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(at), 0x8000_0010);

        var thrown = Assert.Throws<MalformedFileException>(() => PsdReader.ReadStructure(file));
        Assert.Contains("2147483664", thrown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_limits_bound_the_canvas_the_layers_and_the_decoded_bytes()
    {
        byte[] file = File();
        FormatReadLimits limits = FormatReadLimits.Default;
        // Four planes of 35 samples.
        Import(file, new FormatReadLimits(256, 1, 140));

        Assert.Throws<LimitExceededException>(() => Import(file, limits with { MaxDecodedBytes = 139 }));
        Assert.Throws<MalformedFileException>(() => Import(file, limits with { MaxCanvasPixels = 255 }));
        Assert.Throws<MalformedFileException>(() => Import(file, limits with { MaxLayers = 0 }));

        PsdCodec.DecodeCompositeBgra8(file, out _, out _, default, limits with { MaxDecodedBytes = 1024 });
        Assert.Throws<LimitExceededException>(() =>
            PsdCodec.DecodeCompositeBgra8(file, out _, out _, default, limits with { MaxDecodedBytes = 1023 })
        );
    }
}

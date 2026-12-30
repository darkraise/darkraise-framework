using System.Numerics;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

// What a damaged, cut or hostile codestream decodes to. An empty packet is one zero bit; a tile whose packets are all
// empty is mid-gray, a tile the file does not hold zero.
public class Jpeg2000DamageTests
{
    // Of an 8-bit block's nine bit planes with one coding pass and seven bytes: the bits 1 (the packet holds something),
    // 1 (the block is included), 1 (no plane is missing), 0 (one pass), 0 (three bits of length) and 111.
    private const byte SevenBytes = 0xE7;

    [Fact]
    public void A_tile_the_file_does_not_hold_is_zero()
    {
        DecodedPicture picture = Decode(TwoTiles(CodestreamBytes.TilePart(0, 0, 1, [], 0x00)));

        Assert.Equal([.. Enumerable.Repeat(128, 64)], Tile(picture, 0));
        Assert.Equal(new int[64], Tile(picture, 1));
        Assert.Equal(["jpeg2000.truncated"], Codes(picture));
    }

    [Fact]
    public void Packets_missing_at_the_end_of_a_tile_are_empty_ones()
    {
        byte[] file = CodestreamBytes.Join(
            CodestreamBytes.Size(8, 8, 8, 8, 8),
            CodestreamBytes.Coding(1),
            CodestreamBytes.Quantization(1, 8),
            CodestreamBytes.TilePart(0, 0, 1, [], 0x00),
            CodestreamBytes.End
        );

        DecodedPicture picture = Decode(file);

        Assert.Equal([.. Enumerable.Repeat(128, 64)], picture.Components[0].Samples);
        Assert.Equal(["jpeg2000.truncated"], Codes(picture));
    }

    // The packet's body lacks four of its seven bytes: the block is lost, and the other tile is not.
    [Fact]
    public void A_packet_that_passes_its_tile_loses_its_blocks()
    {
        byte[] damaged = TwoTiles(
            CodestreamBytes.TilePart(0, 0, 1, [], SevenBytes, 1, 2, 3),
            CodestreamBytes.TilePart(1, 0, 1, [], [SevenBytes, 1, 2, 3, 4, 5, 6, 7]),
            CodestreamBytes.End
        );

        DecodedPicture picture = Decode(damaged);

        Assert.Equal([.. Enumerable.Repeat(128, 64)], Tile(picture, 0));
        Assert.NotEqual([.. Enumerable.Repeat(128, 64)], Tile(picture, 1));
        Assert.Equal(["jpeg2000.damaged"], Codes(picture));
    }

    // The count of the length's bits grows by one for each one bit before a zero; 0xFF is followed by a stuffed zero.
    [Fact]
    public void A_length_of_more_than_32_bits_ends_the_tile()
    {
        DecodedPicture picture = Decode(
            TwoTiles(
                CodestreamBytes.TilePart(0, 0, 1, [], 0xEF, 0xFF, 0x7F, 0xFF, 0x7F, 0xFF, 0x00, 1, 2, 3),
                CodestreamBytes.TilePart(1, 0, 1, [], 0x00),
                CodestreamBytes.End
            )
        );

        Assert.Equal([.. Enumerable.Repeat(128, 128)], picture.Components[0].Samples);
        Assert.Equal(["jpeg2000.damaged"], Codes(picture));
    }

    // The file is cut in the one bits that count the length's bits. The header is not read to its end, where it would lack
    // bits: it is damaged at the 33rd bit of a length, whatever follows.
    [Fact]
    public void A_length_of_more_than_32_bits_is_not_read_on()
    {
        byte[] file = CodestreamBytes.Join(
            CodestreamBytes.Size(8, 8, 8, 8, 8),
            CodestreamBytes.Coding(0),
            CodestreamBytes.Quantization(0, 8),
            CodestreamBytes.TilePart(0, 0, 1, 1000, [], 0xEF, 0xFF, 0x7F, 0xFF, 0x7F, 0xFF, 0x7F, 0xFF, 0x7F)
        );

        DecodedPicture picture = Decode(file);

        Assert.Equal([.. Enumerable.Repeat(128, 64)], picture.Components[0].Samples);
        Assert.Equal(["jpeg2000.truncated", "jpeg2000.damaged"], Codes(picture));
    }

    [Theory]
    [InlineData(0x00, new byte[] { 0x00, 0xFF, 0x92, 0x00, 0xFF, 0x92 }, "")]
    [InlineData(0x00, new byte[] { 0x00, 0xFF, 0x91, 0x00, 0xFF, 0x92 }, "jpeg2000.damaged")]
    [InlineData(0x00, new byte[] { 0x00, 0x00 }, "jpeg2000.damaged")]
    public void A_packet_header_without_its_declared_end_marker_ends_the_tile(int style, byte[] packets, string warnings)
    {
        byte[] file = CodestreamBytes.Join(
            CodestreamBytes.Size(8, 8, 8, 8, 8),
            CodestreamBytes.Segment(0x52, 4, (byte)style, 0, 1, 0, 1, 4, 4, 0, 1),
            CodestreamBytes.Quantization(1, 8),
            CodestreamBytes.TilePart(0, 0, 1, [], packets),
            CodestreamBytes.End
        );

        DecodedPicture picture = Decode(file);

        Assert.Equal([.. Enumerable.Repeat(128, 64)], picture.Components[0].Samples);
        Assert.Equal(warnings, string.Join(' ', Codes(picture)));
    }

    [Fact]
    public void Layers_without_bytes_are_not_walked()
    {
        var packets = new List<long>();
        byte[] file = CodestreamBytes.Join(
            CodestreamBytes.Size(8, 8, 8, 8, 8),
            CodestreamBytes.Segment(0x52, 0, 0, 0xFF, 0xFF, 0, 0, 4, 4, 0, 1),
            CodestreamBytes.Quantization(0, 8),
            CodestreamBytes.TilePart(0, 0, 1, []),
            CodestreamBytes.End
        );
        Jpeg2000Checkpoints.Hook = (checkpoint, value) =>
        {
            if (checkpoint == Jpeg2000Checkpoint.Packet)
                packets.Add(value);
        };
        try
        {
            Assert.Equal([.. Enumerable.Repeat(128, 64)], Decode(file).Components[0].Samples);
        }
        finally
        {
            Jpeg2000Checkpoints.Hook = null;
        }

        Assert.DoesNotContain(packets, value => value > 0);
    }

    // 1024 x 1024 samples in 65,536 blocks of 4 x 4. The byte 0x80 is a packet that says that it holds something and that
    // its layer is the first of no block, which the root of the inclusion tree says for all of them.
    [Theory]
    [InlineData(200, 200)]
    [InlineData(65535, 1000)]
    public void Packets_that_include_no_block_do_not_look_at_every_block(int layers, int packets)
    {
        byte[] data = [.. Enumerable.Repeat((byte)0x80, packets)];

        // A check in 256 packets and one in 4096 blocks.
        Assert.InRange(PacketChecks(FineBlocks(layers, data)), 1, packets / 256 + 1);
    }

    // One packet includes 65,536 blocks, each with the most zero bit-planes that are counted, one coding pass and no byte.
    [Fact]
    public void A_packet_of_many_blocks_checks_for_cancellation_within_it()
    {
        byte[] header = new byte[1 << 17];
        var writer = new PacketBitWriter(header);
        writer.WriteBit(1);
        for (int y = 0; y < 256; y++)
        for (int x = 0; x < 256; x++)
        {
            // The nodes whose first block this is.
            int nodes = Math.Min(BitOperations.TrailingZeroCount(x | y | 256), 8);
            writer.WriteBits((1u << nodes + 1) - 1, nodes + 1);
            if ((x | y) == 0)
                for (int plane = 0; plane < 999; plane++)
                    writer.WriteBit(0);
            // One pass, three bits of length, and 0.
            writer.WriteBits(0, 5);
        }
        writer.Align();

        int checks = PacketChecks(FineBlocks(1, header[..writer.Position]));

        // One for each 4096 blocks visited, and for each 4096 taken over.
        Assert.InRange(checks, 1 + 65536 / 4096, 1 + 2 * 65536 / 4096);
    }

    // Behind 65,534 empty packets, 256 blocks each take 8 KiB of zero bits to say that the last layer is their first.
    [Fact]
    public void A_packet_header_of_many_bits_checks_for_cancellation_within_it()
    {
        const int Layers = 65535;
        byte[] packets = new byte[Layers + 256 * 8300];
        var writer = new PacketBitWriter(packets.AsSpan(Layers - 1));
        writer.WriteBit(1);
        for (int x = 0; x < 256; x++)
        {
            // The nodes above the block whose first block this is.
            int nodes = Math.Min(BitOperations.TrailingZeroCount(x | 256), 8);
            writer.WriteBits((1u << nodes) - 1, nodes);
            for (int layer = 0; layer < Layers - 1; layer++)
                writer.WriteBit(0);
            writer.WriteBit(1);
            writer.WriteBits((1u << nodes + 1) - 1, nodes + 1);
            // One pass, three bits of length, and 0.
            writer.WriteBits(0, 5);
        }
        writer.Align();

        int checks = PacketChecks(FineBlocks(Layers, packets[..(Layers - 1 + writer.Position)]));

        // One in 256 packets, and one for each 256 KiB of the last one's header.
        Assert.InRange(checks, Layers / 256 + 1 + 6, Layers / 256 + 1 + 10);
    }

    // The transform is asked for where it cannot be: of two components, and of components of different sizes.
    [Theory]
    [InlineData("components-2")]
    [InlineData("order-lrcp-subsampled")]
    [InlineData("tiles-offset-subsampled")]
    public void A_component_transform_that_does_not_fit_is_left_out(string id)
    {
        byte[] file = CodestreamBytes.Case(id).File;
        int[][] expected = [.. Decode(file).Components.Select(component => component.Samples)];
        byte[] asked = [.. file];
        int transform = file.AsSpan().IndexOf((ReadOnlySpan<byte>)[0xFF, 0x52]) + 8;
        Assert.Equal(0, asked[transform]);
        asked[transform] = 1;

        DecodedPicture picture = Decode(asked);

        Assert.Equal(expected, picture.Components.Select(component => component.Samples));
        Assert.Equal(["jpeg2000.damaged"], Codes(picture));
    }

    // The last block of a file lies in its finest subband. Its last two bytes give the length of its MEL and VLC
    // segments, which cannot be under 2.
    [Fact]
    public void A_high_throughput_block_that_is_not_valid_is_left_out_alone()
    {
        byte[] file = [.. CodestreamBytes.Case("ht-gray-8").File];
        DecodedPicture whole = Decode(file);
        DecodedPicture halved = Decode(file, new ComponentRequest(1));
        Assert.Equal(CodestreamBytes.End, file[^2..]);
        file[^4] &= 0xF0;
        file[^3] = 0;

        DecodedPicture picture = Decode(file);

        Assert.Equal(["jpeg2000.damaged"], Codes(picture));
        Assert.Equal(halved.Components[0].Samples, Decode(file, new ComponentRequest(1)).Components[0].Samples);
        Assert.NotEqual(whole.Components[0].Samples, picture.Components[0].Samples);
    }

    [Fact]
    public void Damage_in_every_tile_is_told_once()
    {
        byte[] file = [.. CodestreamBytes.Case("tiles-offset").File];
        foreach (var (_, _, packets, end) in CodestreamBytes.TileParts(file, 0, file.Length))
            file.AsSpan((int)packets, (int)(end - packets)).Fill(0xFE);

        Assert.Equal(["jpeg2000.damaged"], Codes(Decode(file)));
    }

    [Theory]
    [InlineData("rgb-8")]
    [InlineData("rgb-8-lossy")]
    [InlineData("style-63")]
    [InlineData("tiles-offset-subsampled")]
    [InlineData("layers-psnr")]
    [InlineData("ht-refined-2")]
    [InlineData("ht-tiles")]
    [InlineData("jp2-palette-8")]
    public void Damaged_files_fail_only_as_format_errors(string id)
    {
        byte[] file = CodestreamBytes.Case(id).File;
        var random = new Random(file.Length);
        for (int trial = 0; trial < 300; trial++)
        {
            byte[] damaged = [.. file];
            for (int change = 0; change <= trial % 5; change++)
                damaged[random.Next(damaged.Length)] = change % 2 == 0 ? (byte)random.Next(256) : (byte)0xFF;
            if (trial % 4 == 0)
                damaged = damaged[..random.Next(1, damaged.Length)];
            try
            {
                DecodeOptionsHeld(damaged);
            }
            catch (FileFormatException) { }
        }

        static void DecodeOptionsHeld(byte[] file) =>
            Jpeg2000Decoder.DecodeComponents(
                ByteSource.FromMemory(file),
                new ComponentRequest(),
                true,
                DecodeLimits.Default with
                {
                    MaxPixels = 1 << 20,
                    MaxDecompressedBytes = 1 << 26,
                },
                CancellationToken.None
            );
    }

    // 4096 rows of 64 columns: a megabyte of samples, of which a row of tiles holds 16 KiB.
    [Fact]
    public void A_tiled_picture_holds_one_row_of_tiles()
    {
        byte[] file = CodestreamBytes.Join(
            CodestreamBytes.Size(64, 4096, 64, 64, 8),
            CodestreamBytes.Coding(0),
            CodestreamBytes.Quantization(0, 8),
            CodestreamBytes.Join([.. Enumerable.Range(0, 64).Select(tile => CodestreamBytes.TilePart(tile, 0, 1, [], 0x00))]),
            CodestreamBytes.End
        );
        DecodeLimits limits = DecodeLimits.Default with { MaxDecompressedBytes = 64 * 1024 };
        int rows = 0;

        Jpeg2000DecoderTests.Decode(
            file,
            new ComponentRequest(),
            limits,
            [],
            bands =>
            {
                Assert.All(bands[0].Samples[..(64 * 64)], sample => Assert.Equal(128, sample));
                rows += bands[0].Height;
            },
            CancellationToken.None
        );

        Assert.Equal(4096, rows);
        Assert.Throws<ImageLimitExceededException>(() =>
            Jpeg2000Decoder.DecodeComponents(
                ByteSource.FromMemory(file),
                new ComponentRequest(),
                false,
                limits,
                CancellationToken.None
            )
        );
    }

    // Each component is as large as a picture may be, and 32 of them are the most.
    [Fact]
    public void The_samples_of_all_components_together_are_bounded()
    {
        byte[] file = CodestreamBytes.Join(
            CodestreamBytes.Size(64, 64, 64, 16, [.. Enumerable.Repeat((byte)8, 33)]),
            CodestreamBytes.Coding(0),
            CodestreamBytes.Quantization(0, 8),
            CodestreamBytes.Join([.. Enumerable.Range(0, 4).Select(tile => CodestreamBytes.TilePart(tile, 0, 1, [], 0x00))]),
            CodestreamBytes.End
        );
        int rows = 0;

        Request([.. Enumerable.Range(1, 32)]);

        Assert.Equal(64, rows);
        Assert.Throws<ImageLimitExceededException>(() => Request(null));
        Assert.Throws<ImageLimitExceededException>(() => Request(null, new RectI(0, 0, 1, 64)));
        Assert.Equal(64, rows);

        void Request(IReadOnlyList<int>? components, RectI? area = null) =>
            Jpeg2000DecoderTests.Decode(
                file,
                new ComponentRequest(Area: area, Components: components),
                DecodeLimits.Default with
                {
                    MaxPixels = 64 * 64,
                },
                [],
                bands => rows += bands[0].Height,
                CancellationToken.None
            );
    }

    // 8192 x 8192 samples of four bytes in one tile.
    [Fact]
    public void Samples_over_the_limit_are_refused_before_they_are_allocated()
    {
        byte[] file = CodestreamBytes.Join(
            CodestreamBytes.Size(8192, 8192, 8192, 8192, 8),
            CodestreamBytes.Coding(0),
            CodestreamBytes.Quantization(0, 8),
            CodestreamBytes.TilePart(0, 0, 1, [], 0x00),
            CodestreamBytes.End
        );
        const long Limit = 256L << 20;
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() =>
                Jpeg2000Decoder.DecodeComponents(
                    ByteSource.FromMemory(file),
                    new ComponentRequest(),
                    false,
                    DecodeLimits.Default with
                    {
                        MaxDecompressedBytes = Limit,
                    },
                    CancellationToken.None
                )
            );
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(requested, 0, 32L << 20);
    }

    // What the decoder reads of a tile is bounded by the file, whatever the tile-part declares.
    [Fact]
    public void A_tile_part_that_declares_more_than_the_file_reads_the_file()
    {
        byte[] file = CodestreamBytes.Join(
            CodestreamBytes.Size(8, 8, 8, 8, 8),
            CodestreamBytes.Coding(0),
            CodestreamBytes.Quantization(0, 8),
            CodestreamBytes.TilePart(0, 0, 1, 0x7FFFFFFF, [], 0x00)
        );
        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            DecodedPicture picture = Decode(file);

            Assert.Equal([.. Enumerable.Repeat(128, 64)], picture.Components[0].Samples);
            Assert.Equal(["jpeg2000.truncated"], Codes(picture));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(largest, 1, 64 * 1024);
    }

    [Theory]
    [InlineData(nameof(Jpeg2000Checkpoint.Tile))]
    [InlineData(nameof(Jpeg2000Checkpoint.Packet))]
    [InlineData(nameof(Jpeg2000Checkpoint.Block))]
    [InlineData(nameof(Jpeg2000Checkpoint.Wavelet))]
    [InlineData(nameof(Jpeg2000Checkpoint.Rows))]
    public void A_decode_stops_at_the_next_check_after_it_is_cancelled(string checkpoint)
    {
        byte[] file = CodestreamBytes.Case("tiles-offset-lossy").File;
        using var cancellation = new CancellationTokenSource();
        int checks = 0;
        int after = 0;
        Jpeg2000Checkpoints.Hook = (reached, _) =>
        {
            checks++;
            if (cancellation.IsCancellationRequested)
                after++;
            else if (reached.ToString() == checkpoint)
                cancellation.Cancel();
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() =>
                Jpeg2000Decoder.DecodeComponents(
                    ByteSource.FromMemory(file),
                    new ComponentRequest(),
                    false,
                    DecodeLimits.Default,
                    cancellation.Token
                )
            );
        }
        finally
        {
            Jpeg2000Checkpoints.Hook = null;
        }

        Assert.True(checks > 0);
        Assert.Equal(0, after);
    }

    private static byte[] FineBlocks(int layers, byte[] packets) =>
        CodestreamBytes.Join(
            CodestreamBytes.Size(1024, 1024, 1024, 1024, 8),
            CodestreamBytes.Segment(0x52, 0, 0, (byte)(layers >> 8), (byte)layers, 0, 0, 0, 0, 0, 1),
            CodestreamBytes.Quantization(0, 8),
            CodestreamBytes.TilePart(0, 0, 1, [], packets),
            CodestreamBytes.End
        );

    // The checks while the packets of a file are read, of which no block may have a sample.
    private static int PacketChecks(byte[] file)
    {
        int checks = 0;
        Jpeg2000Checkpoints.Hook = (checkpoint, _) => checks += checkpoint == Jpeg2000Checkpoint.Packet ? 1 : 0;
        try
        {
            Assert.DoesNotContain(Decode(file).Components[0].Samples, sample => sample != 128);
        }
        finally
        {
            Jpeg2000Checkpoints.Hook = null;
        }
        return checks;
    }

    private static byte[] TwoTiles(params byte[][] parts) =>
        CodestreamBytes.Join([
            CodestreamBytes.Size(16, 8, 8, 8, 8),
            CodestreamBytes.Coding(0),
            CodestreamBytes.Quantization(0, 8),
            .. parts,
        ]);

    private static DecodedPicture Decode(byte[] file, ComponentRequest? request = null) =>
        Jpeg2000DecoderTests.DecodeAll(file, request ?? new ComponentRequest());

    private static IEnumerable<string> Codes(DecodedPicture picture) => picture.Warnings.Select(warning => warning.Code);

    // The samples of one of the two tiles of TwoTiles.
    private static int[] Tile(DecodedPicture picture, int tile) =>
        [.. picture.Components[0].Samples.Where((_, i) => i % 16 / 8 == tile)];
}

using System.Numerics;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.IO;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

public class HighThroughputBlockDecoderTests
{
    private const int Untouched = 0x5a5a5a5a;

    public static TheoryData<string> Vectors => new(Jpeg2000Assets.VectorIds("ht-decode"));

    [Theory]
    [MemberData(nameof(Vectors))]
    public void A_block_decodes_to_the_recorded_coefficients(string id)
    {
        Assert.Equal(Recorded(id), Decode(Block.Load(id)));
    }

    [Fact]
    public void A_decoder_keeps_nothing_of_the_blocks_before()
    {
        var decoder = new HighThroughputBlockDecoder();
        string[] ids = [.. Jpeg2000Assets.VectorIds("ht-decode")];
        foreach (string id in ids.Concat(ids.Reverse()))
        {
            Assert.True(TryDecode(decoder, Block.Load(id), out int[] coefficients));
            Assert.Equal(Recorded(id), Jpeg2000Assets.Hash(coefficients));
        }
    }

    // The hashes are of what OpenJPEG 2.5.4 decodes from the same bytes.
    [Theory]
    // Bits that should be stuffed after 0xff in the magnitudes and in the propagation pass, and before a byte over 0x8f
    // in the refinement pass.
    [InlineData("ht-refined-2#0", 3, "ffff", "4442073befb6433c97f6d69a9c0c3c67321451f5c3dd0022cc01954d30d070fe")]
    [InlineData("ht-refined-5#0", 1062, "ffffff", "880fbcd6cb3b84d75527598b596262e0838169947798fab3d70498d74321ff02")]
    [InlineData("ht-refined-5#0", 1236, "7f7fff", "913b0f82d091a77eae0f727139e5a44deb35c31cf4c3d69fa5760e4d83bc1f59")]
    // An event sequence no encoder writes, after the four bytes the decoder checks.
    [InlineData("ht-refined-2#0", 126, "ff90", "2e904b754ce7df6d4291d3ff7a3b542fbb2df92d8e4a4491329b658464347b27")]
    // One bit of a codeword.
    [InlineData("ht-refined-2#0", 280, "8b", "3e6c2146f68993bf66a9b53c27a90bff9d6e31e98e7e004116b9373887c339c9")]
    public void Damaged_data_decodes_as_in_the_reference(string id, int offset, string bytes, string sha256)
    {
        Block block = Block.Load(id);
        Convert.FromHexString(bytes).CopyTo(block.Data, offset);

        Assert.Equal(sha256, Decode(block));
    }

    [Theory]
    [InlineData(0, 2, 3, "3e80f401448cb57e4c79cb976dd61974ee3d8fec521c1ec4cfd47328cdfd3cb1")]
    [InlineData(47, 2, 1, "f74b166970fd939c343b9cc3cd070b91f98e75a8697185aab63c20bd63112e9d")]
    // The propagation pass alone, and both passes over one byte that runs dry.
    [InlineData(47, 1, 3, "cb7b564d5b1e94faa4d7cd0b087e60b792618ee6313d597ce08b3bb6052b4b5c")]
    [InlineData(1, 2, 3, "9a4fb66fdf3a1f2d2b9f0b2a1c1b3079da8afb70b4b0d2154610050171cb2f07")]
    public void The_second_segment_refines_as_far_as_it_can(int length, int passes, int bitPlanes, string sha256)
    {
        Block block = Block.Load("ht-refined-2#0");

        Assert.Equal(sha256, Decode(block with { Segments = [block.Segments[0], new(length, passes)], BitPlanes = bitPlanes }));
    }

    // Three placeholder passes stand for one more plane without a bit before the block's own (ITU-T T.814 B.1 and B.3).
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public void Placeholder_passes_before_the_cleanup_pass_take_the_place_of_zero_bit_planes(int sets)
    {
        foreach (string id in Jpeg2000Assets.VectorIds("ht-decode"))
        {
            Block block = Block.Load(id);
            block.Segments[0] = block.Segments[0] with { Passes = 3 * sets + 1 };

            Assert.Equal((id, Recorded(id)), (id, Decode(block with { BitPlanes = block.BitPlanes + sets })));
        }
    }

    // Each set of a cleanup pass and its refinement holds the block with one more bit-plane than the set before it, so that
    // the last with a byte is the one to take (ITU-T T.814 B.1 to B.3). The sets here: another block's, or one without a
    // byte, then the block's own, then more without a byte.
    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(1, 2, 0)]
    [InlineData(0, 1, 2)]
    [InlineData(2, 1, 1)]
    public void The_last_set_with_a_byte_is_decoded(int others, int emptyBefore, int emptyBehind)
    {
        Block other = Block.Load("ht-refined-1#0");
        foreach (string id in Jpeg2000Assets.VectorIds("ht-decode"))
        {
            Block block = Block.Load(id);
            int before = others + emptyBefore;
            var segments = new List<BlockSegment>();
            var data = new List<byte>();
            for (int i = 0; i < others; i++)
            {
                segments.AddRange([other.Segments[0], other.Segments[1] with { Passes = 2 }]);
                data.AddRange(other.Data);
            }
            for (int i = 0; i < emptyBefore; i++)
                segments.AddRange([new(0, 1), new(0, 2)]);
            segments.AddRange(block.Segments);
            data.AddRange(block.Data);
            for (int i = 0; i < emptyBehind; i++)
            {
                if (segments.Count % 2 != 0)
                    segments.Add(new(0, 2));
                segments.Add(new(0, 1));
            }
            // Three placeholder passes ahead of them all.
            segments[0] = segments[0] with
            {
                Passes = 4,
            };

            string result = Decode(
                block with
                {
                    Data = [.. data],
                    Segments = [.. segments],
                    BitPlanes = block.BitPlanes + before + 1,
                }
            );

            Assert.Equal((id, Recorded(id)), (id, result));
        }
    }

    // A region of interest adds planes to the band and to the block, not to the block's zero bit-planes.
    [Fact]
    public void A_block_decodes_the_same_whichever_of_its_planes_a_region_of_interest_added()
    {
        foreach (string id in Jpeg2000Assets.VectorIds("ht-decode"))
        {
            Block block = Block.Load(id);
            int shift = block.BandBitPlanes / 2;
            block = block with
            {
                BitPlanes = block.BitPlanes - shift,
                BandBitPlanes = block.BandBitPlanes - shift,
                RoiShift = shift,
            };

            Assert.Equal((id, Recorded(id)), (id, Decode(block)));
        }
    }

    [Fact]
    public void A_region_of_interest_in_a_file_changes_no_sample()
    {
        byte[] file = BlockDecoderTests.WithRegion(Jpeg2000Assets.Bytes("jpeg2000/cases/ht-gray-8.j2c"), shift: 12);
        // The CAP segment says that there is one (bit 12 of its last 16).
        file[file.AsSpan().IndexOf<byte>([0xFF, 0x50]) + 8] |= 0x10;

        Assert.Equal(
            Jpeg2000Assets.Decodes["ht-gray-8"].GetProperty("components")[0].GetProperty("sha256").GetString(),
            Jpeg2000Assets.Hash(DecodeFile(file))
        );
    }

    // The block's passes in each layer. Those before its last three hold no byte and may fill packets of their own (ITU-T
    // T.814 B.1 to B.3). The hash is of what OpenJPH 0.33.0 decodes from the files of one layer; it reads no others.
    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(9)]
    [InlineData(18)]
    [InlineData(1, 2)]
    [InlineData(1, 1, 1)]
    [InlineData(3, 3)]
    [InlineData(1, 5)]
    [InlineData(4, 1, 1)]
    [InlineData(3, 1, 2)]
    [InlineData(2, 5, 2)]
    [InlineData(5, 1, 3)]
    public void Placeholder_passes_in_a_file_change_no_sample(params int[] layers)
    {
        Assert.Equal(
            "e46f8781c3dda380370e609252fdfbcee85fb49435fc0bd591b4de7c212984ff",
            Jpeg2000Assets.Hash(DecodeFile(FileOfOneBlock(layers, placeholders: layers.Sum() - 3)))
        );
    }

    // Sets of another block's bytes before the block's own, and sets without a byte behind it. The packet with the first
    // cleanup pass holds no second one (ITU-T T.814 B.3), and what follows a set is read from the right place.
    [Theory]
    [InlineData(1, 0, 3, 3)]
    [InlineData(1, 0, 3, 1, 2)]
    [InlineData(1, 0, 1, 5)]
    [InlineData(1, 0, 2, 2, 2)]
    [InlineData(1, 0, 1, 1, 1, 1, 1, 1)]
    [InlineData(2, 0, 3, 6)]
    [InlineData(0, 1, 3, 1)]
    [InlineData(0, 1, 1, 3)]
    [InlineData(0, 1, 1, 4)]
    [InlineData(0, 1, 1, 5)]
    [InlineData(0, 2, 2, 5, 2)]
    [InlineData(1, 11, 3, 36)]
    public void Of_several_sets_in_a_file_the_last_with_a_byte_is_decoded(int before, int behind, params int[] layers)
    {
        byte[] file = FileOfOneBlock(layers, 0, before, behind);
        // The CAP segment says that there may be several (bit 13 of its last 16).
        file[file.AsSpan().IndexOf<byte>([0xFF, 0x50]) + 8] |= 0x20;

        Assert.Equal("e46f8781c3dda380370e609252fdfbcee85fb49435fc0bd591b4de7c212984ff", Jpeg2000Assets.Hash(DecodeFile(file)));
    }

    [Fact]
    public void A_block_of_placeholder_passes_alone_in_a_file_is_zero()
    {
        Assert.All(DecodeFile(FileOfOneBlock([2, 1], placeholders: 3)), sample => Assert.Equal(8, sample));
    }

    [Theory]
    [InlineData("a cleanup segment of one byte")]
    [InlineData("a cleanup segment past the data")]
    [InlineData("a refinement segment past the data")]
    [InlineData("an event and codeword part of one byte")]
    [InlineData("an event and codeword part longer than the segment")]
    [InlineData("an event and codeword part of 4080 bytes")]
    [InlineData("events that start with ff 90")]
    [InlineData("four passes")]
    [InlineData("a cleanup segment that ends before the cleanup pass")]
    [InlineData("more placeholder passes than bit-planes")]
    [InlineData("a refinement segment and an empty cleanup segment")]
    [InlineData("a refinement segment and an empty cleanup segment in the second set")]
    [InlineData("a first set past the data")]
    [InlineData("a second set past the bit-planes")]
    [InlineData("31 bit-planes in the band")]
    [InlineData("no bit-plane")]
    [InlineData("two bit-planes more than the band")]
    [InlineData("a region of interest that takes the band to 31 bit-planes")]
    [InlineData("a sample longer than the bit-planes")]
    [InlineData("a sample right of the block")]
    [InlineData("a sample below the block")]
    public void A_block_that_is_not_valid_is_refused_and_leaves_zeros(string fault)
    {
        Block gray = Block.Load("ht-gray-8#13");
        Block refined = Block.Load("ht-refined-2#0");
        int cleanup = refined.Segments[0].Length;
        Block block = fault switch
        {
            "a cleanup segment of one byte" => gray with { Segments = [new(1, 1)] },
            "a cleanup segment past the data" => gray with { Segments = [new(gray.Data.Length + 1, 1)] },
            "a refinement segment past the data" => refined with { Segments = [refined.Segments[0], new(48, 2)] },
            "an event and codeword part of one byte" => WithSuffix(gray, 1),
            "an event and codeword part longer than the segment" => WithSuffix(gray, gray.Data.Length + 1),
            "an event and codeword part of 4080 bytes" => WithSuffix(
                gray with
                {
                    Data = new byte[5000],
                    Segments = [new(5000, 1)],
                },
                4080
            ),
            "events that start with ff 90" => WithBytes(gray, gray.Data.Length - 137, 0xff, 0x90),
            "four passes" => refined with { Segments = [refined.Segments[0], refined.Segments[1] with { Passes = 3 }] },
            "a cleanup segment that ends before the cleanup pass" => gray with
            {
                Segments = [gray.Segments[0] with { Passes = 6 }],
            },
            "more placeholder passes than bit-planes" => gray with
            {
                Segments = [gray.Segments[0] with { Passes = 3 * gray.BitPlanes + 1 }],
            },
            "a refinement segment and an empty cleanup segment" => refined with { Segments = [new(0, 1), refined.Segments[1]] },
            "a refinement segment and an empty cleanup segment in the second set" => refined with
            {
                Segments = [refined.Segments[0], new(0, 2), new(0, 1), refined.Segments[1]],
            },
            "a first set past the data" => gray with { Segments = [new(gray.Data.Length + 1, 1), new(0, 2), gray.Segments[0]] },
            "a second set past the bit-planes" => gray with
            {
                Segments = [new(0, 3 * gray.BitPlanes - 2), new(0, 2), gray.Segments[0]],
            },
            "31 bit-planes in the band" => gray with { BandBitPlanes = 31 },
            "no bit-plane" => gray with { BitPlanes = 0 },
            "two bit-planes more than the band" => gray with { BitPlanes = gray.BandBitPlanes + 2 },
            "a region of interest that takes the band to 31 bit-planes" => gray with { RoiShift = 31 - gray.BandBitPlanes },
            "a sample longer than the bit-planes" => gray with { BandBitPlanes = 1 },
            "a sample right of the block" => gray with { Width = gray.Width - 1 },
            "a sample below the block" => gray with { Height = gray.Height - 1 },
            _ => throw new ArgumentException(fault),
        };

        Assert.False(TryDecode(new HighThroughputBlockDecoder(), block, out int[] coefficients));

        Assert.All(coefficients, value => Assert.Equal(0, value));
    }

    // The first four bytes are looked at, as many as OpenJPEG looks at where it reads an aligned address. A later
    // sequence of the kind is read as it stands.
    [Theory]
    [InlineData("ff900000", false)]
    [InlineData("00ff9000", false)]
    [InlineData("0000ff90", false)]
    [InlineData("ff8fff8f", true)]
    [InlineData("000000ff90", true)]
    [InlineData("ff", true)]
    [InlineData("", true)]
    public void Events_begin_without_a_byte_over_8f_behind_ff(string bytes, bool valid) =>
        Assert.Equal(valid, HighThroughputEventDecoder.IsValid(Convert.FromHexString(bytes)));

    // The packet with the first cleanup pass may be missing behind those with placeholder passes.
    [Fact]
    public void A_block_without_data_or_bit_planes_is_zero()
    {
        Block block = Block.Load("ht-gray-8#13");
        foreach (
            Block empty in new[]
            {
                block with
                {
                    Segments = [],
                },
                block with
                {
                    Segments = [new(0, 3)],
                },
                block with
                {
                    BandBitPlanes = 0,
                    BitPlanes = 0,
                },
            }
        )
        {
            Assert.True(TryDecode(new HighThroughputBlockDecoder(), empty, out int[] coefficients));
            Assert.All(coefficients, value => Assert.Equal(0, value));
        }
    }

    [Fact]
    public void Damage_never_throws_and_depends_on_nothing_but_the_block()
    {
        var random = new Random(20);
        var used = new HighThroughputBlockDecoder();
        int accepted = 0;
        foreach (string id in Jpeg2000Assets.VectorIds("ht-decode"))
        {
            for (int run = 0; run < 40; run++)
            {
                Block block = Block.Load(id);
                random.NextBytes(block.Data.AsSpan(random.Next(block.Data.Length))[..1]);
                if (run % 4 == 0)
                    block.Data.AsSpan(random.Next(block.Data.Length)).Fill((byte)random.Next(256));
                if (run % 4 == 1)
                    block.Segments[^1] = block.Segments[^1] with { Length = random.Next(block.Segments[^1].Length + 1) };
                block = block with { BandBitPlanes = run % 3 == 0 ? 30 : block.BandBitPlanes };
                accepted += AssertRepeatable(used, block) ? 1 : 0;
            }
        }
        Assert.InRange(accepted, 500, 74 * 40);
    }

    [Theory]
    [InlineData(64, 64)]
    [InlineData(1024, 4)]
    [InlineData(4, 1024)]
    [InlineData(1, 1024)]
    [InlineData(1024, 1)]
    [InlineData(5, 819)]
    public void Random_data_never_throws_in_the_largest_blocks(int width, int height)
    {
        var random = new Random(21);
        var used = new HighThroughputBlockDecoder();
        for (int run = 0; run < 60; run++)
        {
            // Many ones keep most values short enough for a block to be decoded further.
            byte[] data = new byte[18_000];
            random.NextBytes(data);
            for (int i = 0; i < data.Length; i++)
                data[i] |= (byte)(run % 3 == 0 ? 0xff : random.Next(256) | random.Next(256));
            int cleanup = random.Next(16_000, 17_000);
            var block = new Block(
                data,
                [new(cleanup, 1), new(data.Length - cleanup, 2)],
                2 + (run % 2),
                30,
                BlockStyle.HighThroughput,
                width,
                height
            );
            AssertRepeatable(used, WithSuffix(block, 4000));
        }
    }

    // Every quad has four significant samples of 31 bits, one of them known from the codeword (in the first quad for three
    // samples only), and every bit of the stream is a one: there is no magnitude data, and past its end it reads ones.
    [Theory]
    [InlineData(64, 64)]
    [InlineData(1024, 4)]
    [InlineData(4, 1024)]
    public void The_longest_samples_of_the_largest_block_are_read(int width, int height)
    {
        // The codewords, first bit first. A u value of 28 is the prefix 000 and the suffix 23; 1 is the prefix 1.
        var bits = new StringBuilder();
        for (int x = 0; x < width; x += 4)
            bits.Append(x == 0 ? "1101011" : "01000").Append("01000").Append("000").Append("000").Append("11101").Append("11101");
        for (int y = 2; y < height; y += 2)
        {
            for (int x = 0; x < width; x += 4)
                bits.Append(x == 0 ? "1110001" : "100000").Append("100000").Append("11");
        }
        byte[] codewords = Stuffed(bits.ToString());
        // An event of one, a zero bit, for the first quad and for each pair of the first row.
        byte[] data = [.. new byte[(width / 32) + 2], .. codewords.Reverse(), 0];
        Block block = WithSuffix(
            new Block(data, [new(data.Length, 1)], 1, 30, BlockStyle.HighThroughput, width, height),
            data.Length
        );

        Assert.True(TryDecode(new HighThroughputBlockDecoder(), block, out int[] coefficients));

        // 31 ones give 2^31 + 1 half units: the top bit falls into the sign, as in the reference, and leaves 1.
        int[] expected = new int[width * height];
        for (int i = 0; i < expected.Length; i++)
            expected[i] = (i / width) % 2 == 0 && i != 1 ? -((1 << 30) + 1) : -1;
        Assert.Equal(expected, coefficients);
    }

    // The bytes of a stream that grows backward, first byte first: the first holds four bits, above the length of the
    // events and codewords, and after one over 0x8f seven ones fill a byte.
    private static byte[] Stuffed(string bits)
    {
        var bytes = new List<byte>();
        int size = 4;
        bool stuff = true;
        for (int at = 0; at < bits.Length; )
        {
            string next = bits[at..Math.Min(at + size, bits.Length)].PadRight(size, '0');
            if (stuff && !next[..(size - 1)].Contains('0'))
                next = next[..(size - 1)];
            at += next.Length;
            int value = next.Select((bit, i) => (bit - '0') << i).Sum();
            bytes.Add((byte)(bytes.Count == 0 ? value << 4 : value));
            stuff = (bytes.Count == 1 ? bytes[0] | 0xf : bytes[^1]) > 0x8f;
            size = 8;
        }
        return [.. bytes];
    }

    private static int[] DecodeFile(byte[] file)
    {
        DecodedPicture picture = Jpeg2000Decoder.DecodeComponents(
            ByteSource.FromMemory(file),
            new ComponentRequest(),
            applyPalette: false,
            DecodeLimits.Default,
            default
        );
        Assert.Empty(picture.Warnings);
        Assert.All(picture.Components, component => Assert.Equal(picture.Components[0].Samples, component.Samples));
        return picture.Components[0].Samples;
    }

    // Two components of 32 by 32 samples of 4 bits, both the block ht-refined-2#0, with a layer for each entry of layers:
    // the passes it holds. The first placeholders passes have no byte; a cleanup pass and two of refinement follow, after
    // before such sets of other bytes and ahead of behind sets without one.
    private static byte[] FileOfOneBlock(int[] layers, int placeholders, int before = 0, int behind = 0)
    {
        const int BandBitPlanes = 12;
        Block block = Block.Load("ht-refined-2#0");
        Block other = Block.Load("ht-refined-1#0");
        // What each pass has of the bytes: a cleanup pass its segment, a propagation pass that of the refinement.
        List<byte[]> bytes = [.. Enumerable.Repeat<byte[]>([], placeholders)];
        for (int i = 0; i <= before; i++)
        {
            Block set = i == before ? block : other;
            int cleanup = set.Segments[0].Length;
            bytes.AddRange([set.Data[..cleanup], set.Data[cleanup..], []]);
        }
        bytes.AddRange(Enumerable.Repeat<byte[]>([], 3 * behind));

        var packets = new List<byte>();
        int first = 0;
        int lengthBits = 3;
        foreach (int count in layers)
        {
            // A segment ends with the first cleanup pass, then in turn after two passes of refinement and a cleanup pass.
            int end = first + count;
            var segments = new List<(int Passes, byte[] Data)>();
            for (int start = first, next; start < end; start = next)
            {
                int pass = start - placeholders;
                next = Math.Min(end, pass <= 0 ? placeholders + 1 : start + (pass % 3 == 1 ? 2 : 1));
                segments.Add((next - start, [.. bytes[start..next].SelectMany(piece => piece)]));
            }

            var bits = new StringBuilder("11");
            if (first == 0)
                bits.Append('0', BandBitPlanes - block.BitPlanes - placeholders / 3 - before).Append('1');
            bits.Append(
                count switch
                {
                    1 => "0",
                    2 => "10",
                    <= 5 => $"11{count - 3:b2}",
                    <= 36 => $"1111{count - 6:b5}",
                    _ => throw new ArgumentOutOfRangeException(nameof(layers)),
                }
            );
            int needed = segments.Max(segment =>
                32 - BitOperations.LeadingZeroCount((uint)segment.Data.Length) - BitOperations.Log2((uint)segment.Passes)
            );
            bits.Append('1', Math.Max(needed - lengthBits, 0)).Append('0');
            lengthBits = Math.Max(needed, lengthBits);
            foreach ((int passes, byte[] data) in segments)
                bits.Append(Convert.ToString(data.Length, 2).PadLeft(lengthBits + BitOperations.Log2((uint)passes), '0'));

            byte[] packet = [.. PacketHeader(bits.ToString()), .. segments.SelectMany(segment => segment.Data)];
            packets.AddRange([.. packet, .. packet]);
            first = end;
        }
        byte[] file = CodestreamBytes.Join(
            CodestreamBytes.Size(32, 32, 32, 32, 4, 4),
            CodestreamBytes.Segment(0x50, 0, 2, 0, 0, 0, 0),
            CodestreamBytes.Segment(0x52, 0, 0, 0, (byte)layers.Length, 0, 0, 3, 3, 0x40, 1),
            CodestreamBytes.Segment(0x5C, 0x20, BandBitPlanes << 3),
            CodestreamBytes.TilePart(0, 0, 1, [], [.. packets]),
            CodestreamBytes.End
        );
        // Rsiz says that there is a CAP segment.
        file[6] = 0x40;
        return file;
    }

    // A byte after 0xFF holds seven bits.
    private static List<byte> PacketHeader(string bits)
    {
        List<byte> bytes = [];
        for (int at = 0; at < bits.Length; )
        {
            int count = bytes.Count > 0 && bytes[^1] == 0xFF ? 7 : 8;
            bytes.Add(Convert.ToByte(bits[at..Math.Min(at + count, bits.Length)].PadRight(count, '0'), 2));
            at += count;
        }
        if (bytes[^1] == 0xFF)
            bytes.Add(0);
        return bytes;
    }

    private static bool AssertRepeatable(HighThroughputBlockDecoder used, Block block)
    {
        bool valid = TryDecode(used, block, out int[] coefficients);
        Assert.Equal(valid, TryDecode(new HighThroughputBlockDecoder(), block, out int[] again));
        Assert.Equal(again, coefficients);
        if (!valid)
            Assert.DoesNotContain(coefficients, value => value != 0);
        return valid;
    }

    private static Block WithBytes(Block block, int offset, params byte[] bytes)
    {
        bytes.CopyTo(block.Data, offset);
        return block;
    }

    // The length of the events and codewords stands in the last byte and the low half of the one before it.
    private static Block WithSuffix(Block block, int length)
    {
        int end = block.Segments[0].Length;
        return WithBytes(block, end - 2, (byte)((block.Data[end - 2] & 0xf0) | (length & 0xf)), (byte)(length >> 4));
    }

    private static string? Recorded(string id) => Jpeg2000Assets.Vector(id).GetProperty("resultSha256").GetString();

    private static string Decode(Block block)
    {
        Assert.True(TryDecode(new HighThroughputBlockDecoder(), block, out int[] coefficients));
        return Jpeg2000Assets.Hash(coefficients);
    }

    private static bool TryDecode(HighThroughputBlockDecoder decoder, Block block, out int[] coefficients)
    {
        byte[] data = [.. block.Data];
        int count = block.Width * block.Height;
        int[] target = new int[count + 8];
        Array.Fill(target, Untouched);
        bool valid = decoder.TryDecode(
            data,
            block.Segments,
            block.BitPlanes,
            block.RoiShift,
            block.BandBitPlanes,
            block.Style,
            block.Width,
            block.Height,
            target
        );
        Assert.Equal(block.Data, data);
        Assert.All(target[count..], value => Assert.Equal(Untouched, value));
        coefficients = target[..count];
        return valid;
    }

    private sealed record Block(
        byte[] Data,
        BlockSegment[] Segments,
        int BitPlanes,
        int BandBitPlanes,
        BlockStyle Style,
        int Width,
        int Height
    )
    {
        internal int RoiShift { get; init; }

        internal static Block Load(string id)
        {
            JsonElement vector = Jpeg2000Assets.Vector(id);
            return new Block(
                vector.GetProperty("data").GetBytesFromBase64(),
                [
                    .. vector
                        .GetProperty("segments")
                        .EnumerateArray()
                        .Select(segment => new BlockSegment(segment[0].GetInt32(), segment[1].GetInt32())),
                ],
                vector.GetProperty("bitPlanes").GetInt32(),
                vector.GetProperty("bandBitPlanes").GetInt32(),
                (BlockStyle)vector.GetProperty("style").GetInt32(),
                vector.GetProperty("width").GetInt32(),
                vector.GetProperty("height").GetInt32()
            );
        }
    }
}

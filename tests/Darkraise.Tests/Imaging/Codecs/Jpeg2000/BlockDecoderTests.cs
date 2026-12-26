using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.IO;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

public class BlockDecoderTests
{
    private const int Margin = 16;

    public static TheoryData<string> Vectors => new(Jpeg2000Assets.VectorIds("decode"));

    [Theory]
    [MemberData(nameof(Vectors))]
    public void A_block_decodes_to_the_reference_coefficients(string id)
    {
        JsonElement vector = Jpeg2000Assets.Vector(id);

        int[] coefficients = Decode(new BlockDecoder(), vector, Data(vector), Segments(vector));

        Assert.Equal(vector.GetProperty("resultSha256").GetString(), Jpeg2000Assets.Hash(coefficients));
    }

    // A region of interest puts empty bit-planes below a block's own, which changes nothing in how it is coded; the
    // selective bypass too starts in the fifth plane from the top (ITU-T T.800 D.6).
    [Theory]
    [MemberData(nameof(Vectors))]
    public void A_block_decodes_the_same_whichever_of_its_planes_a_region_of_interest_added(string id)
    {
        JsonElement vector = Jpeg2000Assets.Vector(id);
        int shift = vector.GetProperty("bitPlanes").GetInt32() / 2;

        int[] coefficients = Decode(new BlockDecoder(), vector, Data(vector), Segments(vector), shift: shift);

        Assert.Equal(vector.GetProperty("resultSha256").GetString(), Jpeg2000Assets.Hash(coefficients));
    }

    [Fact]
    public void A_region_of_interest_in_a_file_with_the_selective_bypass_changes_no_sample()
    {
        byte[] file = WithRegion(Jpeg2000Assets.Bytes("jpeg2000/cases/style-1.j2k"), shift: 12);

        DecodedPicture picture = Jpeg2000Decoder.DecodeComponents(
            ByteSource.FromMemory(file),
            new ComponentRequest(),
            applyPalette: false,
            DecodeLimits.Default,
            default
        );

        Assert.Empty(picture.Warnings);
        Assert.Equal(
            Jpeg2000Assets.Decodes["style-1"].GetProperty("components")[0].GetProperty("sha256").GetString(),
            Jpeg2000Assets.Hash(picture.Components[0].Samples)
        );
    }

    [Fact]
    public void One_instance_decodes_block_after_block()
    {
        var decoder = new BlockDecoder();
        foreach (string id in Jpeg2000Assets.VectorIds("decode"))
        {
            JsonElement vector = Jpeg2000Assets.Vector(id);
            string hash = Jpeg2000Assets.Hash(Decode(decoder, vector, Data(vector), Segments(vector)));
            Assert.True(vector.GetProperty("resultSha256").GetString() == hash, id);
        }
    }

    // The recorded vectors hold blocks of at most 31 by 24 samples. These hold noise in every other shape, and the
    // hashes of what opj_t1_decode_cblk of OpenJPEG 2.5.4 made of it; of the last, with 21 bit-planes and no region,
    // because its bypass starts too late in a region of interest.
    [Theory]
    [InlineData(64, 64, 0, 10, 0, 0, 6000, "009b900e514e1b799177ab7819aeec30751ebf991e4dfd455698c14bd35b0954")]
    [InlineData(1024, 4, 1, 12, 0, 0, 5000, "cd197837353fa425cbe779c2fa1511a44ef1cd780fec9a67d6ba085640148f08")]
    [InlineData(4, 1024, 2, 9, 0, 8, 4000, "f68c206f50d5e8982968a930aeecc3a65db8c39014c3945f52efe6121ffa42b3")]
    [InlineData(819, 5, 3, 8, 0, 63, 150, "e631a819bcdebc3a678f404d89031015977d14d3b98cf168f78123d6bdcd2b30")]
    [InlineData(1024, 1, 2, 11, 0, 1, 300, "9608d187c1bf3b64ec1b3f725f7d5acd32b966208f087489a4ae639d477fcb65")]
    [InlineData(1, 1024, 1, 7, 0, 34, 700, "b97d226793001fe609350ba63ea9e8018ca22606628c582c6f972cb1ebe1155b")]
    [InlineData(64, 64, 3, 30, 0, 5, 60, "75a9495b930f82d9c383fd80b71d097ba7aa50b33646d6575257bf148b4ddcca")]
    [InlineData(33, 63, 0, 12, 9, 1, 200, "d39afb2050e3089f9b1946572d0d8594a2f623bc55f5ba8baa20d93be079f71e")]
    public void Noise_in_a_block_of_any_shape_decodes_as_the_reference_does(
        int width,
        int height,
        int orientation,
        int bitPlanes,
        int roiShift,
        int style,
        int segmentLength,
        string expected
    )
    {
        BlockSegment[] segments = SegmentsOfStyle((BlockStyle)style, 3 * (bitPlanes + roiShift) - 2, segmentLength);
        byte[] data = Noise(segments.Sum(segment => segment.Length), (uint)(width + height + style));
        int[] coefficients = new int[width * height];

        new BlockDecoder().Decode(
            [.. data, 0, 0],
            segments,
            bitPlanes,
            roiShift,
            (BandOrientation)orientation,
            (BlockStyle)style,
            width,
            height,
            coefficients
        );

        Assert.Equal(expected, Jpeg2000Assets.Hash(coefficients));
    }

    [Theory]
    [InlineData("no data")]
    [InlineData("one byte")]
    [InlineData("half the data")]
    [InlineData("noise")]
    [InlineData("surplus passes in the first segment")]
    [InlineData("surplus passes in the last segment")]
    [InlineData("surplus passes and no data after the first segment")]
    public void A_damaged_block_stays_inside_its_buffers(string damage)
    {
        var decoder = new BlockDecoder();
        foreach (string id in Jpeg2000Assets.VectorIds("decode"))
        {
            JsonElement vector = Jpeg2000Assets.Vector(id);
            byte[] data = Data(vector);
            BlockSegment[] segments = Segments(vector);
            if (segments.Length == 0)
                continue;
            switch (damage)
            {
                case "no data":
                    (data, segments) = Cut(data, segments, 0);
                    break;
                case "one byte":
                    (data, segments) = Cut(data, segments, 1);
                    break;
                case "half the data":
                    (data, segments) = Cut(data, segments, data.Length / 2);
                    break;
                case "noise":
                    data = Noise(data.Length, (uint)data.Length);
                    break;
                case "surplus passes in the first segment":
                    segments[0] = segments[0] with { Passes = 100 };
                    break;
                case "surplus passes in the last segment":
                    segments[^1] = segments[^1] with { Passes = 100 };
                    break;
                default:
                    (data, segments) = Cut(data, segments, segments[0].Length);
                    segments = [.. segments.Select((segment, i) => i == 0 ? segment : segment with { Passes = 100 })];
                    break;
            }

            // Both fillers are bytes that decoding would go on with if it read past the marker.
            int[] coefficients = Decode(decoder, vector, data, segments, filler: 0x00);
            Assert.True(coefficients.AsSpan().SequenceEqual(Decode(decoder, vector, data, segments, filler: 0x5A)), id);
        }
    }

    // The data ends with two bytes that belong to no segment.
    [Theory]
    [InlineData(4, 1, 2)]
    [InlineData(4, 1, -1)]
    [InlineData(1, 0, 0)]
    public void Segments_that_do_not_lie_in_the_data_are_refused(int dataLength, int firstLength, int secondLength)
    {
        byte[] data = Noise(dataLength, 1);
        byte[] before = [.. data];

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new BlockDecoder().Decode(
                data,
                [new BlockSegment(firstLength, 1), new BlockSegment(secondLength, 1)],
                bitPlanes: 4,
                roiShift: 0,
                BandOrientation.LowLow,
                BlockStyle.TerminateEachPass,
                width: 4,
                height: 4,
                new int[16]
            )
        );

        Assert.Equal(before, data);
    }

    // A bare codestream with an RGN segment of its first component before its first tile-part (ITU-T T.800 A.6.3).
    internal static byte[] WithRegion(byte[] codestream, byte shift)
    {
        int tile = codestream.AsSpan().IndexOf<byte>([0xFF, 0x90]);
        return [.. codestream[..tile], 0xFF, 0x5E, 0, 5, 0, 0, shift, .. codestream[tile..]];
    }

    // Decodes with a margin round the data and the coefficients, and holds that nothing but the coefficients changed.
    // shift: how many of the vector's bit-planes are a region of interest's.
    private static int[] Decode(
        BlockDecoder decoder,
        JsonElement vector,
        byte[] data,
        BlockSegment[] segments,
        byte filler = 0,
        int shift = 0
    )
    {
        int width = vector.GetProperty("width").GetInt32();
        int height = vector.GetProperty("height").GetInt32();
        byte[] before = new byte[data.Length + 2 + 2 * Margin];
        before.AsSpan().Fill(filler);
        data.CopyTo(before, Margin);
        byte[] after = [.. before];
        int[] coefficients = new int[width * height + 2 * Margin];
        coefficients.AsSpan().Fill(int.MinValue);

        decoder.Decode(
            after.AsSpan(Margin, data.Length + 2),
            segments,
            vector.GetProperty("bitPlanes").GetInt32() - shift,
            vector.GetProperty("roiShift").GetInt32() + shift,
            (BandOrientation)vector.GetProperty("orientation").GetInt32(),
            (BlockStyle)vector.GetProperty("style").GetInt32(),
            width,
            height,
            coefficients.AsSpan(Margin, width * height)
        );

        Assert.Equal(before, after);
        Assert.Equal(-1, coefficients.AsSpan(0, Margin).IndexOfAnyExcept(int.MinValue));
        Assert.Equal(-1, coefficients.AsSpan(Margin + width * height).IndexOfAnyExcept(int.MinValue));
        return coefficients[Margin..(Margin + width * height)];
    }

    private static byte[] Data(JsonElement vector) => vector.GetProperty("data").GetBytesFromBase64();

    private static BlockSegment[] Segments(JsonElement vector) =>
        [
            .. vector
                .GetProperty("segments")
                .EnumerateArray()
                .Select(segment => new BlockSegment(segment[0].GetInt32(), segment[1].GetInt32())),
        ];

    private static (byte[] Data, BlockSegment[] Segments) Cut(byte[] data, BlockSegment[] segments, int length)
    {
        var cut = new BlockSegment[segments.Length];
        int left = Math.Min(length, data.Length);
        data = data[..left];
        for (int i = 0; i < segments.Length; i++)
        {
            cut[i] = segments[i] with { Length = Math.Min(left, segments[i].Length) };
            left -= cut[i].Length;
        }
        return (data, cut);
    }

    // The passes a segment holds by ITU-T T.800 Table D.9, and no data in every fifth segment.
    private static BlockSegment[] SegmentsOfStyle(BlockStyle style, int passes, int length)
    {
        var segments = new List<BlockSegment>();
        while (passes > 0)
        {
            int i = segments.Count;
            int held = passes;
            if (style.HasFlag(BlockStyle.TerminateEachPass))
                held = 1;
            else if (style.HasFlag(BlockStyle.SelectiveBypass))
                held =
                    i == 0 ? 10
                    : i % 2 == 1 ? 2
                    : 1;
            held = Math.Min(held, passes);
            segments.Add(new BlockSegment(i % 5 == 4 ? 0 : length, held));
            passes -= held;
        }
        return [.. segments];
    }

    // Noise with one byte in eight 0xFF, which the coder treats apart.
    private static byte[] Noise(int length, uint seed)
    {
        byte[] noise = new byte[length];
        for (int i = 0; i < length; i++)
        {
            seed = unchecked(seed * 1664525 + 1013904223);
            noise[i] = ((seed >> 16) & 7) == 0 ? (byte)0xFF : (byte)(seed >> 24);
        }
        return noise;
    }
}

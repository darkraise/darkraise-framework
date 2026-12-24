using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Codecs.Jpeg2000;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

public class BlockEncoderTests
{
    public static TheoryData<string> Vectors => [.. Jpeg2000Assets.VectorIds("encode")];

    [Theory]
    [MemberData(nameof(Vectors))]
    public void A_block_encodes_to_the_bytes_and_passes_of_the_reference(string id) => Check(new BlockEncoder(), id);

    [Fact]
    public void One_instance_encodes_blocks_of_every_size_after_each_other()
    {
        var encoder = new BlockEncoder();

        foreach (string id in Jpeg2000Assets.VectorIds("encode").Reverse())
            Check(encoder, id);
    }

    // The plane's values are the picture's less 2048. Expected: the bytes, and the SHA-256 of them and of the passes, each
    // as a 32-bit rate, a double, a 32-bit length and a byte, from OpenJPEG 2.5.4 with -n 1 -b 64,64 -M style.
    [Theory]
    [InlineData((int)BlockStyle.ResetContexts, 4407, "df2f2764f72dfdaaa1021854c521537ea231b80f644683de6a064b46c7fb43ec")]
    [InlineData((int)BlockStyle.VerticallyCausal, 4405, "292e49f7508ad88c1e40f17f4ef57d5d4d91e3715d14bc74e90e79241fc48d6d")]
    [InlineData((int)BlockStyle.PredictableTermination, 4404, "77c11a9658a657a194bbf05075de21addf8f25bf81be8fd06d91b2b32b32e434")]
    [InlineData((int)BlockStyle.SegmentationSymbols, 4410, "e399894aae468ff0bd0bf518f64c52d59cb1d04e3d0325960d158936778e35d8")]
    [InlineData(
        (int)(BlockStyle.SelectiveBypass | BlockStyle.ResetContexts),
        4311,
        "cb838f32bfdecb4acad236b52a9c2904169df7d2034b55529ee831290df7c3f9"
    )]
    [InlineData(
        (int)(BlockStyle.SelectiveBypass | BlockStyle.TerminateEachPass),
        4319,
        "b5975992720a23906159cd06d48441b65d8aaf434e258b7bb0caa288ca1e8e65"
    )]
    [InlineData(
        (int)(BlockStyle.SelectiveBypass | BlockStyle.PredictableTermination),
        4296,
        "ad206c87b941bcb12fde7b7c811890e671763bcef668363d180fc9d09b3d49c9"
    )]
    [InlineData(
        (int)(BlockStyle.TerminateEachPass | BlockStyle.PredictableTermination),
        4416,
        "99a3604ad11a2fd96a548c6246f3fff380e1eb325af48647b97dc99a5928900c"
    )]
    public void Each_style_bit_encodes_as_the_reference(int style, int length, string sha256)
    {
        const int width = 61;
        const int height = 47;
        int[] plane = new int[width * height];
        uint seed = 1;
        for (int i = 0; i < plane.Length; i++)
        {
            seed = unchecked((seed * 1103515245) + 12345);
            int x = i % width;
            plane[i] = (int)((((uint)(x * (i / width))) + (seed >> 16 >> (x / 8))) & 4095) - 2048;
        }
        var encoder = new BlockEncoder();

        encoder.Encode(plane, width, width, height, Unweighted, (BlockStyle)style);

        Assert.Equal(length, encoder.Data.Length);
        using var record = new MemoryStream();
        using var writer = new BinaryWriter(record);
        writer.Write(encoder.Data);
        foreach (EncodedPass pass in encoder.Passes)
        {
            writer.Write(pass.Rate);
            writer.Write(pass.Distortion);
            writer.Write(pass.Length);
            writer.Write(pass.Terminated);
        }
        Assert.Equal(sha256, Convert.ToHexStringLower(SHA256.HashData(record.ToArray())));
    }

    [Fact]
    public void A_block_of_zeros_after_another_block_has_no_passes()
    {
        var encoder = new BlockEncoder();
        encoder.Encode([5, -6, 7, 8], 2, 2, 2, Unweighted, BlockStyle.None);

        double distortion = encoder.Encode(new int[12], 4, 4, 3, Unweighted, BlockStyle.None);

        Assert.Equal((0, 0.0, 0, 0), (encoder.BitPlanes, distortion, encoder.Passes.Length, encoder.Data.Length));
    }

    [Theory]
    [InlineData(0.49f, 0)]
    [InlineData(-0.49f, 0)]
    [InlineData(0.5f, 1)]
    [InlineData(-1.5f, 2)]
    public void A_coefficient_counts_from_one_step_on(float coefficient, int bitPlanes)
    {
        var weight = new BlockWeight(BandOrientation.HighLow, 0, Reversible: false, StepSize: 0.5, ComponentNorm: 1);
        var encoder = new BlockEncoder();

        encoder.Encode([BitConverter.SingleToInt32Bits(coefficient)], 1, 1, 1, weight, BlockStyle.None);

        Assert.Equal(bitPlanes, encoder.BitPlanes);
        Assert.Equal(Math.Max(0, (3 * bitPlanes) - 2), encoder.Passes.Length);
    }

    private static BlockWeight Unweighted => new(BandOrientation.LowLow, 0, Reversible: true, StepSize: 1, ComponentNorm: 1);

    private static void Check(BlockEncoder encoder, string id)
    {
        JsonElement vector = Jpeg2000Assets.Vector(id);
        int width = vector.GetProperty("width").GetInt32();
        int height = vector.GetProperty("height").GetInt32();
        var weight = new BlockWeight(
            (BandOrientation)vector.GetProperty("orientation").GetInt32(),
            vector.GetProperty("level").GetInt32(),
            vector.GetProperty("reversible").GetBoolean(),
            vector.GetProperty("stepSize").GetDouble(),
            vector.GetProperty("componentNorm").GetDouble()
        );
        int[] input = Jpeg2000Assets.Values(vector, "input");
        int stride = width + 3;
        int[] plane = new int[(stride * (height - 1)) + width];
        Array.Fill(plane, 0x41000000);
        for (int y = 0; y < height; y++)
            input.AsSpan(y * width, width).CopyTo(plane.AsSpan(y * stride));

        double distortion = encoder.Encode(
            plane,
            stride,
            width,
            height,
            weight,
            (BlockStyle)vector.GetProperty("style").GetInt32()
        );

        Assert.Equal(vector.GetProperty("bitPlanes").GetInt32(), encoder.BitPlanes);
        EncodedPass[] passes =
        [
            .. vector
                .GetProperty("passes")
                .EnumerateArray()
                .Select(pass => new EncodedPass(
                    pass[0].GetInt32(),
                    pass[1].GetDouble(),
                    pass[2].GetInt32(),
                    pass[3].GetInt32() != 0
                )),
        ];
        Assert.Equal(passes, encoder.Passes.ToArray());
        Assert.Equal(vector.GetProperty("distortion").GetDouble(), distortion);
        Assert.Equal(vector.GetProperty("resultLength").GetInt32(), encoder.Data.Length);
        Assert.Equal(vector.GetProperty("resultSha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(encoder.Data)));
    }
}

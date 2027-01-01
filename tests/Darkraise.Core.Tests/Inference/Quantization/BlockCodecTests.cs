using System.Buffers.Binary;
using System.Security.Cryptography;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Quantization;

namespace Darkraise.Tests.Inference.Quantization;

public sealed class BlockCodecTests
{
    private const int Rows = 16;
    private const int Columns = 4096;

    // The hashes and numbers were made with gguf-py 0.17.1: gguf.quants.dequantize of the blocks that MakeBlocks gives, and
    // the SHA-256 of its F32 numbers, little-endian.
    [Theory]
    [InlineData(
        "Q4_0",
        "175f3282b10b47ac1d8355d8c14448d42d91fef486714f4fdd7126e4b6d72c21",
        0.00018399953842163086f,
        -0.0003679990768432617f,
        0.0f
    )]
    [InlineData(
        "Q5_0",
        "745cbcb5a24ab89a6ec90b23b63adc010e46f236e78f9adafdd9d7bc244c142a",
        0.0008586645126342773f,
        0.0007359981536865234f,
        -0.0004906654357910156f
    )]
    [InlineData(
        "Q5_1",
        "c9be298d37ae4dea638ccec60d39248e204bd026f2ae0d3059918962835f3cc9",
        -0.012288570404052734f,
        -0.012288570404052734f,
        -0.01216590404510498f
    )]
    [InlineData(
        "Q8_0",
        "b364d3073bbe9f6a9dbad29181cb63ec795b96785179b9c04a2c21a2407b44c8",
        -0.0071759819984436035f,
        -0.005765318870544434f,
        -0.0014719963073730469f
    )]
    [InlineData(
        "Q4_K",
        "7eea235d876a1050d197e3ee13a9b68b6641f15bf0d534f650d9db140a9a1bb9",
        0.3189682960510254f,
        0.3189682960510254f,
        0.32387495040893555f
    )]
    [InlineData(
        "Q5_K",
        "1e89eb8d95a715e9a1e0149870aea7d936fceb2eb4198a870f7236f9c1a19726",
        0.35822153091430664f,
        0.36803483963012695f,
        0.35576820373535156f
    )]
    [InlineData(
        "Q6_K",
        "87239a13b78d356c867699f3bda93b15f3fa499ceb0e8dc687c8aff2ab894e2c",
        -659.4697265625f,
        -628.06640625f,
        157.0166015625f
    )]
    public void Read_BlocksOfAnyBytes_GivesTheBitsOfGgufPy(string typeName, string hash, float first, float second, float third)
    {
        TensorType type = Enum.Parse<TensorType>(typeName);
        byte[] blocks = MakeBlocks(type);
        float[] numbers = new float[Rows * Columns];

        BlockCodec.Read(type, blocks, numbers);

        Assert.Equal([first, second, third], numbers[..3]);
        byte[] bytes = new byte[numbers.Length * sizeof(float)];
        for (int i = 0; i < numbers.Length; i++)
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * sizeof(float)), numbers[i]);
        Assert.Equal(hash, Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    [Fact]
    public void Read_BytesThatAreNotJustTheBlocks_AreRefused()
    {
        foreach (string typeName in new[] { "Q4_0", "Q5_0", "Q5_1", "Q8_0", "Q4_K", "Q5_K", "Q6_K" })
        {
            TensorType type = Enum.Parse<TensorType>(typeName);
            int bytes = type.BlockBytes(),
                columns = type.BlockColumns();
            BlockCodec.Read(type, [], []);
            foreach ((int given, int wanted) in new[] { (bytes - 1, columns), (bytes + 1, columns), (bytes, 0), (0, columns) })
                Assert.Throws<ArgumentException>(() => BlockCodec.Read(type, new byte[given], new float[wanted]));
            Assert.Throws<ArgumentException>(() => BlockCodec.Read(type, new byte[bytes], new float[columns - 1]));
        }

        Assert.Throws<ArgumentException>(() => BlockCodec.Read(TensorType.F32, new byte[4], new float[1]));
    }

    // Any bytes, in which only the exponents of the F16 numbers are made smaller, so that none is infinite.
    private static byte[] MakeBlocks(TensorType type)
    {
        int blockBytes = type.BlockBytes();
        byte[] blocks = new byte[Rows * Columns / type.BlockColumns() * blockBytes];
        uint x = 12345;
        foreach (ref byte b in blocks.AsSpan())
        {
            x = x * 1664525 + 1013904223;
            b = (byte)(x >> 24);
        }

        int[] places = type switch
        {
            TensorType.Q6_K => [209],
            TensorType.Q5_1 or TensorType.Q4_K or TensorType.Q5_K => [1, 3],
            _ => [1],
        };
        for (int block = 0; block < blocks.Length; block += blockBytes)
        {
            foreach (int place in places)
                blocks[block + place] &= 0xBF;
        }

        return blocks;
    }
}

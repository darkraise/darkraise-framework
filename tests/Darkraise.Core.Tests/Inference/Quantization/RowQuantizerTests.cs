using System.Runtime.InteropServices;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Quantization;

namespace Darkraise.Tests.Inference.Quantization;

public sealed class RowQuantizerTests
{
    // Made with numpy by the lines of CTranslate2's converter: amax, 127 / amax, rint.
    private static readonly float[] Rows = [0.5f, -1, 0.25f, 0, 0, 0, 0.5f, 2.5f, -127, 1e-42f, 0, -1e-42f];
    private static readonly sbyte[] Expected = [64, -127, 32, 0, 0, 0, 0, 2, -127, 0, 0, 0];
    private static readonly float[] ExpectedScales = [127, 1, 1, float.MaxValue];

    [Theory]
    [InlineData("F32")]
    [InlineData("F16")]
    [InlineData("BF16")]
    public void ReadRows_GivesTheBytesAndScalesOfTheConverter(string typeName)
    {
        TensorType type = Enum.Parse<TensorType>(typeName);
        // The smallest numbers do not exist in the shorter types.
        int rows = type == TensorType.F32 ? 4 : 3;
        RowQuantizer quantizer = new(new("w", type, rows, 3), new Source(type, 3, Rows[..(rows * 3)]));
        byte[] all = new byte[rows * 3];
        float[] scales = new float[rows];

        quantizer.ReadRows(0, all);
        quantizer.ReadScales(0, scales);

        Assert.Equal(new WeightRequest("w", TensorType.I8Row, rows, 3), quantizer.Request);
        Assert.Equal(Expected[..(rows * 3)], all.Select(b => (sbyte)b));
        Assert.Equal(ExpectedScales[..rows], scales);
        byte[] middle = new byte[6];
        quantizer.ReadRows(1, middle);
        Assert.Equal(all[3..9], middle);
    }

    [Fact]
    public void ReadScales_ARowThatIsNotFinite_HasNoScale()
    {
        RowQuantizer quantizer = new(
            new("w", TensorType.F32, 2, 2),
            new Source(TensorType.F32, 2, [1, float.NaN, float.PositiveInfinity, 1])
        );
        float[] scales = new float[2];

        quantizer.ReadScales(0, scales);

        Assert.All(scales, scale => Assert.True(float.IsNaN(scale)));
        Assert.Throws<ArgumentException>(() =>
            new RowQuantizer(new("w", TensorType.Q8_0, 1, 32), new Source(TensorType.F32, 32, []))
        );
    }

    [Theory]
    [InlineData("F32")]
    [InlineData("F16")]
    [InlineData("BF16")]
    public void BlockQuantizer_EveryBlock_HasItsOwnScale(string typeName)
    {
        TensorType type = Enum.Parse<TensorType>(typeName);
        // The blocks of the first row are a thousand times as large as the next, and then there is one of zeros.
        float[] numbers = [.. Enumerable.Range(0, 128).Select(i => i >= 96 ? 0 : (i % 32 - 15.5f) * (i < 32 ? 64 : 0.0625f))];
        BlockQuantizer quantizer = new(new("w", type, 2, 64), new Source(type, 64, numbers));
        byte[] all = new byte[4 * 34];
        float[] read = new float[128];

        quantizer.ReadRows(0, all);
        BlockCodec.Read(TensorType.Q8_0, all, read);

        Assert.Equal(new WeightRequest("w", TensorType.Q8_0, 2, 64), quantizer.Request);
        for (int i = 0; i < numbers.Length; i++)
            Assert.Equal(numbers[i], read[i], 15.5f * (i < 32 ? 64 : 0.0625f) / 127 * 0.51f + 1e-9f);
        byte[] last = new byte[2 * 34];
        quantizer.ReadRows(1, last);
        Assert.Equal(all[(2 * 34)..], last);
    }

    [Fact]
    public void BlockQuantizer_RefusesWhatIsNoWholeBlock()
    {
        Assert.False(BlockQuantizer.CanQuantize(new("w", TensorType.F32, 1, 33)));
        Assert.False(BlockQuantizer.CanQuantize(new("w", TensorType.I8Row, 1, 32)));
        Assert.Throws<ArgumentException>(() =>
            new BlockQuantizer(new("w", TensorType.F32, 1, 33), new Source(TensorType.F32, 33, new float[33]))
        );
        float[] numbers = new float[32];
        numbers[7] = float.NaN;
        byte[] block = new byte[34];

        new BlockQuantizer(new("w", TensorType.F32, 1, 32), new Source(TensorType.F32, 32, numbers)).ReadRows(0, block);

        Assert.True(Half.IsNaN(BitConverter.ToHalf(block)));
    }

    [Fact]
    public void FloatRows_EveryNumberOf16Bits_IsExact()
    {
        ushort[] all = [.. Enumerable.Range(0, 65536).Select(i => (ushort)i)];
        float[] numbers = new float[all.Length];

        FloatRows.Read(TensorType.F16, MemoryMarshal.AsBytes<ushort>(all), numbers);
        Assert.All(all, bits => Assert.Equal((float)BitConverter.UInt16BitsToHalf(bits), numbers[bits]));
        FloatRows.Read(TensorType.BF16, MemoryMarshal.AsBytes<ushort>(all), numbers);
        Assert.All(all, bits => Assert.Equal((uint)bits << 16, BitConverter.SingleToUInt32Bits(numbers[bits])));
        Assert.Throws<ArgumentException>(() => FloatRows.Read(TensorType.F32, new byte[7], numbers));
    }

    private sealed class Source(TensorType type, int columns, float[] numbers) : IWeightSource
    {
        public void ReadRows(int firstRow, Span<byte> rows)
        {
            ReadOnlySpan<float> wanted = numbers.AsSpan(firstRow * columns, rows.Length / type.BlockBytes());
            for (int i = 0; i < wanted.Length; i++)
            {
                switch (type)
                {
                    case TensorType.F32:
                        MemoryMarshal.Write(rows[(i * 4)..], wanted[i]);
                        break;
                    case TensorType.F16:
                        MemoryMarshal.Write(rows[(i * 2)..], (Half)wanted[i]);
                        break;
                    default:
                        MemoryMarshal.Write(rows[(i * 2)..], (ushort)(BitConverter.SingleToUInt32Bits(wanted[i]) >> 16));
                        break;
                }
            }
        }

        public void ReadScales(int firstRow, Span<float> scales) => throw new NotSupportedException();
    }
}

using Darkraise.Imaging;
using Darkraise.Imaging.Codecs.Jbig2;

namespace Darkraise.Tests.Imaging.Codecs.Jbig2.Procedures;

public sealed class Jbig2BitmapTests
{
    [Fact]
    public void Fill_leaves_the_bits_past_the_width_white()
    {
        var bitmap = new Jbig2Bitmap(11, 2);

        bitmap.Fill(black: true);
        Assert.Equal([0xFF, 0xE0, 0xFF, 0xE0], bitmap.Data);

        bitmap.Fill(black: false);
        Assert.Equal([0, 0, 0, 0], bitmap.Data);
    }

    // T.88's operators on the four pairs of pixels: target 0011, source 0101.
    [Theory]
    [InlineData(Jbig2Operator.Or, 0b0111_0000)]
    [InlineData(Jbig2Operator.And, 0b0001_0000)]
    [InlineData(Jbig2Operator.Xor, 0b0110_0000)]
    [InlineData(Jbig2Operator.Xnor, 0b1001_0000)]
    [InlineData(Jbig2Operator.Replace, 0b0101_0000)]
    public void Compose_combines_a_pixel_as_the_operator_says(object op, byte expected)
    {
        var target = new Jbig2Bitmap(4, 1);
        target.Data[0] = 0b0011_0000;
        var source = new Jbig2Bitmap(4, 1);
        source.Data[0] = 0b0101_0000;

        target.Compose(source, 0, 0, (Jbig2Operator)op);

        Assert.Equal(expected, target.Data[0]);
    }

    // Against one pixel at a time, over the widths and offsets where the words of either bitmap begin and end.
    [Theory]
    [InlineData(1, 1)]
    [InlineData(9, 3)]
    [InlineData(64, 2)]
    [InlineData(71, 5)]
    [InlineData(200, 4)]
    public void Compose_touches_the_pixels_that_overlap_and_no_other(int width, int height)
    {
        Jbig2Bitmap source = Noise(width, height, seed: 1);
        foreach (int targetWidth in (int[])[1, 8, 63, 65, 130])
        {
            Jbig2Bitmap before = Noise(targetWidth, 6, seed: 2);
            foreach (int y in (int[])[-height, -1, 0, 5, 6])
            {
                for (int x = -width - 1; x <= targetWidth + 1; x += x is > -10 and < 10 ? 1 : 7)
                {
                    foreach (Jbig2Operator op in Enum.GetValues<Jbig2Operator>())
                    {
                        var actual = new Jbig2Bitmap(targetWidth, 6);
                        before.Data.CopyTo(actual.Data, 0);
                        actual.Compose(source, x, y, op);

                        Assert.True(
                            PixelByPixel(before, source, x, y, op).AsSpan().SequenceEqual(actual.Data),
                            $"{width}x{height} on {targetWidth} at ({x}, {y}) with {op}"
                        );
                    }
                }
            }
        }
    }

    // Pixels are counted 64 at a time up to past the width less one, which must stay an int.
    [Fact]
    public void A_width_whose_last_64_pixels_pass_an_int_is_refused()
    {
        Assert.Equal(2_147_483_584, new Jbig2Bitmap(2_147_483_584, 0).Width);
        Assert.Throws<ImageLimitExceededException>(() => new Jbig2Bitmap(2_147_483_585, 0));
        Assert.Throws<ImageLimitExceededException>(() => new Jbig2Bitmap(int.MaxValue, 1));
    }

    [Theory]
    [InlineData(int.MinValue, 0)]
    [InlineData(int.MaxValue, 0)]
    [InlineData(0, int.MinValue)]
    [InlineData(0, int.MaxValue)]
    public void Compose_ignores_a_bitmap_far_outside(int x, int y)
    {
        var target = new Jbig2Bitmap(8, 1);
        Jbig2Bitmap source = Noise(40, 3, seed: 1);

        target.Compose(source, x, y, Jbig2Operator.Xnor);

        Assert.Equal(0, target.Data[0]);
        Assert.Equal(0, ComposeCost(target, source, x, y));
    }

    [Theory]
    [InlineData(0, 0, 3, 3)]
    [InlineData(7, 0, 3, 6)]
    [InlineData(-7, 1, 2, 2)]
    [InlineData(-8, 1, 0, 0)]
    [InlineData(23, 2, 1, 1)]
    [InlineData(24, 0, 0, 0)]
    public void A_composition_costs_the_rows_and_the_bytes_of_the_overlap(int x, int y, int rows, int bytes) =>
        Assert.Equal((16 * rows) + bytes, ComposeCost(new Jbig2Bitmap(24, 3), new Jbig2Bitmap(8, 3), x, y));

    [Fact]
    public void Columns_are_copied_from_any_place()
    {
        var bitmap = new Jbig2Bitmap(20, 2);
        ((byte[])[0b0000_0001, 0b0110_1000, 0b0001_0000, 0, 0b1000_0000, 0]).CopyTo(bitmap.Data, 0);

        Jbig2Bitmap columns = bitmap.Columns(7, 10);

        Assert.Equal((10, 2), (columns.Width, columns.Height));
        Assert.Equal([0b1011_0100, 0, 0b0100_0000, 0], columns.Data);
    }

    private static byte[] PixelByPixel(Jbig2Bitmap target, Jbig2Bitmap source, int x, int y, Jbig2Operator op)
    {
        byte[] result = [.. target.Data];
        for (int row = 0; row < source.Height; row++)
        {
            for (int column = 0; column < source.Width; column++)
            {
                if (x + column < 0 || x + column >= target.Width || y + row < 0 || y + row >= target.Height)
                {
                    continue;
                }

                int at = ((y + row) * target.Stride) + ((x + column) / 8);
                int bit = 0x80 >> ((x + column) % 8);
                bool old = (result[at] & bit) != 0;
                bool drawn = (source.Data[(row * source.Stride) + (column / 8)] & (0x80 >> (column % 8))) != 0;
                bool black = op switch
                {
                    Jbig2Operator.Or => old || drawn,
                    Jbig2Operator.And => old && drawn,
                    Jbig2Operator.Xor => old != drawn,
                    Jbig2Operator.Xnor => old == drawn,
                    _ => drawn,
                };
                result[at] = (byte)(black ? result[at] | bit : result[at] & ~bit);
            }
        }

        return result;
    }

    private static long ComposeCost(Jbig2Bitmap target, Jbig2Bitmap source, int x, int y)
    {
        Jbig2Work work = Jbig2CodedBits.Work();
        target.Compose(source, x, y, Jbig2Operator.Or, work);
        return work.Spent;
    }

    private static Jbig2Bitmap Noise(int width, int height, int seed)
    {
        var bitmap = new Jbig2Bitmap(width, height);
        new Random(seed).NextBytes(bitmap.Data);
        for (int y = 0; y < height && width % 8 != 0; y++)
        {
            bitmap.Row(y)[^1] &= (byte)(0xFF00 >> (width % 8));
        }

        return bitmap;
    }
}

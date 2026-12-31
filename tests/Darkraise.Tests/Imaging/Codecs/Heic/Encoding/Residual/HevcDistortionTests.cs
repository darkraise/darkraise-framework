using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Residual;

public class HevcDistortionTests
{
    public static TheoryData<string, int> Files => HevcKernelTraces.Files;

    [Theory]
    [MemberData(nameof(Files))]
    public void Satd_is_the_reference_encoders(string file, int depth) =>
        HevcKernelTraces.Check<HevcSatdRecord>(
            file,
            record =>
                Assert.Equal(
                    record.Cost,
                    HevcDistortion.Satd(record.Source, record.Size, record.Prediction, record.Size, record.Size, depth)
                )
        );

    // One sample differs by d, so every Hadamard coefficient is d or -d: 16 of them at 4x4, 64 in one 8x8 block. A 4x4
    // block's cost stays at the scale of 10-bit samples.
    [Theory]
    [InlineData(4, 8, 255, 2040)]
    [InlineData(8, 8, 255, 4080)]
    [InlineData(32, 8, 255, 4080)]
    [InlineData(4, 10, 1023, 8184)]
    [InlineData(16, 10, 1023, 4092)]
    public void Satd_of_one_differing_sample(int size, int depth, int difference, int cost) =>
        HevcKernelTraces.AtEveryWidth(() =>
        {
            int stride = size + 3;
            ushort[] source = new ushort[stride * size];
            ushort[] prediction = new ushort[size * size];
            source[(stride * (size - 1)) + size - 2] = (ushort)difference;
            Assert.Equal(cost, HevcDistortion.Satd(source, stride, prediction, size, size, depth));
            Assert.Equal(cost, HevcDistortion.Satd(prediction, size, source, stride, size, depth));
        });

    // A block that differs by d everywhere has one coefficient a transform, 16d or 64d: past 16 bits at 10-bit samples.
    [Theory]
    [InlineData(4, 8, 255, 2040)]
    [InlineData(8, 8, 255, 4080)]
    [InlineData(32, 8, 255, 65280)]
    [InlineData(4, 10, 1023, 8184)]
    [InlineData(8, 10, 1023, 4092)]
    [InlineData(32, 10, 1023, 65472)]
    public void Satd_of_the_largest_difference(int size, int depth, int difference, int cost) =>
        HevcKernelTraces.AtEveryWidth(() =>
        {
            ushort[] source = new ushort[size * size];
            ushort[] prediction = new ushort[size * size];
            Array.Fill(source, (ushort)difference);
            Assert.Equal(cost, HevcDistortion.Satd(source, size, prediction, size, size, depth));
            Assert.Equal(cost, HevcDistortion.Satd(prediction, size, source, size, size, depth));
        });

    // size * size * d * d, brought to the scale of 8-bit samples by one shift of the whole sum.
    [Theory]
    [InlineData(4, 8, 255, 1040400)]
    [InlineData(8, 8, 3, 576)]
    [InlineData(32, 8, 255, 66585600)]
    [InlineData(4, 10, 1, 1)]
    [InlineData(8, 10, 1023, 4186116)]
    [InlineData(16, 10, 1023, 16744464)]
    [InlineData(32, 10, 1023, 66977856)]
    public void Ssd_of_an_even_difference(int size, int depth, int difference, int cost) =>
        HevcKernelTraces.AtEveryWidth(() =>
        {
            int stride = size + 5;
            ushort[] source = new ushort[stride * size];
            Array.Fill(source, (ushort)1023);
            ushort[] reconstruction = new ushort[size * size];
            Array.Fill(reconstruction, (ushort)(1023 - difference));
            Assert.Equal(cost, HevcDistortion.Ssd(source, stride, reconstruction, size, size, depth));
            Assert.Equal(cost, HevcDistortion.Ssd(reconstruction, size, source, stride, size, depth));
        });

    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(32)]
    public void Ssd_reads_the_blocks_samples_alone(int size) =>
        HevcKernelTraces.AtEveryWidth(() =>
        {
            int stride = size + 1;
            ushort[] source = new ushort[(stride * (size - 1)) + size];
            ushort[] reconstruction = new ushort[size * size];
            int expected = 0;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    source[(y * stride) + x] = (ushort)((7 * x) + (3 * y));
                    reconstruction[(y * size) + x] = (ushort)(5 * y);
                    expected += ((7 * x) - (2 * y)) * ((7 * x) - (2 * y));
                }

                if (y < size - 1)
                    source[(y * stride) + size] = 200;
            }

            Assert.Equal(expected, HevcDistortion.Ssd(source, stride, reconstruction, size, size, 8));
        });
}

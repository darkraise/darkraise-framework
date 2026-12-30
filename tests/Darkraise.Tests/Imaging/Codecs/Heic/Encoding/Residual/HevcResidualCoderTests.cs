using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.Imaging.Codecs.Heic.Hevc.Transform;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Residual;

public class HevcResidualCoderTests
{
    public static TheoryData<string, int> Files => HevcKernelTraces.Files;

    [Theory]
    [MemberData(nameof(Files))]
    public void A_unit_is_coded_as_the_reference_encoder_codes_it(string file, int depth) =>
        HevcKernelTraces.Check<HevcTuRecord>(
            file,
            record =>
            {
                short[] levels = new short[record.Levels.Length];
                ushort[] reconstruction = new ushort[record.Reconstruction.Length];
                bool isCoded = HevcResidualCoder.Code(
                    record.Source,
                    record.Size,
                    record.Prediction,
                    record.Size,
                    reconstruction,
                    record.Size,
                    levels,
                    Parameters(record, depth),
                    record.Contexts
                );
                Assert.Equal(record.Levels.AsSpan().ContainsAnyExcept((short)0), isCoded);
                Assert.Equal(record.Levels, levels);
                Assert.Equal(record.Reconstruction, reconstruction);
            }
        );

    [Theory]
    [MemberData(nameof(Files))]
    public void A_unit_may_be_reconstructed_over_its_prediction(string file, int depth) =>
        HevcKernelTraces.Check<HevcTuRecord>(
            file,
            record =>
            {
                int sourceStride = record.Size + 7;
                int stride = record.Size + 9;
                ushort[] source = Padded(record.Source, record.Size, sourceStride, 1);
                ushort[] samples = Padded(record.Prediction, record.Size, stride, 2);
                short[] levels = new short[record.Levels.Length];
                HevcResidualCoder.Code(
                    source,
                    sourceStride,
                    samples,
                    stride,
                    samples,
                    stride,
                    levels,
                    Parameters(record, depth),
                    record.Contexts
                );
                Assert.Equal(record.Levels, levels);
                Assert.Equal(Padded(record.Reconstruction, record.Size, stride, 2), samples);
            }
        );

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void A_unit_without_levels_takes_its_prediction(int log2Size) =>
        HevcKernelTraces.AtEveryWidth(() =>
        {
            int size = 1 << log2Size;
            ushort[] prediction = [.. Enumerable.Range(0, size * size).Select(i => (ushort)(i % 251))];
            ushort[] source = [.. prediction.Select(sample => (ushort)(sample + 1))];
            ushort[] reconstruction = new ushort[size * size];
            short[] levels = new short[size * size];
            Array.Fill(levels, (short)99);
            byte[] contexts = new byte[HevcContexts.Count];
            HevcContexts.Initialize(contexts, 40);
            var tu = new HevcTuParameters(0, log2Size, HevcScan.DiagonalIndex, 0, 40, 8, HevcLambda.For(40));
            Assert.False(HevcResidualCoder.Code(source, size, prediction, size, reconstruction, size, levels, tu, contexts));
            Assert.Equal(prediction, reconstruction);
            Assert.False(levels.AsSpan().ContainsAnyExcept((short)0));
        });

    internal static HevcTuParameters Parameters(HevcTuRecord record, int depth) =>
        new(record.Component, int.Log2(record.Size), record.Scan, record.TransformDepth, record.Qp, depth, record.Lambda);

    private static ushort[] Padded(ushort[] block, int size, int stride, ushort filler)
    {
        ushort[] padded = new ushort[stride * size];
        Array.Fill(padded, filler);
        for (int y = 0; y < size; y++)
            block.AsSpan(y * size, size).CopyTo(padded.AsSpan(y * stride));
        return padded;
    }
}

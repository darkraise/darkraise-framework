using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.Imaging.Codecs.Heic.Hevc.Transform;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Residual;

public class HevcQuantizerTests
{
    public static TheoryData<string, int> Files => HevcKernelTraces.Files;

    [Theory]
    [MemberData(nameof(Files))]
    public void Optimised_levels_are_the_reference_encoders(string file, int depth) =>
        HevcKernelTraces.Check<HevcRdoqRecord>(
            file,
            record =>
            {
                var tu = new HevcTuParameters(
                    record.IsLuma ? 0 : 1,
                    int.Log2(record.Size),
                    record.Scan,
                    record.TransformDepth,
                    record.Qp,
                    depth,
                    record.Lambda
                );
                AssertLevels(record.Levels, record.Coefficients, tu, record.Contexts);
            }
        );

    [Theory]
    [MemberData(nameof(Files))]
    public void The_levels_of_whole_units_are_the_reference_encoders(string file, int depth) =>
        HevcKernelTraces.Check<HevcTuRecord>(
            file,
            record =>
                AssertLevels(
                    record.Levels,
                    record.Coefficients,
                    HevcResidualCoderTests.Parameters(record, depth),
                    record.Contexts
                )
        );

    [Fact]
    public void Sign_hiding_overflows_as_in_the_reference_encoder()
    {
        AssertTraced(HevcTracedBlock.OverflowAt50);
        AssertTraced(HevcTracedBlock.OverflowAt51);
    }

    [Fact]
    public void Sign_hiding_does_not_raise_a_first_level_it_may_not_drop() => AssertTraced(HevcTracedBlock.FirstLevelStays);

    // At QP 0 a 4x4 block at 8 bits has (32768 * 26214 + 175104) >> 19 and a 32x32 one 32768 * 26214 / 65536, whole.
    [Theory]
    [InlineData(2, -32768, -1638)]
    [InlineData(2, 32767, 1638)]
    [InlineData(5, -32768, -13107)]
    [InlineData(5, 32767, 13107)]
    public void The_largest_coefficients_keep_their_level(int log2Size, int coefficient, int level) =>
        HevcKernelTraces.AtEveryWidth(() =>
        {
            short[] coefficients = new short[1 << (2 * log2Size)];
            coefficients[0] = (short)coefficient;
            short[] levels = new short[coefficients.Length];
            Array.Fill(levels, (short)99);
            HevcResidualCoder.Quantize(coefficients, levels, Luma(log2Size, 0, 8), Contexts(0));
            Assert.Equal(level, levels[0]);
            Assert.False(levels.AsSpan(1).ContainsAnyExcept((short)0));
        });

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Small_coefficients_have_no_levels(int log2Size) =>
        HevcKernelTraces.AtEveryWidth(() =>
        {
            short[] coefficients = new short[1 << (2 * log2Size)];
            Array.Fill(coefficients, (short)-20);
            short[] levels = new short[coefficients.Length];
            Array.Fill(levels, (short)99);
            HevcResidualCoder.Quantize(coefficients, levels, Luma(log2Size, 51, 8), Contexts(51));
            Assert.False(levels.AsSpan().ContainsAnyExcept((short)0));
        });

    private static HevcTuParameters Luma(int log2Size, int qp, int depth) =>
        new(0, log2Size, HevcScan.DiagonalIndex, 0, qp, depth, HevcLambda.For(qp));

    private static byte[] Contexts(int qp)
    {
        byte[] contexts = new byte[HevcContexts.Count];
        HevcContexts.Initialize(contexts, qp);
        return contexts;
    }

    private static void AssertTraced(HevcTracedBlock block) =>
        HevcKernelTraces.AtEveryWidth(() => AssertLevels(block.Levels, block.Coefficients, block.Parameters, block.Contexts));

    private static void AssertLevels(short[] expected, short[] coefficients, in HevcTuParameters tu, byte[] contexts)
    {
        short[] levels = new short[expected.Length];
        Array.Fill(levels, (short)99);
        HevcResidualCoder.Quantize(coefficients, levels, tu, contexts);
        int same = expected.AsSpan().CommonPrefixLength(levels);
        if (same < expected.Length)
            Assert.Fail($"{tu}: level {same} is {levels[same]}, not {expected[same]}.");
    }
}

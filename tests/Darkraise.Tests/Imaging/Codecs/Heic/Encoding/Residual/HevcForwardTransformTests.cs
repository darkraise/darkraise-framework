using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Transform;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Residual;

public class HevcForwardTransformTests
{
    private static readonly int[] s_sine = [29, 55, 74, 84, 74, 74, 0, -74, 84, -29, -74, 55, 55, -84, 74, -29];

    public static TheoryData<string, int> Files => HevcKernelTraces.Files;

    public static TheoryData<int, bool, int> Kinds
    {
        get
        {
            var kinds = new TheoryData<int, bool, int>();
            foreach (int depth in (int[])[8, 10])
            {
                kinds.Add(2, true, depth);
                for (int log2Size = 2; log2Size <= 5; log2Size++)
                    kinds.Add(log2Size, false, depth);
            }

            return kinds;
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Coefficients_are_the_reference_encoders(string file, int depth) =>
        HevcKernelTraces.Check<HevcTuRecord>(
            file,
            record =>
            {
                short[] residual = [.. record.Source.Zip(record.Prediction, (source, sample) => (short)(source - sample))];
                short[] coefficients = new short[residual.Length];
                bool isDst = record.Component == 0 && record.Size == 4;
                HevcResidualCoder.Forward(residual, coefficients, int.Log2(record.Size), isDst, depth);
                Assert.Equal(record.Coefficients, coefficients);
            }
        );

    // 64 * size * 1023 >> (log2 size + 1), which the column pass keeps: the largest coefficient a DCT gives.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void The_largest_flat_residual_gives_one_coefficient(int log2Size) =>
        HevcKernelTraces.AtEveryWidth(() =>
        {
            short[] residual = new short[1 << (2 * log2Size)];
            short[] coefficients = new short[residual.Length];
            Array.Fill(residual, (short)-1023);
            HevcResidualCoder.Forward(residual, coefficients, log2Size, isDst: false, 10);
            Assert.Equal(-32736, coefficients[0]);
            Assert.False(coefficients.AsSpan(1).ContainsAnyExcept((short)0));
        });

    // The residuals that follow the signs of a row of the matrix in both directions give the largest results of both
    // passes; with random ones they cover sums of two rows that need more than 16 bits, and those that do not.
    [Theory]
    [MemberData(nameof(Kinds))]
    public void The_passes_are_whole_matrix_products(int log2Size, bool isDst, int depth)
    {
        int size = 1 << log2Size;
        int[] matrix = isDst ? s_sine : HevcInverseTransform.Matrix(size).ToArray();
        int largest = (1 << depth) - 1;
        var random = new Random(7);
        for (int trial = 0; trial < 2 * size; trial++)
        {
            int row = trial >> 1;
            bool follows = (trial & 1) == 0;
            short[] residual = new short[size * size];
            for (int i = 0; i < residual.Length; i++)
            {
                residual[i] = (short)(
                    follows
                        ? largest * Math.Sign(matrix[(row * size) + (i % size)]) * Math.Sign(matrix[(row * size) + (i / size)])
                    : (trial & 2) == 0 ? random.Next(-largest, largest + 1)
                    : random.Next(-largest / 8, (largest / 8) + 1)
                );
            }

            short[] expected = Product(residual, matrix, log2Size, depth);
            HevcKernelTraces.AtEveryWidth(() =>
            {
                short[] coefficients = new short[size * size];
                HevcResidualCoder.Forward(residual, coefficients, log2Size, isDst, depth);
                Assert.Equal(expected, coefficients);
            });
        }
    }

    private static short[] Product(short[] residual, int[] matrix, int log2Size, int depth)
    {
        int size = 1 << log2Size;
        int rowShift = log2Size + depth - 9;
        int columnShift = log2Size + 6;
        short[] coefficients = new short[size * size];
        for (int v = 0; v < size; v++)
        {
            for (int h = 0; h < size; h++)
            {
                int column = 0;
                for (int y = 0; y < size; y++)
                {
                    int row = 0;
                    for (int x = 0; x < size; x++)
                        row += matrix[(h * size) + x] * residual[(y * size) + x];
                    column += matrix[(v * size) + y] * (short)((row + (1 << (rowShift - 1))) >> rowShift);
                }

                coefficients[(v * size) + h] = (short)((column + (1 << (columnShift - 1))) >> columnShift);
            }
        }

        return coefficients;
    }
}

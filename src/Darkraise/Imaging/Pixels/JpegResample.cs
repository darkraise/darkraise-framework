// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdsample.c and src/jcsample.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;

namespace Darkraise.Imaging.Pixels;

// jdsample.c's h2v1_fancy_upsample, h1v2_fancy_upsample, h2v2_fancy_upsample and int_upsample (h2v1_upsample and
// h2v2_upsample are its factor-2 cases) and jcsample.c's h2v1_downsample, h2v2_downsample and int_downsample, one
// row per call, at 8 bits and, over ushort samples, at 12 and 16 bits; 16 bits has no fancy upsampling, as in
// libjpeg-turbo. The fancy upsamplers' first and last outputs, which the C code copies, are the triangle filter over
// an edge-replicated row, which equals the copy; libjpeg-turbo switches rows of 1 or 2 samples to box upsampling, and
// here a one-sample row is that filter too. A downsampler's input shorter than its output needs is extended by its
// last sample, as expand_right_edge does.
internal static partial class JpegResample
{
    private static readonly SimdWidth Width = SimdSupport.Detected;

    public static void UpsampleH2V1Fancy(ReadOnlySpan<byte> input, int inputWidth, Span<byte> output)
    {
        switch (Width)
        {
            case SimdWidth.V256:
                UpsampleH2V1FancyV256(input, inputWidth, output);
                break;
            case SimdWidth.V128:
                UpsampleH2V1FancyV128(input, inputWidth, output);
                break;
            default:
                UpsampleH2V1FancyScalar(input, inputWidth, output);
                break;
        }
    }

    public static void UpsampleH2V1FancyScalar(ReadOnlySpan<byte> input, int inputWidth, Span<byte> output) =>
        H2V1Fancy(input, inputWidth, output);

    public static void UpsampleH2V1Fancy(ReadOnlySpan<ushort> input, int inputWidth, Span<ushort> output, int bits)
    {
        CheckFancyDepth(bits);
        H2V1Fancy(input, inputWidth, output);
    }

    public static void UpsampleH1V2Fancy(
        ReadOnlySpan<byte> nearer,
        ReadOnlySpan<byte> further,
        int width,
        bool lowerRow,
        Span<byte> output
    ) => H1V2Fancy(nearer, further, width, lowerRow, output);

    public static void UpsampleH1V2Fancy(
        ReadOnlySpan<ushort> nearer,
        ReadOnlySpan<ushort> further,
        int width,
        bool lowerRow,
        Span<ushort> output,
        int bits
    )
    {
        CheckFancyDepth(bits);
        H1V2Fancy(nearer, further, width, lowerRow, output);
    }

    public static void UpsampleH2V2Fancy(ReadOnlySpan<byte> nearer, ReadOnlySpan<byte> further, int inputWidth, Span<byte> output)
    {
        switch (Width)
        {
            case SimdWidth.V256:
                UpsampleH2V2FancyV256(nearer, further, inputWidth, output);
                break;
            case SimdWidth.V128:
                UpsampleH2V2FancyV128(nearer, further, inputWidth, output);
                break;
            default:
                UpsampleH2V2FancyScalar(nearer, further, inputWidth, output);
                break;
        }
    }

    public static void UpsampleH2V2FancyScalar(
        ReadOnlySpan<byte> nearer,
        ReadOnlySpan<byte> further,
        int inputWidth,
        Span<byte> output
    ) => H2V2Fancy(nearer, further, inputWidth, output);

    public static void UpsampleH2V2Fancy(
        ReadOnlySpan<ushort> nearer,
        ReadOnlySpan<ushort> further,
        int inputWidth,
        Span<ushort> output,
        int bits
    )
    {
        CheckFancyDepth(bits);
        H2V2Fancy(nearer, further, inputWidth, output);
    }

    public static void UpsampleBox(ReadOnlySpan<byte> input, int inputWidth, int horizontalFactor, Span<byte> output) =>
        Box(input, inputWidth, horizontalFactor, output);

    public static void UpsampleBox(
        ReadOnlySpan<ushort> input,
        int inputWidth,
        int horizontalFactor,
        Span<ushort> output,
        int bits
    )
    {
        CheckDepth(bits);
        Box(input, inputWidth, horizontalFactor, output);
    }

    public static void DownsampleH2V1(ReadOnlySpan<byte> input, int outputWidth, Span<byte> output)
    {
        switch (Width)
        {
            case SimdWidth.V256:
                DownsampleH2V1V256(input, outputWidth, output);
                break;
            case SimdWidth.V128:
                DownsampleH2V1V128(input, outputWidth, output);
                break;
            default:
                DownsampleH2V1Scalar(input, outputWidth, output);
                break;
        }
    }

    public static void DownsampleH2V1Scalar(ReadOnlySpan<byte> input, int outputWidth, Span<byte> output) =>
        H2V1Down(input, outputWidth, output);

    public static void DownsampleH2V1(ReadOnlySpan<ushort> input, int outputWidth, Span<ushort> output, int bits)
    {
        CheckDepth(bits);
        H2V1Down(input, outputWidth, output);
    }

    public static void DownsampleH2V2(ReadOnlySpan<byte> row0, ReadOnlySpan<byte> row1, int outputWidth, Span<byte> output)
    {
        switch (Width)
        {
            case SimdWidth.V256:
                DownsampleH2V2V256(row0, row1, outputWidth, output);
                break;
            case SimdWidth.V128:
                DownsampleH2V2V128(row0, row1, outputWidth, output);
                break;
            default:
                DownsampleH2V2Scalar(row0, row1, outputWidth, output);
                break;
        }
    }

    public static void DownsampleH2V2Scalar(
        ReadOnlySpan<byte> row0,
        ReadOnlySpan<byte> row1,
        int outputWidth,
        Span<byte> output
    ) => H2V2Down(row0, row1, outputWidth, output);

    public static void DownsampleH2V2(
        ReadOnlySpan<ushort> row0,
        ReadOnlySpan<ushort> row1,
        int outputWidth,
        Span<ushort> output,
        int bits
    )
    {
        CheckDepth(bits);
        H2V2Down(row0, row1, outputWidth, output);
    }

    // rows holds verticalFactor rows of rowStride samples each.
    public static void DownsampleBox(
        ReadOnlySpan<byte> rows,
        int rowStride,
        int horizontalFactor,
        int verticalFactor,
        int outputWidth,
        Span<byte> output
    ) => BoxDown(rows, rowStride, horizontalFactor, verticalFactor, outputWidth, output);

    public static void DownsampleBox(
        ReadOnlySpan<ushort> rows,
        int rowStride,
        int horizontalFactor,
        int verticalFactor,
        int outputWidth,
        Span<ushort> output,
        int bits
    )
    {
        CheckDepth(bits);
        BoxDown(rows, rowStride, horizontalFactor, verticalFactor, outputWidth, output);
    }

    private static void H2V1Fancy<T>(ReadOnlySpan<T> input, int width, Span<T> output)
        where T : unmanaged, IBinaryInteger<T>
    {
        CheckWidth(width, 1);
        CheckLength(input.Length, width, nameof(input));
        CheckLength(output.Length, 2 * width, nameof(output));
        for (int i = 0; i < width; i++)
        {
            int value = 3 * int.CreateTruncating(input[i]);
            int left = int.CreateTruncating(input[Math.Max(i - 1, 0)]);
            int right = int.CreateTruncating(input[Math.Min(i + 1, width - 1)]);
            output[2 * i] = T.CreateTruncating((value + left + 1) >> 2);
            output[(2 * i) + 1] = T.CreateTruncating((value + right + 2) >> 2);
        }
    }

    private static void H1V2Fancy<T>(ReadOnlySpan<T> nearer, ReadOnlySpan<T> further, int width, bool lowerRow, Span<T> output)
        where T : unmanaged, IBinaryInteger<T>
    {
        CheckWidth(width, 0);
        CheckLength(nearer.Length, width, nameof(nearer));
        CheckLength(further.Length, width, nameof(further));
        CheckLength(output.Length, width, nameof(output));
        int bias = lowerRow ? 2 : 1;
        for (int i = 0; i < width; i++)
            output[i] = T.CreateTruncating(
                ((3 * int.CreateTruncating(nearer[i])) + int.CreateTruncating(further[i]) + bias) >> 2
            );
    }

    private static void H2V2Fancy<T>(ReadOnlySpan<T> nearer, ReadOnlySpan<T> further, int width, Span<T> output)
        where T : unmanaged, IBinaryInteger<T>
    {
        CheckWidth(width, 1);
        CheckLength(nearer.Length, width, nameof(nearer));
        CheckLength(further.Length, width, nameof(further));
        CheckLength(output.Length, 2 * width, nameof(output));
        int ColumnSum(ReadOnlySpan<T> n, ReadOnlySpan<T> f, int i) =>
            (3 * int.CreateTruncating(n[i])) + int.CreateTruncating(f[i]);

        int last = ColumnSum(nearer, further, 0);
        int current = last;
        for (int i = 0; i < width; i++)
        {
            int next = i + 1 < width ? ColumnSum(nearer, further, i + 1) : current;
            output[2 * i] = T.CreateTruncating(((3 * current) + last + 8) >> 4);
            output[(2 * i) + 1] = T.CreateTruncating(((3 * current) + next + 7) >> 4);
            last = current;
            current = next;
        }
    }

    private static void Box<T>(ReadOnlySpan<T> input, int width, int factor, Span<T> output)
        where T : unmanaged
    {
        CheckWidth(width, 0);
        ArgumentOutOfRangeException.ThrowIfLessThan(factor, 1);
        CheckLength(input.Length, width, nameof(input));
        CheckLength(output.Length, width * factor, nameof(output));
        for (int i = 0; i < width; i++)
            output.Slice(i * factor, factor).Fill(input[i]);
    }

    // Outputs from the column from on; the rounding bias alternates by output column.
    private static void H2V1Down<T>(ReadOnlySpan<T> input, int outputWidth, Span<T> output, int from = 0)
        where T : unmanaged, IBinaryInteger<T>
    {
        CheckDown(input.Length, outputWidth, output.Length);
        int bias = from & 1;
        for (int k = from; k < outputWidth; k++)
        {
            output[k] = T.CreateTruncating((Edge(input, 2 * k) + Edge(input, (2 * k) + 1) + bias) >> 1);
            bias ^= 1;
        }
    }

    private static void H2V2Down<T>(ReadOnlySpan<T> row0, ReadOnlySpan<T> row1, int outputWidth, Span<T> output, int from = 0)
        where T : unmanaged, IBinaryInteger<T>
    {
        CheckDown(row0.Length, outputWidth, output.Length);
        CheckDown(row1.Length, outputWidth, output.Length);
        int bias = 1 + (from & 1);
        for (int k = from; k < outputWidth; k++)
        {
            int sum = Edge(row0, 2 * k) + Edge(row0, (2 * k) + 1) + Edge(row1, 2 * k) + Edge(row1, (2 * k) + 1);
            output[k] = T.CreateTruncating((sum + bias) >> 2);
            bias ^= 3;
        }
    }

    private static void BoxDown<T>(
        ReadOnlySpan<T> rows,
        int stride,
        int horizontal,
        int vertical,
        int outputWidth,
        Span<T> output
    )
        where T : unmanaged, IBinaryInteger<T>
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(horizontal, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(vertical, 1);
        CheckWidth(outputWidth, 0);
        CheckLength(rows.Length, vertical * stride, nameof(rows));
        CheckLength(output.Length, outputWidth, nameof(output));
        int count = horizontal * vertical;
        for (int k = 0; k < outputWidth; k++)
        {
            long sum = 0;
            for (int v = 0; v < vertical; v++)
            {
                ReadOnlySpan<T> row = rows.Slice(v * stride, stride);
                for (int h = 0; h < horizontal; h++)
                    sum += Edge(row, (k * horizontal) + h);
            }
            output[k] = T.CreateTruncating((sum + (count / 2)) / count);
        }
    }

    // A sample of an input row extended to the right by its last sample.
    private static int Edge<T>(ReadOnlySpan<T> row, int index)
        where T : unmanaged, IBinaryInteger<T> => int.CreateTruncating(row[Math.Min(index, row.Length - 1)]);

    private static void CheckFancyDepth(int bits)
    {
        if (bits != 12)
            throw new ArgumentOutOfRangeException(
                nameof(bits),
                bits,
                "Fancy upsampling exists for 8- and 12-bit samples only, as in libjpeg-turbo."
            );
    }

    private static void CheckDepth(int bits)
    {
        if (bits is not (12 or 16))
            throw new ArgumentOutOfRangeException(nameof(bits), bits, "The sample depth must be 12 or 16 bits.");
    }

    private static void CheckWidth(int width, int minimum) => ArgumentOutOfRangeException.ThrowIfLessThan(width, minimum);

    private static void CheckDown(int input, int outputWidth, int output)
    {
        CheckWidth(outputWidth, 0);
        if (outputWidth > 0 && input < 1)
            throw new ArgumentException("A downsampler needs at least one input sample.", nameof(input));
        CheckLength(output, outputWidth, nameof(output));
    }

    private static void CheckLength(int length, int needed, string name)
    {
        if (length < needed)
            throw new ArgumentException($"The span holds {length} samples; the row needs {needed}.", name);
    }
}

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Adjustments;

namespace Darkraise.Imaging.Editor.Canvas;

/// <summary>What the frame pump measures on each presented frame (spec §6.1).</summary>
[Flags]
public enum FrameAnalysisRequest
{
    None = 0,
    Histogram = 1,
    ClipMask = 2,

    /// <summary>Also measure the fast preview frames, which are otherwise skipped (the Alt clipping map wants them).</summary>
    IncludePreviewFrames = 4,
}

/// <summary>
/// One presented frame's measurement (spec §6.1): its histogram at view resolution and, when asked for, its clipping
/// flags. The pump reuses these objects, so a receiver copies what it keeps past the next result.
/// </summary>
public sealed class FrameAnalysisResult
{
    public const int BinCount = 256;

    internal const int Banks = 4;

    private byte[]? _clipBuffer;

    internal int[] BankCounts { get; } = new int[Banks * 4 * BinCount];

    public int[] R { get; } = new int[BinCount];
    public int[] G { get; } = new int[BinCount];
    public int[] B { get; } = new int[BinCount];
    public int[] Luma { get; } = new int[BinCount];

    /// <summary>The pixels binned: every opaque or partly transparent pixel, none of the letterbox.</summary>
    public long PixelCount { get; internal set; }

    /// <summary>
    /// One <see cref="ClippingMask"/> byte per pixel, row-major at <see cref="Width"/>, or null when the clip mask was
    /// not asked for. The buffer can be longer than <see cref="Width"/> × <see cref="Height"/>.
    /// </summary>
    public byte[]? ClipFlags { get; internal set; }

    public int Width { get; internal set; }

    public int Height { get; internal set; }

    internal Span<byte> ClipFlagsFor(int pixels)
    {
        if (_clipBuffer is null || _clipBuffer.Length < pixels)
            _clipBuffer = new byte[pixels];
        ClipFlags = _clipBuffer;
        return _clipBuffer.AsSpan(0, pixels);
    }
}

internal static class FrameAnalyzer
{
    private const FrameAnalysisRequest Measures = FrameAnalysisRequest.Histogram | FrameAnalysisRequest.ClipMask;

    public static bool Wants(FrameAnalysisRequest request, bool isPreviewQuality) =>
        (request & Measures) != 0 && (!isPreviewQuality || (request & FrameAnalysisRequest.IncludePreviewFrames) != 0);

    public static void Analyze(
        ReadOnlySpan<byte> bgra,
        int stride,
        int width,
        int height,
        FrameAnalysisRequest request,
        ClippingLimits limits,
        FrameAnalysisResult into
    )
    {
        ArgumentNullException.ThrowIfNull(into);
        into.Width = width;
        into.Height = height;

        if ((request & FrameAnalysisRequest.Histogram) != 0)
            Bin(bgra, stride, width, height, into);
        else
            Clear(into);

        if ((request & FrameAnalysisRequest.ClipMask) != 0)
            ClippingMask.Compute(bgra, stride, width, height, limits, into.ClipFlagsFor(width * height));
        else
            into.ClipFlags = null;
    }

    private static void Clear(FrameAnalysisResult into)
    {
        Array.Clear(into.R);
        Array.Clear(into.G);
        Array.Clear(into.B);
        Array.Clear(into.Luma);
        into.PixelCount = 0;
    }

    private static void Bin(ReadOnlySpan<byte> bgra, int stride, int width, int height, FrameAnalysisResult into)
    {
        const int bankSize = 4 * FrameAnalysisResult.BinCount;
        const int greenOffset = FrameAnalysisResult.BinCount;
        const int redOffset = 2 * FrameAnalysisResult.BinCount;
        const int lumaOffset = 3 * FrameAnalysisResult.BinCount;

        var banks = into.BankCounts;
        Array.Clear(banks);
        // Four banks keep consecutive pixels off the same counter, which would otherwise serialise on store-to-load
        // forwarding. Unchecked indexing through refs: every index is a byte, or a luma whose weights sum to 256, so it
        // is always inside the 256 bins of its bank.
        ref int counts = ref MemoryMarshal.GetArrayDataReference(banks);
        long count = 0;
        for (int y = 0; y < height; y++)
        {
            var row = MemoryMarshal.Cast<byte, uint>(bgra.Slice(y * stride, width * 4));
            ref uint pixels = ref MemoryMarshal.GetReference(row);
            int groupEnd = width & ~3;
            int x = 0;
            for (; x < groupEnd; x += 4)
            {
                count += Add(ref counts, Unsafe.Add(ref pixels, x));
                count += Add(ref Unsafe.Add(ref counts, bankSize), Unsafe.Add(ref pixels, x + 1));
                count += Add(ref Unsafe.Add(ref counts, 2 * bankSize), Unsafe.Add(ref pixels, x + 2));
                count += Add(ref Unsafe.Add(ref counts, 3 * bankSize), Unsafe.Add(ref pixels, x + 3));
            }
            for (; x < width; x++)
                count += Add(ref counts, Unsafe.Add(ref pixels, x));
        }

        for (int i = 0; i < FrameAnalysisResult.BinCount; i++)
        {
            int blue = 0,
                green = 0,
                red = 0,
                luma = 0;
            for (int k = 0; k < FrameAnalysisResult.Banks; k++)
            {
                int baseIndex = k * bankSize;
                blue += banks[baseIndex + i];
                green += banks[baseIndex + greenOffset + i];
                red += banks[baseIndex + redOffset + i];
                luma += banks[baseIndex + lumaOffset + i];
            }
            into.B[i] = blue;
            into.G[i] = green;
            into.R[i] = red;
            into.Luma[i] = luma;
        }
        into.PixelCount = count;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Add(ref int bank, uint pixel)
    {
        if (pixel < 0x0100_0000u)
            return 0;
        int b = (int)(pixel & 0xFF);
        int g = (int)((pixel >> 8) & 0xFF);
        int r = (int)((pixel >> 16) & 0xFF);
        Unsafe.Add(ref bank, b)++;
        Unsafe.Add(ref bank, FrameAnalysisResult.BinCount + g)++;
        Unsafe.Add(ref bank, (2 * FrameAnalysisResult.BinCount) + r)++;
        Unsafe.Add(ref bank, (3 * FrameAnalysisResult.BinCount) + (((r * 77) + (g * 151) + (b * 28)) >> 8))++;
        return 1;
    }
}

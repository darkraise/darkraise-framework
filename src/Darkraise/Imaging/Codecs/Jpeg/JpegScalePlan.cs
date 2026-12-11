// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdmaster.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>The scale of a decode: the denominator d of the 1/d output size and each component's IDCT size.</summary>
internal sealed class JpegScalePlan
{
    private readonly int[] _componentSizes;

    private JpegScalePlan(JpegFrame frame, int denominator, int[] componentSizes)
    {
        Denominator = denominator;
        _componentSizes = componentSizes;
        Width = (int)DivRoundUp(frame.Width, denominator);
        Height = (int)DivRoundUp(frame.Height, denominator);
    }

    /// <summary>The denominator d: the output is the stored size divided by d, rounded up.</summary>
    public int Denominator { get; }

    /// <summary>The smallest IDCT size, 8 / d (libjpeg's <c>min_DCT_scaled_size</c>).</summary>
    public int MinSize => 8 / Denominator;

    /// <summary>The decoded width (libjpeg's <c>output_width</c>).</summary>
    public int Width { get; }

    /// <summary>The decoded height (libjpeg's <c>output_height</c>).</summary>
    public int Height { get; }

    /// <summary>Each component's IDCT size (libjpeg's <c>DCT_scaled_size</c>), by frame component index.</summary>
    public IReadOnlyList<int> ComponentSizes => _componentSizes;

    /// <summary>The full-scale plan: denominator 1 and every component decoded by the 8×8 IDCT.</summary>
    public static JpegScalePlan Full(JpegFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        int[] sizes = new int[frame.Components.Length];
        Array.Fill(sizes, 8);
        return new JpegScalePlan(frame, 1, sizes);
    }

    /// <summary>
    /// The plan for <paramref name="target"/>: the largest d in {1, 2, 4, 8} whose output still covers it, or the full
    /// scale when there is no target or the frame is lossless. Each component's IDCT size starts at 8 / d and doubles,
    /// up to 8, while the frame's largest sampling factors stay a multiple of the component's doubled ones
    /// (<c>jpeg_calc_output_dimensions</c>), so chroma is scaled up by the IDCT rather than by upsampling.
    /// </summary>
    public static JpegScalePlan For(JpegFrame frame, SizeI? target)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (target is not { } size || frame.Lossless)
            return Full(frame);
        int denominator = 1;
        foreach (int d in (ReadOnlySpan<int>)[8, 4, 2])
            if (DivRoundUp(frame.Width, d) >= size.Width && DivRoundUp(frame.Height, d) >= size.Height)
            {
                denominator = d;
                break;
            }
        int min = 8 / denominator;
        int[] sizes = new int[frame.Components.Length];
        foreach (JpegComponent component in frame.Components)
        {
            int ssize = min;
            while (
                ssize < 8
                && (frame.MaxH * min) % (component.H * ssize * 2) == 0
                && (frame.MaxV * min) % (component.V * ssize * 2) == 0
            )
                ssize *= 2;
            sizes[component.Index] = ssize;
        }
        return new JpegScalePlan(frame, denominator, sizes);
    }

    private static long DivRoundUp(long value, long divisor) => (value + divisor - 1) / divisor;
}

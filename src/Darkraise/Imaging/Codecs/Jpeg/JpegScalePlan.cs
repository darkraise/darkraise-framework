namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>The scale of a decode: the denominator d of the 1/d output size and each component's IDCT size.</summary>
internal sealed class JpegScalePlan
{
    private readonly int[] _componentSizes;

    private JpegScalePlan(int denominator, int[] componentSizes)
    {
        Denominator = denominator;
        _componentSizes = componentSizes;
    }

    /// <summary>The denominator d: the output is the stored size divided by d, rounded up.</summary>
    public int Denominator { get; }

    /// <summary>Each component's IDCT size (libjpeg's <c>DCT_scaled_size</c>), by frame component index.</summary>
    public IReadOnlyList<int> ComponentSizes => _componentSizes;

    /// <summary>The full-scale plan: denominator 1 and every component decoded by the 8×8 IDCT.</summary>
    public static JpegScalePlan Full(JpegFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        int[] sizes = new int[frame.Components.Length];
        Array.Fill(sizes, 8);
        return new JpegScalePlan(1, sizes);
    }
}

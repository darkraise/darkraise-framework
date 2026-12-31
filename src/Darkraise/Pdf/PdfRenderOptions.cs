using Darkraise.Graphics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Pdf;

/// <summary>How a page is drawn.</summary>
public sealed record PdfRenderOptions
{
    /// <summary>One pixel a point, on white, with annotations.</summary>
    public static PdfRenderOptions Default { get; } = new();

    /// <summary>How many pixels a point of 1/72 inch gets: 1 unless set, which is 72 dots per inch.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a number above 0.</exception>
    public double Scale
    {
        get;
        init =>
            field =
                value > 0 && double.IsFinite(value)
                    ? value
                    : throw new ArgumentOutOfRangeException(nameof(value), value, "The scale is a number above 0.");
    } = 1;

    /// <summary>What lies under the page: white unless set; null for nothing, which leaves the picture clear there.</summary>
    public ColorRgba? Background { get; init; } = new ColorRgba(255, 255, 255, 255);

    /// <summary>Whether notes, stamps and form fields on the page are drawn too: true unless set.</summary>
    public bool IncludesAnnotations { get; init; } = true;

    /// <summary>The most pixels the picture may have: 2^28 unless set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1.</exception>
    public long MaxPixels
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            field = value;
        }
    } = 1L << 28;

    /// <summary>What the canvas of the picture may spend.</summary>
    public GraphicsLimits Graphics { get; init; } = GraphicsLimits.Default;
}

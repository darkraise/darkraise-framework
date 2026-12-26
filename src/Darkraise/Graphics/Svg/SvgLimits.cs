namespace Darkraise.Graphics.Svg;

/// <summary>What drawing one SVG document may cost. A document past a limit is refused with an
/// <see cref="Darkraise.Imaging.ImageLimitExceededException"/>.</summary>
public sealed record SvgLimits
{
    /// <summary>The limits for documents from anywhere.</summary>
    public static SvgLimits Default { get; } = new();

    /// <summary>
    /// The most elements, counting each copy that <c>use</c>, a pattern or a marker makes of one: 200,000 unless set.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public int MaxElements
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 200_000;

    /// <summary>
    /// The most steps a drawing may take, where a step is about one pixel of a layer or of a filter: 8,000,000,000 unless set.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public long MaxWork
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 8_000_000_000;

    /// <summary>The most pixels the pictures inside a document may have together: 2^26 unless set.</summary>
    /// <remarks>A picture that would pass the limit is left out.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public long MaxImagePixels
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 1L << 26;

    /// <summary>The most pixels a filter may work on at once: 2^26 unless set.</summary>
    /// <remarks>Each step of the filter holds a picture of that size, four bytes a pixel.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public long MaxFilterPixels
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 1L << 26;

    /// <summary>What the canvas may spend on each of the pictures a drawing is put together from.</summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public GraphicsLimits Graphics
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            field = value;
        }
    } = GraphicsLimits.Default;
}

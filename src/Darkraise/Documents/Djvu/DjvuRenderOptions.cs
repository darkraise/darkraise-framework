namespace Darkraise.Documents.Djvu;

/// <summary>How a page is drawn.</summary>
public sealed record DjvuRenderOptions
{
    /// <summary>The page as it was scanned.</summary>
    public static DjvuRenderOptions Default { get; } = new();

    /// <summary>How many pixels a scanned pixel gets: 1 unless set; <c>72.0 / page.Dpi</c> gives 72 dots per inch.</summary>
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
}

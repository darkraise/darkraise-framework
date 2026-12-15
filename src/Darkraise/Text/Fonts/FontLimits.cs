using Darkraise.Imaging;

namespace Darkraise.Text.Fonts;

/// <summary>
/// The sizes a font, or one of its glyphs, is refused for with <see cref="ImageLimitExceededException"/>, before anything
/// is allocated for them. Every limit is at least 1 and at most <see cref="Array.MaxLength"/>, unless it says less.
/// </summary>
public sealed record FontLimits
{
    // Nested structures are read by recursion, so a larger limit could end the process instead of the load.
    private const int MaxNesting = 256;

    /// <summary>Creates limits with every default value.</summary>
    public FontLimits() { }

    /// <summary>The limits a load uses when given none.</summary>
    public static FontLimits Default { get; } = new();

    /// <summary>The largest font file, in bytes; also the most bytes <see cref="FontFile.ReadInfoAsync"/> reads.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is out of range.</exception>
    public int MaxFileBytes
    {
        get;
        init => field = Checked(value, nameof(MaxFileBytes));
    } = 268_435_456;

    /// <summary>
    /// The most bytes one load may unpack from the file, what it keeps of names, character maps and glyph names included.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is out of range.</exception>
    public int MaxDecompressedBytes
    {
        get;
        init => field = Checked(value, nameof(MaxDecompressedBytes));
    } = 268_435_456;

    /// <summary>The most tables in one face.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is out of range.</exception>
    public int MaxTables
    {
        get;
        init => field = Checked(value, nameof(MaxTables));
    } = 1_024;

    /// <summary>The most faces in one collection.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is out of range.</exception>
    public int MaxFaces
    {
        get;
        init => field = Checked(value, nameof(MaxFaces));
    } = 256;

    /// <summary>How many levels deep the components of a TrueType glyph may nest; at most 256.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is out of range.</exception>
    public int MaxCompositeDepth
    {
        get;
        init => field = Checked(value, nameof(MaxCompositeDepth), MaxNesting);
    } = 16;

    /// <summary>The most points in one glyph, those of its components included.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is out of range.</exception>
    public int MaxPointsPerGlyph
    {
        get;
        init => field = Checked(value, nameof(MaxPointsPerGlyph));
    } = 65_535;

    /// <summary>
    /// The most steps outlining one glyph may take; every component, contour and point costs one each time it is
    /// processed.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is out of range.</exception>
    public int MaxGlyphWork
    {
        get;
        init => field = Checked(value, nameof(MaxGlyphWork));
    } = 1_000_000;

    private static int Checked(int value, string name) => Checked(value, name, Array.MaxLength);

    private static int Checked(int value, string name, int most)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, most, name);
        return value;
    }
}

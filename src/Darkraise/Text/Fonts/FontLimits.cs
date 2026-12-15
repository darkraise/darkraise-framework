using Darkraise.Imaging;

namespace Darkraise.Text.Fonts;

/// <summary>
/// The sizes a font is refused for with <see cref="ImageLimitExceededException"/>, before anything is allocated for
/// them. Every limit is at least 1 and at most <see cref="Array.MaxLength"/>.
/// </summary>
public sealed record FontLimits
{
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

    private static int Checked(int value, string name)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, Array.MaxLength, name);
        return value;
    }
}

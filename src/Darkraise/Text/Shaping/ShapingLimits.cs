using Darkraise.Imaging;

namespace Darkraise.Text.Shaping;

/// <summary>
/// The work and sizes shaping a run, or reading a font's layout tables, is refused for, with HarfBuzz 11.4.5's values:
/// a cap reached fails the call with <see cref="ImageLimitExceededException"/>, and a table past its budget is left out
/// with a <see cref="ShapingWarning"/>. Every limit is at least 1 and at most <see cref="int.MaxValue"/>, unless it says
/// less.
/// </summary>
public sealed record ShapingLimits
{
    /// <summary>Creates limits with every default value.</summary>
    public ShapingLimits() { }

    /// <summary>The limits used when given none.</summary>
    public static ShapingLimits Default { get; } = new();

    /// <summary>
    /// How deep contextual lookups may call one another; at most 256, since each level is a call on the stack.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is out of range.</exception>
    public int MaxNestingLevel
    {
        get;
        init => field = Checked(value, 256, nameof(MaxNestingLevel));
    } = 64;

    /// <summary>The most glyphs a contextual lookup matches; at most 1,024.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is out of range.</exception>
    public int MaxContextLength
    {
        get;
        init => field = Checked(value, 1_024, nameof(MaxContextLength));
    } = 64;

    /// <summary>The most glyphs a run may hold, as a multiple of its characters; never fewer than 65,536.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is out of range.</exception>
    public int MaxGlyphFactor
    {
        get;
        init => field = Checked(value, int.MaxValue, nameof(MaxGlyphFactor));
    } = 256;

    /// <summary>The most operations shaping a run may take, as a multiple of its characters; never fewer than 65,536.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is out of range.</exception>
    public int MaxOperationFactor
    {
        get;
        init => field = Checked(value, int.MaxValue, nameof(MaxOperationFactor));
    } = 4_096;

    /// <summary>
    /// The most steps checking a layout table may take, as a multiple of its length in bytes; never fewer than 16,384.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is out of range.</exception>
    public int MaxSanitizeFactor
    {
        get;
        init => field = Checked(value, int.MaxValue, nameof(MaxSanitizeFactor));
    } = 64;

    /// <summary>
    /// The most glyph work one call may spend reading advances and vertical origins, in the units of the font module's
    /// <c>MaxGlyphWork</c>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is out of range.</exception>
    public int MaxMetricWork
    {
        get;
        init => field = Checked(value, int.MaxValue, nameof(MaxMetricWork));
    } = 16_777_216;

    internal const int MinGlyphs = 65_536;

    internal const int MinOperations = 65_536;

    internal const int MinSanitizeSteps = 16_384;

    internal long GlyphCap(long characters) => Math.Max(characters * MaxGlyphFactor, MinGlyphs);

    internal long OperationCap(long characters) => Math.Max(characters * MaxOperationFactor, MinOperations);

    internal long SanitizeCap(long bytes) => Math.Max(bytes * MaxSanitizeFactor, MinSanitizeSteps);

    private static int Checked(int value, int maximum, string name)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, 1, name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, maximum, name);
        return value;
    }
}

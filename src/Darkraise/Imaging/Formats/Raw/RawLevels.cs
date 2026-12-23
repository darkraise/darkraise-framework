namespace Darkraise.Imaging.Formats.Raw;

/// <summary>
/// How stored samples map to linear light: value = (table[stored] - black) / (white - blackest), where black is the
/// sample's own (its pattern cell plus both deltas) and blackest the largest that any one sample of its channel has. A cell
/// meets only the deltas of its own columns and rows, so this may be less than the sum of the three largest numbers.
/// </summary>
/// <remarks>
/// Levels are in the file's own units, as the frame's samples are, after <see cref="Table"/>. Every position is counted from
/// the active area's top-left sample. No array is changed after creation.
/// </remarks>
internal sealed record RawLevels
{
    /// <summary>The linearisation table, or null. A stored value past its end takes the last entry.</summary>
    public ushort[]? Table { get; init; }

    /// <summary>The width of the repeating black pattern, 1-8.</summary>
    public int BlackColumns { get; init; } = 1;

    /// <summary>The height of the repeating black pattern, 1-8.</summary>
    public int BlackRows { get; init; } = 1;

    /// <summary>The black pattern: rows, then columns, then channels.</summary>
    public required double[] Black { get; init; }

    /// <summary>What each column of the active area adds to black, or null.</summary>
    public double[]? BlackDeltaColumns { get; init; }

    /// <summary>What each row of the active area adds to black, or null.</summary>
    public double[]? BlackDeltaRows { get; init; }

    /// <summary>The white level of each channel, above its largest black: a reader refuses a file whose white is not.</summary>
    public required double[] White { get; init; }
}

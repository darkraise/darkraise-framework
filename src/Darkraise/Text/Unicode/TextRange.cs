namespace Darkraise.Text.Unicode;

/// <summary>A range of UTF-16 code units of a text.</summary>
/// <param name="Start">The index of the range's first code unit.</param>
/// <param name="Length">The number of code units in the range.</param>
public readonly record struct TextRange(int Start, int Length)
{
    /// <summary>The index just past the range's last code unit.</summary>
    public int End => Start + Length;
}

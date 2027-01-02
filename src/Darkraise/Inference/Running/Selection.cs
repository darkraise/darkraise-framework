namespace Darkraise.Inference.Running;

/// <summary>
/// Which logits of a row the host gets from a device that selects them (<see cref="Compute.SelectLargest"/>).
/// </summary>
/// <param name="Kept">The columns at the start that it always gets.</param>
/// <param name="Count">How many of the largest others.</param>
internal sealed record Selection(int Kept, int Count)
{
    /// <summary>The numbers of a row, which are in the order of the node.</summary>
    internal int Columns => Kept + 2 * Count + 1;

    /// <summary>What a search looks at.</summary>
    /// <param name="columns">The logits of a row.</param>
    /// <param name="kept">Those that the search has rules for.</param>
    /// <param name="beams">The translations that are followed.</param>
    /// <returns>Null when there are no others than those.</returns>
    internal static Selection? For(int columns, int kept, int beams) =>
        columns > kept ? new(kept, Math.Min(2 * beams + RepetitionBan.MostTokens, columns - kept)) : null;
}

/// <summary>The logits that a translation can go on with: all of a row, or those that a device has selected.</summary>
internal ref struct LogitRow
{
    private readonly ReadOnlySpan<float> _columns;
    private readonly int _kept;

    /// <summary>All logits of a row, each at the place of its column.</summary>
    internal LogitRow(Span<float> logits)
    {
        Logits = logits;
        Rest = float.NegativeInfinity;
    }

    /// <param name="numbers">What the device has given for a row.</param>
    /// <param name="selection">What it was asked for.</param>
    internal LogitRow(Span<float> numbers, Selection selection)
    {
        _kept = selection.Kept;
        int places = selection.Kept + selection.Count;
        Logits = numbers[..places];
        Rest = numbers[places];
        _columns = numbers[(places + 1)..];
    }

    /// <summary>The logits. A token that is not allowed gets negative infinity.</summary>
    internal Span<float> Logits { get; }

    /// <summary>The logarithm of the sum of e^x of the logits that are not there.</summary>
    internal float Rest { get; set; }

    /// <summary>The column of a logit.</summary>
    internal readonly int ColumnAt(int place) => place < _kept || _columns.IsEmpty ? place : (int)_columns[place - _kept];

    /// <summary>
    /// Forbids a token. One that is not there stays in the rest, where it weighs less than any that was selected.
    /// </summary>
    internal readonly void Ban(int column)
    {
        if (column >= _kept && !_columns.IsEmpty)
        {
            int selected = _columns.IndexOf(column);
            if (selected < 0)
                return;
            column = _kept + selected;
        }

        Logits[column] = float.NegativeInfinity;
    }
}

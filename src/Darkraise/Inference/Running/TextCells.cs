namespace Darkraise.Inference.Running;

/// <summary>What the recurrent layers have kept of the first tokens of a text. It never changes, so several texts can have it.</summary>
/// <param name="position">The tokens.</param>
/// <param name="cell">The cell that holds it.</param>
/// <param name="isBehindToolResult">Whether the prompt that it was saved for ends with what a tool gave.</param>
internal sealed class SavedState(int position, int cell, bool isBehindToolResult)
{
    internal int Position => position;

    internal int Cell => cell;

    internal bool IsBehindToolResult => isBehindToolResult;

    /// <summary>When a text last began or went on from it, by a counter.</summary>
    internal long LastUse { get; set; }
}

/// <summary>
/// Counts who uses each cell, a row that the recurrent layers of a model keep for what they know of a whole text. A cell that is
/// used is never written: a step reads one and writes another, so a step that fails has changed nothing. One thread uses it.
/// </summary>
/// <param name="count">The cells.</param>
internal sealed class TextCells(int count)
{
    /// <summary>What a text without tokens has instead of a cell.</summary>
    internal const int None = -1;

    private readonly int[] _users = new int[count];

    internal int Count => _users.Length;

    internal int InUse => _users.Count(users => users > 0);

    /// <summary>Takes a cell that nobody uses.</summary>
    internal int Take()
    {
        int cell = Array.IndexOf(_users, 0);
        if (cell < 0)
            throw new InvalidOperationException("No cell is free.");
        _users[cell] = 1;
        return cell;
    }

    /// <summary>Counts one user more.</summary>
    /// <returns>The cell.</returns>
    internal int Share(int cell)
    {
        if (cell != None)
            _users[cell]++;
        return cell;
    }

    /// <summary>Counts one user less.</summary>
    internal void Free(int cell)
    {
        if (cell != None)
            _users[cell]--;
    }
}

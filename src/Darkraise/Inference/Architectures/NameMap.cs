namespace Darkraise.Inference.Architectures;

/// <summary>Which rows of a file make a weight, where these are not all of them in their order.</summary>
/// <param name="Stored">The rows that the file has.</param>
/// <param name="Rows">For each row of the weight its place among them.</param>
internal sealed record RowChoice(int Stored, int[] Rows)
{
    /// <summary>
    /// For rows that lie in pairs. In each head row <c>2i</c> of the file is row <c>i</c> of the network, and row <c>2i + 1</c> the
    /// one half a head behind it.
    /// </summary>
    /// <param name="rows">The rows, an even number for each head.</param>
    /// <param name="heads">The heads that share them.</param>
    internal static RowChoice Paired(int rows, int heads)
    {
        int ofHead = rows / heads,
            half = ofHead / 2;
        int[] order = new int[rows];
        for (int row = 0; row < rows; row++)
        {
            int place = row % ofHead;
            order[row] = row - place + 2 * (place % half) + place / half;
        }

        return new RowChoice(rows, order);
    }

    /// <summary>For rows of which each head has two kinds, one behind the other.</summary>
    /// <param name="heads">The heads.</param>
    /// <param name="ofHead">The rows of one kind in a head.</param>
    /// <param name="isSecond">Whether the weight is the second kind.</param>
    internal static RowChoice HalfOfHeads(int heads, int ofHead, bool isSecond)
    {
        int[] order = new int[heads * ofHead];
        for (int row = 0; row < order.Length; row++)
            order[row] = row + (row / ofHead + (isSecond ? 1 : 0)) * ofHead;
        return new RowChoice(2 * order.Length, order);
    }

    /// <summary>For rows that follow each other.</summary>
    internal static RowChoice Part(int stored, int first, int count) => new(stored, [.. Enumerable.Range(first, count)]);
}

/// <summary>The names that a kind of file gives to the weights of a family.</summary>
/// <param name="lines">
/// For the engine's name of a weight the stored ones, whose rows follow each other in this order. <c>N</c> between two dots and
/// <c>{N}</c> stand for the number of a layer.
/// </param>
/// <param name="rows">The weights that are some rows of what the file has; null for none.</param>
/// <param name="numbers">The weights of one row whose numbers the file has in another form, and what gives them; null for none.</param>
internal sealed class NameMap(
    IReadOnlyDictionary<string, string[]> lines,
    IReadOnlyDictionary<string, RowChoice>? rows = null,
    IReadOnlyDictionary<string, Func<float, float>>? numbers = null
)
{
    private const string Block = ".blk.";

    /// <summary>The stored names of a weight.</summary>
    internal string[] Find(string name)
    {
        (string line, string layer) = LineOf(name);
        return Array.ConvertAll(lines[line], stored => stored.Replace("{N}", layer, StringComparison.Ordinal));
    }

    /// <summary>What makes the numbers of a weight of those in the file; null when they are the same.</summary>
    internal Func<float, float>? NumbersOf(string name) => numbers?.GetValueOrDefault(LineOf(name).Line);

    /// <summary>The rows of a weight in the file; null when they are all there in their order.</summary>
    internal RowChoice? RowsOf(string name) => rows?.GetValueOrDefault(LineOf(name).Line);

    // The line of a weight, and the number of its layer.
    private static (string Line, string Layer) LineOf(string name)
    {
        int block = name.IndexOf(Block, StringComparison.Ordinal);
        if (block < 0)
            return (name, "");
        int start = block + Block.Length,
            end = name.IndexOf('.', start);
        return ($"{name.AsSpan(0, start)}N{name.AsSpan(end)}", name[start..end]);
    }
}

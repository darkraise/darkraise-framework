namespace Darkraise.Inference.Architectures;

/// <summary>The names that a kind of file gives to the weights of a family.</summary>
/// <param name="lines">
/// For the engine's name of a weight the stored ones, whose rows follow each other in this order. <c>N</c> between two dots and
/// <c>{N}</c> stand for the number of a layer.
/// </param>
/// <param name="paired">
/// The weights whose rows lie in pairs in the file, with the heads that the rows are shared by; null for none. In each head row
/// <c>2i</c> of the file is row <c>i</c> of the network, and row <c>2i + 1</c> the one half a head behind it.
/// </param>
/// <param name="lessOne">The weights that the file stores less 1; null for none.</param>
internal sealed class NameMap(
    IReadOnlyDictionary<string, string[]> lines,
    IReadOnlyDictionary<string, int>? paired = null,
    IReadOnlySet<string>? lessOne = null
)
{
    private const string Block = ".blk.";

    /// <summary>The stored names of a weight.</summary>
    internal string[] Find(string name)
    {
        (string line, string layer) = LineOf(name);
        return Array.ConvertAll(lines[line], stored => stored.Replace("{N}", layer, StringComparison.Ordinal));
    }

    /// <summary>Whether the file stores the numbers of a weight less 1.</summary>
    internal bool IsLessOne(string name) => lessOne is not null && lessOne.Contains(LineOf(name).Line);

    /// <summary>The places that the rows of a weight have in the file; null when they lie in their order.</summary>
    /// <param name="name">The engine's name.</param>
    /// <param name="rows">The rows, an even number for each head.</param>
    internal int[]? OrderOf(string name, int rows)
    {
        if (paired is null || !paired.TryGetValue(LineOf(name).Line, out int heads))
            return null;
        int ofHead = rows / heads,
            half = ofHead / 2;
        int[] order = new int[rows];
        for (int row = 0; row < rows; row++)
        {
            int place = row % ofHead;
            order[row] = row - place + 2 * (place % half) + place / half;
        }

        return order;
    }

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

namespace Darkraise.Inference.Architectures;

/// <summary>The names that a kind of file gives to the weights of a family.</summary>
/// <param name="lines">
/// For the engine's name of a weight the stored ones, whose rows follow each other in this order. <c>N</c> between two dots and
/// <c>{N}</c> stand for the number of a layer.
/// </param>
internal sealed class NameMap(IReadOnlyDictionary<string, string[]> lines)
{
    private const string Block = ".blk.";

    /// <summary>The stored names of a weight.</summary>
    internal string[] Find(string name)
    {
        int block = name.IndexOf(Block, StringComparison.Ordinal);
        if (block < 0)
            return lines[name];
        int start = block + Block.Length,
            end = name.IndexOf('.', start);
        string layer = name[start..end];
        return Array.ConvertAll(lines[$"{name.AsSpan(0, start)}N{name.AsSpan(end)}"], stored =>
            stored.Replace("{N}", layer, StringComparison.Ordinal)
        );
    }
}

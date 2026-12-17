namespace Darkraise.Assets;

// The catalogue's own order: file name, then relative path, both without case, then the path's exact spelling.
internal static class AssetOrder
{
    public static Comparison<AssetEntry> ByName { get; } = Compare;

    /// <summary>
    /// <paramref name="current"/> without the entries whose relative path is in <paramref name="removed"/>, with
    /// <paramref name="added"/> merged in. Both lists are in the catalogue's order, and so is the result.
    /// </summary>
    public static AssetEntry[] Merge(AssetEntry[] current, HashSet<string> removed, AssetEntry[] added)
    {
        var merged = new AssetEntry[current.Length - removed.Count + added.Length];
        int count = 0;
        int next = 0;
        foreach (AssetEntry entry in current)
        {
            if (removed.Contains(entry.RelativePath))
                continue;
            while (next < added.Length && Compare(added[next], entry) < 0)
                merged[count++] = added[next++];
            merged[count++] = entry;
        }

        while (next < added.Length)
            merged[count++] = added[next++];
        return merged;
    }

    private static int Compare(AssetEntry a, AssetEntry b)
    {
        int order = Path.GetFileName(a.RelativePath.AsSpan())
            .CompareTo(Path.GetFileName(b.RelativePath.AsSpan()), StringComparison.OrdinalIgnoreCase);
        if (order != 0)
            return order;
        order = string.Compare(a.RelativePath, b.RelativePath, StringComparison.OrdinalIgnoreCase);
        return order != 0 ? order : string.CompareOrdinal(a.RelativePath, b.RelativePath);
    }
}

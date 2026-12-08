namespace Darkraise.Assets;

// One state of a catalogue. It never changes, so a query needs no lock; a scan replaces the whole snapshot.
internal sealed class AssetSnapshot(AssetEntry[] entries)
{
    // For each key other than the name, the positions in Entries in that key's order, built when first asked for. A
    // query then walks one of them and never sorts.
    private int[]? _bySize;
    private int[]? _byDate;
    private int[]? _byDimensions;

    public static AssetSnapshot Empty { get; } = new([]);

    /// <summary>The entries in the catalogue's order.</summary>
    public AssetEntry[] Entries { get; } = entries;

    public IReadOnlyList<AssetEntry> Query(AssetQuery query)
    {
        var filter = new Filter(query);
        if (filter.KeepsEverything && query is { Sort: AssetSort.Name, Descending: false })
            return Entries;

        int[]? order = query.Sort switch
        {
            AssetSort.Size => _bySize ??= OrderBy(static entry => entry.Length),
            AssetSort.Date => _byDate ??= OrderBy(static entry => entry.LastWriteTimeUtc.Ticks),
            AssetSort.Dimensions => _byDimensions ??= OrderBy(static entry => (long)entry.Width * entry.Height),
            _ => null,
        };

        var matches = new List<AssetEntry>(filter.KeepsEverything ? Entries.Length : 0);
        for (int i = 0; i < Entries.Length; i++)
        {
            int position = query.Descending ? Entries.Length - 1 - i : i;
            AssetEntry entry = Entries[order is null ? position : order[position]];
            if (filter.Matches(entry))
                matches.Add(entry);
        }

        return matches;
    }

    private int[] OrderBy(Func<AssetEntry, long> key)
    {
        var keys = new long[Entries.Length];
        var positions = new int[Entries.Length];
        for (int i = 0; i < keys.Length; i++)
        {
            keys[i] = key(Entries[i]);
            positions[i] = i;
        }

        Array.Sort(keys, positions);

        // The sort does not keep equal keys in their first order, which is the name order: put each run back.
        for (int start = 0; start < keys.Length; )
        {
            int end = start + 1;
            while (end < keys.Length && keys[end] == keys[start])
                end++;
            if (end - start > 1)
                Array.Sort(positions, start, end - start);
            start = end;
        }

        return positions;
    }

    private readonly struct Filter
    {
        private readonly int _kinds;
        private readonly string[] _extensions;
        private readonly string? _folder;
        private readonly string? _name;

        public Filter(AssetQuery query)
        {
            foreach (AssetKind kind in query.Kinds)
                _kinds |= 1 << (int)kind;
            _extensions = [.. query.Extensions.Select(extension => extension is ['.', ..] or "" ? extension : "." + extension)];
            string? folder = query.Folder?.Replace('\\', '/').Trim('/');
            _folder = string.IsNullOrEmpty(folder) ? null : folder + "/";
            _name = string.IsNullOrEmpty(query.NameContains) ? null : query.NameContains;
        }

        public bool KeepsEverything => _kinds == 0 && _extensions.Length == 0 && _folder is null && _name is null;

        public bool Matches(AssetEntry entry)
        {
            if (_kinds != 0 && (_kinds & (1 << (int)entry.Kind)) == 0)
                return false;

            ReadOnlySpan<char> path = entry.RelativePath;
            if (_folder is not null && !path.StartsWith(_folder, StringComparison.OrdinalIgnoreCase))
                return false;

            ReadOnlySpan<char> name = Path.GetFileName(path);
            if (_name is not null && !name.Contains(_name, StringComparison.OrdinalIgnoreCase))
                return false;

            return _extensions.Length == 0 || HasOneOf(_extensions, Path.GetExtension(name));
        }

        private static bool HasOneOf(string[] extensions, ReadOnlySpan<char> extension)
        {
            foreach (string candidate in extensions)
            {
                if (extension.Equals(candidate, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
    }
}

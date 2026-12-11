namespace Darkraise.Assets;

// One state of a catalogue. It never changes, so a query needs no lock; a scan replaces the whole snapshot.
//
// All holds every file the scan found, the .meta files of Unity projects among them, and is what scans merge into and
// the index keeps. Entries is All without those .meta files, each asset of a Unity project carrying the GUID of its own.
internal sealed class AssetSnapshot
{
    private readonly Dictionary<string, AssetEntry>? _byGuid;

    // For each key other than the name, the positions in Entries in that key's order, built when first asked for. A
    // query then walks one of them and never sorts.
    private int[]? _bySize;
    private int[]? _byDate;
    private int[]? _byDimensions;

    /// <param name="all">Every file found, in the catalogue's order.</param>
    /// <param name="unityProjects">The relative paths of the Unity projects' roots, in ordinal order.</param>
    public AssetSnapshot(AssetEntry[] all, string[] unityProjects)
    {
        All = all;
        UnityProjects = unityProjects;
        if (unityProjects.Length == 0)
        {
            Entries = all;
            return;
        }

        var guids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (AssetEntry entry in all)
        {
            if (entry.MetaGuid is { } guid && IsInAProject(entry.RelativePath))
                guids[entry.RelativePath] = guid;
        }

        var entries = new List<AssetEntry>(all.Length - guids.Count);
        _byGuid = new Dictionary<string, AssetEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (AssetEntry entry in all)
        {
            if (!IsInAProject(entry.RelativePath))
            {
                entries.Add(entry);
                continue;
            }

            if (UnityMeta.IsMeta(entry.RelativePath))
                continue;
            if (!guids.TryGetValue(entry.RelativePath + UnityMeta.Extension, out string? guid))
            {
                entries.Add(entry);
                continue;
            }

            AssetEntry withGuid = entry with { UnityGuid = guid };
            entries.Add(withGuid);
            if (
                !_byGuid.TryGetValue(guid, out AssetEntry? first)
                || string.Compare(withGuid.RelativePath, first.RelativePath, StringComparison.OrdinalIgnoreCase) < 0
            )
                _byGuid[guid] = withGuid;
        }

        Entries = [.. entries];
    }

    public static AssetSnapshot Empty { get; } = new([], []);

    /// <summary>Every file found, in the catalogue's order.</summary>
    public AssetEntry[] All { get; }

    /// <summary>The entries in the catalogue's order.</summary>
    public AssetEntry[] Entries { get; }

    public string[] UnityProjects { get; }

    public AssetEntry? FindByGuid(string guid) =>
        _byGuid is not null && _byGuid.TryGetValue(guid, out AssetEntry? entry) ? entry : null;

    private bool IsInAProject(string relativePath)
    {
        foreach (string root in UnityProjects)
        {
            if (
                root.Length == 0
                || (
                    relativePath.Length > root.Length
                    && relativePath[root.Length] == '/'
                    && relativePath.StartsWith(root, StringComparison.Ordinal)
                )
            )
                return true;
        }

        return false;
    }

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
            if (
                _name is not null
                && !name.Contains(_name, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(entry.UnityGuid, _name, StringComparison.OrdinalIgnoreCase)
            )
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

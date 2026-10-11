namespace Darkraise.Win32UI.Dialogs;

/// <summary>What a file browser is picking.</summary>
internal enum FileBrowserMode
{
    Open,
    Save,
    Folder,
}

/// <summary>One row in the file listing.</summary>
internal readonly record struct FileEntry(string Name, string FullPath, bool IsDir, bool IsDrive, bool IsParent)
{
    /// <summary>File size in bytes; null for directories, drives, and the parent ("..") entry.</summary>
    public long? Size { get; init; }

    /// <summary>Last-modified timestamp; null where unknown.</summary>
    public System.DateTime? Modified { get; init; }

    /// <summary>
    /// True for the pending "new folder" row: a listing placeholder the inline editor sits over,
    /// naming a directory that does not exist on disk yet. The view keeps it out of every terminal
    /// path — it is never a result, never navigable, and never counted as an item.
    /// </summary>
    public bool IsPlaceholder { get; init; }
}

/// <summary>What a path typed into the breadcrumb's address editor resolves to.</summary>
internal enum PathEditKind
{
    /// <summary>Nothing was typed — restore the breadcrumb and navigate nowhere.</summary>
    Restore,

    /// <summary>An existing directory: navigate into it.</summary>
    Navigate,

    /// <summary>An existing file this mode returns straight away.</summary>
    Confirm,

    /// <summary>A file this mode names rather than returns: navigate to its directory and put the
    /// leaf in the file-name box.</summary>
    Seed,

    /// <summary>Nothing on disk answers to it — keep the editor open so the text can be fixed.</summary>
    Reject,
}

/// <summary>A <see cref="PathEditKind"/> plus the directory/file it resolved to (both empty when
/// the kind carries no destination).</summary>
internal readonly record struct PathEditResolution(PathEditKind Kind, string Path, string Name);

/// <summary>
/// Pure, HWND-free logic for the file browser — filter parsing/matching, breadcrumb and
/// navigation-pane construction, search matching, New-folder naming, and per-mode result
/// resolution. Held apart from <see cref="FileBrowserView"/> so every decision is unit-testable
/// without a window.
/// </summary>
internal static class FileBrowserLogic
{
    // ── Filters ──

    // "Desc (*.png)|*.png|All files|*.*" → [(Desc, [*.png]), (All files, [*.*])]. Patterns may be ';'-separated.
    public static (string Label, string[] Patterns)[] ParseFilter(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
            return [("All files (*.*)", ["*.*"])];

        var parts = filter.Split('|');
        var result = new List<(string, string[])>();
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            var label = parts[i];
            var patterns = parts[i + 1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            result.Add((label, patterns.Length > 0 ? patterns : ["*.*"]));
        }
        return result.Count > 0 ? result.ToArray() : [("All files (*.*)", ["*.*"])];
    }

    public static bool MatchesFilter(string fileName, string[] patterns)
    {
        if (patterns.Length == 0)
            return true;
        foreach (var raw in patterns)
        {
            var p = raw.Trim();
            if (p is "*.*" or "*" or "")
                return true;
            if (p.StartsWith("*.", StringComparison.Ordinal))
            {
                if (fileName.EndsWith(p[1..], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            else if (string.Equals(p, fileName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Case-insensitive filename search; an empty query matches everything. A query containing '*' or
    /// '?' matches the WHOLE name against that wildcard pattern via <see cref="MatchesWildcard"/>;
    /// otherwise this stays the original plain substring search, byte-identical to before wildcard
    /// support existed.
    ///
    /// Deliberately does not call Darkraise.Win32UI.Automation.Windows.WildcardMatcher, even though Win32UI ships
    /// one and DRY would normally point there. Its FindWindowOptions parameter defaults to None, so the
    /// enum itself is not actually a blocker — WildcardMatcher.IsMatch(name, query) is callable without
    /// ever naming the enum. What blocks reuse is that its public entry point unconditionally treats a
    /// pattern starting with "**r " as a full Regex, with no flag to turn that off (see
    /// WildcardMatcherTests.RegexPrefix, which passes under default flags) — an automation-domain escape
    /// hatch this file search box must not silently inherit. Duplicating the ~20-line two-pointer core
    /// keeps this box's semantics fixed to '*' / '?' only.
    /// </summary>
    public static bool MatchesSearch(string name, string query)
    {
        if (string.IsNullOrEmpty(query))
            return true;
        return query.Contains('*') || query.Contains('?')
            ? MatchesWildcard(name, query)
            : name.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Iterative, allocation-free two-pointer wildcard match against the WHOLE of <paramref name="name"/>
    /// ('*' = any run of characters including none, '?' = exactly one character), case-insensitive. A
    /// recursive matcher over user-supplied search text is a denial-of-service shape — a pattern like
    /// "a*a*a*a*...b" against a long non-matching name blows up combinatorially under naive backtracking
    /// recursion — so this keeps a single rewind point (the most recent '*') instead of recursing.
    /// </summary>
    private static bool MatchesWildcard(string name, string pattern)
    {
        int iName = 0,
            iPattern = 0;
        int starPattern = -1,
            starName = -1;

        while (iName < name.Length)
        {
            if (
                iPattern < pattern.Length
                && (pattern[iPattern] == '?' || char.ToUpperInvariant(pattern[iPattern]) == char.ToUpperInvariant(name[iName]))
            )
            {
                iName++;
                iPattern++;
            }
            else if (iPattern < pattern.Length && pattern[iPattern] == '*')
            {
                starPattern = iPattern++;
                starName = iName;
            }
            else if (starPattern >= 0)
            {
                iPattern = starPattern + 1;
                iName = ++starName;
            }
            else
            {
                return false;
            }
        }

        while (iPattern < pattern.Length && pattern[iPattern] == '*')
            iPattern++;

        return iPattern == pattern.Length;
    }

    // ── Formatting ──

    /// <summary>Human-readable byte size: "0 B" / "4 KB" / "1.4 MB" / "3.4 GB" (1024-based).</summary>
    public static string FormatSize(long bytes)
    {
        if (bytes < 1024)
            return $"{bytes} B";
        double kb = bytes / 1024.0;
        if (kb < 1024)
            return $"{Math.Round(kb)} KB";
        double mb = kb / 1024.0;
        if (mb < 1024)
            return mb.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
        double gb = mb / 1024.0;
        return gb.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " GB";
    }

    /// <summary>Compact local timestamp, "yyyy-MM-dd HH:mm" (24h, culture-invariant).</summary>
    public static string FormatModified(System.DateTime when) =>
        when.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Fraction of a drive that is used, clamped to [0, 1]; 0 when <paramref name="total"/> &lt;= 0.</summary>
    public static double UsedFraction(long total, long free)
    {
        if (total <= 0)
            return 0;
        double used = (double)(total - free) / total;
        return Math.Clamp(used, 0.0, 1.0);
    }

    // ── Breadcrumb / navigation ──

    /// <summary>
    /// Address-bar segments from a directory, root "This PC" (Path = "" = the drives view) first.
    /// <c>C:\Users\me</c> → [(This PC,""),(C:,"C:\"),(Users,"C:\Users"),(me,"C:\Users\me")].
    /// </summary>
    public static IReadOnlyList<(string Label, string Path)> BuildBreadcrumb(string? currentDir)
    {
        var list = new List<(string Label, string Path)> { ("This PC", "") };
        if (string.IsNullOrEmpty(currentDir))
            return list;

        var root = System.IO.Path.GetPathRoot(currentDir);
        if (string.IsNullOrEmpty(root))
            return list;

        list.Add((root.TrimEnd('\\', '/'), root));
        var rest = currentDir[root.Length..].Trim('\\', '/');
        if (rest.Length == 0)
            return list;

        var accum = root;
        foreach (var seg in rest.Split('\\', '/', StringSplitOptions.RemoveEmptyEntries))
        {
            accum = System.IO.Path.Combine(accum, seg);
            list.Add((seg, accum));
        }
        return list;
    }

    /// <summary>
    /// Decide which breadcrumb segments stay visible when the full set is wider than
    /// <paramref name="available"/>. Returns ordered items: a segment index (&gt;= 0) to show, or
    /// -1 for a collapsed-middle "…" chip. The first (root) and last segment are always kept; middle
    /// segments are added back from the end inward until the chips + separators (+ one ellipsis when
    /// any are dropped) fit. With two or fewer segments returns every index unchanged. When not even
    /// "root › … › last" fits, returns [first, -1, last] — root, ellipsis, and the current-folder
    /// chip (the latter hard-clipped to the bar width by the renderer; no trailing ellipsis).
    /// </summary>
    public static IReadOnlyList<int> CollapseBreadcrumb(
        IReadOnlyList<float> chipWidths,
        float separatorWidth,
        float ellipsisWidth,
        float available
    )
    {
        int n = chipWidths.Count;
        if (n <= 2)
        {
            var all = new List<int>(n);
            for (int i = 0; i < n; i++)
                all.Add(i);
            return all;
        }

        int first = 0;
        int last = n - 1;

        float full = (n - 1) * separatorWidth;
        for (int i = 0; i < n; i++)
            full += chipWidths[i];
        if (full <= available)
        {
            var all = new List<int>(n);
            for (int i = 0; i < n; i++)
                all.Add(i);
            return all;
        }

        // Collapsed layout: "root › … › [middle tail…] › last". Minimal is just root + … + last.
        float minimal = chipWidths[first] + separatorWidth + ellipsisWidth + separatorWidth + chipWidths[last];
        if (minimal > available)
            return new List<int> { first, -1, last }; // keep the current folder (hard-clipped), don't drop it

        var tail = new List<int> { last };
        float used = minimal;
        for (int i = last - 1; i > first; i--)
        {
            float add = separatorWidth + chipWidths[i];
            if (used + add <= available)
            {
                tail.Insert(0, i);
                used += add;
            }
            else
            {
                break; // keep the tail contiguous nearest the current folder
            }
        }

        var result = new List<int> { first, -1 };
        result.AddRange(tail);
        return result;
    }

    /// <summary>Quick-access shortcuts — the user's common folders that exist on disk.</summary>
    public static IReadOnlyList<(string Label, string Path)> BuildQuickAccess()
    {
        var result = new List<(string Label, string Path)>();
        void Add(string label, string? path)
        {
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
                result.Add((label, path));
        }
        Add("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        Add("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(profile))
            Add("Downloads", Path.Combine(profile, "Downloads"));
        Add("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        return result;
    }

    /// <summary>Ready drives ("This PC") as nav shortcuts.</summary>
    public static IReadOnlyList<(string Label, string Path)> BuildDrives()
    {
        var result = new List<(string Label, string Path)>();
        foreach (var d in DriveInfo.GetDrives())
        {
            if (!d.IsReady)
                continue;
            try
            {
                string label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? d.Name : $"{d.Name.TrimEnd('\\')} ({d.VolumeLabel})";
                result.Add((label, d.Name));
            }
            catch
            {
                // VolumeLabel unreadable (e.g. transient I/O, drive removed mid-enumeration): skip
                // it, matching the guard FileBrowserView.BuildNavPane already has around its own
                // (separate) drive loop.
            }
        }
        return result;
    }

    /// <summary>
    /// Default starting directory for Folder-picker mode when no explicit initial directory is
    /// given. Open/Save mode falls back to the process's current directory, whose nearest-ancestor
    /// nav match (<see cref="SelectedNavIndex"/>) is usually just a drive — misleadingly highlighting
    /// "This PC \ C:" while a deep, unrelated folder is actually listed. Picking a path that is
    /// itself one of the nav shortcuts keeps the highlight honest. Prefers "Documents", then any
    /// other Quick-access shortcut, then any ready drive, so a machine missing Documents (an exotic
    /// account, a sandboxed profile, ...) still lands on a folder that exists and is listable.
    /// <paramref name="drives"/> is a factory, not a value, so the (potentially slow — dead network
    /// shares, empty optical drives) drive probe only runs on the near-empty machine that actually
    /// needs it; a normal machine with Quick-access folders never pays for it.
    /// </summary>
    public static string? DefaultFolderModeDirectory(
        IReadOnlyList<(string Label, string Path)> quickAccess,
        Func<IReadOnlyList<(string Label, string Path)>> drives
    )
    {
        foreach (var (label, path) in quickAccess)
            if (label == "Documents")
                return path;
        if (quickAccess.Count > 0)
            return quickAccess[0].Path;
        var d = drives();
        if (d.Count > 0)
            return d[0].Path;
        return null;
    }

    /// <summary>
    /// Index of the nav shortcut whose path is the current directory or its nearest ancestor (the
    /// longest matching path wins), or -1 when there is no current directory or nothing matches.
    /// Comparison is case-insensitive and matched on path-segment boundaries, so "C:\Userme" does
    /// not count as inside "C:\User".
    /// </summary>
    public static int SelectedNavIndex(string? currentDir, IReadOnlyList<string> navPaths)
    {
        if (string.IsNullOrEmpty(currentDir))
            return -1;
        string cur = NormalizeNavPath(currentDir);
        int best = -1;
        int bestLen = -1;
        for (int i = 0; i < navPaths.Count; i++)
        {
            string cand = NormalizeNavPath(navPaths[i]);
            if (cand.Length > bestLen && IsSameOrAncestor(cand, cur))
            {
                best = i;
                bestLen = cand.Length;
            }
        }
        return best;
    }

    private static string NormalizeNavPath(string path) => path.TrimEnd('\\', '/').ToLowerInvariant();

    private static bool IsSameOrAncestor(string candidate, string current)
    {
        if (candidate.Length == 0)
            return false;
        return current.Equals(candidate, StringComparison.Ordinal)
            || current.StartsWith(candidate + "\\", StringComparison.Ordinal)
            || current.StartsWith(candidate + "/", StringComparison.Ordinal);
    }

    // ── New folder ──

    /// <summary>True when <paramref name="name"/> is a usable single-segment folder name (non-empty, no path separators / invalid chars, not "." or "..").</summary>
    public static bool IsValidFolderName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or "..")
            return false;
        foreach (var c in Path.GetInvalidFileNameChars())
            if (name.Contains(c))
                return false;
        return true;
    }

    /// <summary>"New folder", else "New folder (2)", "(3)"… — the first name not present in <paramref name="dir"/>.</summary>
    public static string NextNewFolderName(string dir)
    {
        const string baseName = "New folder";
        if (!Directory.Exists(Path.Combine(dir, baseName)))
            return baseName;
        for (int i = 2; ; i++)
        {
            var name = $"{baseName} ({i})";
            if (!Directory.Exists(Path.Combine(dir, name)))
                return name;
        }
    }

    // ── Address-bar path editing ──

    /// <summary>
    /// Trims a path typed or pasted into the address editor and unwraps ONE matched pair of surrounding
    /// double quotes — the form Explorer's "Copy as path" and most shells produce. An unmatched quote is
    /// left alone: it is a legal file-name character, so stripping it would rename what the user meant.
    /// </summary>
    public static string NormalizeTypedPath(string? raw)
    {
        var s = (raw ?? "").Trim();
        if (s.Length >= 2 && s[0] == '"' && s[^1] == '"')
            s = s[1..^1].Trim();
        return s;
    }

    /// <summary>
    /// What the address editor's contents mean for <paramref name="mode"/>. Absolute and
    /// <paramref name="currentDir"/>-relative input both resolve; an existing directory navigates; an
    /// existing file is returned only by Open, because Save (like activating a file row) names it in the
    /// file-name box rather than confirming behind the user's back, and Folder mode lists no files at
    /// all. Save additionally accepts a new leaf under an existing directory. Everything else is
    /// rejected so the caller can leave the editor open with the text intact.
    /// </summary>
    public static PathEditResolution ResolvePathEdit(FileBrowserMode mode, string? currentDir, string? raw)
    {
        var text = NormalizeTypedPath(raw);
        if (text.Length == 0)
            return new PathEditResolution(PathEditKind.Restore, "", "");

        string full;
        try
        {
            if (Path.IsPathRooted(text))
                full = Path.GetFullPath(text);
            else if (currentDir is not null)
                full = Path.GetFullPath(Path.Combine(currentDir, text));
            else
                return new PathEditResolution(PathEditKind.Reject, "", ""); // relative, at the drives view
        }
        catch
        {
            // Invalid characters, a reserved device name, too long — not something to navigate to.
            return new PathEditResolution(PathEditKind.Reject, "", "");
        }

        if (Directory.Exists(full))
            return new PathEditResolution(PathEditKind.Navigate, full, "");

        var leaf = Path.GetFileName(full);
        var parent = Path.GetDirectoryName(full);

        if (File.Exists(full))
        {
            return mode switch
            {
                FileBrowserMode.Open => new PathEditResolution(PathEditKind.Confirm, full, leaf),
                FileBrowserMode.Save => new PathEditResolution(PathEditKind.Seed, parent ?? "", leaf),
                _ => new PathEditResolution(PathEditKind.Reject, "", ""),
            };
        }

        // Nothing on disk: only Save can mean a file that does not exist yet.
        if (mode == FileBrowserMode.Save && !string.IsNullOrEmpty(parent) && Directory.Exists(parent) && IsValidFolderName(leaf))
            return new PathEditResolution(PathEditKind.Seed, parent, leaf);

        return new PathEditResolution(PathEditKind.Reject, "", "");
    }

    // ── Result resolution ──

    /// <summary>
    /// The path a confirm yields, or null when there is nothing to return (caller should stay /
    /// the typed name is invalid). Navigation (entering a folder/drive/parent) is the view's job;
    /// this assumes <paramref name="selected"/> is a terminal pick.
    /// </summary>
    public static string? ResolveResult(FileBrowserMode mode, string? currentDir, FileEntry? selected, string? typedName)
    {
        var typed = typedName?.Trim() ?? "";
        switch (mode)
        {
            case FileBrowserMode.Folder:
                if (selected is { IsDir: true, IsDrive: false, IsParent: false } s)
                    return s.FullPath;
                return currentDir;

            case FileBrowserMode.Open:
                if (selected is { IsDir: false, IsDrive: false, IsParent: false } f)
                    return f.FullPath;
                if (typed.Length == 0)
                    return null;
                var openPath =
                    Path.IsPathRooted(typed) ? typed
                    : currentDir is not null ? Path.Combine(currentDir, typed)
                    : null;
                return openPath is not null && File.Exists(openPath) ? openPath : null;

            default: // Save
                if (typed.Length == 0)
                    return null;
                return Path.IsPathRooted(typed) ? typed
                    : currentDir is not null ? Path.Combine(currentDir, typed)
                    : null;
        }
    }

    /// <summary>
    /// The multi-select counterpart of <see cref="ResolveResult"/> — Open mode only (Save/Folder always
    /// pick exactly one destination). Every plain-file entry in <paramref name="selected"/> contributes
    /// its full path, in the order given; directories, drives, the parent row, and — critically — any
    /// <see cref="FileEntry.IsPlaceholder"/> row are all excluded here (not left to the caller), so no
    /// new reader of a multi-selection can forget T-6.19's placeholder guard. When nothing selectable
    /// remains (an empty selection, or one made up entirely of directories/the placeholder), this falls
    /// back to <paramref name="typedName"/> exactly like the single-select Open path — a single named,
    /// existing file, or nothing.
    /// </summary>
    public static IReadOnlyList<string> ResolveResults(string? currentDir, IReadOnlyList<FileEntry> selected, string? typedName)
    {
        var files = new List<string>();
        foreach (var e in selected)
            if (!e.IsPlaceholder && !e.IsDir && !e.IsDrive && !e.IsParent)
                files.Add(e.FullPath);

        if (files.Count > 0)
            return files;

        var single = ResolveResult(FileBrowserMode.Open, currentDir, null, typedName);
        return single is null ? [] : [single];
    }
}

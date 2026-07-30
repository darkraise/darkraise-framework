namespace Darkraise.Win32UI.Dialogs;

/// <summary>Outcome of a filesystem operation: whether it fully succeeded, the first error if not,
/// and the paths that completed before it stopped.</summary>
internal readonly record struct FileOpResult(bool Success, string? Error, IReadOnlyList<string> Completed)
{
    public static FileOpResult Ok(IReadOnlyList<string> completed) => new(true, null, completed);

    public static FileOpResult Fail(string error, IReadOnlyList<string> completed) => new(false, error, completed);
}

/// <summary>
/// The file dialog's context-menu operations, kept free of any UI so they can be tested without a
/// dialog. Deliberately minimal and synchronous (no batching, no progress, no undo): a multi-path
/// operation stops at the first failure and reports what already completed rather than rolling back,
/// because a partial roll-back of real filesystem writes is less predictable than leaving them.
/// </summary>
internal static class FileBrowserCommands
{
    public static FileOpResult Rename(string path, string newName)
    {
        if (!FileBrowserLogic.IsValidFolderName(newName))
            return FileOpResult.Fail("That name contains characters that are not allowed.", []);

        var directory = Path.GetDirectoryName(path);
        if (directory is null)
            return FileOpResult.Fail("That item cannot be renamed.", []);

        var target = Path.Combine(directory, newName);
        if (string.Equals(target, path, StringComparison.Ordinal))
            return FileOpResult.Ok([path]); // identical — nothing to do

        // A pure case change ("readme.txt" -> "README.txt") differs from path only under
        // case-insensitive comparison. File.Move/Directory.Move silently no-op for this on Windows —
        // the OS treats the two paths as the same entry and skips the rename without erroring or
        // updating the stored casing — so it is routed through a temporary name to force a real
        // two-step rename instead.
        bool caseOnlyChange = string.Equals(target, path, StringComparison.OrdinalIgnoreCase);
        if (!caseOnlyChange && (File.Exists(target) || Directory.Exists(target)))
            return FileOpResult.Fail($"\"{newName}\" already exists.", []);

        try
        {
            bool isDir = Directory.Exists(path);
            if (caseOnlyChange)
                RenameCaseOnly(path, target, directory, isDir);
            else if (isDir)
                Directory.Move(path, target);
            else
                File.Move(path, target);
            return FileOpResult.Ok([target]);
        }
        catch (Exception ex)
        {
            return FileOpResult.Fail(ex.Message, []);
        }
    }

    private static void RenameCaseOnly(string path, string target, string directory, bool isDir)
    {
        var temp = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        if (isDir)
            Directory.Move(path, temp);
        else
            File.Move(path, temp);

        try
        {
            if (isDir)
                Directory.Move(temp, target);
            else
                File.Move(temp, target);
        }
        catch
        {
            // Best effort: put it back under its original name rather than leaving it stranded
            // under a temporary GUID name the user never asked for. A restore failure here must not
            // replace the exception below — it's still the real cause the caller needs to see.
            try
            {
                if (isDir)
                    Directory.Move(temp, path);
                else
                    File.Move(temp, path);
            }
            catch { }
            throw;
        }
    }

    public static FileOpResult Delete(IReadOnlyList<string> paths)
    {
        var done = new List<string>();
        foreach (var path in paths)
        {
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
                else if (File.Exists(path))
                    File.Delete(path);
                done.Add(path);
            }
            catch (Exception ex)
            {
                return FileOpResult.Fail(ex.Message, done);
            }
        }
        return FileOpResult.Ok(done);
    }

    public static FileOpResult Paste(string targetDirectory, IReadOnlyList<string> sources, bool move)
    {
        var done = new List<string>();
        foreach (var source in sources)
        {
            var name = Path.GetFileName(source.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var target = Path.Combine(targetDirectory, name);

            if (string.Equals(target, source, StringComparison.OrdinalIgnoreCase))
                return FileOpResult.Fail($"\"{name}\" is already in this folder.", done);
            // Pasting a directory into itself or a subfolder of itself would make CopyDirectory (or
            // Directory.Move, which cannot move a directory inside itself either) recurse into the
            // very destination it is creating, live inside the source it is still walking — unbounded.
            if (Directory.Exists(source) && IsSameOrDescendant(targetDirectory, source))
                return FileOpResult.Fail($"\"{name}\" cannot be pasted into its own subfolder.", done);
            if (File.Exists(target) || Directory.Exists(target))
                return FileOpResult.Fail($"\"{name}\" already exists here.", done);

            try
            {
                if (Directory.Exists(source))
                {
                    if (move)
                        Directory.Move(source, target);
                    else
                        CopyDirectory(source, target);
                }
                else if (move)
                    File.Move(source, target);
                else
                    File.Copy(source, target);
                done.Add(target);
            }
            catch (Exception ex)
            {
                return FileOpResult.Fail(ex.Message, done);
            }
        }
        return FileOpResult.Ok(done);
    }

    /// <summary>
    /// Writes <paramref name="paths"/> to the clipboard as a CF_HDROP file-drop list via
    /// <see cref="Automation.Input.Clipboard.SetFiles"/> — the only clipboard helper in this codebase that
    /// speaks CF_HDROP at all; <see cref="Controls.CodeHighlighting.CodeClipboard"/> moves text only and
    /// has no file-list format. That helper opens the clipboard with a NULL owner by design (it is a
    /// standalone automation utility with no window of its own), which looks inconsistent with
    /// CodeClipboard.SetText refusing to run without a real owner HWND. It is not actually a
    /// contradiction: CodeClipboard's refusal exists to stop a CodeDisplay editor that has not yet been
    /// parented into a real window from silently clobbering the user's clipboard as a side effect, not
    /// because a NULL owner cannot write — Automation.Input.Clipboard's own Set* methods round-trip
    /// reliably with a NULL owner (see ClipboardTests.SetFiles_ReturnsTrue_AndRoundTripsThroughRealClipboard,
    /// which passes against the real Windows clipboard). This dialog always has a real owner window, but
    /// the mandated API has no HWND parameter to give it one, so this follows Automation.Input.Clipboard's
    /// NULL-owner discipline rather than CodeClipboard's.
    /// </summary>
    public static bool CopyToClipboard(IReadOnlyList<string> paths) =>
        paths.Count > 0 && Automation.Input.Clipboard.SetFiles([.. paths]);

    /// <summary>Files on the clipboard as a CF_HDROP list, ready for a Paste — empty when the clipboard
    /// holds no file-drop payload.</summary>
    public static string[] PasteSources() =>
        Automation.Input.Clipboard.ContainsFiles() ? Automation.Input.Clipboard.GetFiles() ?? [] : [];

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            if (IsReparsePoint(file))
                continue;
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        }
        foreach (var dir in Directory.EnumerateDirectories(source))
        {
            // A junction or symlink here can point anywhere, including back at an ancestor of
            // `source` — the lexical descendant check in Paste cannot see through it, so without this
            // the recursion below has no bound.
            if (IsReparsePoint(dir))
                continue;
            CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
        }
    }

    private static bool IsReparsePoint(string path) => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

    /// <summary>True when <paramref name="path"/> is <paramref name="potentialAncestor"/> itself, or
    /// nested anywhere inside it.</summary>
    private static bool IsSameOrDescendant(string path, string potentialAncestor)
    {
        var normalizedPath = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalizedAncestor = Path.GetFullPath(potentialAncestor)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return normalizedPath.Equals(normalizedAncestor, StringComparison.OrdinalIgnoreCase)
            || normalizedPath.StartsWith(normalizedAncestor + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}

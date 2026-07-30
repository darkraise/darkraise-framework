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
        if (string.Equals(target, path, StringComparison.OrdinalIgnoreCase))
            return FileOpResult.Ok([path]);
        if (File.Exists(target) || Directory.Exists(target))
            return FileOpResult.Fail($"\"{newName}\" already exists.", []);

        try
        {
            if (Directory.Exists(path))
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
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        foreach (var dir in Directory.EnumerateDirectories(source))
            CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
    }
}

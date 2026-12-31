namespace Darkraise.IO;

/// <summary>Writes a file so that one of the same name stays as it was until the new one is whole.</summary>
internal static class FileReplacement
{
    /// <summary>Writes a file, or replaces it. A link stays one, and leads to the new file.</summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="write">Writes what is in it. When it throws, nothing has changed.</param>
    internal static void Write(string path, Action<Stream> write)
    {
        var file = new FileInfo(path);
        string target = file.LinkTarget is null ? file.FullName : file.ResolveLinkTarget(returnFinalTarget: true)!.FullName;
        string temporary = $"{target}.{Guid.NewGuid():N}.tmp";
        bool isNew = !File.Exists(target);
        try
        {
            using (var stream = new FileStream(temporary, NewFile(isNew)))
            {
                // Before the first byte: what is in the file may be for its owner only.
                if (!isNew && !OperatingSystem.IsWindows())
                    File.SetUnixFileMode(stream.SafeFileHandle, File.GetUnixFileMode(target));
                write(stream);
                stream.Flush(flushToDisk: true);
            }

            Replace(temporary, target);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    private static void Replace(string temporary, string target)
    {
        try
        {
            File.Move(temporary, target, overwrite: true);
        }
        catch (Exception error)
            when (OperatingSystem.IsWindows()
                && error is IOException or UnauthorizedAccessException
                && File.Exists(target)
                && (File.GetAttributes(target) & FileAttributes.ReadOnly) == 0
            )
        {
            // Windows writes over no file that is open, but gives another name to one whose readers allow it.
            string old = $"{target}.{Guid.NewGuid():N}.tmp";
            File.Move(target, old);
            try
            {
                File.Move(temporary, target);
            }
            catch
            {
                File.Move(old, target);
                throw;
            }

            File.Delete(old);
        }
    }

    private static FileStreamOptions NewFile(bool isNew)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite };
        if (!isNew && !OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return options;
    }
}

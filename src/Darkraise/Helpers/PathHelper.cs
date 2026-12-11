using System.Text.RegularExpressions;

namespace Darkraise.Helpers;

public static class PathHelper
{
    public static string EnsureDirectory(string directory)
    {
        if (!Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }

        return directory;
    }

    public static bool IsDirectory(string path)
    {
        var attribute = File.GetAttributes(path);
        return (attribute & FileAttributes.Directory) == FileAttributes.Directory;
    }

    private static readonly Regex removeInvalidChars = new(
        $"[{Regex.Escape(new string(Path.GetInvalidFileNameChars()))}]",
        RegexOptions.Singleline | RegexOptions.Compiled | RegexOptions.CultureInvariant
    );

    public static string SanitizeFileName(string fileName, string replacement = "_")
    {
        return removeInvalidChars.Replace(fileName, replacement);
    }

    /// <summary>
    /// Copies a file, creating the destination's folder first. The destination is checked before anything else: a
    /// null one throws <see cref="ArgumentNullException"/>, and an empty one or a root path, which names no file, throws
    /// <see cref="ArgumentException"/>. A source that does not exist then returns without doing anything. The
    /// destination's folder is created only when the destination has a directory part, so a bare file name is copied
    /// into the current directory. The copy is <see cref="File.Copy(string, string, bool)"/>, which throws
    /// <see cref="IOException"/> for an existing destination unless <paramref name="overwrite"/> is set.
    /// </summary>
    public static void CopyFileSafe(string sourceFileName, string destFileName, bool overwrite = false)
    {
        ArgumentNullException.ThrowIfNull(destFileName);
        var destDir = destFileName.Length == 0 ? null : Path.GetDirectoryName(destFileName);
        if (destDir == null)
        {
            throw new ArgumentException("The destination names no file.", nameof(destFileName));
        }
        if (!File.Exists(sourceFileName))
        {
            return;
        }
        if (destDir.Length > 0)
        {
            EnsureDirectory(destDir);
        }
        File.Copy(sourceFileName, destFileName, overwrite);
    }
}

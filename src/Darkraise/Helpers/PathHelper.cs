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

    public static void CopyFileSafe(string sourceFileName, string destFileName, bool overwrite = false)
    {
        if (!File.Exists(sourceFileName))
        {
            return;
        }
        var destDir = Path.GetDirectoryName(destFileName);
        if (destDir == null)
        {
            return;
        }
        EnsureDirectory(destDir);
        File.Copy(sourceFileName, destFileName, overwrite);
    }
}

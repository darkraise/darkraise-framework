using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp.Transfers;

// The path of a local directory without any link in it, as realpath gives it on Unix. .NET resolves the last name of a path
// alone, and a link that leads back to a directory of the tree can stand before it.
[Experimental("DRREMOTE001")]
internal static class SftpTreeRealPath
{
    // As many as Linux follows in one path. Links that lead round in a circle end here too.
    private const int MostLinks = 40;

    private static readonly char[] Separators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];

    public static string Of(string path)
    {
        string full = Path.GetFullPath(path);
        string resolved = RootOf(full);

        // The names still to be looked at, the next one on top.
        var rest = new Stack<string>();
        PushNames(rest, full[resolved.Length..]);
        int links = 0;
        while (rest.TryPop(out string? name))
        {
            if (name == ".")
            {
                continue;
            }

            // Only the target of a link holds one, and by then the names before it are resolved, so it means the directory above.
            if (name == "..")
            {
                resolved = Path.GetDirectoryName(resolved) ?? resolved;
                continue;
            }

            string next = Path.Join(resolved, name);
            if (new DirectoryInfo(next).LinkTarget is not { } target || IsVolume(target))
            {
                resolved = next;
                continue;
            }

            links++;
            if (links > MostLinks)
            {
                throw new IOException("The path leads through more links than a system follows.");
            }

            if (Path.IsPathRooted(target))
            {
                // Windows has rooted paths that leave the drive to the place they are read in.
                target = Path.IsPathFullyQualified(target) ? target : Path.GetFullPath(target, resolved);
                resolved = RootOf(target);
                target = target[resolved.Length..];
            }

            PushNames(rest, target);
        }

        return resolved;
    }

    // To .NET a folder in which Windows has mounted a volume is a link as well. What it gives as the target is the name of the
    // volume, which is no path, so such a folder keeps the one it has.
    private static bool IsVolume(string target) =>
        OperatingSystem.IsWindows() && target.StartsWith("Volume{", StringComparison.OrdinalIgnoreCase);

    private static string RootOf(string fullPath) => Path.GetPathRoot(fullPath) ?? "";

    private static void PushNames(Stack<string> rest, string path)
    {
        string[] names = path.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
        for (int i = names.Length - 1; i >= 0; i--)
        {
            rest.Push(names[i]);
        }
    }
}

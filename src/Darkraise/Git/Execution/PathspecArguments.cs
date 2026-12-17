using System.Text;

namespace Darkraise.Git.Execution;

// Windows caps a command line at 32,767 characters, so a long path list goes to git on stdin instead.
// Every path is a literal pathspec: "a[1].txt" names that file, not a glob.
public static class PathspecArguments
{
    public const int InlineLimit = 100;

    internal const int InlineCharacterLimit = 8000;

    private const string LiteralMagic = ":(literal)";

    public static (IReadOnlyList<string> Arguments, ReadOnlyMemory<byte>? StandardInput) Build(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        // An empty pathspec means "everything" to add, reset and restore, which no caller ever wants by accident.
        if (paths.Count == 0)
            throw new ArgumentException("At least one path is required.", nameof(paths));

        var characters = 0;
        foreach (var path in paths)
        {
            if (string.IsNullOrEmpty(path) || path.Contains('\0'))
                throw new ArgumentException("Paths must be non-empty and must not contain NUL.", nameof(paths));
            characters += LiteralMagic.Length + path.Length + 1;
        }

        if (paths.Count <= InlineLimit && characters <= InlineCharacterLimit)
        {
            var arguments = new string[paths.Count + 1];
            arguments[0] = "--";
            for (var i = 0; i < paths.Count; i++)
                arguments[i + 1] = LiteralMagic + paths[i];
            return (arguments, null);
        }

        var input = new StringBuilder(characters);
        foreach (var path in paths)
            input.Append(LiteralMagic).Append(path).Append('\0');
        return (["--pathspec-from-file=-", "--pathspec-file-nul"], Encoding.UTF8.GetBytes(input.ToString()));
    }

    // Every path of the work tree, from the top whatever the command directory, except the given literal paths; always
    // on stdin, since the exclusions can be many.
    public static (IReadOnlyList<string> Arguments, ReadOnlyMemory<byte> StandardInput) BuildAllExcept(
        IReadOnlyList<string> excluded
    )
    {
        ArgumentNullException.ThrowIfNull(excluded);
        var input = new StringBuilder(":(top)\0");
        foreach (var path in excluded)
        {
            if (string.IsNullOrEmpty(path) || path.Contains('\0'))
                throw new ArgumentException("Paths must be non-empty and must not contain NUL.", nameof(excluded));
            input.Append(":(exclude,top,literal)").Append(path).Append('\0');
        }
        return (["--pathspec-from-file=-", "--pathspec-file-nul"], Encoding.UTF8.GetBytes(input.ToString()));
    }

    // False for a path git normalizes even inside a literal pathspec, which can make it name the work-tree root and so
    // every file: ".", "./", "a/..", an absolute path, and on Windows "C:" or the same forms with '\'. A path with an
    // empty, "." or ".." segment is refused; one trailing separator (a directory entry) is allowed.
    internal static bool IsPlainRelative(string path)
    {
        if (string.IsNullOrEmpty(path) || Path.IsPathRooted(path))
            return false;
        var segments = OperatingSystem.IsWindows() ? path.Split('/', '\\') : path.Split('/');
        var count = segments[^1].Length == 0 ? segments.Length - 1 : segments.Length;
        for (var i = 0; i < count; i++)
        {
            if (segments[i] is "" or "." or "..")
                return false;
        }
        return true;
    }
}

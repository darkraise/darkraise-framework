using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Darkraise.Git.Objects;

internal static class ObjectDirectories
{
    // git ignores an alternates file read deeper than this (probe: six nested levels resolve, a seventh does not).
    internal const int MaxAlternateDepth = 5;

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static IReadOnlyList<string> Resolve(string objectsDirectory)
    {
        ArgumentNullException.ThrowIfNull(objectsDirectory);

        var primary = Normalize(objectsDirectory);
        var directories = new List<string> { primary };
        var seen = new HashSet<string>(PathComparer) { primary };
        Visit(primary, depth: 0, directories, seen);
        return directories;
    }

    private static void Visit(string directory, int depth, List<string> directories, HashSet<string> seen)
    {
        if (depth > MaxAlternateDepth)
            return;

        var content = ReadShared(Path.Combine(directory, "info", "alternates"));
        if (content is null)
            return;

        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#')
                continue;
            if (line[0] == '"' && !TryUnquote(line, out line))
                continue;

            if (!TryNormalize(Path.IsPathFullyQualified(line) ? line : Path.Combine(directory, line), out var candidate))
                continue;
            if (!Directory.Exists(candidate) || !seen.Add(candidate))
                continue;

            directories.Add(candidate);
            Visit(candidate, depth + 1, directories, seen);
        }
    }

    // A line starting with a double quote is a C-style quoted path (\" \\ \t \n and \ooo octal bytes).
    internal static bool TryUnquote(string quoted, out string value)
    {
        value = quoted;
        var source = Encoding.UTF8.GetBytes(quoted);
        if (source.Length < 2 || source[0] != (byte)'"' || source[^1] != (byte)'"')
            return false;

        var bytes = new List<byte>(source.Length);
        for (var i = 1; i < source.Length - 1; i++)
        {
            var current = source[i];
            if (current != (byte)'\\')
            {
                bytes.Add(current);
                continue;
            }

            if (++i >= source.Length - 1)
                return false;
            var escape = source[i];
            if (escape is >= (byte)'0' and <= (byte)'3')
            {
                if (i + 2 >= source.Length - 1 || !IsOctal(source[i + 1]) || !IsOctal(source[i + 2]))
                    return false;
                bytes.Add((byte)(((escape - '0') << 6) | ((source[i + 1] - '0') << 3) | (source[i + 2] - '0')));
                i += 2;
                continue;
            }

            byte? simple = escape switch
            {
                (byte)'a' => 0x07,
                (byte)'b' => 0x08,
                (byte)'f' => 0x0C,
                (byte)'n' => 0x0A,
                (byte)'r' => 0x0D,
                (byte)'t' => 0x09,
                (byte)'v' => 0x0B,
                (byte)'\\' => (byte)'\\',
                (byte)'"' => (byte)'"',
                _ => null,
            };
            if (simple is null)
                return false;
            bytes.Add(simple.Value);
        }

        value = Encoding.UTF8.GetString(bytes.ToArray());
        return true;

        static bool IsOctal(byte b) => b is >= (byte)'0' and <= (byte)'7';
    }

    internal static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    // A path with a NUL or another character the platform rejects cannot name a directory, so callers skip it.
    internal static bool TryNormalize(string path, [NotNullWhen(true)] out string? normalized)
    {
        try
        {
            normalized = Normalize(path);
            return true;
        }
        catch (ArgumentException)
        {
            normalized = null;
            return false;
        }
    }

    // A directory that is missing, locked or denied lists as empty; callers decide what an empty listing means.
    internal static string[] GetFiles(string directory, string pattern, SearchOption searchOption = SearchOption.TopDirectoryOnly)
    {
        try
        {
            return Directory.GetFiles(directory, pattern, searchOption);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    // Sharing Delete keeps this read from blocking git while it rewrites the file.
    internal static string? ReadShared(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

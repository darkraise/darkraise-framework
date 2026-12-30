using System;

namespace Darkraise.Documents.Epub;

internal static class PathExt
{
    public static string GetDirectoryPath(string filePath)
    {
        var lastSlashIndex = filePath.LastIndexOf('/');
        var dir = lastSlashIndex == -1 ? string.Empty : filePath[..lastSlashIndex];
        if (dir == "/")
        {
            dir = "";
        }
        return dir;
    }

    /// <summary>The way from one file to another, both as paths from the same place.</summary>
    public static string MakeRelative(string from, string to)
    {
        string[] start = from.TrimStart('/').Split('/')[..^1],
            end = to.TrimStart('/').Split('/');
        int same = 0;
        while (same < start.Length && same < end.Length - 1 && start[same] == end[same])
            same++;
        return string.Concat(Enumerable.Repeat("../", start.Length - same)) + string.Join('/', end[same..]);
    }

    /// <summary>A path as it is written in a URL.</summary>
    public static string Escape(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    public static string Combine(string directory, string filename)
    {
        static string ensurePrefix(string str, string prefix)
        {
            return str.StartsWith(prefix, StringComparison.Ordinal) ? str : prefix + str;
        }

        if (string.IsNullOrEmpty(directory) || filename.StartsWith('/'))
        {
            return ensurePrefix(filename, "/");
        }

        if (directory.EndsWith('/'))
        {
            directory = directory[..^1];
        }

        while (true)
        {
            if (filename.StartsWith("../", StringComparison.Ordinal))
            {
                var newDir = GetDirectoryPath(directory);
                if (newDir == directory)
                {
                    throw new InvalidOperationException(
                        $"There is no room to normalize '../'. Directory={directory}, filename={filename}"
                    );
                }

                directory = newDir;
                filename = filename[3..];
            }
            else if (filename.StartsWith("./", StringComparison.Ordinal))
            {
                filename = filename[2..];
            }
            else
            {
                break;
            }
        }

        if (string.IsNullOrEmpty(directory))
        {
            return ensurePrefix(filename, "/");
        }
        else
        {
            //if (!directory.StartsWith("/"))
            //    directory = "/" + directory;
            return string.Concat(directory, "/", filename);
        }
    }
}

namespace Darkraise.Testing;

public static partial class Assert
{
    /// <summary>Compares text snapshots after normalizing line endings. Trailing newlines and spaces are significant.</summary>
    public static void Snapshot(string expected, string actual)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);
        CompareSnapshot(expected, actual, null);
    }

    /// <summary>Compares actual text to a UTF-8 snapshot file. Never creates or updates the file.</summary>
    public static void SnapshotFile(string path, string actual)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(actual);
        string expected;
        try
        {
            expected = File.ReadAllText(path);
        }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            throw Failure("SnapshotFile", "Missing snapshot " + path);
        }
        CompareSnapshot(expected, actual, path);
    }

    private static void CompareSnapshot(string expected, string actual, string? path)
    {
        if (expected == actual)
            return;
        expected = expected.ReplaceLineEndings("\n");
        actual = actual.ReplaceLineEndings("\n");
        if (expected == actual)
            return;

        int offset = expected.AsSpan().CommonPrefixLength(actual);
        ReadOnlySpan<char> prefix = expected.AsSpan(0, offset);
        int line = prefix.Count('\n') + 1;
        int start = prefix.LastIndexOf('\n') + 1;
        int column = offset - start + 1;
        string location = (path is null ? "" : path + ", ") + "line " + Number(line) + ", column " + Number(column);
        throw Failure(
            path is null ? "Snapshot" : "SnapshotFile",
            "Difference at " + location,
            Pair(Excerpt(expected), Excerpt(actual))
        );

        // A minified document can occupy a single line. Keep a bounded window on either
        // side of the mismatch, including a newline if it ends the line in that window.
        string Excerpt(string text)
        {
            const int context = 64;
            int from = Math.Max(start, offset - context);
            int end = offset + Math.Min(context, text.Length - offset);
            int newline = text.IndexOf('\n', offset, end - offset);
            if (newline >= 0)
                end = newline + 1;
            return (from > start ? "…" : "") + text[from..end] + (newline < 0 && end < text.Length ? "…" : "");
        }
    }
}

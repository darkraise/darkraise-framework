using Darkraise.Tests.Remote.Connections;

namespace Darkraise.Tests.Remote.Ssh;

// What the README's section "Untrusted text, secrets and diagnostics" lists of the log, held beside what a connect has written.
internal static class ReadmeLogLines
{
    // The beginning of a line is enough where the rest is the system's.
    public static void AssertListedAndWritten(RecordingLogger log, params (string Listed, string Written)[] rows)
    {
        string listed = Read();
        string[] lines = [.. log.Lines];
        List<string> wrong =
        [
            .. rows.Where(row => !listed.Contains(row.Listed, StringComparison.Ordinal))
                .Select(row => $"not listed: {row.Listed}"),
            .. rows.Where(row => !lines.Any(line => line.StartsWith(row.Written, StringComparison.Ordinal)))
                .Select(row => $"not written: {row.Written}"),
        ];
        Assert.True(wrong.Count == 0, string.Join('\n', [.. wrong, "", .. lines]));
    }

    // Everything of the section's table and of the paragraph behind it, its lines joined.
    private static string Read()
    {
        string text = File.ReadAllText(RepositoryFiles.Path("src/Darkraise/Remote/README.md"));
        int start = text.IndexOf("| Level | Lines |", StringComparison.Ordinal);
        int end = text.IndexOf("\n## ", start, StringComparison.Ordinal);
        return string.Join(' ', text[start..end].Split((char[])['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
    }
}

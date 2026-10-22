namespace Darkraise.Git.Diff;

// Parses git's patch output ("diff --git" sections). Paths come from the rename/copy lines, then the ---/+++
// lines, then the "diff --git" header, so mode-only, binary and empty-file sections still get their names.
public static class UnifiedDiffParser
{
    public static IReadOnlyList<FileDiff> Parse(ReadOnlySpan<byte> output, DiffOptions options) =>
        Parse(output, options, TextDecoding.DefaultFallbackCodePage);

    internal static IReadOnlyList<FileDiff> Parse(ReadOnlySpan<byte> output, DiffOptions options, int fallbackCodePage)
    {
        var reader = new UnifiedDiffReader(options, stopAtLimit: false, fallbackCodePage);
        reader.Write(output);
        return reader.Complete();
    }
}

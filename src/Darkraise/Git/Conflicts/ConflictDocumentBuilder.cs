using Darkraise.Git.Diff;

namespace Darkraise.Git.Conflicts;

// Turns a conflict's stages, or git merge-file's diff3 output for them, into ConflictDocument regions.
internal static class ConflictDocumentBuilder
{
    internal const string OursLabel = "ours";
    internal const string BaseLabel = "base";
    internal const string TheirsLabel = "theirs";

    // Markers longer than every line of the three inputs can never be mistaken for content, however the file
    // happens to use runs of '<', '|', '=' or '>'.
    internal static int MarkerSize(ConflictStages stages)
    {
        ArgumentNullException.ThrowIfNull(stages);

        var longest = 0;
        foreach (var content in new[] { stages.Base, stages.Ours, stages.Theirs })
        {
            if (content is null)
                continue;
            var start = 0;
            for (var i = 0; i <= content.Length; i++)
            {
                if (i < content.Length && content[i] != (byte)'\n')
                    continue;
                longest = Math.Max(longest, i - start);
                start = i + 1;
            }
        }
        return Math.Max(7, longest + 1);
    }

    internal static bool IsBinary(ConflictStages stages) =>
        (stages.Base is { } b && TextDecoding.LooksBinary(b))
        || (stages.Ours is { } o && TextDecoding.LooksBinary(o))
        || (stages.Theirs is { } t && TextDecoding.LooksBinary(t));

    // A missing stage (add/add, modify/delete, both deleted) leaves nothing to merge line by line: the whole file
    // is one conflict, and an absent side is an empty list.
    internal static IReadOnlyList<ConflictRegion> WholeFile(ConflictStages stages) =>
        [new ConflictRegion(ConflictRegionKind.Conflict, Lines(stages.Ours), Lines(stages.Base), Lines(stages.Theirs))];

    // Reads `git merge-file -p --diff3 --marker-size=<markerSize> -L ours -L base -L theirs` output.
    internal static IReadOnlyList<ConflictRegion> ParseMerged(string merged, int markerSize)
    {
        ArgumentNullException.ThrowIfNull(merged);

        var open = new string('<', markerSize) + " " + OursLabel;
        var middle = new string('|', markerSize) + " " + BaseLabel;
        var separator = new string('=', markerSize);
        var close = new string('>', markerSize) + " " + TheirsLabel;

        var regions = new List<ConflictRegion>();
        var common = new List<string>();
        List<string> ours = [],
            @base = [],
            theirs = [];
        var section = 0; // 0 common, 1 ours, 2 base, 3 theirs
        foreach (var line in SplitLines(merged))
        {
            switch (section)
            {
                case 0 when line == open:
                    if (common.Count > 0)
                        regions.Add(new ConflictRegion(ConflictRegionKind.Common, common, common, common));
                    common = [];
                    ours = [];
                    section = 1;
                    break;
                case 0:
                    common.Add(line);
                    break;
                case 1 when line == middle:
                    @base = [];
                    section = 2;
                    break;
                case 1:
                    ours.Add(line);
                    break;
                case 2 when line == separator:
                    theirs = [];
                    section = 3;
                    break;
                case 2:
                    @base.Add(line);
                    break;
                case 3 when line == close:
                    regions.Add(new ConflictRegion(ConflictRegionKind.Conflict, ours, @base, theirs));
                    section = 0;
                    break;
                default:
                    theirs.Add(line);
                    break;
            }
        }

        if (section != 0)
            throw new FormatException("git merge-file output ended inside a conflict.");
        if (common.Count > 0)
            regions.Add(new ConflictRegion(ConflictRegionKind.Common, common, common, common));
        return regions;
    }

    // The ending most lines use; "\n" when there is a tie or no line break at all.
    internal static string DetectLineEnding(ReadOnlySpan<byte> content)
    {
        int crlf = 0,
            lf = 0;
        for (var i = 0; i < content.Length; i++)
        {
            if (content[i] != (byte)'\n')
                continue;
            if (i > 0 && content[i - 1] == (byte)'\r')
                crlf++;
            else
                lf++;
        }
        return crlf > lf ? "\r\n" : "\n";
    }

    internal static IReadOnlyList<string> Lines(byte[]? content) =>
        content is null ? [] : SplitLines(TextDecoding.Decode(content));

    // Splits on '\n' and drops one trailing '\r' per line; a final line break does not start another line.
    internal static List<string> SplitLines(string text)
    {
        var lines = new List<string>(text.Split('\n'));
        if (lines[^1].Length == 0)
            lines.RemoveAt(lines.Count - 1);
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].EndsWith('\r'))
                lines[i] = lines[i][..^1];
        }
        return lines;
    }
}

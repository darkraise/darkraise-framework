using System.Globalization;
using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Git.Log;

namespace Darkraise.Git.Staging;

public enum ApplyMode
{
    Stage,
    Unstage,
    DiscardWorkTree,
}

public readonly record struct DiffLineRef(int Hunk, int Line);

// Builds a patch holding only the selected lines of a diff read with IgnoreWhitespace off (spec 6.1). Stage applies
// it forward to the index; Unstage and DiscardWorkTree apply it in reverse, to the index and to the work tree.
// Forward, an unselected deletion stays as context where it was and an unselected addition is dropped; in reverse
// the roles swap. So staging "-3 +three" of "-3 -4 +three +four" yields "4" then "three".
// Hunk headers are recounted and "\ No newline at end of file" markers kept, so git apply needs no fuzz.
public static class PartialPatchBuilder
{
    private const string GitlinkMode = "160000";
    private const string LfsPointerStart = "version https://git-lfs.github.com/spec/v1";

    private readonly record struct PatchLine(char Marker, string Text, bool NoNewline);

    // Binary, LFS pointer, submodule, mode-change, rename, copy and type-change diffs stage only as a whole file.
    public static bool CanPartiallyApply(FileDiff diff)
    {
        ArgumentNullException.ThrowIfNull(diff);
        if (diff.IsBinary || diff.IsTruncated || diff.Hunks.Count == 0)
            return false;
        if (diff.Kind is not (ChangeKind.Modified or ChangeKind.Added or ChangeKind.Deleted))
            return false;
        if (diff.OldMode == GitlinkMode || diff.NewMode == GitlinkMode)
            return false;
        if (diff.OldMode is not null && diff.NewMode is not null && diff.OldMode != diff.NewMode)
            return false;
        foreach (var hunk in diff.Hunks)
        {
            foreach (var line in hunk.Lines)
            {
                if (line.Text.StartsWith(LfsPointerStart, StringComparison.Ordinal))
                    return false;
            }
        }
        return true;
    }

    public static byte[] BuildHunk(FileDiff diff, int hunkIndex, ApplyMode mode)
    {
        ArgumentNullException.ThrowIfNull(diff);
        ArgumentOutOfRangeException.ThrowIfNegative(hunkIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(hunkIndex, diff.Hunks.Count);

        var selected = new HashSet<DiffLineRef>();
        var lines = diff.Hunks[hunkIndex].Lines;
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Kind is DiffLineKind.Added or DiffLineKind.Deleted)
                selected.Add(new DiffLineRef(hunkIndex, i));
        }
        return Build(diff, selected, mode);
    }

    // Returns an empty array when the selection changes nothing.
    public static byte[] Build(FileDiff diff, IReadOnlySet<DiffLineRef> selected, ApplyMode mode)
    {
        ArgumentNullException.ThrowIfNull(diff);
        ArgumentNullException.ThrowIfNull(selected);
        if (!CanPartiallyApply(diff))
            throw new ArgumentException("This change can only be staged, unstaged or discarded as a whole file.", nameof(diff));

        var reverse = mode != ApplyMode.Stage;
        var wholeFile = true;
        var delta = 0;
        var body = new StringBuilder();
        for (var h = 0; h < diff.Hunks.Count; h++)
        {
            var hunk = diff.Hunks[h];
            var lines = reverse ? Reverse(hunk, h, selected, ref wholeFile) : Forward(hunk, h, selected, ref wholeFile);
            if (!lines.Exists(line => line.Marker != ' '))
                continue;

            var oldCount = lines.Count(line => line.Marker != '+');
            var newCount = lines.Count(line => line.Marker != '-');
            int oldStart,
                newStart;
            // A side with no lines names the line before the change, so convert to "first line" and back.
            if (reverse)
            {
                newStart = hunk.NewStart;
                var oldFirst = (hunk.NewCount == 0 ? hunk.NewStart + 1 : hunk.NewStart) - delta;
                oldStart = oldCount == 0 ? oldFirst - 1 : oldFirst;
            }
            else
            {
                oldStart = hunk.OldStart;
                var newFirst = (hunk.OldCount == 0 ? hunk.OldStart + 1 : hunk.OldStart) + delta;
                newStart = newCount == 0 ? newFirst - 1 : newFirst;
            }
            delta += newCount - oldCount;

            body.Append(CultureInfo.InvariantCulture, $"@@ -{oldStart},{oldCount} +{newStart},{newCount} @@\n");
            foreach (var line in lines)
            {
                body.Append(line.Marker).Append(line.Text).Append('\n');
                if (line.NoNewline)
                    body.Append("\\ No newline at end of file\n");
            }
        }

        if (body.Length == 0)
            return [];
        return Encoding.UTF8.GetBytes(Header(diff, reverse, wholeFile) + body);
    }

    private static List<PatchLine> Forward(DiffHunk hunk, int hunkIndex, IReadOnlySet<DiffLineRef> selected, ref bool wholeFile)
    {
        var output = new List<PatchLine>(hunk.Lines.Count);
        for (var i = 0; i < hunk.Lines.Count; i++)
        {
            var line = hunk.Lines[i];
            var noNewline = EndsWithoutNewline(hunk, i);
            var isSelected = selected.Contains(new DiffLineRef(hunkIndex, i));
            switch (line.Kind)
            {
                case DiffLineKind.Context:
                    output.Add(new PatchLine(' ', line.Text, noNewline));
                    break;
                case DiffLineKind.Added when isSelected:
                    output.Add(new PatchLine('+', line.Text, noNewline));
                    break;
                case DiffLineKind.Deleted when isSelected:
                    output.Add(new PatchLine('-', line.Text, noNewline));
                    break;
                case DiffLineKind.Added:
                    wholeFile = false;
                    break;
                case DiffLineKind.Deleted:
                    wholeFile = false;
                    output.Add(new PatchLine(' ', line.Text, noNewline));
                    break;
            }
        }

        // The old file's last line had no newline; if kept lines now follow it, the new side must give it one.
        for (var j = 0; j < output.Count; j++)
        {
            if (output[j] is { Marker: ' ', NoNewline: true } last && output.Skip(j + 1).Any(line => line.Marker == '+'))
            {
                output[j] = last with { Marker = '-' };
                output.Insert(j + 1, new PatchLine('+', last.Text, false));
                break;
            }
        }
        return output;
    }

    private static List<PatchLine> Reverse(DiffHunk hunk, int hunkIndex, IReadOnlySet<DiffLineRef> selected, ref bool wholeFile)
    {
        var output = new List<PatchLine>(hunk.Lines.Count);
        for (var i = 0; i < hunk.Lines.Count; i++)
        {
            var line = hunk.Lines[i];
            var noNewline = EndsWithoutNewline(hunk, i);
            var isSelected = selected.Contains(new DiffLineRef(hunkIndex, i));
            switch (line.Kind)
            {
                case DiffLineKind.Context:
                    output.Add(new PatchLine(' ', line.Text, noNewline));
                    break;
                case DiffLineKind.Added when isSelected:
                    output.Add(new PatchLine('+', line.Text, noNewline));
                    break;
                case DiffLineKind.Deleted when isSelected:
                    output.Add(new PatchLine('-', line.Text, noNewline));
                    break;
                case DiffLineKind.Added:
                    wholeFile = false;
                    output.Add(new PatchLine(' ', line.Text, noNewline));
                    break;
                case DiffLineKind.Deleted:
                    wholeFile = false;
                    break;
            }
        }

        // A restored line that had no newline gets one when kept lines now follow it on the old side.
        for (var j = 0; j < output.Count; j++)
        {
            if (output[j] is { Marker: '-', NoNewline: true } restored && output.Skip(j + 1).Any(line => line.Marker == ' '))
                output[j] = restored with { NoNewline = false };
        }
        return output;
    }

    private static bool EndsWithoutNewline(DiffHunk hunk, int index) =>
        index + 1 < hunk.Lines.Count && hunk.Lines[index + 1].Kind == DiffLineKind.NoNewlineMarker;

    // A partial selection of an added or deleted file is written as a modification, so it neither creates nor
    // deletes the file; the reverse of a deletion recreates the file from the selected lines.
    private static string Header(FileDiff diff, bool reverse, bool wholeFile)
    {
        var path = diff.NewPath ?? diff.OldPath!;
        var header = new StringBuilder();
        header.Append("diff --git ").Append(Quote("a/" + path)).Append(' ').Append(Quote("b/" + path)).Append('\n');
        if (diff.Kind == ChangeKind.Added && (!reverse || wholeFile))
        {
            header.Append("new file mode ").Append(diff.NewMode ?? "100644").Append('\n');
            header.Append("--- /dev/null\n");
            header.Append("+++ ").Append(PatchName("b/" + path)).Append('\n');
        }
        else if (diff.Kind == ChangeKind.Deleted && (reverse || wholeFile))
        {
            header.Append("deleted file mode ").Append(diff.OldMode ?? "100644").Append('\n');
            header.Append("--- ").Append(PatchName("a/" + path)).Append('\n');
            header.Append("+++ /dev/null\n");
        }
        else
        {
            header.Append("--- ").Append(PatchName("a/" + path)).Append('\n');
            header.Append("+++ ").Append(PatchName("b/" + path)).Append('\n');
        }
        return header.ToString();
    }

    // git appends a tab to a ---/+++ name that holds a space, so the name's end is unambiguous.
    private static string PatchName(string name)
    {
        var quoted = Quote(name);
        return quoted[0] != '"' && quoted.Contains(' ') ? quoted + "\t" : quoted;
    }

    // C-style quoting, as git writes names holding '"', '\' or control characters (core.quotepath=off keeps
    // other non-ASCII characters raw).
    private static string Quote(string name)
    {
        if (!name.Any(c => c is '"' or '\\' or < ' ' or '\x7f'))
            return name;

        var quoted = new StringBuilder("\"");
        foreach (var c in name)
        {
            quoted.Append(
                c switch
                {
                    '"' => "\\\"",
                    '\\' => "\\\\",
                    '\a' => "\\a",
                    '\b' => "\\b",
                    '\t' => "\\t",
                    '\n' => "\\n",
                    '\v' => "\\v",
                    '\f' => "\\f",
                    '\r' => "\\r",
                    < ' ' or '\x7f' => "\\" + Convert.ToString(c, 8).PadLeft(3, '0'),
                    _ => c.ToString(),
                }
            );
        }
        return quoted.Append('"').ToString();
    }
}

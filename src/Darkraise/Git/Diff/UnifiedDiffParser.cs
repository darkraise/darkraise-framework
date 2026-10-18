using System.Globalization;
using System.Text;
using System.Text.Unicode;
using Darkraise.Git.Log;

namespace Darkraise.Git.Diff;

// Parses git's patch output ("diff --git" sections). Paths come from the rename/copy lines, then the ---/+++
// lines, then the "diff --git" header, so mode-only, binary and empty-file sections still get their names.
public static class UnifiedDiffParser
{
    public static IReadOnlyList<FileDiff> Parse(ReadOnlySpan<byte> output, DiffOptions options) =>
        Parse(output, options, TextDecoding.DefaultFallbackCodePage);

    internal static IReadOnlyList<FileDiff> Parse(ReadOnlySpan<byte> output, DiffOptions options, int fallbackCodePage)
    {
        ArgumentNullException.ThrowIfNull(options);

        var files = new List<(FileDiff Diff, int Lines, long Bytes)>();
        FileSection? file = null;
        HunkSection? hunk = null;
        var position = 0;
        while (position < output.Length)
        {
            var start = position;
            var newline = output[start..].IndexOf((byte)'\n');
            var length = newline < 0 ? output.Length - start : newline;
            position = newline < 0 ? output.Length : start + length + 1;
            var line = output.Slice(start, length);

            if (line.StartsWith("diff --git "u8))
            {
                if (file is not null)
                    files.Add((file.Build(output, options, fallbackCodePage), file.LineCount, file.Bytes));
                file = new FileSection(line["diff --git "u8.Length..]);
                hunk = null;
                file.Bytes += position - start;
                continue;
            }
            if (file is null)
                continue;

            file.Bytes += position - start;
            if (hunk is not null && hunk.TryAdd(file, line, start, options))
                continue;
            hunk = null;

            if (line.StartsWith("@@ "u8) && HunkSection.TryParse(line, start, out var parsed))
            {
                hunk = parsed;
                file.Hunks.Add(parsed);
                continue;
            }
            file.ReadHeaderLine(line);
        }

        if (file is not null)
            files.Add((file.Build(output, options, fallbackCodePage), file.LineCount, file.Bytes));
        return MergeTypeChanges(files, options);
    }

    // git shows a type change (file to symlink, file to submodule) as a deletion followed by an addition.
    // The limits apply to the merged entry as a whole.
    private static List<FileDiff> MergeTypeChanges(List<(FileDiff Diff, int Lines, long Bytes)> files, DiffOptions options)
    {
        var merged = new List<FileDiff>(files.Count);
        for (var i = 0; i < files.Count; i++)
        {
            var current = files[i];
            if (
                i + 1 < files.Count
                && current.Diff.Kind == ChangeKind.Deleted
                && files[i + 1] is { Diff.Kind: ChangeKind.Added } next
                && current.Diff.OldPath is not null
                && current.Diff.OldPath == next.Diff.NewPath
            )
            {
                var truncated =
                    current.Diff.IsTruncated
                    || next.Diff.IsTruncated
                    || current.Lines + next.Lines > options.MaxLines
                    || current.Bytes + next.Bytes > options.MaxBytes;
                merged.Add(
                    new FileDiff(
                        current.Diff.OldPath,
                        next.Diff.NewPath,
                        ChangeKind.TypeChanged,
                        current.Diff.IsBinary || next.Diff.IsBinary,
                        current.Diff.OldMode,
                        next.Diff.NewMode,
                        null,
                        truncated ? [] : [.. current.Diff.Hunks, .. next.Diff.Hunks],
                        truncated
                    )
                );
                i++;
                continue;
            }
            merged.Add(current.Diff);
        }
        return merged;
    }

    private readonly record struct RawLine(DiffLineKind Kind, int? OldLine, int? NewLine, int Start, int Length);

    private sealed class HunkSection
    {
        private int _nextOld;
        private int _nextNew;
        private int _remainingOld;
        private int _remainingNew;

        private HunkSection(int oldStart, int oldCount, int newStart, int newCount, int headerStart, int headerLength)
        {
            OldStart = oldStart;
            OldCount = oldCount;
            NewStart = newStart;
            NewCount = newCount;
            HeaderStart = headerStart;
            HeaderLength = headerLength;
            _nextOld = oldStart;
            _nextNew = newStart;
            _remainingOld = oldCount;
            _remainingNew = newCount;
        }

        public int OldStart { get; }

        public int OldCount { get; }

        public int NewStart { get; }

        public int NewCount { get; }

        public int HeaderStart { get; }

        public int HeaderLength { get; }

        public List<RawLine> Lines { get; } = [];

        // "@@ -a[,b] +c[,d] @@[ context]"; an omitted count means 1.
        public static bool TryParse(ReadOnlySpan<byte> line, int start, out HunkSection hunk)
        {
            hunk = null!;
            var rest = line[3..];
            if (rest.IsEmpty || rest[0] != (byte)'-')
                return false;
            rest = rest[1..];
            if (!TryRange(ref rest, out var oldStart, out var oldCount) || !rest.StartsWith(" +"u8))
                return false;
            rest = rest[2..];
            if (!TryRange(ref rest, out var newStart, out var newCount) || !rest.StartsWith(" @@"u8))
                return false;
            hunk = new HunkSection(oldStart, oldCount, newStart, newCount, start, line.Length);
            return true;
        }

        private static bool TryRange(ref ReadOnlySpan<byte> text, out int first, out int count)
        {
            count = 1;
            if (!TryNumber(ref text, out first))
                return false;
            if (text.IsEmpty || text[0] != (byte)',')
                return true;
            text = text[1..];
            return TryNumber(ref text, out count);
        }

        private static bool TryNumber(ref ReadOnlySpan<byte> text, out int value)
        {
            var digits = 0;
            while (digits < text.Length && text[digits] is >= (byte)'0' and <= (byte)'9')
                digits++;
            var parsed = int.TryParse(text[..digits], NumberStyles.None, CultureInfo.InvariantCulture, out value);
            text = text[digits..];
            return digits > 0 && parsed;
        }

        // A body line belongs to the hunk while its counts are not used up; the no-newline marker may follow the last.
        public bool TryAdd(FileSection file, ReadOnlySpan<byte> line, int start, DiffOptions options)
        {
            RawLine raw;
            if (!line.IsEmpty && line[0] == (byte)'\\')
            {
                var textStart = Math.Min(2, line.Length);
                raw = new RawLine(DiffLineKind.NoNewlineMarker, null, null, start + textStart, line.Length - textStart);
            }
            else
            {
                if (_remainingOld <= 0 && _remainingNew <= 0)
                    return false;

                // An empty line is a blank context line whose leading space was stripped.
                var marker = line.IsEmpty ? (byte)' ' : line[0];
                var textStart = line.IsEmpty ? start : start + 1;
                var textLength = Math.Max(0, line.Length - 1);
                switch (marker)
                {
                    case (byte)' ':
                        raw = new RawLine(DiffLineKind.Context, _nextOld++, _nextNew++, textStart, textLength);
                        _remainingOld--;
                        _remainingNew--;
                        break;
                    case (byte)'+':
                        raw = new RawLine(DiffLineKind.Added, null, _nextNew++, textStart, textLength);
                        _remainingNew--;
                        break;
                    case (byte)'-':
                        raw = new RawLine(DiffLineKind.Deleted, _nextOld++, null, textStart, textLength);
                        _remainingOld--;
                        break;
                    default:
                        return false;
                }
            }

            file.LineCount++;
            if (file.LineCount > options.MaxLines || file.Bytes > options.MaxBytes)
                file.IsTruncated = true;
            if (!file.IsTruncated)
                Lines.Add(raw);
            return true;
        }
    }

    private sealed class FileSection(ReadOnlySpan<byte> headerNames)
    {
        private readonly (string? Old, string? New) _headerNames = ParseHeaderNames(headerNames);
        private ChangeKind? _kind;
        private bool _isBinary;
        private string? _oldMode;
        private string? _newMode;
        private string? _indexMode;
        private int? _similarity;
        private string? _renameFrom;
        private string? _renameTo;
        private string? _minusPath;
        private string? _plusPath;

        public List<HunkSection> Hunks { get; } = [];

        public long Bytes { get; set; }

        public int LineCount { get; set; }

        public bool IsTruncated { get; set; }

        public void ReadHeaderLine(ReadOnlySpan<byte> line)
        {
            if (line.StartsWith("old mode "u8))
                _oldMode = Text(line["old mode "u8.Length..]);
            else if (line.StartsWith("new mode "u8))
                _newMode = Text(line["new mode "u8.Length..]);
            else if (line.StartsWith("deleted file mode "u8))
            {
                _kind = ChangeKind.Deleted;
                _oldMode = Text(line["deleted file mode "u8.Length..]);
            }
            else if (line.StartsWith("new file mode "u8))
            {
                _kind = ChangeKind.Added;
                _newMode = Text(line["new file mode "u8.Length..]);
            }
            else if (line.StartsWith("similarity index "u8))
                _similarity = Percent(line["similarity index "u8.Length..]);
            else if (line.StartsWith("rename from "u8))
            {
                _kind = ChangeKind.Renamed;
                _renameFrom = GitQuotedPath.Read(line["rename from "u8.Length..]);
            }
            else if (line.StartsWith("rename to "u8))
                _renameTo = GitQuotedPath.Read(line["rename to "u8.Length..]);
            else if (line.StartsWith("copy from "u8))
            {
                _kind = ChangeKind.Copied;
                _renameFrom = GitQuotedPath.Read(line["copy from "u8.Length..]);
            }
            else if (line.StartsWith("copy to "u8))
                _renameTo = GitQuotedPath.Read(line["copy to "u8.Length..]);
            else if (line.StartsWith("index "u8))
            {
                var space = line["index "u8.Length..].IndexOf((byte)' ');
                if (space >= 0)
                    _indexMode = Text(line[("index "u8.Length + space + 1)..]);
            }
            else if (line.StartsWith("--- "u8))
                _minusPath = PatchPath(line[4..]);
            else if (line.StartsWith("+++ "u8))
                _plusPath = PatchPath(line[4..]);
            else if (line.StartsWith("Binary files "u8) || line.StartsWith("GIT binary patch"u8))
                _isBinary = true;
        }

        public FileDiff Build(ReadOnlySpan<byte> output, DiffOptions options, int fallbackCodePage)
        {
            var kind = _kind ?? ChangeKind.Modified;
            var oldPath = kind == ChangeKind.Added ? null : _renameFrom ?? _minusPath ?? _headerNames.Old;
            var newPath = kind == ChangeKind.Deleted ? null : _renameTo ?? _plusPath ?? _headerNames.New;
            var oldMode = kind == ChangeKind.Added ? null : _oldMode ?? _indexMode;
            var newMode = kind == ChangeKind.Deleted ? null : _newMode ?? _indexMode;
            if (Bytes > options.MaxBytes)
                IsTruncated = true;

            IReadOnlyList<DiffHunk> hunks = IsTruncated ? [] : BuildHunks(output, fallbackCodePage);
            return new FileDiff(oldPath, newPath, kind, _isBinary, oldMode, newMode, _similarity, hunks, IsTruncated);
        }

        // One encoding per file: UTF-8 when every line is valid UTF-8, else the fallback code page.
        private List<DiffHunk> BuildHunks(ReadOnlySpan<byte> output, int fallbackCodePage)
        {
            var isUtf8 = true;
            foreach (var hunk in Hunks)
            {
                isUtf8 &= Utf8.IsValid(output.Slice(hunk.HeaderStart, hunk.HeaderLength));
                foreach (var line in hunk.Lines)
                    isUtf8 &= Utf8.IsValid(output.Slice(line.Start, line.Length));
            }
            var encoding = isUtf8 ? Encoding.UTF8 : TextDecoding.Fallback(fallbackCodePage);

            var hunks = new List<DiffHunk>(Hunks.Count);
            foreach (var hunk in Hunks)
            {
                var lines = new DiffLine[hunk.Lines.Count];
                for (var i = 0; i < lines.Length; i++)
                {
                    var raw = hunk.Lines[i];
                    lines[i] = new DiffLine(
                        raw.Kind,
                        raw.OldLine,
                        raw.NewLine,
                        encoding.GetString(output.Slice(raw.Start, raw.Length))
                    );
                }
                var header = encoding.GetString(output.Slice(hunk.HeaderStart, hunk.HeaderLength));
                hunks.Add(new DiffHunk(hunk.OldStart, hunk.OldCount, hunk.NewStart, hunk.NewCount, header, lines));
            }
            return hunks;
        }

        private static string Text(ReadOnlySpan<byte> value) => Encoding.UTF8.GetString(value).Trim();

        private static int? Percent(ReadOnlySpan<byte> value)
        {
            var end = value.IndexOf((byte)'%');
            return int.TryParse(end < 0 ? value : value[..end], NumberStyles.None, CultureInfo.InvariantCulture, out var percent)
                ? percent
                : null;
        }

        // "--- a/name" or "+++ b/name"; git appends a tab when the name holds a space, and /dev/null means no file.
        private static string? PatchPath(ReadOnlySpan<byte> value)
        {
            if (value.EndsWith("\t"u8))
                value = value[..^1];
            if (value.SequenceEqual("/dev/null"u8))
                return null;
            return StripPrefix(GitQuotedPath.Read(value));
        }

        private static (string? Old, string? New) ParseHeaderNames(ReadOnlySpan<byte> text)
        {
            if (text.IsEmpty)
                return (null, null);

            if (text[0] == (byte)'"')
            {
                if (!GitQuotedPath.TryUnquote(text, out var quotedOld, out var used))
                    return (null, null);
                var rest = text[used..];
                return rest.Length > 1 && rest[0] == (byte)' '
                    ? (StripPrefix(quotedOld), StripPrefix(GitQuotedPath.Read(rest[1..])))
                    : (StripPrefix(quotedOld), null);
            }

            // A quoted new name never contains an unescaped '"', so the last ' "' opens it.
            if (text[^1] == (byte)'"')
            {
                var open = text.LastIndexOf(" \""u8);
                if (open > 0 && GitQuotedPath.TryUnquote(text[(open + 1)..], out var quotedNew, out var used))
                {
                    if (used == text.Length - open - 1)
                        return (StripPrefix(Encoding.UTF8.GetString(text[..open])), StripPrefix(quotedNew));
                }
            }

            // Unquoted "a/X b/X" names the same X twice, so the separating space sits exactly in the middle.
            if (text.Length % 2 == 1)
            {
                var half = text.Length / 2;
                if (
                    text[half] == (byte)' '
                    && text.StartsWith("a/"u8)
                    && text[(half + 1)..].StartsWith("b/"u8)
                    && text[2..half].SequenceEqual(text[(half + 3)..])
                )
                {
                    var name = Encoding.UTF8.GetString(text[2..half]);
                    return (name, name);
                }
            }

            var separator = text.IndexOf(" b/"u8);
            return separator < 0
                ? (null, null)
                : (StripPrefix(Encoding.UTF8.GetString(text[..separator])), Encoding.UTF8.GetString(text[(separator + 3)..]));
        }

        private static string StripPrefix(string path) =>
            path.StartsWith("a/", StringComparison.Ordinal) || path.StartsWith("b/", StringComparison.Ordinal) ? path[2..] : path;
    }
}

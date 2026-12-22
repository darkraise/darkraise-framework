using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Unicode;
using Darkraise.Git.Log;

namespace Darkraise.Git.Diff;

// Reads git's patch output as it arrives, in pieces of any size. A section keeps only its own hunk text and lets it go
// once the section passes MaxLines or MaxBytes, so memory stays near the limits whatever the patch's size. With
// stopAtLimit the whole output counts as one file (a single-file read, whose type change comes as two sections):
// Write returns false once the output passes the limits, and the caller stops git. With a page tally Write returns false
// once the page is full, and Complete returns the files the page keeps.
internal sealed class UnifiedDiffReader
{
    private readonly DiffOptions _options;
    private readonly bool _stopAtLimit;
    private readonly int _fallbackCodePage;
    private readonly DiffPageTally? _tally;
    private readonly List<(FileDiff Diff, int Lines, long Bytes)> _files = [];

    // Page mode: a finished deletion whose add half is the section being read, so the two are kept or dropped together.
    private (FileDiff Diff, int Lines, long Bytes)? _deleteHalf;
    private readonly ArrayBufferWriter<byte> _line = new();
    private long _lineLength;
    private FileSection? _file;
    private HunkSection? _hunk;
    private long _finishedLines;
    private long _finishedBytes;

    internal UnifiedDiffReader(DiffOptions options, bool stopAtLimit, int fallbackCodePage)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _stopAtLimit = stopAtLimit;
        _fallbackCodePage = fallbackCodePage;
    }

    internal UnifiedDiffReader(DiffOptions options, DiffPageTally tally, int fallbackCodePage)
        : this(options, stopAtLimit: false, fallbackCodePage)
    {
        ArgumentNullException.ThrowIfNull(tally);
        _tally = tally;
    }

    internal bool IsStopped { get; private set; }

    internal bool PageStopped => _tally is not null && IsStopped;

    internal long KeptBytesForTest => _line.WrittenCount + (long)(_file?.KeptBytes ?? 0);

    internal bool Write(ReadOnlySpan<byte> chunk)
    {
        if (IsStopped)
            return false;
        if (_tally is not null)
        {
            ReadPage(_tally, chunk);
            return !IsStopped;
        }

        Read(chunk);
        if (_stopAtLimit && _file is not null && IsOverLimit(_file))
        {
            IsStopped = true;
            _file.Truncate();
        }
        return !IsStopped;
    }

    private void Read(ReadOnlySpan<byte> chunk)
    {
        while (!chunk.IsEmpty)
        {
            var newline = chunk.IndexOf((byte)'\n');
            if (newline < 0)
            {
                Append(chunk);
                break;
            }
            Append(chunk[..newline]);
            ReadLine(_line.WrittenSpan, _lineLength + 1);
            _line.ResetWrittenCount();
            _lineLength = 0;
            chunk = chunk[(newline + 1)..];
        }
    }

    // Reads at most one line at a time, and ends a piece at the byte that passes the scan limit, so where the page stops
    // does not follow the size of the chunks git's output came in.
    private void ReadPage(DiffPageTally tally, ReadOnlySpan<byte> chunk)
    {
        while (!chunk.IsEmpty && !IsStopped)
        {
            var newline = chunk.IndexOf((byte)'\n');
            var length = newline < 0 ? chunk.Length : newline + 1;
            var beforeLimit = tally.ScanLimit - tally.ScannedBytes;
            if (beforeLimit >= 0 && beforeLimit < length)
                length = (int)beforeLimit + 1;
            tally.ScannedBytes += length;
            Read(chunk[..length]);
            StopFullPage(tally);
            chunk = chunk[length..];
        }
        tally.ScannedBytes += chunk.Length;
    }

    private void StopFullPage(DiffPageTally tally)
    {
        if (_file is null)
            return;

        if (tally.FilesKept > 0)
        {
            // Only a body line surely belongs to this section; another may be the next one's header.
            var partial = _hunk is not null && _line.WrittenCount > 0 && _hunk.Accepts(_line.WrittenSpan[0]) ? _lineLength : 0;
            var lines = (_deleteHalf?.Lines ?? 0) + (long)_file.LineCount;
            var bytes = (_deleteHalf?.Bytes ?? 0) + _file.Bytes + partial;
            if (
                !IsTruncated(_file.IsTruncated || _deleteHalf is { Diff.IsTruncated: true }, lines, bytes)
                && !tally.HasRoomFor(lines, bytes)
            )
            {
                StopPage();
                return;
            }
        }

        if (tally.ScannedBytes <= tally.ScanLimit)
            return;
        // A deletion may be half of a type change until the next section shows it is not. A type change is kept only when
        // the page would otherwise be empty.
        var settled = _file.IsTruncated && !_file.IsDeletion;
        if (tally.FilesKept == 0 && !settled)
            return;
        if (settled && (_deleteHalf is null || tally.FilesKept == 0))
            FinishFile();
        StopPage();
    }

    private void StopPage()
    {
        IsStopped = true;
        _file = null;
        _hunk = null;
        _deleteHalf = null;
    }

    // The limits for one file hold for a type change's two halves together, as MergeTypeChanges applies them.
    private bool IsTruncated(bool truncated, long lines, long bytes) =>
        truncated || lines > _options.MaxLines || bytes > _options.MaxBytes;

    internal IReadOnlyList<FileDiff> Complete()
    {
        // The last line had no newline; a stopped read drops it with the rest of its truncated section.
        if (!IsStopped && _lineLength > 0)
        {
            ReadLine(_line.WrittenSpan, _lineLength);
            _line.ResetWrittenCount();
            _lineLength = 0;
            if (_tally is not null)
                StopFullPage(_tally);
        }
        _line.ResetWrittenCount();
        _lineLength = 0;
        FinishFile();
        KeepDeleteHalf();
        return MergeTypeChanges(_files, _options);
    }

    private bool IsOverLimit(FileSection file) =>
        _finishedLines + file.LineCount > _options.MaxLines || _finishedBytes + file.Bytes + _lineLength > _options.MaxBytes;

    private void Append(ReadOnlySpan<byte> part)
    {
        if (part.IsEmpty)
            return;
        _lineLength += part.Length;
        if (_line.WrittenCount == 0)
        {
            _line.Write(part[..1]);
            part = part[1..];
        }

        // A body line counts against its section as it arrives, so one long line cannot outgrow the limits, and a
        // section already past them keeps only the line's marker.
        if (_file is not null && _hunk is not null && _hunk.Accepts(_line.WrittenSpan[0]))
        {
            if (_file.Bytes + _lineLength > _options.MaxBytes)
                _file.Truncate();
            if (_file.IsTruncated)
                return;
        }
        _line.Write(part);
    }

    private void ReadLine(ReadOnlySpan<byte> line, long length)
    {
        if (line.StartsWith("diff --git "u8))
        {
            FinishFile();
            _file = new FileSection(line["diff --git "u8.Length..]);
            if (_deleteHalf is { } half && half.Diff.OldPath != _file.HeaderNewPath)
                KeepDeleteHalf();
            _file.Bytes += length;
            _file.CheckLimits(_options);
            return;
        }
        if (_file is null)
            return;

        _file.Bytes += length;
        _file.CheckLimits(_options);
        if (_hunk is not null && _hunk.TryAdd(_file, line, _options))
            return;
        _hunk = null;

        if (line.StartsWith("@@ "u8) && HunkSection.TryParse(line, out var parsed))
        {
            _hunk = parsed;
            _file.AddHunk(parsed, line);
            return;
        }
        _file.ReadHeaderLine(line);
    }

    private void FinishFile()
    {
        if (_file is null)
            return;
        var finished = (Diff: _file.Build(_fallbackCodePage), Lines: _file.LineCount, _file.Bytes);
        _finishedLines += _file.LineCount;
        _finishedBytes += _file.Bytes;
        _file = null;
        _hunk = null;

        if (_tally is null)
            _files.Add(finished);
        else if (_deleteHalf is { } half)
        {
            _deleteHalf = null;
            Keep(
                _tally,
                half.Diff.IsTruncated || finished.Diff.IsTruncated,
                half.Lines + finished.Lines,
                half.Bytes + finished.Bytes
            );
            _files.Add(half);
            _files.Add(finished);
        }
        else if (finished.Diff.Kind == ChangeKind.Deleted)
            _deleteHalf = finished;
        else
        {
            Keep(_tally, finished.Diff.IsTruncated, finished.Lines, finished.Bytes);
            _files.Add(finished);
        }
    }

    // The section after the deletion is not its add half, or there is none: the deletion is a file of its own.
    private void KeepDeleteHalf()
    {
        if (_tally is null || _deleteHalf is not { } half)
            return;
        _deleteHalf = null;
        Keep(_tally, half.Diff.IsTruncated, half.Lines, half.Bytes);
        _files.Add(half);
    }

    private void Keep(DiffPageTally tally, bool truncated, long lines, long bytes)
    {
        if (IsTruncated(truncated, lines, bytes))
            tally.Keep(0, 0);
        else
            tally.Keep(lines, bytes);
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

        private HunkSection(int oldStart, int oldCount, int newStart, int newCount)
        {
            OldStart = oldStart;
            OldCount = oldCount;
            NewStart = newStart;
            NewCount = newCount;
            _nextOld = oldStart;
            _nextNew = newStart;
            _remainingOld = oldCount;
            _remainingNew = newCount;
        }

        public int OldStart { get; }

        public int OldCount { get; }

        public int NewStart { get; }

        public int NewCount { get; }

        public int HeaderStart { get; set; }

        public int HeaderLength { get; set; }

        public List<RawLine> Lines { get; } = [];

        // "@@ -a[,b] +c[,d] @@[ context]"; an omitted count means 1.
        public static bool TryParse(ReadOnlySpan<byte> line, out HunkSection hunk)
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
            hunk = new HunkSection(oldStart, oldCount, newStart, newCount);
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

        // Whether a line starting with this marker is a body line TryAdd takes, so its text can be dropped unread.
        public bool Accepts(byte marker) =>
            (_remainingOld > 0 || _remainingNew > 0) && marker is (byte)' ' or (byte)'+' or (byte)'-';

        // A body line belongs to the hunk while its counts are not used up; the no-newline marker may follow the last.
        public bool TryAdd(FileSection file, ReadOnlySpan<byte> line, DiffOptions options)
        {
            DiffLineKind kind;
            int? oldLine = null;
            int? newLine = null;
            ReadOnlySpan<byte> text;
            if (!line.IsEmpty && line[0] == (byte)'\\')
            {
                kind = DiffLineKind.NoNewlineMarker;
                text = line[Math.Min(2, line.Length)..];
            }
            else
            {
                if (_remainingOld <= 0 && _remainingNew <= 0)
                    return false;

                // An empty line is a blank context line whose leading space was stripped.
                var marker = line.IsEmpty ? (byte)' ' : line[0];
                text = line.IsEmpty ? line : line[1..];
                switch (marker)
                {
                    case (byte)' ':
                        kind = DiffLineKind.Context;
                        oldLine = _nextOld++;
                        newLine = _nextNew++;
                        _remainingOld--;
                        _remainingNew--;
                        break;
                    case (byte)'+':
                        kind = DiffLineKind.Added;
                        newLine = _nextNew++;
                        _remainingNew--;
                        break;
                    case (byte)'-':
                        kind = DiffLineKind.Deleted;
                        oldLine = _nextOld++;
                        _remainingOld--;
                        break;
                    default:
                        return false;
                }
            }

            // The marker only describes the line before it, so it is not counted as a line of its own.
            if (kind != DiffLineKind.NoNewlineMarker)
            {
                file.LineCount++;
                file.CheckLimits(options);
            }
            if (!file.IsTruncated)
                Lines.Add(new RawLine(kind, oldLine, newLine, file.Keep(text), text.Length));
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
        private ArrayBufferWriter<byte>? _text = new();
        private bool _isUtf8 = true;

        public string? HeaderNewPath => _headerNames.New;

        public bool IsDeletion => _kind == ChangeKind.Deleted;

        public List<HunkSection> Hunks { get; } = [];

        public long Bytes { get; set; }

        public int LineCount { get; set; }

        public bool IsTruncated { get; private set; }

        public int KeptBytes => _text?.WrittenCount ?? 0;

        public void CheckLimits(DiffOptions options)
        {
            if (!IsTruncated && (LineCount > options.MaxLines || Bytes > options.MaxBytes))
                Truncate();
        }

        // A section past its limits shows no hunks, so the text it kept is let go.
        public void Truncate()
        {
            IsTruncated = true;
            _text = null;
            Hunks.Clear();
        }

        public void AddHunk(HunkSection hunk, ReadOnlySpan<byte> header)
        {
            if (IsTruncated)
                return;
            hunk.HeaderStart = Keep(header);
            hunk.HeaderLength = header.Length;
            Hunks.Add(hunk);
        }

        // Keeps a hunk header or a line's text and returns where it starts; only called while not truncated.
        public int Keep(ReadOnlySpan<byte> text)
        {
            var start = _text!.WrittenCount;
            _isUtf8 &= Utf8.IsValid(text);
            _text.Write(text);
            return start;
        }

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

        public FileDiff Build(int fallbackCodePage)
        {
            var kind = _kind ?? ChangeKind.Modified;
            var oldPath = kind == ChangeKind.Added ? null : _renameFrom ?? _minusPath ?? _headerNames.Old;
            var newPath = kind == ChangeKind.Deleted ? null : _renameTo ?? _plusPath ?? _headerNames.New;
            var oldMode = kind == ChangeKind.Added ? null : _oldMode ?? _indexMode;
            var newMode = kind == ChangeKind.Deleted ? null : _newMode ?? _indexMode;
            IReadOnlyList<DiffHunk> hunks = IsTruncated ? [] : BuildHunks(_text!.WrittenSpan, fallbackCodePage);
            _text = null;
            return new FileDiff(oldPath, newPath, kind, _isBinary, oldMode, newMode, _similarity, hunks, IsTruncated);
        }

        // One encoding per file: UTF-8 when every line is valid UTF-8, else the fallback code page.
        private List<DiffHunk> BuildHunks(ReadOnlySpan<byte> text, int fallbackCodePage)
        {
            var encoding = _isUtf8 ? Encoding.UTF8 : TextDecoding.Fallback(fallbackCodePage);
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
                        encoding.GetString(text.Slice(raw.Start, raw.Length))
                    );
                }
                var header = encoding.GetString(text.Slice(hunk.HeaderStart, hunk.HeaderLength));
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

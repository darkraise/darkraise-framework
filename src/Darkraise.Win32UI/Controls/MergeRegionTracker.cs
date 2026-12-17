using Darkraise.Git.Conflicts;

namespace Darkraise.Win32UI.Controls;

// Follows each conflict of a merge result through free edits of the result text. The result starts as the common
// regions' lines with one marker line per unresolved conflict; every document change is fed to Apply or ApplyBatch, which
// moves, grows or shrinks the conflicts' line ranges and re-derives each touched conflict's choice from its text alone, so
// undo and redo need no special case.
internal sealed class MergeRegionTracker
{
    public const string Marker = "--- Merge Conflict ---";

    private readonly ConflictDocument _document;
    private readonly IReadOnlyList<int> _conflictRegions;
    private readonly List<string> _shadow = [];
    private readonly (int Start, int Count)[] _lines;
    private readonly ConflictChoice?[] _choices;
    private MergeResolution? _resolution;

    public MergeRegionTracker(ConflictDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        _document = document;
        _conflictRegions = new MergeResolution(document).ConflictRegions;
        _lines = new (int, int)[_conflictRegions.Count];
        _choices = new ConflictChoice?[_conflictRegions.Count];
        var conflict = 0;
        foreach (var region in document.Regions)
        {
            if (region.Kind == ConflictRegionKind.Common)
            {
                _shadow.AddRange(region.Ours);
                continue;
            }
            _lines[conflict++] = (_shadow.Count, 1);
            _shadow.Add(Marker);
        }
        Text = string.Join('\n', _shadow);
    }

    // The initial result text.
    public string Text { get; }

    public IReadOnlyList<ConflictChoice?> Choices => _choices;

    // Each conflict's lines in the result, by conflict ordinal.
    public IReadOnlyList<(int Start, int Count)> ConflictLines => _lines;

    // The lines a choice puts in the result: the marker while unresolved, else the side text the choice selects.
    public IReadOnlyList<string> LinesFor(int conflict, ConflictChoice? choice)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(conflict);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(conflict, _lines.Length);
        if (choice is null)
            return [Marker];
        if (choice == ConflictChoice.Custom)
            return _shadow.GetRange(_lines[conflict].Start, _lines[conflict].Count);
        if (_resolution is null)
        {
            _resolution = new MergeResolution(_document);
            ResolutionBuildsForTest++;
        }
        _resolution.Choose(_conflictRegions[conflict], choice.Value);
        return _resolution.ResolutionAt(_conflictRegions[conflict])!;
    }

    internal int ResolutionBuildsForTest { get; private set; }

    internal IReadOnlyList<string> ShadowForTest => _shadow;

    // The conflict whose lines hold the line, or -1.
    internal int ConflictAt(int line)
    {
        int low = 0;
        int high = _lines.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (_lines[middle].Start <= line)
                low = middle + 1;
            else
                high = middle;
        }
        // Of the conflicts starting on one line only the last can hold lines, so the one before the first later start is
        // the only candidate.
        return low > 0 && line < _lines[low - 1].Start + _lines[low - 1].Count ? low - 1 : -1;
    }

    // The choice the next derivation keeps while the conflict's lines still match it, so a tick can name a choice
    // whose lines equal another's (Ours where ours equals base).
    public void SetChoice(int conflict, ConflictChoice? choice)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(conflict);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(conflict, _lines.Length);
        _choices[conflict] = choice;
        _resolution = null;
    }

    // The conflict a host rewrites with the change it is about to make, or null. A rewrite replaces exactly that conflict's
    // lines, so the change goes to it alone: a change that narrows to an insertion on a line where an empty conflict
    // also starts cannot tell the two apart by its text. The host sets it for one edit and clears it after.
    public int? Rewriting
    {
        get => _rewriting;
        set
        {
            if (value is { } conflict)
            {
                ArgumentOutOfRangeException.ThrowIfNegative(conflict);
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(conflict, _lines.Length);
            }
            _rewriting = value;
        }
    }

    private int? _rewriting;

    public void Apply(TextChange change, Func<int, string> lineAt)
    {
        ArgumentNullException.ThrowIfNull(lineAt);
        if (change.IsReset)
            return;

        int start = Math.Clamp(change.StartLine, 0, _shadow.Count);
        var added = new string[Math.Max(0, change.NewLineCount)];
        for (var i = 0; i < added.Length; i++)
            added[i] = lineAt(start + i);
        ApplyBatch([(change, added)]);
    }

    // Each change's lines are the ones the document held right after it: a later change of the list may have rewritten
    // them since. Changes ordered from the bottom up move the conflicts in one sweep.
    public void ApplyBatch(IReadOnlyList<(TextChange Change, IReadOnlyList<string> NewLines)> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var touched = new HashSet<int>();
        if (_rewriting is { } target)
        {
            Rewrite(target, changes);
            touched.Add(target);
        }
        else if (IsBottomUp(changes))
        {
            Sweep(changes, touched);
        }
        else
        {
            foreach (var change in changes)
            {
                if (!change.Change.IsReset)
                    Sweep([change], touched);
            }
        }

        foreach (var conflict in touched)
            _choices[conflict] = Derive(conflict);
    }

    private static bool IsBottomUp(IReadOnlyList<(TextChange Change, IReadOnlyList<string> NewLines)> changes)
    {
        for (var i = 0; i < changes.Count; i++)
        {
            var change = changes[i].Change;
            if (change.IsReset)
                return false;
            if (i == 0)
                continue;
            int below = changes[i - 1].Change.StartLine;
            if (change.StartLine >= below || change.StartLine + change.OldLineCount > below)
                return false;
        }
        return true;
    }

    // The target's lines grow or shrink by the changes' line delta; the conflicts after it move by it, those before it,
    // an empty one on the target's first line included, stay.
    private void Rewrite(int target, IReadOnlyList<(TextChange Change, IReadOnlyList<string> NewLines)> changes)
    {
        int delta = 0;
        foreach (var (change, added) in changes)
        {
            if (!change.IsReset)
                delta += EditShadow(change, added, out _, out _, out _, out _);
        }
        _lines[target].Count += delta;
        for (var c = target + 1; c < _lines.Length; c++)
            _lines[c].Start += delta;
    }

    // Writes one change into the shadow, keeping only the lines that differ, and returns its line delta.
    private int EditShadow(
        TextChange change,
        IReadOnlyList<string> added,
        out int start,
        out int oldCount,
        out int s,
        out int old
    )
    {
        start = Math.Clamp(change.StartLine, 0, _shadow.Count);
        oldCount = Math.Clamp(change.OldLineCount, 0, _shadow.Count - start);

        // The document reports whole lines, at least one old and one new; keep only the lines that differ, so a
        // pure insertion has no old lines and a pure deletion no new ones.
        int prefix = 0;
        while (prefix < oldCount && prefix < added.Count && _shadow[start + prefix] == added[prefix])
            prefix++;
        int suffix = 0;
        while (
            suffix < oldCount - prefix
            && suffix < added.Count - prefix
            && _shadow[start + oldCount - 1 - suffix] == added[added.Count - 1 - suffix]
        )
            suffix++;
        s = start + prefix;
        old = oldCount - prefix - suffix;
        int fresh = added.Count - prefix - suffix;
        if (old == 0 && fresh == 0)
            return 0;

        int kept = Math.Min(old, fresh);
        for (var i = 0; i < kept; i++)
            _shadow[s + i] = added[prefix + i];
        if (old > kept)
            _shadow.RemoveRange(s + kept, old - kept);
        else if (fresh > kept)
            _shadow.InsertRange(s + kept, [.. added.Skip(prefix + kept).Take(fresh - kept)]);
        _resolution = null;
        return fresh - old;
    }

    // Applies changes that run from the bottom up without overlap. A conflict below a change is out of reach of every
    // change after it, so it leaves the sweep there and takes the rest of the line shift at the end.
    private void Sweep(IReadOnlyList<(TextChange Change, IReadOnlyList<string> NewLines)> changes, HashSet<int> touched)
    {
        int reachable = _lines.Length; // conflicts from here on have left the sweep
        int shift = 0;
        var shiftWhenLeft = changes.Count > 1 ? new int[_lines.Length] : null;
        foreach (var (change, added) in changes)
        {
            int delta = EditShadow(change, added, out int start, out int oldCount, out int s, out int old);
            int fresh = old + delta;
            if (old == 0 && fresh == 0)
                continue;

            for (; reachable > 0 && _lines[reachable - 1].Start > start + oldCount; reachable--)
            {
                if (shiftWhenLeft is not null)
                    shiftWhenLeft[reachable - 1] = shift;
            }

            shift += delta;
            int first = reachable;
            // A replacement starting where an empty region and a non-empty one both start rewrites the non-empty one's
            // lines, so the empty one stays out of it. The sweep meets the non-empty one first: the empty ones precede it.
            bool filledStartsAtS = false;
            for (; first > 0 && _lines[first - 1].Start + _lines[first - 1].Count >= s; first--)
            {
                int c = first - 1;
                var (rs, rc) = _lines[c];
                int re = rs + rc;
                filledStartsAtS |= rc > 0 && rs == s;
                // An insertion at a region's edge belongs to it when the change as reported overlapped it: rewriting
                // [b1] as [b1, b2, b3] narrows to an insertion after b1, and Enter at the end of a region's last line
                // narrows to an insertion after it.
                bool reportedOverlap = rc > 0 && rs < start + oldCount && start < re;
                bool touches =
                    old > 0 ? rs < s + old && s < re || rc == 0 && rs >= s && rs <= s + old && !(rs == s && filledStartsAtS)
                    : rc == 0 ? rs == s
                    : rs < s && s < re || (s == re || s == rs) && reportedOverlap;
                if (touches)
                {
                    int newStart = Math.Min(rs, s);
                    int newEnd = re > s + old ? re + delta : s + fresh;
                    _lines[c] = (newStart, newEnd - newStart);
                    touched.Add(c);
                }
                else if (rs >= s + old)
                {
                    _lines[c] = (rs + delta, rc);
                }
            }

            // Regions never overlap: where an edit grew two of them over each other, the first keeps the shared lines.
            for (var c = first + 1; c < reachable; c++)
            {
                int previousEnd = _lines[c - 1].Start + _lines[c - 1].Count;
                if (_lines[c].Start < previousEnd)
                {
                    int end = Math.Max(previousEnd, _lines[c].Start + _lines[c].Count);
                    _lines[c] = (previousEnd, end - previousEnd);
                }
            }
        }

        for (var c = reachable; c < _lines.Length; c++)
            _lines[c].Start += shift - (shiftWhenLeft?[c] ?? 0);
    }

    // Unresolved while the lines are the marker; the current choice while they still match it; else the first offered
    // choice they match; else custom.
    private ConflictChoice? Derive(int conflict)
    {
        var lines = _shadow.GetRange(_lines[conflict].Start, _lines[conflict].Count);
        if (lines.Count == 1 && lines[0] == Marker)
            return null;
        if (_choices[conflict] is { } current and not ConflictChoice.Custom && lines.SequenceEqual(LinesFor(conflict, current)))
            return current;
        var region = _document.Regions[_conflictRegions[conflict]];
        foreach (var choice in MergeLayout.ChoicesFor(region))
        {
            if (lines.SequenceEqual(LinesFor(conflict, choice)))
                return choice;
        }
        return ConflictChoice.Custom;
    }
}

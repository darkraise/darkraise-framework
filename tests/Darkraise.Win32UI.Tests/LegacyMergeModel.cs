using Darkraise.Git.Conflicts;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Win32UI.Tests;

// The tracker as it was before edits were applied in batches, kept as the reference for the random model test.
// Follows each conflict of a merge result through free edits of the result text. The result starts as the common
// regions' lines with one marker line per unresolved conflict; every document change is fed to Apply, which moves,
// grows or shrinks the conflicts' line ranges and re-derives each touched conflict's choice from its text alone, so
// undo and redo need no special case.
internal sealed class LegacyMergeRegionTracker
{
    public const string Marker = "--- Merge Conflict ---";

    private readonly ConflictDocument _document;
    private readonly IReadOnlyList<int> _conflictRegions;
    private readonly List<string> _shadow = [];
    private readonly (int Start, int Count)[] _lines;
    private readonly ConflictChoice?[] _choices;

    public LegacyMergeRegionTracker(ConflictDocument document)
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
        var scratch = new MergeResolution(_document);
        scratch.Choose(_conflictRegions[conflict], choice.Value);
        return scratch.ResolutionAt(_conflictRegions[conflict])!;
    }

    // The choice the next derivation keeps while the conflict's lines still match it, so a tick can name a choice
    // whose lines equal another's (Ours where ours equals base).
    public void SetChoice(int conflict, ConflictChoice? choice)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(conflict);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(conflict, _lines.Length);
        _choices[conflict] = choice;
    }

    // The conflict the model's tick rewrites with the next change, or null: that change goes to it alone.
    public int? Rewriting { get; set; }

    public void Apply(TextChange change, Func<int, string> lineAt)
    {
        ArgumentNullException.ThrowIfNull(lineAt);
        if (change.IsReset)
            return;

        int start = Math.Clamp(change.StartLine, 0, _shadow.Count);
        int oldCount = Math.Clamp(change.OldLineCount, 0, _shadow.Count - start);
        var added = new string[Math.Max(0, change.NewLineCount)];
        for (var i = 0; i < added.Length; i++)
            added[i] = lineAt(start + i);

        // The document reports whole lines, at least one old and one new; keep only the lines that differ, so a pure
        // insertion has no old lines and a pure deletion no new ones.
        int prefix = 0;
        while (prefix < oldCount && prefix < added.Length && _shadow[start + prefix] == added[prefix])
            prefix++;
        int suffix = 0;
        while (
            suffix < oldCount - prefix
            && suffix < added.Length - prefix
            && _shadow[start + oldCount - 1 - suffix] == added[added.Length - 1 - suffix]
        )
            suffix++;
        int s = start + prefix;
        int old = oldCount - prefix - suffix;
        int fresh = added.Length - prefix - suffix;

        _shadow.RemoveRange(s, old);
        _shadow.InsertRange(s, added.Skip(prefix).Take(fresh));
        if (old == 0 && fresh == 0)
            return;

        int delta = fresh - old;
        if (Rewriting is { } target)
        {
            _lines[target] = (_lines[target].Start, _lines[target].Count + delta);
            for (var c = target + 1; c < _lines.Length; c++)
                _lines[c] = (_lines[c].Start + delta, _lines[c].Count);
            _choices[target] = Derive(target);
            return;
        }
        var touched = new List<int>();
        // A replacement starting where an empty region and a non-empty one both start rewrites the non-empty one's lines.
        bool filledStartsAtS = _lines.Any(l => l.Count > 0 && l.Start == s);
        for (var c = 0; c < _lines.Length; c++)
        {
            var (rs, rc) = _lines[c];
            int re = rs + rc;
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
        for (var c = 1; c < _lines.Length; c++)
        {
            int previousEnd = _lines[c - 1].Start + _lines[c - 1].Count;
            if (_lines[c].Start < previousEnd)
            {
                int end = Math.Max(previousEnd, _lines[c].Start + _lines[c].Count);
                _lines[c] = (previousEnd, end - previousEnd);
            }
        }

        foreach (var c in touched)
            _choices[c] = Derive(c);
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

// The result pane's logic as it was before MergePanes followed undo units: every document change splits the whole text,
// and a tick-all rewrites one conflict at a time, so each conflict is its own undo step.
internal sealed class LegacyMergeModel
{
    private readonly ConflictDocument _document;
    private readonly LegacyMergeRegionTracker _tracker;

    public LegacyMergeModel(ConflictDocument document)
    {
        _document = document;
        _tracker = new LegacyMergeRegionTracker(document);
        Result = new CodeDisplay
        {
            Code = _tracker.Text,
            Width = 1200,
            Height = 350,
            ReadOnly = false,
            UndoLimitForTest = int.MaxValue,
        };
        Result.TextChanged += change =>
        {
            var lines = Result.Code.Split('\n');
            _tracker.Apply(change, line => line < lines.Length ? lines[line] : "");
        };
    }

    public CodeDisplay Result { get; }

    public IReadOnlyList<ConflictChoice?> Choices => _tracker.Choices;

    public IReadOnlyList<(int Start, int Count)> ConflictLines => _tracker.ConflictLines;

    public string ResultText
    {
        get
        {
            var lines = Result.Code.Split('\n');
            int count = lines[^1].Length == 0 ? lines.Length - 1 : lines.Length;
            return string.Concat(lines.Take(count).Select(line => line + _document.LineEnding));
        }
    }

    public void ToggleTick(int conflict, bool theirs) => Rewrite(conflict, Toggled(Choices[conflict], theirs));

    public void ToggleAll(bool theirs)
    {
        bool everywhere = Choices.All(choice => Includes(choice, theirs));
        var affected = Enumerable.Range(0, Choices.Count).Where(c => everywhere || !Includes(Choices[c], theirs)).ToList();
        foreach (var conflict in affected)
            Rewrite(conflict, Toggled(Choices[conflict], theirs));
    }

    private void Rewrite(int conflict, ConflictChoice? choice)
    {
        var (start, count) = _tracker.ConflictLines[conflict];
        _tracker.SetChoice(conflict, choice);
        _tracker.Rewriting = conflict;
        try
        {
            Result.ReplaceLines(start, count, _tracker.LinesFor(conflict, choice));
        }
        finally
        {
            _tracker.Rewriting = null;
        }
    }

    private static bool Includes(ConflictChoice? choice, bool theirs) =>
        choice is ConflictChoice.OursThenTheirs or ConflictChoice.TheirsThenOurs
        || choice == (theirs ? ConflictChoice.Theirs : ConflictChoice.Ours);

    private static ConflictChoice? Toggled(ConflictChoice? choice, bool theirs)
    {
        var side = theirs ? ConflictChoice.Theirs : ConflictChoice.Ours;
        var other = theirs ? ConflictChoice.Ours : ConflictChoice.Theirs;
        if (Includes(choice, theirs))
            return Includes(choice, !theirs) ? other : null;
        if (choice == other)
            return theirs ? ConflictChoice.OursThenTheirs : ConflictChoice.TheirsThenOurs;
        return side;
    }
}

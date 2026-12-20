using Darkraise.Git.Conflicts;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Controls;

/// <summary>
/// A three-pane merge: theirs on the left and ours on the right, both read-only, over an editable result. Each side
/// pane ticks its side of a conflict from the gutter, or every conflict from its header; the result's text is free to
/// edit, and each conflict's choice follows what its lines say (<see cref="MergeRegionTracker"/>).
/// </summary>
public sealed partial class MergePanes : ContainerControl
{
    private const string ReplacePrompt = "Replace your edits to this conflict?";

    private readonly MergePane _theirs;
    private readonly MergePane _ours;
    private readonly MergePane _result;
    private readonly CheckBox _theirsTick = new();
    private readonly CheckBox _oursTick = new();
    private readonly Label _theirsCaption = new() { Text = "Theirs", Wrap = false };
    private readonly Label _oursCaption = new() { Text = "Ours", Wrap = false };
    private readonly Label _theirsDetail = new()
    {
        TextColor = ThemeColor.Muted,
        Wrap = false,
        Visible = false,
    };
    private readonly Label _oursDetail = new()
    {
        TextColor = ThemeColor.Muted,
        Wrap = false,
        Visible = false,
    };

    private ConflictDocument? _document;
    private MergeRegionTracker? _tracker;
    private (int Start, int Count)[] _theirsLines = [];
    private (int Start, int Count)[] _oursLines = [];
    private ConflictChoice?[] _reported = [];
    private string[] _loadedLines = [];
    private int _currentConflict = -1;
    private bool _refreshingTicks;
    private bool _settingDocument;

    // The result's changes since its last EditApplied, each with its lines as the document held them right after it.
    private readonly List<(TextChange Change, IReadOnlyList<string> NewLines)> _pending = [];
    private bool _resultScrolledWhilePending;

    public MergePanes()
    {
        _theirs = new MergePane(this) { ReadOnly = true };
        _ours = new MergePane(this) { ReadOnly = true };
        _result = new MergePane(this) { ReadOnly = false };
        var dock = new DockLayout();
        Layout = dock;
        var counter = BuildCounterRow();
        dock.SetDockPosition(counter, DockPosition.Top);
        Add(counter);
        var sides = new Resizable
        {
            Left = Column(_theirsTick, _theirsCaption, _theirsDetail, _theirs),
            Right = Column(_oursTick, _oursCaption, _oursDetail, _ours),
        };
        var split = new Resizable
        {
            Orientation = Orientation.Vertical,
            Left = sides,
            Right = _result,
        };
        dock.SetDockPosition(split, DockPosition.Fill);
        Add(split);

        _theirs.GutterMarkers = line => MarkerAt(line, theirs: true);
        _ours.GutterMarkers = line => MarkerAt(line, theirs: false);
        _theirs.LineBackground = line => InSide(_theirsLines, line) ? Colors().Theirs : null;
        _ours.LineBackground = line => InSide(_oursLines, line) ? Colors().Ours : null;
        _result.LineBackground = ResultTint;
        _theirs.GutterMarkerClicked += line => TickFromGutter(_theirsLines, line, theirs: true);
        _ours.GutterMarkerClicked += line => TickFromGutter(_oursLines, line, theirs: false);
        _result.TextChanged += OnResultChanged;
        _result.EditApplied += OnResultEdited;
        _theirs.ScrollChanged += () => SyncScroll(_theirs);
        _ours.ScrollChanged += () => SyncScroll(_ours);
        _result.ScrollChanged += OnResultScrolled;
        _theirsTick.CheckedChanged += _ => OnHeaderTick(theirs: true);
        _oursTick.CheckedChanged += _ => OnHeaderTick(theirs: false);
    }

    // The header docks rather than stacks: a stack offers its labels unbounded width, so a long branch or subject
    // would run past the column; docked, the caption and then the detail trim to what the tick leaves.
    private static Panel Column(CheckBox tick, Label caption, Label detail, CodeDisplay pane)
    {
        var headerDock = new DockLayout();
        var header = new Panel { Layout = headerDock };
        caption.Padding = Padding.Zero with { Left = Tokens.SpacingSm };
        caption.VAlign = 1;
        detail.Padding = Padding.Zero with { Left = Tokens.SpacingSm };
        detail.VAlign = 1;
        header.Add(tick);
        header.Add(caption);
        header.Add(detail);
        headerDock.SetDockPosition(tick, DockPosition.Left);
        headerDock.SetDockPosition(caption, DockPosition.Left);
        headerDock.SetDockPosition(detail, DockPosition.Fill);
        var column = new Panel { Layout = new DockLayout() };
        var dock = (DockLayout)column.Layout!;
        dock.SetDockPosition(header, DockPosition.Top);
        column.Add(header);
        dock.SetDockPosition(pane, DockPosition.Fill);
        column.Add(pane);
        return column;
    }

    public ConflictDocument? Document
    {
        get => _document;
        set
        {
            _document = value;
            _tracker = value is null ? null : new MergeRegionTracker(value);
            _theirsLines = [];
            _oursLines = [];
            _settingDocument = true;
            try
            {
                if (value is null)
                {
                    _theirs.Code = "";
                    _ours.Code = "";
                    _result.Code = "";
                }
                else
                {
                    _theirs.Code = SideText(value, theirs: true, out _theirsLines);
                    _ours.Code = SideText(value, theirs: false, out _oursLines);
                    _result.Code = _tracker!.Text;
                }
            }
            finally
            {
                _settingDocument = false;
            }
            _reported = [.. Choices];
            _loadedLines = new string[ResultLineCount];
            for (var i = 0; i < _loadedLines.Length; i++)
                _loadedLines[i] = _result.TextDocument.GetLine(i);
            CurrentConflict = ConflictCount > 0 ? 0 : -1;
            RefreshTicks();
            UpdateCounter();
            Invalidate();
        }
    }

    // A side's whole file: the common lines with that side's lines in each conflict.
    private static string SideText(ConflictDocument document, bool theirs, out (int Start, int Count)[] lines)
    {
        var text = new List<string>();
        var conflicts = new List<(int, int)>();
        foreach (var region in document.Regions)
        {
            if (region.Kind == ConflictRegionKind.Common)
            {
                text.AddRange(region.Ours);
                continue;
            }
            var side = theirs ? region.Theirs : region.Ours;
            conflicts.Add((text.Count, side.Count));
            text.AddRange(side);
        }
        lines = [.. conflicts];
        return string.Join('\n', text);
    }

    public IReadOnlyList<ConflictChoice?> Choices => _tracker?.Choices ?? [];

    public int ConflictCount => Choices.Count;

    public int UnresolvedCount => Choices.Count(choice => choice is null);

    public event EventHandler? ChoicesChanged;

    /// <summary>Raised after the result's text changes, by typing anywhere in it or by a choice; not when
    /// <see cref="Document"/> is set. Text typed outside every conflict changes no choice, so this is the one
    /// notification of it.</summary>
    public event EventHandler? ResultChanged;

    public event EventHandler? CurrentConflictChanged;

    public int CurrentConflict
    {
        get => _currentConflict;
        set
        {
            int clamped = ConflictCount == 0 ? -1 : Math.Clamp(value, 0, ConflictCount - 1);
            if (clamped == _currentConflict)
                return;
            _currentConflict = clamped;
            ScrollToCurrentConflict();
            UpdateCounter();
            CurrentConflictChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Asked before a tick replaces text typed into a conflict; false keeps the typed text.</summary>
    public Func<string, Task<bool>>? ConfirmReplace { get; set; }

    /// <summary>
    /// The last tick's work (a gutter, header or Space tick); completes when it has. A tick that asks
    /// <see cref="ConfirmReplace"/> first is pending until the answer is given and the choice applied.
    /// </summary>
    public Task TickTask { get; private set; } = Task.CompletedTask;

    /// <summary>The tint colours; null uses the theme's merge colours. Read on every paint.</summary>
    public Func<MergeViewColors>? Palette { get; set; }

    public CodeLanguage Language
    {
        get => _result.Language;
        set
        {
            _theirs.Language = value;
            _ours.Language = value;
            _result.Language = value;
        }
    }

    public string TheirsCaption
    {
        get => _theirsCaption.Text;
        set => _theirsCaption.Text = value;
    }

    public string OursCaption
    {
        get => _oursCaption.Text;
        set => _oursCaption.Text = value;
    }

    public string? TheirsDetail
    {
        get => _theirsDetail.Visible ? _theirsDetail.Text : null;
        set => SetDetail(_theirsDetail, value);
    }

    public string? OursDetail
    {
        get => _oursDetail.Visible ? _oursDetail.Text : null;
        set => SetDetail(_oursDetail, value);
    }

    private static void SetDetail(Label label, string? text)
    {
        label.Text = text ?? "";
        label.Visible = !string.IsNullOrEmpty(text);
    }

    /// <summary>The result's lines, each followed by the document's line ending; a final empty line is dropped, so
    /// untouched choices give exactly what <see cref="MergeView.BuildResult"/> gives.</summary>
    public string ResultText
    {
        get
        {
            var document = _result.TextDocument;
            int count = ResultLineCount;
            string ending = _document?.LineEnding ?? "\n";
            var text = new System.Text.StringBuilder();
            for (var i = 0; i < count; i++)
                text.Append(document.GetLine(i)).Append(ending);
            return text.ToString();
        }
    }

    private int ResultLineCount
    {
        get
        {
            int count = _result.TextDocument.LineCount;
            return _result.TextDocument.GetLine(count - 1).Length == 0 ? count - 1 : count;
        }
    }

    /// <summary>Whether the result differs from the text the document produced when it was loaded.</summary>
    public bool HasEdits
    {
        get
        {
            if (ResultLineCount != _loadedLines.Length)
                return true;
            for (var i = 0; i < _loadedLines.Length; i++)
            {
                if (_result.TextDocument.GetLine(i) != _loadedLines[i])
                    return true;
            }
            return false;
        }
    }

    public void Choose(int conflict, ConflictChoice choice) => Rewrite(conflict, choice);

    public void ClearChoice(int conflict) => Rewrite(conflict, null);

    private void Rewrite(int conflict, ConflictChoice? choice)
    {
        if (_tracker is null)
            return;
        var (start, count) = _tracker.ConflictLines[conflict];
        _tracker.SetChoice(conflict, choice);
        // The edit is applied to the tracker before ReplaceLines returns (its EditApplied).
        _tracker.Rewriting = conflict;
        try
        {
            _result.ReplaceLines(start, count, _tracker.LinesFor(conflict, choice));
        }
        finally
        {
            _tracker.Rewriting = null;
        }
        // An edit that changes no text raises no TextChanged, but SetChoice may still have changed the choice.
        ReportChoices();
    }

    internal CodeDisplay TheirsPane => _theirs;

    internal CodeDisplay OursPane => _ours;

    internal CodeDisplay ResultPane => _result;

    internal MergeRegionTracker? TrackerForTest => _tracker;

    internal IReadOnlyList<(int Start, int Count)> TheirsLines => _theirsLines;

    internal IReadOnlyList<(int Start, int Count)> OursLines => _oursLines;

    internal CheckBox TheirsHeaderTick => _theirsTick;

    internal CheckBox OursHeaderTick => _oursTick;

    // Fork's ticks: a side is ticked when the choice includes it; ticking adds it after the ticked side, unticking
    // one of two leaves the other, unticking the only tick unresolves the conflict.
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

    internal async Task ToggleTickAsync(int conflict, bool theirs)
    {
        if (_tracker is null || conflict < 0 || conflict >= ConflictCount)
            return;
        if (Choices[conflict] == ConflictChoice.Custom && ConfirmReplace is { } confirm && !await confirm(ReplacePrompt))
            return;
        Rewrite(conflict, Toggled(Choices[conflict], theirs));
    }

    internal async Task ToggleAllAsync(bool theirs)
    {
        if (_tracker is null || ConflictCount == 0)
            return;
        bool everywhere = Enumerable.Range(0, ConflictCount).All(c => Includes(Choices[c], theirs));
        var affected = Enumerable.Range(0, ConflictCount).Where(c => everywhere || !Includes(Choices[c], theirs)).ToList();
        if (
            affected.Any(c => Choices[c] == ConflictChoice.Custom)
            && ConfirmReplace is { } confirm
            && !await confirm(ReplacePrompt)
        )
        {
            RefreshTicks();
            return;
        }
        if (AnEmptyConflictSharesItsLine(_tracker.ConflictLines))
        {
            foreach (var conflict in affected)
                Rewrite(conflict, Toggled(Choices[conflict], theirs));
            RefreshTicks();
            return;
        }
        foreach (var conflict in affected)
            _tracker.SetChoice(conflict, Toggled(Choices[conflict], theirs));
        _result.ReplaceLinesBatch([
            .. affected.Select(conflict =>
            {
                var (start, count) = _tracker.ConflictLines[conflict];
                return new LineReplacement(start, count, _tracker.LinesFor(conflict, Choices[conflict]));
            }),
        ]);
        // A side with no lines changes a choice but no text, so it raises no EditApplied.
        ReportChoices();
        RefreshTicks();
    }

    // Whether an empty conflict starts on the line of the conflict below it, as when the common lines between them were
    // deleted. The tracker cannot tell whose lines a change there writes, and a batch, which runs from the bottom up,
    // would give the lower conflict's to the empty one. Rewritten from the top down, one edit each, the upper conflict
    // has its lines before the lower one changes.
    private static bool AnEmptyConflictSharesItsLine(IReadOnlyList<(int Start, int Count)> lines)
    {
        for (var c = 1; c < lines.Count; c++)
        {
            if (lines[c - 1].Count == 0 && lines[c - 1].Start == lines[c].Start)
                return true;
        }
        return false;
    }

    private void TickFromGutter((int Start, int Count)[] lines, int line, bool theirs)
    {
        int conflict = FirstStartingFrom(lines, line);
        if (conflict < lines.Length && lines[conflict].Start == line)
            TickTask = ToggleTickAsync(conflict, theirs);
    }

    private void OnHeaderTick(bool theirs)
    {
        if (!_refreshingTicks)
            TickTask = ToggleAllAsync(theirs);
    }

    private GutterMarker MarkerAt(int line, bool theirs)
    {
        var lines = theirs ? _theirsLines : _oursLines;
        int conflict = FirstStartingFrom(lines, line);
        if (conflict >= lines.Length || lines[conflict].Start != line || conflict >= ConflictCount)
            return GutterMarker.None;
        return Includes(Choices[conflict], theirs) ? GutterMarker.Ticked : GutterMarker.Unticked;
    }

    private static bool InSide((int Start, int Count)[] lines, int line)
    {
        // Of the conflicts starting on one line only the last can hold lines.
        int conflict = FirstStartingFrom(lines, line + 1) - 1;
        return conflict >= 0 && line < lines[conflict].Start + lines[conflict].Count;
    }

    // The first conflict that starts at the line or after it, or the conflict count.
    private static int FirstStartingFrom((int Start, int Count)[] lines, int line)
    {
        int low = 0;
        int high = lines.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (lines[middle].Start < line)
                low = middle + 1;
            else
                high = middle;
        }
        return low;
    }

    private Color? ResultTint(int line)
    {
        int conflict = _tracker?.ConflictAt(line) ?? -1;
        if (conflict < 0)
            return null;
        return Choices[conflict] is null ? Colors().Base : Colors().Resolved;
    }

    private MergeViewColors Colors() => Palette?.Invoke() ?? MergeView.DefaultColors(Tokens);

    private void OnResultChanged(TextChange change)
    {
        if (change.IsReset)
        {
            _pending.Clear();
            return;
        }
        var lines = new string[change.NewLineCount];
        for (var i = 0; i < lines.Length; i++)
            lines[i] = _result.TextDocument.GetLine(change.StartLine + i);
        _pending.Add((change, lines));
    }

    private void OnResultEdited(IReadOnlyList<TextChange> changes)
    {
        (TextChange, IReadOnlyList<string>)[] pending = [.. _pending];
        bool scrolled = _resultScrolledWhilePending;
        _pending.Clear();
        _resultScrolledWhilePending = false;
        if (_tracker is null)
            return;
        _tracker.ApplyBatch(pending);
        if (scrolled)
            SyncScroll(_result);
        ReportChoices();
        if (!_settingDocument)
            ResultChanged?.Invoke(this, EventArgs.Empty);
    }

    // An edit scrolls to its caret before the tracker has moved the conflicts, so the other panes follow once it has.
    private void OnResultScrolled()
    {
        if (_pending.Count > 0)
            _resultScrolledWhilePending = true;
        else
            SyncScroll(_result);
    }

    private void ReportChoices()
    {
        if (Choices.SequenceEqual(_reported))
            return;
        _reported = [.. Choices];
        RefreshTicks();
        _theirs.Invalidate();
        _ours.Invalidate();
        UpdateCounter();
        ChoicesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshTicks()
    {
        _refreshingTicks = true;
        try
        {
            SetTriState(_theirsTick, theirs: true);
            SetTriState(_oursTick, theirs: false);
        }
        finally
        {
            _refreshingTicks = false;
        }
    }

    private void SetTriState(CheckBox tick, bool theirs)
    {
        int ticked = Enumerable.Range(0, ConflictCount).Count(c => Includes(Choices[c], theirs));
        if (ticked > 0 && ticked < ConflictCount)
        {
            tick.IsIndeterminate = true;
            return;
        }
        tick.IsIndeterminate = false;
        tick.IsChecked = ConflictCount > 0 && ticked == ConflictCount;
    }
}

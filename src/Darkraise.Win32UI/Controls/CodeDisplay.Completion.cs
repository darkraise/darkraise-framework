namespace Darkraise.Win32UI.Controls;

using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Win32UI.Controls.CodeActions;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.CodeLenses;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Controls.Diagnostics;
using Darkraise.Win32UI.Controls.Diff;
using Darkraise.Win32UI.Controls.Editing;
using Darkraise.Win32UI.Controls.InlayHints;
using Darkraise.Win32UI.Controls.Refactoring;
using Darkraise.Win32UI.Controls.Snippets;
using Darkraise.Win32UI.Controls.Symbols;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public partial class CodeDisplay
{
    // ── Autocomplete (document words) ──

    private const int CompletionMaxItems = 200;

    /// <summary>Whether the autocomplete list is currently shown.</summary>
    public bool IsCompletionActive => _completionActive;

    /// <summary>
    /// Characters that open the completion list as they are typed, such as '.' and ':' for Lua. The list opens only
    /// when the character follows a name, ')' or ']', that name is not a number, the character is code rather than
    /// part of a string or comment, and it is not the second '.' of "..". Empty by default, so nothing opens unless
    /// a caller opts in.
    /// </summary>
    public ISet<char> CompletionTriggerCharacters { get; } = new HashSet<char>();

    /// <summary>The items the open completion list shows; empty while it is closed.</summary>
    public IReadOnlyList<CompletionItem> CompletionItems => _completionActive ? _completionItems : [];

    /// <summary>
    /// Types <paramref name="text"/> as the keyboard does: every character runs the typing path, so auto-close,
    /// completion triggers and signature help behave as for keystrokes. A '\n' closes any open list first (text
    /// typed by a program has no list to choose from) and then inserts a line break.
    /// </summary>
    public void TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        EnsureInputLayout();
        foreach (char c in text)
        {
            if (c == '\n')
            {
                DismissCompletion();
                if (!ReadOnly)
                    InsertNewLine();
                continue;
            }
            OnChar(c);
        }
    }

    // Runs after a typed character went in (single caret only).
    private void MaybeTriggerCompletion(char c)
    {
        if (ReadOnly)
            return;
        if (IsWordChar(c) && _asyncRequest is { Arrived: true, Incomplete: true } partial && StillInWord(partial))
        {
            TriggerCompletion();
            return;
        }
        if (c is '"' or '\'')
        {
            if (QuoteOpensCompletion(c))
                TriggerCompletion();
            return;
        }
        if (!CompletionTriggerCharacters.Contains(c))
            return;
        int at = _caretCol - 1;
        string line = _document.GetLine(_caretLine);
        if (at < 0 || at >= line.Length || line[at] != c)
            return;
        if (c == '.' && at > 0 && line[at - 1] == '.')
        {
            DismissCompletion();
            return;
        }
        if (at == 0)
            return;
        char before = line[at - 1];
        if (IsWordChar(before))
        {
            int start = at - 1;
            while (start > 0 && IsWordChar(line[start - 1]))
                start--;
            if (char.IsDigit(line[start]))
                return;
        }
        else if (before is not (')' or ']'))
        {
            return;
        }
        EnsureTokens();
        if (!IsCodePosition(_caretLine, at))
            return;
        TriggerCompletion();
    }

    private bool QuoteOpensCompletion(char quote)
    {
        CompletionContext? context = null;
        foreach (var provider in _completionProviders)
        {
            if (provider is not ICompletionTriggerFilter filter)
                continue;
            context ??= CompletionContextFor("");
            if (filter.ShouldTriggerOnQuote(context, quote))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Show the document-word completion list for the identifier being typed (Ctrl+Space): every distinct
    /// word in the document that starts with the current prefix. No-op when read-only or when nothing matches.
    /// </summary>
    public void TriggerCompletion()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        _secondaryCarets.Clear(); // single-caret feature
        int start = WordStartBefore(_caretLine, _caretCol);
        StartAsyncCompletion(start);
        string prefix = _document.GetLine(_caretLine)[start.._caretCol];
        var items = GatherCompletions(prefix);
        if (items.Count == 0)
        {
            CloseCompletionList();
            return;
        }
        _completionActive = true;
        _completionLine = _caretLine;
        _completionStartCol = start;
        _completionItems = items;
        _completionIndex = 0;
        OpenPopupMotion(_completionMotion);
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>Accept the highlighted completion, replacing the typed prefix. No-op when inactive.</summary>
    public void AcceptCompletion()
    {
        if (ReadOnly || !_completionActive || _completionIndex < 0 || _completionIndex >= _completionItems.Count)
            return;
        var item = _completionItems[_completionIndex];
        int line = _completionLine,
            start = item.ReplaceStartColumn is int from && from >= 0 && from <= _completionStartCol ? from : _completionStartCol;
        DismissCompletion(); // before the edit so the edit's caret move doesn't re-trigger a refresh
        if (_caretLine != line || _caretCol < start)
            return;
        if (item.IsSnippet)
            InsertSnippetOver(line, start, _caretLine, _caretCol, SnippetParser.Parse(item.Snippet!));
        else
            ApplyEdit(line, start, _caretLine, _caretCol, item.Insert, EditKind.Other);
    }

    /// <summary>Dismiss the completion list, and drop the items any asynchronous provider is still computing.</summary>
    public void DismissCompletion()
    {
        CancelAsyncCompletion();
        CloseCompletionList();
    }

    private void CloseCompletionList()
    {
        if (!_completionActive)
            return;
        _completionActive = false;
        // The pointer may rest on a word the list covered; showing its hover now would pop up with no gesture.
        _hoverWaitsForPointer = true;
        ClosePopupMotion(_completionMotion); // paint lingers through the leave fade; input is dead now
        Invalidate();
        RaiseStateChanged();
    }

    private void MoveCompletionSelection(int delta)
    {
        if (!_completionActive || _completionItems.Count == 0)
            return;
        _completionIndex = (_completionIndex + delta + _completionItems.Count) % _completionItems.Count;
        Invalidate();
    }

    // Re-filter the list against the (possibly extended/shortened) prefix after a caret move/edit; dismiss
    // when the caret leaves the word being completed.
    private void RefreshCompletion()
    {
        if (!_completionActive)
            return;
        if (_caretLine != _completionLine || _caretCol < _completionStartCol)
        {
            DismissCompletion();
            return;
        }
        string prefix = _document.GetLine(_completionLine)[_completionStartCol.._caretCol];
        var items = GatherCompletions(prefix);
        if (items.Count == 0)
        {
            DismissCompletion();
            return;
        }
        _completionItems = items;
        if (_completionIndex >= items.Count)
            _completionIndex = 0;
        Invalidate();
    }

    private int WordStartBefore(int line, int col)
    {
        string s = _document.GetLine(line);
        int i = Math.Min(col, s.Length);
        while (i > 0 && IsWordChar(s[i - 1]))
            i--;
        return i;
    }

    /// <summary>Register a custom completion provider. Earlier providers win when two items share insert text.</summary>
    public void AddCompletionProvider(ICompletionProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _completionProviders.Add(provider);
    }

    /// <summary>Remove all completion providers (including the built-in keyword and document-word providers).</summary>
    public void ClearCompletionProviders() => _completionProviders.Clear();

    /// <summary>
    /// How many completion providers were attached by a caller, over and above the two this control
    /// seeds itself with. A seam, not a feature: a second display opened over the same buffer can
    /// silently ship with none of the document's providers, and no existing member could report that
    /// — the built-ins make a bare <c>Count</c> non-zero, so a "has any provider" test would pass
    /// whether or not anything was attached.
    /// </summary>
    public int ExtraCompletionProviderCountForTest => Math.Max(0, _completionProviders.Count - BuiltInCompletionProviderCount);

    /// <summary>The providers the field initialiser seeds: keyword and document-word. Declared here
    /// beside the only reader; if that initialiser gains or loses one, this moves in the same commit.</summary>
    private const int BuiltInCompletionProviderCount = 2;

    // Merge every provider's candidates for the prefix: de-duplicate by insert text (first provider wins),
    // sort by priority then label, and cap the list.
    private CompletionContext CompletionContextFor(string prefix) =>
        new()
        {
            Prefix = prefix,
            Line = _caretLine,
            Column = _caretCol,
            LineText = _document.GetLine(_caretLine),
            Language = _language,
            LineCount = _document.LineCount,
            GetLine = _document.GetLine,
        };

    private List<CompletionItem> GatherCompletions(string prefix)
    {
        var context = CompletionContextFor(prefix);
        var byInsert = new Dictionary<string, CompletionItem>(StringComparer.Ordinal);
        foreach (var provider in _completionProviders)
        {
            foreach (var item in provider.GetCompletions(context))
                byInsert.TryAdd(item.Insert, item);
            if (byInsert.Count >= CompletionMaxItems * 2)
                break; // enough gathered — stop querying further providers
        }
        if (_asyncRequest is { Arrived: true } arrived && arrived.Line == _caretLine)
        {
            foreach (var item in arrived.Items)
            {
                if (item.Label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    byInsert.TryAdd(item.Insert, item);
            }
        }
        var list = new List<CompletionItem>(byInsert.Values);
        list.Sort(
            static (a, b) =>
            {
                int p = a.SortPriority.CompareTo(b.SortPriority);
                return p != 0 ? p : string.CompareOrdinal(a.Label, b.Label);
            }
        );
        if (list.Count > CompletionMaxItems)
            list.RemoveRange(CompletionMaxItems, list.Count - CompletionMaxItems);
        return list;
    }

    // ── Asynchronous completion ──

    private readonly List<IAsyncCompletionProvider> _asyncCompletionProviders = [];

    // Arrivals wait here for the UI thread: a provider's task completes on any thread.
    private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _asyncArrivals = new();
    private volatile bool _pumpArrivalsByHand;
    private AsyncCompletionRequest? _asyncRequest;

    // The word one trigger asked about. Its items count only while the caret stays in that word and every edit since
    // was on its line: the line's text before the word and the line count must not have changed.
    private sealed class AsyncCompletionRequest(int line, int startCol, string before, int lineCount)
    {
        public CancellationTokenSource Cancel { get; } = new();
        public int Line { get; } = line;
        public int StartCol { get; } = startCol;
        public string Before { get; } = before;
        public int LineCount { get; } = lineCount;
        public List<CompletionItem> Items { get; } = [];
        public bool Incomplete { get; set; }
        public bool Arrived { get; set; }
    }

    /// <summary>
    /// Register a provider whose candidates arrive later. Each trigger asks it once, without waiting, and its items join
    /// the list after the synchronous providers' when they arrive.
    /// </summary>
    public void AddAsyncCompletionProvider(IAsyncCompletionProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _asyncCompletionProviders.Add(provider);
    }

    /// <summary>Every synchronous completion provider, the built-in ones included (test hook).</summary>
    internal int SyncProviderCountForTest => _completionProviders.Count;

    /// <summary>Every asynchronous provider attached, of all four kinds (test hook).</summary>
    internal int AsyncProviderCountForTest =>
        _asyncCompletionProviders.Count
        + _asyncHoverProviders.Count
        + _asyncSignatureProviders.Count
        + _asyncDefinitionProviders.Count;

    /// <summary>
    /// Types one character as <see cref="TypeText"/> does (test hook). From then on, arrived results wait for
    /// <see cref="PumpForTest"/> instead of the message loop.
    /// </summary>
    internal void TypeForTest(char c)
    {
        _pumpArrivalsByHand = true;
        TypeText(c.ToString());
    }

    /// <summary>Applies the results that have arrived, as the UI thread would (test hook).</summary>
    internal void PumpForTest() => DrainAsyncArrivals();

    /// <summary>Puts a single caret at (line, column) as a click does (test hook); arrivals then wait for
    /// <see cref="PumpForTest"/>.</summary>
    internal void SetCaretForTest(int line, int column)
    {
        _pumpArrivalsByHand = true;
        EnsureInputLayout();
        _secondaryCarets.Clear();
        MoveCaret(line, column, extend: false);
    }

    /// <summary>Puts the caret at (line, column) and types one character there (test hook).</summary>
    internal void TypeAtForTest(int line, int column, char c)
    {
        SetCaretForTest(line, column);
        TypeText(c.ToString());
    }

    private void StartAsyncCompletion(int start)
    {
        CancelAsyncCompletion();
        if (_asyncCompletionProviders.Count == 0)
            return;
        string line = _document.GetLine(_caretLine);
        var request = _asyncRequest = new AsyncCompletionRequest(_caretLine, start, line[..start], _document.LineCount);
        var context = CompletionContextFor(line[start.._caretCol]);
        foreach (var provider in _asyncCompletionProviders)
        {
            Task<AsyncCompletionResult> pending;
            try
            {
                pending = provider.GetCompletionsAsync(context, request.Cancel.Token);
            }
            catch (Exception)
            {
                continue; // a provider that fails shows nothing
            }
            PostArrival(pending, done => OnAsyncCompletionArrived(request, done));
        }
    }

    private void PostArrival<T>(Task<T> pending, Action<Task<T>> arrived) =>
        pending.ContinueWith(
            done =>
            {
                _asyncArrivals.Enqueue(() => arrived(done));
                if (!_pumpArrivalsByHand)
                    MessageLoop.BeginInvoke(DrainAsyncArrivals);
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );

    private static bool IsOneLineChangeOn(int line, TextChange change) =>
        change.StartLine == line && change.OldLineCount == 1 && change.NewLineCount == 1;

    private void CancelAsyncCompletion()
    {
        if (_asyncRequest is not { } request)
            return;
        _asyncRequest = null;
        request.Cancel.Cancel();
    }

    private void DrainAsyncArrivals()
    {
        while (_asyncArrivals.TryDequeue(out var arrival))
            arrival();
    }

    private bool StillInWord(AsyncCompletionRequest request)
    {
        if (_caretLine != request.Line || _document.LineCount != request.LineCount)
            return false;
        string line = _document.GetLine(request.Line);
        return line.Length >= request.StartCol
            && string.CompareOrdinal(line, 0, request.Before, 0, request.StartCol) == 0
            && WordStartBefore(_caretLine, _caretCol) == request.StartCol;
    }

    private void OnAsyncCompletionArrived(AsyncCompletionRequest request, Task<AsyncCompletionResult> done)
    {
        if (!ReferenceEquals(request, _asyncRequest) || request.Cancel.IsCancellationRequested || !done.IsCompletedSuccessfully)
            return;
        if (!StillInWord(request))
        {
            CancelAsyncCompletion();
            return;
        }
        request.Items.AddRange(done.Result.Items);
        request.Incomplete |= done.Result.Incomplete;
        request.Arrived = true;
        var items = GatherCompletions(_document.GetLine(request.Line)[request.StartCol.._caretCol]);
        if (items.Count == 0)
            return;
        if (!_completionActive)
        {
            _completionActive = true;
            _completionLine = request.Line;
            _completionStartCol = request.StartCol;
            _completionIndex = 0;
            OpenPopupMotion(_completionMotion);
            RaiseStateChanged();
        }
        _completionItems = items;
        if (_completionIndex >= items.Count)
            _completionIndex = 0;
        Invalidate();
    }

    /// <summary>The current completion candidate labels (test hook).</summary>
    internal IReadOnlyList<string> DebugCompletionItems()
    {
        var labels = new List<string>(_completionItems.Count);
        foreach (var c in _completionItems)
            labels.Add(c.Label);
        return labels;
    }

    /// <summary>The current completion candidate kinds, parallel to <see cref="DebugCompletionItems"/> (test hook).</summary>
    internal IReadOnlyList<CompletionItemKind> DebugCompletionKinds()
    {
        var kinds = new List<CompletionItemKind>(_completionItems.Count);
        foreach (var c in _completionItems)
            kinds.Add(c.Kind);
        return kinds;
    }

    /// <summary>The highlighted completion index (test hook).</summary>
    internal int DebugCompletionIndex => _completionIndex;

    /// <summary>The completion popup's Pop motion state (test hook).</summary>
    internal PopupMotion.MotionState DebugCompletionMotionState => _completionMotion.State;

    private void PaintCompletion(IDrawingContext ctx)
    {
        if (_completionItems.Count == 0)
            return;
        const int maxVisible = 8;
        int count = _completionItems.Count;
        int itemH = _lineHeight;
        int start = Math.Clamp(_completionIndex - maxVisible / 2, 0, Math.Max(0, count - maxVisible));
        int shown = Math.Min(maxVisible, count - start);

        int glyphW = (int)(_charWidth * 1.8f);
        int maxLabel = 1,
            maxDetail = 0;
        for (int i = start; i < start + shown; i++)
        {
            maxLabel = Math.Max(maxLabel, _completionItems[i].Label.Length);
            maxDetail = Math.Max(maxDetail, _completionItems[i].Detail?.Length ?? 0);
        }
        // Reserve a right-hand column for the (right-aligned) detail so it never overlaps the label.
        int detailReserveW = maxDetail > 0 ? (int)(maxDetail * _charWidth) + 8 : 0;
        int textW = (int)(maxLabel * _charWidth) + detailReserveW;
        int boxW = Math.Clamp(glyphW + textW + 16, (int)(_charWidth * 12), 460);
        int boxH = shown * itemH + 4;

        int px = (int)ColX(_completionLine, _completionStartCol);
        int lineY = LineYCol(_completionLine, _completionStartCol);
        int py = lineY + _lineHeight;
        if (py + boxH > _contentRect.Y + _contentRect.Height)
            py = lineY - boxH; // flip above when no room below
        ClampPopup(ref px, ref py, ref boxW, boxH);

        int labelX = px + 6 + glyphW;
        int labelW = Math.Max(0, boxW - glyphW - 12 - detailReserveW);
        uint motionState = ctx.SaveState();
        ApplyPopupMotion(ctx, _completionMotion, px, py);
        PaintPopupChrome(ctx, px, py, boxW, boxH, Tokens.RadiusLg);
        for (int i = 0; i < shown; i++)
        {
            int idx = start + i;
            var item = _completionItems[idx];
            int iy = py + 2 + i * itemH;
            if (idx == _completionIndex)
                ctx.FillRectangle(px + 2, iy, boxW - 4, itemH, Tokens.SelectionFill);
            var (glyph, glyphColor) = CompletionGlyph(item.Kind);
            ctx.DrawText(glyph, FontFamily, _fontSize, 0, glyphColor, px + 6, iy, glyphW, itemH, 0, 1);
            ctx.DrawText(item.Label, FontFamily, _fontSize, 0, Tokens.Foreground, labelX, iy, labelW, itemH, 0, 1);
            if (!string.IsNullOrEmpty(item.Detail) && detailReserveW > 0)
            {
                int dW = Math.Min((int)(item.Detail.Length * _charWidth), detailReserveW - 8);
                ctx.DrawText(
                    item.Detail,
                    FontFamily,
                    _fontSize,
                    0,
                    Tokens.ForegroundMuted,
                    px + boxW - dW - 8,
                    iy,
                    dW,
                    itemH,
                    0,
                    1
                );
            }
        }
        ctx.RestoreState(motionState);
    }

    // A one-letter badge + colour per completion kind, coloured from the active syntax palette.
    private (string Glyph, Color Color) CompletionGlyph(CompletionItemKind kind)
    {
        var p = Palette;
        return kind switch
        {
            CompletionItemKind.Keyword => ("K", p.Keyword),
            CompletionItemKind.Snippet => ("S", p.StringLiteral),
            CompletionItemKind.Function => ("F", p.Function),
            CompletionItemKind.Method => ("M", p.Function),
            CompletionItemKind.Variable => ("V", p.Variable),
            CompletionItemKind.Field => ("F", p.Variable),
            CompletionItemKind.Property => ("P", p.Function), // code.md nine-hue collapse: Property -> Function
            CompletionItemKind.Class => ("C", p.Type),
            CompletionItemKind.Type => ("T", p.Type),
            CompletionItemKind.Constant => ("#", p.Number), // code.md nine-hue collapse: Constant -> Number
            CompletionItemKind.Module => ("M", p.Type),
            _ => ("·", Tokens.ForegroundMuted),
        };
    }

    // ── Hover tooltips ──

    /// <summary>Register a hover provider, queried when the pointer dwells over a word.</summary>
    public void AddHoverProvider(IHoverProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _hoverProviders.Add(provider);
    }

    /// <summary>Remove all hover providers.</summary>
    public void ClearHoverProviders() => _hoverProviders.Clear();

    private readonly List<IAsyncHoverProvider> _asyncHoverProviders = [];
    private AsyncHoverRequest? _asyncHover;

    private sealed class AsyncHoverRequest(int line, int start, int end, long version)
    {
        public CancellationTokenSource Cancel { get; } = new();
        public int Line { get; } = line;
        public int Start { get; } = start;
        public int End { get; } = end;
        public long Version { get; } = version;
    }

    /// <summary>
    /// Register a provider whose hover content arrives later. It is asked only when no synchronous provider answered,
    /// and its answer is shown if the pointer is still on the same word of the same document version.
    /// </summary>
    public void AddAsyncHoverProvider(IAsyncHoverProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _asyncHoverProviders.Add(provider);
    }

    private bool HasHoverSources => _hoverProviders.Count > 0 || _asyncHoverProviders.Count > 0 || _diagnostics.Count > 0;

    private void StartAsyncHover(HoverContext context, int line, int start, int end)
    {
        if (_asyncHoverProviders.Count == 0)
            return;
        _hoverWordLine = line; // pending, so a pointer resting in the word keeps the request alive
        _hoverWordStart = start;
        _hoverWordEnd = end;
        var request = _asyncHover = new AsyncHoverRequest(line, start, end, DocumentVersion);
        foreach (var provider in _asyncHoverProviders)
        {
            Task<HoverInfo?> pending;
            try
            {
                pending = provider.GetHoverAsync(context, request.Cancel.Token);
            }
            catch (Exception)
            {
                continue;
            }
            PostArrival(pending, done => OnAsyncHoverArrived(request, done));
        }
    }

    private void CancelAsyncHover()
    {
        if (_asyncHover is not { } request)
            return;
        _asyncHover = null;
        request.Cancel.Cancel();
    }

    private void OnAsyncHoverArrived(AsyncHoverRequest request, Task<HoverInfo?> done)
    {
        if (
            !ReferenceEquals(request, _asyncHover)
            || request.Cancel.IsCancellationRequested
            || !done.IsCompletedSuccessfully
            || done.Result is not { } info
        )
            return;
        CancelAsyncHover(); // the first non-null answer wins
        bool sameWord =
            DocumentVersion == request.Version
            && _hoverWordLine == request.Line
            && _hoverWordStart == request.Start
            && _hoverWordEnd == request.End;
        if (sameWord && !_completionActive)
            ShowHoverInfo(info, request.Line, request.Start, request.End, request.Start);
    }

    /// <summary>Shows the hover for the word at (line, column) as a finished pointer dwell does (test hook); arrivals
    /// then wait for <see cref="PumpForTest"/>.</summary>
    internal void HoverAtForTest(int line, int column)
    {
        _pumpArrivalsByHand = true;
        EnsureInputLayout();
        ShowHoverAt(line, column);
    }

    /// <summary>The shown hover's info, or null when none is shown (test hook).</summary>
    internal HoverInfo? VisibleHoverForTest => _hoverActive ? _hoverInfo : null;

    private void UpdateHoverTarget(int x, int y)
    {
        _hoverWaitsForPointer = false;
        if (InlayHintAt(x, y) is { Tooltip: not null } hint)
        {
            // By position, not reference: a status refresh rebuilds the hint objects under a resting pointer.
            int ordinal = OrdinalAtColumn(hint);
            if (
                _hoverHint is { } current
                && current.Line == hint.Line
                && current.Column == hint.Column
                && _hoverHintOrdinal == ordinal
            )
            {
                _hoverHint = hint;
                _hoverPointerX = x;
                _hoverPointerY = y;
                return;
            }
            DismissHover();
            _hoverHint = hint;
            _hoverHintOrdinal = ordinal;
            ScheduleHover(x, y);
            return;
        }
        if (_hoverHint is not null)
            DismissHover();
        var (line, col) = PositionFromPoint(x, y);
        var (start, end) = WordRangeAt(line, col);
        if (end <= start)
        {
            // No word here, but a diagnostic at this position is still hoverable — track its span instead.
            var d = DiagnosticAt(line, col);
            if (d is null)
            {
                DismissHover();
                return;
            }
            string text = _document.GetLine(line);
            start = Math.Clamp(d.StartColumn, 0, text.Length);
            end = Math.Clamp(Math.Max(d.EndColumn, d.StartColumn + 1), start + 1, Math.Max(start + 1, text.Length));
        }
        if (_hoverWordLine == line && _hoverWordStart == start && _hoverWordEnd == end)
        {
            _hoverPointerX = x; // same word — keep the pending/shown hover
            _hoverPointerY = y;
            return;
        }
        DismissHover();
        _hoverWordLine = line; // remember the pending word so staying within it doesn't re-trigger
        _hoverWordStart = start;
        _hoverWordEnd = end;
        ScheduleHover(x, y);
    }

    private void ScheduleHover(int x, int y)
    {
        _hoverPointerX = x;
        _hoverPointerY = y;
        if (!MessageLoop.IsRunning)
            return;
        _hoverTimer ??= new System.Threading.Timer(
            _ =>
            {
                if (_hoverTickPending)
                    return; // a HoverTick is already queued to the UI thread
                _hoverTickPending = true;
                MessageLoop.BeginInvoke(HoverTick);
            },
            null,
            System.Threading.Timeout.Infinite,
            System.Threading.Timeout.Infinite
        );
        _hoverTimer.Change(HoverDelayMs, System.Threading.Timeout.Infinite);
    }

    private void StopHoverTimer() => _hoverTimer?.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);

    private void HoverTick()
    {
        _hoverTickPending = false;
        // The chip may have been refreshed away since the dwell started; this drops a hover on a vanished chip.
        EnsureInlayHints();
        if (_hoverHint is { } pendingHint)
        {
            if (!_completionActive)
                ShowHintHover(pendingHint);
            return;
        }
        if (
            !HasHoverSources
            || _completionActive
            || _hoverWaitsForPointer
            || _hoverWordLine < 0
            || _hoverWordLine >= _document.LineCount
        )
            return;
        var (line, col) = PositionFromPoint(_hoverPointerX, _hoverPointerY);
        ShowHoverAt(line, col);
    }

    private bool _hoverWaitsForPointer;

    private void ShowHoverAtCaret()
    {
        EnsureInputLayout();
        ShowHoverAt(_caretLine, _caretCol);
    }

    private void ShowHoverAt(int line, int col)
    {
        if (!HasHoverSources || (uint)line >= (uint)_document.LineCount)
            return;
        var (start, end) = WordRangeAt(line, col);
        // A diagnostic under the pointer takes precedence; otherwise query hover providers for the word.
        HoverInfo? info = DiagnosticHover(line, col);
        HoverContext? context = null;
        if (info is null && end > start)
        {
            string s = _document.GetLine(line);
            context = new HoverContext
            {
                Line = line,
                Column = col,
                Word = s[start..end],
                LineText = s,
                Language = _language,
                LineCount = _document.LineCount,
                GetLine = _document.GetLine,
            };
            info = QueryHover(context);
        }
        if (info is null)
        {
            DismissHover();
            if (context is not null)
                StartAsyncHover(context, line, start, end);
            return;
        }
        ShowHoverInfo(info, line, start, end, col);
    }

    private void ShowHoverInfo(HoverInfo info, int line, int start, int end, int col)
    {
        _hoverActive = true;
        _hoverInfo = info;
        _hoverWordLine = line;
        _hoverWordStart = end > start ? start : col; // anchor at the word, or the pointer column for a diagnostic on whitespace
        _hoverWordEnd = end > start ? end : col;
        _hoverAnchorLine = _hoverWordLine; // paint anchor snapshot — survives DismissHover's pending-word reset
        _hoverAnchorStart = _hoverWordStart;
        _hoverAnchorBack = 0f;
        OpenPopupMotion(_hoverMotion);
        Invalidate();
    }

    /// <summary>
    /// Whether a diagnostic's hover card opens with a severity header such as <c>Error (csc)</c> (default).
    /// When false the card shows only the message, its <see cref="Diagnostic.Code"/> bold before it, in a
    /// border of the severity's colour.
    /// </summary>
    public bool DiagnosticHoverHeader { get; set; } = true;

    private HoverInfo? DiagnosticHover(int line, int col)
    {
        var d = DiagnosticAt(line, col);
        if (d is null)
            return null;
        if (!DiagnosticHoverHeader)
            return new HoverInfo
            {
                Content = string.IsNullOrEmpty(d.Code) ? d.Message : $"**{d.Code}** {d.Message}",
                ProseContent = true,
                Severity = d.Severity,
            };
        string title = d.Severity switch
        {
            DiagnosticSeverity.Error => "Error",
            DiagnosticSeverity.Warning => "Warning",
            DiagnosticSeverity.Info => "Info",
            _ => "Hint",
        };
        if (!string.IsNullOrEmpty(d.Source))
            title += " (" + d.Source + ")";
        return new HoverInfo { Title = title, Content = d.Message };
    }

    private HoverInfo? QueryHover(HoverContext ctx)
    {
        foreach (var provider in _hoverProviders)
        {
            var info = provider.GetHover(ctx);
            if (info is not null)
                return info;
        }
        return null;
    }

    private void DismissHover()
    {
        StopHoverTimer();
        CancelAsyncHover();
        bool was = _hoverActive;
        _hoverActive = false;
        _hoverWordLine = _hoverWordStart = _hoverWordEnd = -1; // pending-word dedup resets now, unconditionally
        _hoverHint = null;
        if (was)
        {
            ClosePopupMotion(_hoverMotion); // _hoverInfo / anchor linger for PaintHover through the leave fade
            Invalidate();
        }
    }

    private void PaintHover(IDrawingContext ctx)
    {
        if (_hoverInfo is null)
            return;
        var info = _hoverInfo;
        bool prose = info.ProseContent;
        string bodyFont = prose ? Tokens.FontFamily : FontFamily;
        var bodyColor = info.Severity is null ? Tokens.ForegroundMuted : Tokens.Foreground;
        var title = string.IsNullOrEmpty(info.Title) ? null : info.Title;
        var rows = new List<List<(string Text, bool Bold, float Width)>>();
        float maxW = title is null ? 1 : title.Length * _charWidth;
        float Measure(string text, bool bold) =>
            prose ? ctx.MeasureText(text, bodyFont, _fontSize, bold ? 1 : 0).Width : text.Length * _charWidth;
        foreach (var ln in info.Content.Split('\n'))
        {
            var runs = new List<(string Text, bool Bold, float Width)>();
            if (prose)
            {
                var parts = ln.Split("**");
                for (int i = 0; i < parts.Length; i++)
                {
                    if (parts[i].Length == 0)
                        continue;
                    bool bold = i % 2 == 1;
                    runs.Add((parts[i], bold, Measure(parts[i], bold)));
                }
            }
            else
            {
                runs.Add((ln, false, ln.Length * _charWidth));
            }
            foreach (var row in WrapHoverRow(runs, HoverMaxWidth - 16, Measure))
            {
                rows.Add(row);
                maxW = Math.Max(maxW, row.Sum(run => run.Width));
            }
        }
        int boxW = Math.Clamp((int)Math.Ceiling(maxW) + 16, (int)(_charWidth * 8), HoverMaxWidth);
        int boxH = (rows.Count + (title is null ? 0 : 1)) * _lineHeight + 8;

        int wy = LineYCol(_hoverAnchorLine, _hoverAnchorStart);
        int px = (int)HoverAnchorX();
        int py = wy + _lineHeight + 2;
        if (py + boxH > _contentRect.Y + _contentRect.Height)
            py = wy - boxH - 2; // flip above the word when no room below
        ClampPopup(ref px, ref py, ref boxW, boxH);

        uint motionState = ctx.SaveState();
        ApplyPopupMotion(ctx, _hoverMotion, px, py);
        var border = info.Severity switch
        {
            DiagnosticSeverity.Error => Tokens.Destructive.Base,
            DiagnosticSeverity.Warning => Tokens.Warning.Base,
            _ => Tokens.Border,
        };
        PaintPopupChrome(ctx, px, py, boxW, boxH, Tokens.RadiusMd, border);
        int ty = py + 4;
        if (title is not null)
        {
            ctx.DrawText(title, FontFamily, _fontSize, 0, Tokens.Foreground, px + 8, ty, boxW - 16, _lineHeight, 0, 1);
            ty += _lineHeight;
        }
        foreach (var runs in rows)
        {
            float x = px + 8;
            foreach (var (t, bold, w) in runs)
            {
                float room = px + boxW - 8 - x;
                if (room <= 0)
                    break;
                ctx.DrawText(t, bodyFont, _fontSize, bold ? 1 : 0, bodyColor, x, ty, room, _lineHeight, 0, 1);
                x += w;
            }
            ty += _lineHeight;
        }
        ctx.RestoreState(motionState);
    }

    private const int HoverMaxWidth = 480;

    // Breaks a hover row at spaces so no line is wider than limit; a single word wider than that keeps its own line.
    private static List<List<(string Text, bool Bold, float Width)>> WrapHoverRow(
        List<(string Text, bool Bold, float Width)> runs,
        float limit,
        Func<string, bool, float> measure
    )
    {
        var lines = new List<List<(string Text, bool Bold, float Width)>> { new() };
        float width = 0;
        if (runs.Sum(run => run.Width) <= limit)
        {
            lines[0].AddRange(runs);
            return lines;
        }
        foreach (var (text, bold, _) in runs)
        {
            var words = text.Split(' ');
            for (int i = 0; i < words.Length; i++)
            {
                var piece = i < words.Length - 1 ? words[i] + " " : words[i];
                if (piece.Length == 0)
                    continue;
                float w = measure(piece, bold);
                if (width + measure(piece.TrimEnd(), bold) > limit && lines[^1].Count > 0)
                {
                    lines.Add([]);
                    width = 0;
                }
                var line = lines[^1];
                if (line.Count > 0 && line[^1].Bold == bold)
                    line[^1] = (line[^1].Text + piece, bold, line[^1].Width + w);
                else
                    line.Add((piece, bold, w));
                width += w;
            }
        }
        return lines;
    }

    /// <summary>The hover info for the word at (line, col), bypassing the dwell timer (test hook).</summary>
    internal HoverInfo? DebugHoverAt(int line, int col)
    {
        if ((uint)line >= (uint)_document.LineCount)
            return null;
        var diag = DiagnosticHover(line, col);
        if (diag is not null)
            return diag;
        var (start, end) = WordRangeAt(line, col);
        if (end <= start)
            return null;
        string s = _document.GetLine(line);
        return QueryHover(
            new HoverContext
            {
                Line = line,
                Column = col,
                Word = s[start..end],
                LineText = s,
                Language = _language,
                LineCount = _document.LineCount,
                GetLine = _document.GetLine,
            }
        );
    }

    /// <summary>Whether a hover tooltip is currently shown (test hook).</summary>
    internal bool DebugHoverActive => _hoverActive;

    /// <summary>The hover popup's Pop motion state (test hook).</summary>
    internal PopupMotion.MotionState DebugHoverMotionState => _hoverMotion.State;

    /// <summary>Force-show a hover at (line, col), bypassing the dwell timer (test hook).</summary>
    internal void DebugShowHover(int line, int col)
    {
        EnsureInputLayout();
        ShowHoverAt(line, col);
    }

    /// <summary>Run the dwell timer's tick now (test hook): the timer only arms under a running message loop.</summary>
    internal void DebugHoverTick() => HoverTick();

    /// <summary>The shown hover's info, or null when none is shown (test hook).</summary>
    internal HoverInfo? DebugHoverInfo => _hoverActive ? _hoverInfo : null;

    private float HoverAnchorX() => ColX(_hoverAnchorLine, _hoverAnchorStart) - _hoverAnchorBack;

    // ── Signature help ──

    /// <summary>Register a signature-help provider, queried while the caret is inside a call's arguments.</summary>
    public void AddSignatureHelpProvider(ISignatureHelpProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _signatureProviders.Add(provider);
    }

    /// <summary>Remove all signature-help providers.</summary>
    public void ClearSignatureHelpProviders() => _signatureProviders.Clear();

    /// <summary>Manually request signature help for the call the caret is inside (VS Code Ctrl+Shift+Space).</summary>
    public void ShowSignatureHelp()
    {
        EnsureInputLayout();
        UpdateSignatureHelp(trigger: true);
    }

    private const int SignatureScanMaxLines = 30;

    // Scan back (across lines, so multi-line calls work) to the unmatched '(' of the enclosing call; report its
    // function name, the active argument index (top-level commas before the caret), and the '(' position so the
    // popup can anchor to the call site. False when the caret isn't inside a named call.
    private bool TryGetCallContext(out string functionName, out int activeParameter, out int parenLine, out int parenCol)
    {
        functionName = "";
        activeParameter = 0;
        parenLine = -1;
        parenCol = -1;
        int depth = 0,
            braces = 0,
            blocks = 0,
            commas = 0,
            line = _caretLine,
            scanned = 0;
        bool lua = _language == CodeLanguage.Lua;
        while (line >= 0 && scanned < SignatureScanMaxLines && parenLine < 0)
        {
            string s = _document.GetLine(line);
            int from = line == _caretLine ? Math.Min(_caretCol, s.Length) - 1 : s.Length - 1;
            for (int i = from; i >= 0; i--)
            {
                char c = s[i];
                if (!IsCodePosition(line, i))
                    continue; // ignore parens/commas inside strings & comments
                // A table constructor or block is one argument: its parens, commas and ';' belong to it, not the call.
                if (c == '}')
                {
                    braces++;
                    continue;
                }
                if (c == '{')
                {
                    if (braces == 0)
                        return false; // the caret is inside the braces themselves
                    braces--;
                    continue;
                }
                if (braces > 0)
                    continue;
                // Lua's blocks are keywords: a closed `function ... end` is one argument, and an open block means the
                // caret is in a body, where the call around the function is not the one being typed.
                if (lua && depth == 0 && IsWordChar(c) && (i == 0 || !IsWordChar(s[i - 1])))
                {
                    int block = LuaBlockWord(s, i, from + 1);
                    if (block > 0)
                        blocks++;
                    else if (block < 0 && blocks-- == 0)
                        return false;
                    if (block != 0)
                        continue;
                }
                if (c == ')')
                    depth++;
                else if (c == '(')
                {
                    if (depth == 0)
                    {
                        parenLine = line;
                        parenCol = i;
                        break;
                    }
                    depth--;
                }
                else if (c == ',' && depth == 0)
                    commas++;
                else if (c == ';')
                    return false; // a statement boundary → the caret isn't inside a call
            }
            line--;
            scanned++;
        }
        if (parenLine < 0)
            return false; // no enclosing '('
        string ps = _document.GetLine(parenLine);
        int end = parenCol;
        while (end > 0 && char.IsWhiteSpace(ps[end - 1]))
            end--;
        int start = end;
        while (start > 0 && IsWordChar(ps[start - 1]))
            start--;
        if (start == end)
            return false; // a grouping paren, not a call
        functionName = ps[start..end];
        activeParameter = commas;
        return true;
    }

    // +1 for a word that closes a Lua block (end, until), -1 for one that opens it (function, if, do, repeat; while and
    // for open theirs with the do), 0 for any other word starting at start and ending before limit.
    private static int LuaBlockWord(string s, int start, int limit)
    {
        int end = start;
        while (end < limit && IsWordChar(s[end]))
            end++;
        return s.AsSpan(start, end - start) switch
        {
            "end" or "until" => 1,
            "function" or "if" or "do" or "repeat" => -1,
            _ => 0,
        };
    }

    private readonly List<IAsyncSignatureHelpProvider> _asyncSignatureProviders = [];
    private AsyncSignatureRequest? _asyncSignature;

    // The argument list one request asked about: the call's name and opening parenthesis.
    private sealed class AsyncSignatureRequest(string function, int parenLine, int parenCol)
    {
        public CancellationTokenSource Cancel { get; } = new();
        public string Function { get; } = function;
        public int ParenLine { get; } = parenLine;
        public int ParenCol { get; } = parenCol;
    }

    /// <summary>
    /// Register a provider whose signature help arrives later. It is asked only when no synchronous provider answered,
    /// and its answer is shown while the caret is still inside the same argument list.
    /// </summary>
    public void AddAsyncSignatureHelpProvider(IAsyncSignatureHelpProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _asyncSignatureProviders.Add(provider);
    }

    private void StartAsyncSignature(SignatureHelpContext context)
    {
        CancelAsyncSignature();
        var request = _asyncSignature = new AsyncSignatureRequest(context.FunctionName, context.CallLine, context.CallColumn);
        foreach (var provider in _asyncSignatureProviders)
        {
            Task<SignatureHelp?> pending;
            try
            {
                pending = provider.GetSignatureHelpAsync(context, request.Cancel.Token);
            }
            catch (Exception)
            {
                continue;
            }
            PostArrival(pending, done => OnAsyncSignatureArrived(request, done));
        }
    }

    private void CancelAsyncSignature()
    {
        if (_asyncSignature is not { } request)
            return;
        _asyncSignature = null;
        request.Cancel.Cancel();
    }

    private void OnAsyncSignatureArrived(AsyncSignatureRequest request, Task<SignatureHelp?> done)
    {
        if (
            !ReferenceEquals(request, _asyncSignature)
            || request.Cancel.IsCancellationRequested
            || !done.IsCompletedSuccessfully
            || done.Result is not { } help
        )
            return;
        CancelAsyncSignature(); // the first non-null answer wins
        if (
            TryGetCallContext(out var func, out var activeParam, out var parenLine, out var parenCol)
            && parenLine == request.ParenLine
            && parenCol == request.ParenCol
            && func == request.Function
        )
            ShowSignature(help, activeParam, parenLine, parenCol);
    }

    /// <summary>The shown signature, or null when none is shown (test hook).</summary>
    internal SignatureHelp? VisibleSignatureForTest => _signatureActive ? _signatureHelp : null;

    private void UpdateSignatureHelp(bool trigger)
    {
        if (_signatureProviders.Count == 0 && _asyncSignatureProviders.Count == 0)
        {
            DismissSignature(); // providers were cleared — drop any shown signature
            return;
        }
        if (!trigger && !_signatureActive)
            return;
        if (!TryGetCallContext(out var func, out var activeParam, out var parenLine, out var parenCol))
        {
            DismissSignature();
            return;
        }
        var ctx = new SignatureHelpContext
        {
            Line = _caretLine,
            Column = _caretCol,
            LineText = _document.GetLine(_caretLine),
            Language = _language,
            FunctionName = func,
            ActiveParameter = activeParam,
            LineCount = _document.LineCount,
            GetLine = _document.GetLine,
            CallLine = parenLine,
            CallColumn = parenCol,
        };
        SignatureHelp? help = null;
        foreach (var provider in _signatureProviders)
        {
            help = provider.GetSignatureHelp(ctx);
            if (help is not null)
                break;
        }
        if (help is null)
        {
            if (_asyncSignatureProviders.Count == 0)
            {
                DismissSignature();
                return;
            }
            // An arrived signature stays up while the caret moves inside its own call; the count is ours to update.
            bool sameCall = _signatureActive && _signatureLine == parenLine && _signatureCol == parenCol;
            if (sameCall)
            {
                _signatureActiveParam = activeParam;
                Invalidate();
            }
            else
            {
                DismissSignature();
            }
            if (trigger || !sameCall)
                StartAsyncSignature(ctx);
            return;
        }
        CancelAsyncSignature();
        ShowSignature(help, activeParam, parenLine, parenCol);
    }

    private void ShowSignature(SignatureHelp help, int activeParam, int parenLine, int parenCol)
    {
        _signatureActive = true;
        _signatureHelp = help;
        _signatureActiveParam = activeParam;
        _signatureLine = parenLine; // anchor the popup to the call's opening parenthesis
        _signatureCol = parenCol;
        OpenPopupMotion(_signatureMotion); // no-op restart while already Entering/Shown — active-param
        // changes (trigger: false, re-evaluated every comma) repaint at full current progress.
        Invalidate();
    }

    private void DismissSignature()
    {
        CancelAsyncSignature();
        if (!_signatureActive)
            return;
        _signatureActive = false;
        ClosePopupMotion(_signatureMotion); // _signatureHelp lingers for PaintSignature through the leave fade
        Invalidate();
    }

    // Clamp a popup rectangle to the text viewport (left of the scrollbar/minimap, within top/bottom).
    private void ClampPopup(ref int px, ref int py, ref int boxW, int boxH)
    {
        int left = _contentRect.X;
        int right = _textX + _viewTextW;
        boxW = Math.Min(boxW, Math.Max(1, right - left));
        px = Math.Clamp(px, left, Math.Max(left, right - boxW));
        int top = _contentRect.Y;
        int bottom = _contentRect.Y + _contentRect.Height;
        py = Math.Clamp(py, top, Math.Max(top, bottom - boxH));
    }

    // The character span of the active parameter within a (single-line) signature label, walked from the first
    // '(' over the top-level argument list — robust against the parameter text recurring in the function name.
    private static (int Start, int Length) ActiveParamSpan(string label, int activeParam)
    {
        int p0 = label.IndexOf('(');
        if (p0 < 0 || activeParam < 0)
            return (-1, 0);
        int depth = 0,
            seg = 0,
            segStart = p0 + 1;
        for (int i = p0 + 1; i < label.Length; i++)
        {
            char c = label[i];
            if (c is '(' or '[' or '{')
                depth++;
            else if (c is ')' or ']' or '}')
            {
                if (depth == 0)
                    return seg == activeParam ? TrimSpan(label, segStart, i) : (-1, 0);
                depth--;
            }
            else if (c == ',' && depth == 0)
            {
                if (seg == activeParam)
                    return TrimSpan(label, segStart, i);
                seg++;
                segStart = i + 1;
            }
        }
        return seg == activeParam ? TrimSpan(label, segStart, label.Length) : (-1, 0);
    }

    private static (int Start, int Length) TrimSpan(string s, int start, int end)
    {
        while (start < end && char.IsWhiteSpace(s[start]))
            start++;
        while (end > start && char.IsWhiteSpace(s[end - 1]))
            end--;
        return (start, end - start);
    }

    private void PaintSignature(IDrawingContext ctx)
    {
        if (_signatureHelp is null)
            return;
        string label = _signatureHelp.Label;
        int boxW = Math.Clamp((int)(label.Length * _charWidth) + 16, (int)(_charWidth * 8), 520);
        int boxH = _lineHeight + 8;

        int px = (int)ColX(_signatureLine, _signatureCol);
        int caretY = LineYCol(_signatureLine, _signatureCol);
        int py = caretY - boxH - 2; // signature help sits above the call site by convention
        if (py < _contentRect.Y)
            py = caretY + _lineHeight + 2; // flip below when no room above
        ClampPopup(ref px, ref py, ref boxW, boxH);

        uint motionState = ctx.SaveState();
        ApplyPopupMotion(ctx, _signatureMotion, px, py);
        PaintPopupChrome(ctx, px, py, boxW, boxH, Tokens.RadiusMd);
        ctx.DrawText(label, FontFamily, _fontSize, 0, Tokens.ForegroundMuted, px + 8, py + 4, boxW - 16, _lineHeight, 0, 1);

        var (aStart, aLen) = ActiveParamSpan(label, _signatureActiveParam);
        if (aLen > 0)
        {
            float ax = px + 8 + aStart * _charWidth;
            string active = label.Substring(aStart, aLen);
            float regularW = aLen * _charWidth;
            // Bold glyphs can be wider than the regular run under them; widen the box rather than clip the last one.
            float boldW = Math.Max(regularW, ctx.MeasureText(active, FontFamily, _fontSize, 1).Width);
            ctx.DrawText(
                active,
                FontFamily,
                _fontSize,
                1,
                Palette.Keyword,
                ax,
                py + 4,
                (int)Math.Ceiling(boldW) + 2,
                _lineHeight,
                0,
                1
            );
        }
        ctx.RestoreState(motionState);
    }

    /// <summary>The active parameter's (start, length) span within the current signature label (test hook).</summary>
    internal (int Start, int Length) DebugActiveParamSpan() =>
        _signatureActive && _signatureHelp is not null ? ActiveParamSpan(_signatureHelp.Label, _signatureActiveParam) : (-1, 0);

    /// <summary>The active signature label, or null when no signature is shown (test hook).</summary>
    internal string? DebugSignatureLabel => _signatureActive ? _signatureHelp?.Label : null;

    /// <summary>The active-parameter index of the shown signature (test hook).</summary>
    internal int DebugSignatureActiveParam => _signatureActiveParam;

    /// <summary>Whether signature help is currently shown (test hook).</summary>
    internal bool DebugSignatureActive => _signatureActive;

    /// <summary>The signature-help popup's Pop motion state (test hook).</summary>
    internal PopupMotion.MotionState DebugSignatureMotionState => _signatureMotion.State;
}

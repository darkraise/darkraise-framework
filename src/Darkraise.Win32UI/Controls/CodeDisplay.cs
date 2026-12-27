namespace Darkraise.Win32UI.Controls;

using System.Globalization;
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
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Controls.Snippets;
using Darkraise.Win32UI.Controls.Symbols;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A syntax-highlighted source-code viewer and editor. Renders monospace text on a sunken code surface
/// with a pinned line-number gutter, a caret, current-line highlight, mouse text selection, a copy
/// button, and its own virtualized vertical + horizontal scrolling. Read-only by default; set
/// <see cref="ReadOnly"/> to <c>false</c> (or build one with <c>View.CodeEditor</c>) to enable full
/// editing: typing, insert/delete, paste/cut, Tab indentation, auto-indent, line operations, comment
/// toggling, and undo/redo.
/// </summary>
/// <remarks>
/// The control owns its viewport (rather than relying on an outer <see cref="ScrollViewer"/>) so it can
/// pin the gutter, paint only the visible lines, and host a caret that follows the scroll offset. The
/// text lives in a <see cref="CodeDocument"/> (edited via <see cref="CodeDocument.ReplaceRange"/>) and is
/// tokenized one line at a time via an <see cref="ISyntaxTokenizer"/>. Each line's start/end state is
/// cached, so an edit re-tokenizes only from the changed line forward, stopping as soon as a line's
/// carry-state matches what it was before (incremental highlighting).
///
/// <para>
/// <b>Sealed chrome (T-5.22):</b> this control's border is theme-radius-owned and NOT customisable. The
/// universal <see cref="Control.CornerRadius"/>, <see cref="Control.BorderThickness"/>, and
/// <see cref="Control.BorderColor"/> knobs that every other box-model control honours are silently
/// ignored here (see <see cref="AllowsChromeOverrides"/>) — CodeDisplay always renders a uniform
/// <see cref="ThemeTokens.RadiusMd"/> corner in the theme <see cref="ThemeTokens.Border"/> colour.
/// <see cref="ShowBorder"/> is the only supported chrome knob: it toggles the border on/off for a
/// full-bleed (borderless) embedding, per design ref C-14.
/// </para>
/// </remarks>
public partial class CodeDisplay : Control, IScrollable, IFrameTickable
{
    // ── Layout constants ──
    private const int BorderW = 1;
    private const int TopPad = 10;
    private const int BottomPad = 6;

    /// <summary>
    /// Gutter kept clear on the trailing edge. Wrapped text derived its column count from the full
    /// text width, so the last column was painted flush against the edge and a glyph wider than the
    /// column average was clipped by it. Reserving a gutter costs one column and gives the text the
    /// same air on the right that <see cref="TopPad"/> gives it above.
    /// </summary>
    private const int RightPad = 8;
    private const int GutterLeftPad = 10;
    private const int GutterRightPad = 18;
    private const int TextLeftPad = 10;
    private const int ScrollbarSize = Scrolling.ScrollbarPainter.StripWidth;
    private const int CopyBtnSize = 28;
    private const int CopyBtnMargin = 8;
    private const int CopyIconSize = 16;
    private const int CaretWidth = 2;
    private const int MaxUndo = 500;
    private const long MultiClickMs = 400;
    private const long AutoScrollIntervalMs = 30;

    private readonly CodeDocument _document = new();
    private CodeLanguage _language = CodeLanguage.PlainText;
    private SyntaxTheme? _customTheme;
    private string? _syntaxThemeName;
    private string? _fontFamily;
    private float _fontSize;

    // A caller or a zoom chose the size; without one it follows the density.
    private bool _fontSizeIsSet;
    private int _fontWeight;
    private int _tabSize = 4;
    private bool _showLineNumbers = true;
    private bool _showCopyButton = true;
    private bool _highlightCurrentLine = true;
    private bool _showBorder = true;
    private bool _showWhitespace;
    private bool _showIndentGuides;
    private int[] _rulers = [];
    private bool _bracketColorization = true;
    private bool _wordWrap;
    private int _wrapColumns = int.MaxValue; // visual columns per wrapped row; MaxValue when wrap is off
    private bool _debugWrapOverride; // tests pin _wrapColumns (otherwise it's derived from the viewport width)
    private bool _showMinimap;
    private int _minimapW; // reserved right-strip width when the minimap is shown (0 otherwise)
    private const int MinimapWidth = 64;
    private bool _stickyScroll;
    private const int StickyMaxHeaders = 5;

    // Nesting depth at the START of each line, counting only code-position brackets; drives bracket-pair colorization.
    // Holds the lines from the top that are known: an edit cuts it after its first line, and paint extends it.
    private readonly List<int> _lineStartDepth = [];

    // Per-line caches, kept in sync line-for-line with the document. _lineEndStates[i] is the tokenizer
    // carry-state AFTER line i — the seam that lets an edit re-tokenize only the changed line and the
    // following lines whose start-state changed, instead of the whole document.
    private readonly List<CodeToken[]> _lineTokens = [];
    private readonly List<CodeToken> _tokenScratch = [];
    private readonly List<TokenizerState> _lineEndStates = [];
    private readonly List<int> _lineCols = [];
    private int _maxLineCols = 1;
    private bool _tokensDirty = true;

    // Metrics (monospace).
    private float _charWidth;
    private int _lineHeight;
    private bool _metricsDirty = true;

    // Scroll offsets (pixels) — eased. The int names stay as read-only properties so the
    // many read sites across the partials need no edit; only writes (below) change.
    private readonly SmoothScroller _vScroller = new();
    private readonly SmoothScroller _hScroller = new();
    private int _scrollX => _hScroller.Offset;
    private int _scrollY => _vScroller.Offset;

    // Resolved layout from the last paint (shared with input handlers so coordinates match).
    private Rectangle _contentRect;
    private int _gutterW;
    private int _textX;
    private int _textTop;
    private int _viewTextW;
    private int _viewTextH;
    private bool _vbar;
    private bool _hbar;
    private int _maxScrollX;
    private int _maxScrollY;
    private (int Width, int Height) _layoutSize;

    // Selection (raw line/column).
    private int _anchorLine,
        _anchorCol,
        _caretLine,
        _caretCol;
    private bool _hasSelection;
    private bool _selecting;

    // Mouse multi-click word/line selection.
    private long _lastClickTick;
    private int _lastClickX,
        _lastClickY;
    private int _clickCount;
    private int _wordAnchorStart = -1,
        _wordAnchorEnd = -1; // word/line span the drag pivots around after a double/triple click

    // Sticky visual column for vertical caret movement (Up/Down/PageUp/PageDown preserve it).
    private int _desiredCol;

    // Additional carets for multi-cursor editing. The "primary" caret is the _anchor*/_caret*/_desiredCol
    // fields above; these are the extra ones. When this list is empty the control behaves exactly as a
    // single-caret editor (every existing code path is unchanged), so multi-cursor adds zero risk to the
    // common case. Each caret carries its own selection anchor and sticky column.
    private readonly List<Caret> _secondaryCarets = [];

    // Expand/shrink selection (Shift+Alt+Right/Left). The stack holds prior selections so Shrink can step
    // back; _lastExpand is the range Expand last produced, used to detect a manual selection change that
    // should reset the ladder.
    private readonly List<(int AnchorLine, int AnchorCol, int CaretLine, int CaretCol, bool HadSelection)> _expandStack = [];
    private (int sL, int sC, int eL, int eC)? _lastExpand;

    // Column (box) selection via Shift+Alt+drag: a caret per line within a visual-column rectangle.
    private bool _boxSelecting;
    private int _boxAnchorLine,
        _boxAnchorVisCol;

    // True while CodeDisplay is editing its own document, so OnDocumentChanged keeps the caret/scroll
    // (the reset there is only for an external full-text replacement via Code/SetText).
    private bool _editing;

    // Caret blink. A dedicated low-frequency timer toggles _caretBlinkOn ~twice a second while focused —
    // deliberately NOT the FrameScheduler, which would repaint the whole window at frame rate. The caret
    // shows solid on any activity (caret move / edit) and resumes blinking after a pause.
    private const int CaretBlinkMs = 530;
    private bool _caretBlink = true;
    private bool _caretBlinkOn = true;
    private System.Threading.Timer? _blinkTimer;

    // Bookmarked line numbers (gutter markers + Next/Previous navigation). Kept in sync with edits that
    // insert or remove lines so a bookmark stays on its line.
    private readonly SortedSet<int> _bookmarks = [];

    // Code folding: line indices that are collapsed region starts. _visibleLines maps visual rows →
    // document line indices, skipping the hidden lines of folded regions; it equals [0..LineCount) when
    // nothing is folded, so LineToRow/RowToLine are the identity and the unfolded path is unchanged.
    private readonly SortedSet<int> _foldedStarts = [];
    private readonly List<int> _visibleLines = []; // document line shown at each visual row (repeats per wrap segment)
    private readonly List<int> _rowStart = []; // segment start raw-col for each visual row (0 unless word-wrapped)
    private readonly List<int> _rowEnd = []; // segment end raw-col for each visual row (line length unless wrapped)
    private bool _visibleDirty = true;

    // Where the view was anchored when the UI scale changed: the top visible document line and which
    // of its wrap segments sat on top. A scale change reflows the text, so the pixel offset alone
    // would land on a different line.
    private (int Line, int Segment)? _scaleAnchor;

    // Undo / redo. Each entry is one logically-undoable edit; consecutive typing or deletes coalesce.
    private readonly List<EditRecord> _undo = [];
    private readonly List<EditRecord> _redo = [];
    private bool _coalesceBroken;

    // Drag-select auto-scroll throttle.
    private long _lastAutoScrollTick;

    // Scrollbar drag + hover (the painters own the drag math and render the hover/drag thumb state).
    private bool _draggingV,
        _draggingH;
    private bool _hoverV,
        _hoverH;

    // Copy button.
    private bool _copyHover;
    private bool _copyPressed;
    private bool _copied;

    // Clipboard access, indirected so editing tests can substitute an in-memory clipboard. ClipboardSet
    // returns whether the write reached the clipboard, so callers can surface a failure instead of
    // silently swallowing it; its default is wired in the constructor because it needs the control's window.
    internal Func<string?> ClipboardGet { get; set; } = () => CodeClipboard.GetText();

    // Separate from ClipboardGet because availability is asked far more often than text is read, and a
    // read opens the clipboard, which is a lock other processes contend for.
    internal Func<bool> ClipboardHasText { get; set; } = CodeClipboard.HasText;
    internal Func<string, bool> ClipboardSet { get; set; }

    // The layout the UI thread types with, indirected so key tests can answer for a layout they load.
    internal Func<nint> KeyboardLayout { get; set; }

    // Search state. Matches are line-local (the query never contains a newline) and kept sorted by
    // (line, col). While a query is active, each undo unit searches again only the lines it edited: _matchChanges holds
    // the changes since the matches were last brought up to date.
    private string _searchQuery = "";
    private bool _searchCaseSensitive;
    private bool _searchWholeWord;
    private bool _searchRegex;
    private Regex? _searchPattern; // null for a plain-text query and for an invalid pattern, which matches nothing
    private readonly List<TextChange> _matchChanges = [];
    private readonly List<(int Line, int Col, int Length)> _matches = [];
    private int _currentMatch = -1;

    // Find/replace bar (code.md:78-82): a real hosted child, attached and arranged manually (the
    // DataGrid.CellHost pattern — CodeDisplay is a plain Control, not a ContainerControl) rather than via
    // Add()/Children. _findBar is created lazily on first show; _findBarMotion drives its top-edge slide
    // (its own PopupMotion instance, ticked alongside the other six in TickPopupMotions); _findBarRestRect
    // is its pinned top-right resting position and _findBarRect is that rect plus the CURRENT slide offset
    // — both recomputed every UpdateLayout pass (CodeDisplay.FindBar.cs) so a real arrange/resize while the
    // bar is mid-slide re-applies the in-flight offset instead of snapping it to rest (the 7.5 lesson).
    private FindReplaceBar? _findBar;
    private readonly PopupMotion _findBarMotion = new();
    private Rectangle _findBarRestRect;
    private Rectangle _findBarRect;

    // Autocomplete (Ctrl+Space). A floating list aggregated from the registered providers (keywords + document
    // words by default, plus any custom providers) matching the prefix; navigated with Up/Down, accepted with
    // Tab/Enter, dismissed with Esc.
    private bool _completionActive;
    private List<CompletionItem> _completionItems = [];
    private int _completionIndex;
    private int _completionLine,
        _completionStartCol;
    private readonly List<ICompletionProvider> _completionProviders =
    [
        new KeywordCompletionProvider(),
        new DocumentWordCompletionProvider(),
    ];
    private readonly PopupMotion _completionMotion = new();

    // Hover tooltips: providers queried when the pointer dwells over a word; the result floats in a popup.
    private readonly List<IHoverProvider> _hoverProviders = [];
    private System.Threading.Timer? _hoverTimer;
    private const int HoverDelayMs = 400;
    private bool _hoverActive;
    private bool _hoverTickPending; // de-dupes HoverTick callbacks already queued to the UI thread
    private HoverInfo? _hoverInfo;
    private int _hoverWordLine = -1,
        _hoverWordStart = -1,
        _hoverWordEnd = -1;
    private int _hoverPointerX,
        _hoverPointerY;
    private readonly PopupMotion _hoverMotion = new();

    // Paint anchor for the hover popup — a snapshot of _hoverWordLine/_hoverWordStart taken when the hover
    // is shown, kept separate from the pending-word-dedup fields above (which DismissHover must keep
    // resetting immediately) so PaintHover still has a position to draw at through the leave fade.
    private int _hoverAnchorLine = -1,
        _hoverAnchorStart = -1;

    // Diagnostics: problems pushed by a host, rendered as squiggles + gutter markers, surfaced on hover, and
    // navigable with F8 / Shift+F8. Kept sorted by (line, start column).
    private readonly List<Diagnostic> _diagnostics = [];

    // Document outline: a symbol tree from the registered providers (built-in indentation heuristic by default),
    // driving Go-to-Symbol (Ctrl+Shift+O) and the breadcrumb scope chain. Recomputed lazily on edit.
    private readonly List<IDocumentSymbolProvider> _symbolProviders = [new IndentSymbolProvider()];
    private IReadOnlyList<DocumentSymbol> _symbols = [];
    private bool _symbolsDirty = true;
    private bool _showBreadcrumbs;

    // Go-to-Symbol quick-pick (Ctrl+Shift+O): a filterable flat list of the outline.
    private bool _symbolPickerActive;
    private string _symbolPickerFilter = "";
    private List<(DocumentSymbol Symbol, int Depth)> _symbolPickerItems = [];
    private int _symbolPickerIndex;
    private readonly PopupMotion _symbolPickerMotion = new();

    // Change (diff) gutter: line-level diff of the document against an optional baseline, shown as gutter bars
    // (added/modified) and deletion carets, navigable with Alt+F5 / Shift+Alt+F5, with a click-to-peek popup.
    private string[]? _baseline;
    private readonly List<DiffHunk> _hunks = [];
    private readonly HashSet<int> _deletionLines = []; // current lines with removed baseline lines just above
    private DocLineView? _docLineView;
    private bool _diffDirty = true;
    private bool _peekActive; // logical: true while the diff peek is open (gates toggle/dismiss semantics)
    private int _peekLine = -1; // anchor line the peek paints at (-1 = none); lingers through the leave fade
    private readonly PopupMotion _diffPeekMotion = new();

    // Signature help: providers queried while the caret is inside a call's argument list (triggered on '(' / ',').
    private readonly List<ISignatureHelpProvider> _signatureProviders = [];
    private bool _signatureActive;
    private SignatureHelp? _signatureHelp;
    private int _signatureActiveParam;
    private int _signatureLine,
        _signatureCol;
    private readonly PopupMotion _signatureMotion = new();

    // Occurrence highlight: every other instance of the word under the caret (whole-word) or the
    // single-line selection (substring). Recomputed only when the signature below changes; suppressed
    // while a search query is active (search highlighting takes over) and painted only while focused.
    private bool _highlightOccurrences = true;
    private readonly List<(int Line, int Col, int Length)> _occurrences = [];
    private (int CaretL, int CaretC, int AnchorL, int AnchorC, bool Sel, bool Search, int Gen, bool On) _occSig = (
        -1,
        -1,
        -1,
        -1,
        false,
        false,
        -1,
        false
    );

    public CodeDisplay()
    {
        UsesBoxModel = true;
        Focusable = true;
        Cursor = CursorType.IBeam;
        // code.md: editor text renders "at Body size 13px", weight 400 for all tokens —
        // hierarchy comes from hue only.
        BindTokens(_ =>
        {
            if (!_fontSizeIsSet)
                ApplyFontSize(DefaultFontSize);
        });
        _fontWeight = Tokens.FontWeightNormal;
        _document.Changed += OnDocumentChanged;
        _vScroller.Moved = OnScrollerMoved;
        _hScroller.Moved = OnScrollerMoved;
        ClipboardSet = text => CodeClipboard.SetText(text, (OwnerWindow ?? FindOwnerWindow())?.Handle ?? Handle);
        KeyboardLayout = () => NativeMethods.GetKeyboardLayout(0);
    }

    // ── Public API ──

    /// <summary>
    /// The source code shown. Replacing it resets scroll, selection, history, and re-tokenizes. After
    /// an edit the first read builds the text from the lines, so read it on the UI thread.
    /// </summary>
    public string Code
    {
        get => _document.Text;
        set => _document.SetText(value);
    }

    /// <summary>The vertical scroll offset in pixels, as painted, for a host that keeps a document's view across a
    /// refresh.</summary>
    public int VerticalScrollOffset
    {
        get => _vScroller.Offset;
        set
        {
            EnsureInputLayout();
            int clamped = Math.Clamp(value, 0, _maxScrollY);
            if (clamped == _vScroller.Offset && !_vScroller.IsAnimating)
                return;
            _vScroller.SnapTo(clamped);
            Invalidate();
        }
    }

    /// <summary>The horizontal scroll offset in pixels, as painted; setting it clamps to the scrollable width.</summary>
    public int HorizontalScrollOffset
    {
        get => _hScroller.Offset;
        set
        {
            EnsureInputLayout();
            int clamped = Math.Clamp(value, 0, _maxScrollX);
            if (clamped == _hScroller.Offset && !_hScroller.IsAnimating)
                return;
            _hScroller.SnapTo(clamped);
            Invalidate();
        }
    }

    /// <summary>Raised when either scroll offset changes — a setter, the wheel, keys, a scrollbar drag, the caret
    /// pulling the view along — once per change, and on each frame of an eased scroll.</summary>
    public event Action? ScrollChanged;

    /// <summary>A background colour per document line, painted behind the text (not the gutter); null leaves a line
    /// untinted. The current-line band and the selection paint over it.</summary>
    public Func<int, Color?>? LineBackground
    {
        get => _lineBackground;
        set
        {
            _lineBackground = value;
            Invalidate();
        }
    }

    private Func<int, Color?>? _lineBackground;

    // Offsets and targets as last reported; the scrollers call back on every move, an unchanged pair is not news.
    private (int V, int H, double VTarget, double HTarget) _reportedScroll;

    private void OnScrollerMoved()
    {
        var now = (_vScroller.Offset, _hScroller.Offset, _vScroller.Target, _hScroller.Target);
        if (now == _reportedScroll)
            return;
        _reportedScroll = now;
        ScrollChanged?.Invoke();
    }

    /// <summary>
    /// Replace the whole text as one undoable edit, for a host refreshing a document from disk. Unlike setting
    /// <see cref="Code"/>, the undo history survives (one Undo brings the old text back), the caret keeps its line and
    /// column (clamped to the new text) and the view keeps its scroll offset. Works on a read-only editor too: the host,
    /// not the user, changes the text. Line breaks are normalised to LF, as the document does for every edit. No-op when
    /// the text is unchanged. Each changing call keeps the whole old and new text in one undo record (up to the editor's
    /// 500-record undo limit), which is the price of an undoable refresh.
    /// </summary>
    public void ReplaceAllText(string text)
    {
        // Normalised before the comparison, so a CRLF copy of the current text is no change.
        text = (text ?? "").Replace("\r\n", "\n").Replace("\r", "\n");
        if (text == _document.Text)
            return;
        EnsureInputLayout();
        int caretLine = _caretLine;
        int caretCol = _caretCol;
        int scrollX = _hScroller.Offset;
        int scrollY = _vScroller.Offset;
        int lastLine = _document.LineCount - 1;
        // One edit over the whole document, as ReplaceAll does, so the refresh is a single undo unit.
        _coalesceBroken = true;
        _deferStateChanged = true;
        try
        {
            // Every live session indexes the old text; setting Code ends them the same way.
            DismissCompletion();
            DismissSignature();
            DismissCodeActions();
            CancelRename();
            EndSnippetSession();
            _expandStack.Clear();
            ApplyEdit(0, 0, lastLine, _document.GetLine(lastLine).Length, text, EditKind.Other);
            MoveCaret(caretLine, caretCol, false);
        }
        finally
        {
            _deferStateChanged = false;
        }
        // ApplyEdit and MoveCaret scroll the caret into view; a refresh must not move the view, so put it back, clamped to
        // the new content once a layout exists.
        if (_lineHeight > 0 && _viewTextH > 0)
        {
            scrollY = Math.Clamp(scrollY, 0, Math.Max(0, VisibleRowCount() * _lineHeight - _viewTextH));
            scrollX = Math.Clamp(scrollX, 0, Math.Max(0, (int)Math.Ceiling(_maxLineCols * _charWidth) - _viewTextW));
        }
        _vScroller.SnapTo(scrollY);
        _hScroller.SnapTo(scrollX);
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>The language used for syntax highlighting.</summary>
    public CodeLanguage Language
    {
        get => _language;
        set
        {
            if (_language == value)
                return;
            _language = value;
            _tokensDirty = true;
            _bracketCacheValid = false; // token kinds drive bracket skip in strings/comments
            ResetLines(_lineStartDepth, 0);
            MarkSymbolsDirty(); // language-aware symbol providers may produce different outlines
            Invalidate();
        }
    }

    /// <summary>
    /// A custom palette, or <c>null</c> to follow the active light/dark theme. Setting this directly
    /// clears any active <see cref="SyntaxThemeName"/> selection, so the two properties resolve as
    /// "whichever was set most recently," not two axes that must be kept in sync.
    /// </summary>
    public SyntaxTheme? SyntaxTheme
    {
        get => _customTheme;
        set
        {
            _customTheme = value;
            _syntaxThemeName = null;
            Invalidate();
        }
    }

    /// <summary>
    /// Convenience over <see cref="SyntaxThemes.TryGet"/>: selects a registry preset by name. Unlike
    /// <see cref="SyntaxTheme"/>, the preset is NOT resolved and stored at assignment time — only the
    /// (canonicalized) name is stored, and <see cref="Palette"/> re-resolves it fresh on every access,
    /// so a named scheme keeps tracking accent/surface/mode switches exactly like the <c>null</c>
    /// default already does (a stored, resolved <see cref="SyntaxTheme"/> instance would otherwise be a
    /// construction-time snapshot that goes stale after a live theme switch). An unknown name (or
    /// <c>null</c>) is a no-op: it clears this selection without touching <see cref="SyntaxTheme"/>, so
    /// resolution falls back to whatever that already holds (or, if that is also <c>null</c>, the
    /// theme-tracked default) rather than clobbering a directly-assigned custom theme. Setting
    /// <see cref="SyntaxTheme"/> directly clears this selection the same way, so the two properties act
    /// as "whichever was set most recently" wins.
    /// </summary>
    public string? SyntaxThemeName
    {
        get => _syntaxThemeName;
        set
        {
            _syntaxThemeName = value is null ? null : CanonicalSchemeName(value);
            Invalidate();
        }
    }

    private static string? CanonicalSchemeName(string name)
    {
        foreach (var candidate in SyntaxThemes.Names)
        {
            if (string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase))
                return candidate;
        }
        return null;
    }

    /// <summary>Show the left line-number gutter (default true).</summary>
    public bool ShowLineNumbers
    {
        get => _showLineNumbers;
        set
        {
            if (_showLineNumbers == value)
                return;
            _showLineNumbers = value;
            Invalidate();
        }
    }

    /// <summary>Show the top-right copy-to-clipboard button (default true).</summary>
    public bool ShowCopyButton
    {
        get => _showCopyButton;
        set
        {
            if (_showCopyButton == value)
                return;
            _showCopyButton = value;
            Invalidate();
        }
    }

    /// <summary>Paint a subtle highlight across the caret's line while focused (default true).</summary>
    public bool HighlightCurrentLine
    {
        get => _highlightCurrentLine;
        set
        {
            if (_highlightCurrentLine == value)
                return;
            _highlightCurrentLine = value;
            Invalidate();
        }
    }

    /// <summary>Draw the 1px surface border (default true). Disable when an outer container frames it.</summary>
    public bool ShowBorder
    {
        get => _showBorder;
        set
        {
            if (_showBorder == value)
                return;
            _showBorder = value;
            InvalidateBoxStyle(animate: false);
            Invalidate();
            RequestHostLayout();
        }
    }

    /// <summary>Render visible glyphs for spaces (·) and tabs (→) (default false).</summary>
    public bool ShowWhitespace
    {
        get => _showWhitespace;
        set
        {
            if (_showWhitespace == value)
                return;
            _showWhitespace = value;
            Invalidate();
        }
    }

    /// <summary>Draw faint vertical guides at each indentation level (default false).</summary>
    public bool ShowIndentGuides
    {
        get => _showIndentGuides;
        set
        {
            if (_showIndentGuides == value)
                return;
            _showIndentGuides = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Columns at which to draw vertical ruler guides (e.g. 80 and 120). Empty by default. Values are
    /// de-duplicated, sorted, and clamped to positive columns.
    /// </summary>
    public IReadOnlyList<int> Rulers
    {
        get => _rulers;
        set
        {
            _rulers = value is null ? [] : value.Where(c => c > 0).Distinct().OrderBy(c => c).ToArray();
            Invalidate();
        }
    }

    /// <summary>Colour matching bracket pairs by nesting depth, VS Code style (default true).</summary>
    public bool BracketColorization
    {
        get => _bracketColorization;
        set
        {
            if (_bracketColorization == value)
                return;
            _bracketColorization = value;
            Invalidate();
        }
    }

    /// <summary>Pin the enclosing scope headers to the top while scrolling (default false).</summary>
    public bool StickyScroll
    {
        get => _stickyScroll;
        set
        {
            if (_stickyScroll == value)
                return;
            _stickyScroll = value;
            Invalidate();
        }
    }

    /// <summary>Show a scaled minimap overview in a right-hand strip (default false).</summary>
    public bool ShowMinimap
    {
        get => _showMinimap;
        set
        {
            if (_showMinimap == value)
                return;
            _showMinimap = value;
            InvalidateAndRelayout();
        }
    }

    /// <summary>Wrap long lines to the viewport width instead of scrolling horizontally (default false).</summary>
    public bool WordWrap
    {
        get => _wordWrap;
        set
        {
            if (_wordWrap == value)
                return;
            _wordWrap = value;
            _hScroller.SnapTo(0);
            _visibleDirty = true;
            InvalidateAndRelayout();
            WordWrapChanged?.Invoke(value);
        }
    }

    /// <summary>Raised whenever <see cref="WordWrap"/> changes, however it changed. The
    /// <see cref="CodeEditorCommand.ToggleWordWrap"/> chord flips the property from inside this
    /// control, so a host that keeps wrap as a saved preference has no other way to hear about it.</summary>
    public event Action<bool>? WordWrapChanged;

    private void InvalidateAndRelayout()
    {
        if (!HasExplicitWidth || !HasExplicitHeight)
            RequestHostLayout();
        Invalidate();
    }

    /// <summary>
    /// Highlight every other occurrence of the word under the caret (whole-word), or of the current
    /// single-line selection (substring), while focused (default true). Suppressed during an active search.
    /// </summary>
    public bool HighlightOccurrences
    {
        get => _highlightOccurrences;
        set
        {
            if (_highlightOccurrences == value)
                return;
            _highlightOccurrences = value;
            Invalidate();
        }
    }

    /// <summary>Blink the caret while focused (default true); when false the caret is steady.</summary>
    public bool CaretBlink
    {
        get => _caretBlink;
        set
        {
            if (_caretBlink == value)
                return;
            _caretBlink = value;
            _caretBlinkOn = true;
            if (value)
                RestartBlink();
            else
                StopBlink();
            Invalidate();
        }
    }

    /// <summary>
    /// When true (the default) the control is a read-only viewer. Set to false to enable editing:
    /// typing, paste/cut, Backspace/Delete, Enter (auto-indent), Tab indentation, line operations,
    /// comment toggling, and undo/redo. Setting it back to true closes what only an editable editor opens:
    /// the completion list, the quick-fix menu, the rename box and a snippet session.
    /// </summary>
    public bool ReadOnly
    {
        get => _readOnly;
        set
        {
            if (_readOnly == value)
                return;
            _readOnly = value;
            if (value)
            {
                DismissCompletion();
                DismissCodeActions();
                CancelRename();
                EndSnippetSession();
            }
            _codeActionsCacheKey = (-1, -1, -1, -1, -1); // a read-only editor gathers none
            Invalidate();
        }
    }

    private bool _readOnly = true;

    /// <summary>When editing, insert spaces for Tab/indent (default true); otherwise insert a tab character.</summary>
    public bool IndentWithSpaces { get; set; } = true;

    /// <summary>
    /// Auto-close brackets and quotes while editing (default true): typing an opener inserts the pair and
    /// places the caret between, a selection is wrapped, a closer types over an existing one, and Backspace
    /// inside an empty pair removes both.
    /// </summary>
    public bool AutoCloseBrackets { get; set; } = true;

    /// <summary>Number of spaces a tab character expands to (default 4).</summary>
    public int TabSize
    {
        get => _tabSize;
        set
        {
            value = Math.Max(1, value);
            if (_tabSize == value)
                return;
            _tabSize = value;
            _tokensDirty = true;
            Invalidate();
        }
    }

    /// <summary>Monospace font family (default <see cref="ThemeTokens.FontFamilyMono"/>).</summary>
    public string FontFamily
    {
        get => _fontFamily ?? ThemeTokens.FontFamilyMono;
        set
        {
            value = string.IsNullOrWhiteSpace(value) ? ThemeTokens.FontFamilyMono : value;
            if (_fontFamily == value)
                return;
            _fontFamily = value;
            _metricsDirty = true;
            Invalidate();
        }
    }

    /// <summary>Font size in DIPs. Until it is set, and again after <see cref="ResetZoom"/>, it is the active density's Body
    /// size (13 at Comfortable) and follows a density change.</summary>
    public float FontSize
    {
        get => _fontSize;
        set
        {
            _fontSizeIsSet = true;
            ApplyFontSize(value);
        }
    }

    private void ApplyFontSize(float value)
    {
        value = Math.Clamp(value, 6f, 96f);
        if (Math.Abs(_fontSize - value) < 0.01f)
            return;
        _fontSize = value;
        _metricsDirty = true;
        Invalidate();
    }

    /// <summary>Font weight as a DWRITE numeric value (100–900; default 400 = Normal, 700 = Bold).</summary>
    public int FontWeight
    {
        get => _fontWeight;
        set
        {
            value = Math.Clamp(value, 100, 900);
            if (_fontWeight == value)
                return;
            _fontWeight = value;
            _metricsDirty = true;
            Invalidate();
        }
    }

    /// <summary>DrawText/MeasureText fontStyle flags: base bold/italic bits plus the explicit weight.</summary>
    private int FontStyleBits(int baseStyle) => baseStyle | (_fontWeight << 16);

    /// <summary>Whether an undo step is available.</summary>
    public bool CanUndo => _undo.Count > 0;

    /// <summary>Whether a redo step is available.</summary>
    public bool CanRedo => _redo.Count > 0;

    /// <summary>
    /// Raised after the caret moves, the selection changes, the document text changes, or undo/redo
    /// availability changes — a single hook a toolbar or status bar can use to refresh itself. Fires
    /// exactly once per change, after all state is consistent. Handlers should treat the control as
    /// read-only (read caret/selection/undo state); mutating the document from a handler is not supported.
    /// </summary>
    public event Action? StateChanged;

    // When set, intermediate StateChanged fires are suppressed so a multi-step operation (e.g. Replace,
    // which edits then re-selects the next match) notifies exactly once, at the end.
    private bool _deferStateChanged;

    private void RaiseStateChanged()
    {
        if (!_deferStateChanged)
            StateChanged?.Invoke();
    }

    /// <summary>Raised when the user presses Ctrl+F — a host can use it to reveal/focus a find bar.</summary>
    public event Action? FindRequested;

    /// <summary>Raised when the user presses Ctrl+H — a host can use it to reveal/focus a replace bar.</summary>
    public event Action? ReplaceRequested;

    /// <summary>Raised when the user presses Ctrl+G — a host can use it to prompt for a line number.</summary>
    public event Action? GoToLineRequested;

    /// <summary>Raised by Ctrl+Shift+O and the context menu's "Go to Symbol" INSTEAD of opening the built-in
    /// picker, once a host handles it: a host with its own symbol navigation takes both over. With no handler
    /// both open the built-in picker, which <see cref="ShowGoToSymbol"/> still opens directly.</summary>
    public event Action? GoToSymbolRequested;

    // A named scheme (SyntaxThemeName) is resolved HERE, on every access, never stored as a built
    // instance -- storing the resolved SyntaxTheme in _customTheme (as an earlier version of this
    // property did) would snapshot it at assignment time, so it would go stale after a live
    // accent/surface/mode switch exactly the way the null (theme-tracked) path never does.
    private SyntaxTheme Palette =>
        _syntaxThemeName is { } schemeName && SyntaxThemes.TryGet(schemeName, out var theme)
            ? theme
            : _customTheme ?? SyntaxTheme.ForTheme(ThemeManager.Theme);

    protected internal override bool WantsTabKey => !ReadOnly && IsFocused;

    protected internal override bool TakesTextInput => true;

    // ── Box model ──

    public override Color GetPaintedBackground() => Tokens.SurfaceSunken;

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.SurfaceSunken,
            BorderColor = Tokens.Border,
            BorderWidth = _showBorder ? BorderW : 0,
            // Theme-radius-owned (see AllowsChromeOverrides below): always Tokens.RadiusMd, never a
            // consumer override.
            Radius = new CornerRadius(Tokens.RadiusMd),
            ClipChildren = true,
            // C-14 (code.md): the bordered/embedded configuration rings on keyboard focus; a
            // full-bleed (borderless) editor's caret + current-line band are the focus signal.
            FocusRing = _showBorder && IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };

    /// <summary>
    /// <see langword="false"/> — <see cref="CodeDisplay"/>'s chrome is sealed. The base
    /// <see cref="Control.CornerRadius"/>, <see cref="Control.BorderThickness"/>, and
    /// <see cref="Control.BorderColor"/> overrides are still settable (they are declared on
    /// <see cref="Control"/>) but silently have NO EFFECT here: <see cref="ComputeBoxStyle"/> always
    /// renders a uniform <see cref="ThemeTokens.RadiusMd"/> corner with the theme <see cref="ThemeTokens.Border"/>
    /// colour, and this override stops <see cref="Control.BuildBoxStyle"/> from layering the universal
    /// knobs on top. <see cref="ShowBorder"/> is unaffected — it is CodeDisplay's own full-bleed on/off
    /// switch (design ref C-14), not a chrome override, so it keeps working.
    /// </summary>
    protected override bool AllowsChromeOverrides => false;

    // ── Measurement / layout ──

    public override Size MeasureOverride(Size available)
    {
        EnsureMetrics();
        EnsureTokens();

        int gutterW = GutterWidth();
        var desired = InflateByBoxInsets(
            new Size(
                gutterW + TextLeftPad + (int)Math.Ceiling(_maxLineCols * _charWidth) + ScrollbarSize,
                VisibleRowCount() * _lineHeight + TopPad + BottomPad
            )
        );

        int w =
            HasExplicitWidth ? AuthoredWidth
            : available.Width is > 0 and < int.MaxValue / 2 ? Math.Min(desired.Width, available.Width)
            : desired.Width;
        int h =
            HasExplicitHeight ? AuthoredHeight
            : available.Height is > 0 and < int.MaxValue / 2 ? Math.Min(desired.Height, available.Height)
            : desired.Height;
        return new Size(w, h);
    }

    private int GutterWidth()
    {
        if (!_showLineNumbers)
            return 0;
        int digits = Math.Max(2, _document.LineCount.ToString(CultureInfo.CurrentCulture).Length);
        return (int)Math.Ceiling(digits * _charWidth) + GutterLeftPad + GutterRightPad;
    }

    private static bool Contains(Rectangle r, int x, int y) => x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;

    private void UpdateLayout(Rectangle content)
    {
        _contentRect = content;
        _layoutSize = (Width, Height);
        _gutterW = GutterWidth();
        _textX = content.X + _gutterW + TextLeftPad;
        int breadcrumbBar = _showBreadcrumbs ? BreadcrumbHeight : 0; // reserve a strip at the top for breadcrumbs
        _textTop = content.Y + TopPad + breadcrumbBar;

        _minimapW = _showMinimap ? MinimapWidth : 0;
        int viewW0 = content.X + content.Width - _minimapW - _textX;
        int viewH0 = content.Height - TopPad - BottomPad - breadcrumbBar;

        // Word wrap: derive the wrap column from the text width (reserving the v-scrollbar so it doesn't
        // oscillate). A changed wrap column invalidates the row segmentation.
        if (_wordWrap && !_debugWrapOverride)
        {
            int cols = Math.Max(1, (int)(Math.Max(0, viewW0 - ScrollbarSize - RightPad) / Math.Max(1f, _charWidth)));
            if (cols != _wrapColumns)
            {
                _wrapColumns = cols;
                _visibleDirty = true;
                DismissHover(); // reflow shifts word positions — drop a now-misaligned hover
            }
        }
        else if (!_wordWrap && _wrapColumns != int.MaxValue)
        {
            _wrapColumns = int.MaxValue;
            _visibleDirty = true;
            DismissHover();
        }

        int lineCount = VisibleRowCount(); // folded lines + wrap segments determine vertical extent
        int contentPixelW = _wordWrap ? 0 : (int)Math.Ceiling(_maxLineCols * _charWidth); // no h-scroll when wrapped
        int contentPixelH = lineCount * _lineHeight;

        _vbar = contentPixelH > viewH0;
        _hbar = contentPixelW > viewW0 - (_vbar ? ScrollbarSize : 0);
        _viewTextW = Math.Max(0, viewW0 - (_vbar ? ScrollbarSize : 0));
        _viewTextH = Math.Max(0, viewH0 - (_hbar ? ScrollbarSize : 0));
        if (!_vbar && contentPixelH > _viewTextH)
        {
            _vbar = true;
            _viewTextW = Math.Max(0, _viewTextW - ScrollbarSize);
        }

        // Wrapped text is CLIPPED to its own wrap width, not to the whole text viewport. PaintLine
        // draws the entire line shifted by the segment's start column and lets the clip show only
        // this segment's slice — so a clip wider than the wrap width let the FOLLOWING segment's
        // first characters bleed onto the end of every wrapped row, which reads as words being cut.
        // Clipping to the wrap width ends each row exactly where its segment ends and leaves
        // RightPad of clear gutter after it.
        if (_wordWrap && _wrapColumns != int.MaxValue)
            _viewTextW = Math.Min(_viewTextW, (int)Math.Ceiling(_wrapColumns * _charWidth));

        _maxScrollX = Math.Max(0, contentPixelW - _viewTextW);
        _maxScrollY = Math.Max(0, contentPixelH - _viewTextH);
        _hScroller.ClampTo(_maxScrollX);
        _vScroller.ClampTo(_maxScrollY);

        if (_scaleAnchor is { } anchor)
        {
            _scaleAnchor = null;
            _vScroller.SnapTo(Math.Clamp(LineSegmentToRow(anchor.Line, anchor.Segment) * _lineHeight, 0, _maxScrollY));
        }

        // Never affects any of the metrics above — the bar is measured/arranged after they're final,
        // and touches only its own fields (decision 1: the bar never influences the editor's own
        // measure/scroll metrics).
        ArrangeFindBar(content);
    }

    private void EnsureMetrics()
    {
        if (!_metricsDirty && _charWidth > 0)
            return;
        var (w, h) = DWriteTextMeasurer.Instance.MeasureText("0", FontFamily, _fontSize, FontStyleBits(0));
        _charWidth = w > 0 ? w : _fontSize * 0.6f;
        _lineHeight = Math.Max((int)Math.Ceiling(h), (int)Math.Ceiling(_fontSize * 1.3f));
        _metricsDirty = false;
    }

    private void OnDocumentChanged(TextChange change)
    {
        DocumentVersion++;
        // An edit off the word's line moves what the asynchronous providers were asked about.
        if (_asyncRequest is { } asked && (!_editing || change.IsReset || !IsOneLineChangeOn(asked.Line, change)))
            CancelAsyncCompletion();
        DismissHover(); // any edit can move/remove the hovered word — drop a stale or pending hover
        DismissPeek();
        DismissSymbolPicker();
        _docGeneration++; // invalidates the bracket-match cache
        DropBracketDepthsBelow(change.StartLine);
        // With one row per line a same-line edit only changes its segment end.
        // Lenses, folds and wrapping can change row membership anywhere.
        if (
            !_visibleDirty
            && !change.IsReset
            && change.OldLineCount == 1
            && change.NewLineCount == 1
            && !_wordWrap
            && _foldedStarts.Count == 0
            && _codeLensByLine.Count == 0
            && _rowEnd.Count == _document.LineCount
        )
            _rowEnd[change.StartLine] = _document.GetLine(change.StartLine).Length;
        else
            _visibleDirty = true;
        _diffDirty = true;
        MarkSymbolsDirty();
        _inlayDirty = true; // inlay hints / code lens are document-derived — recompute on the next paint
        _codeLensDirty = true;
        AdjustBookmarks(change);
        AdjustLineSet(_foldedStarts, change);
        if (_editing)
        {
            IncrementalRetokenize(change);
        }
        else
        {
            // External full-text replacement (Code/SetText): reset the view, caret, history, and search.
            ResetLines(_lineStartDepth, 0);
            _tokensDirty = true;
            _hScroller.SnapTo(0);
            _vScroller.SnapTo(0);
            _hasSelection = false;
            _anchorLine = _anchorCol = _caretLine = _caretCol = 0;
            _desiredCol = 0;
            _undo.Clear();
            _redo.Clear();
            _coalesceBroken = true;
            _searchQuery = "";
            _matches.Clear();
            _currentMatch = -1;
            _completionActive = false;
            _completionItems = [];
            _signatureActive = false;
            _signatureHelp = null;
            _secondaryCarets.Clear();
            _expandStack.Clear();
            _snippetActive = false; // a full-text replacement invalidates every live session
            _snippetStops.Clear();
            _renameActive = false;
            _codeActionMenuActive = false;
            _codeActionItems = [];
        }

        // Keep search highlights in sync with edits while a query is active.
        if (_searchQuery.Length > 0)
        {
            _matchesStale = true;
            _matchChanges.Add(change);
        }
        _hostLayoutStale |= !HasExplicitWidth || !HasExplicitHeight;
        if (_unitDepth == 0)
            RunStalePasses();
        Invalidate();
        // During an edit the caret hasn't moved yet; the terminal MoveCaret / ReselectBlock / Undo
        // raises StateChanged once, after all state is consistent. Only the external-replacement
        // path (Code/SetText, _editing == false) notifies from here.
        if (!_editing)
            RaiseStateChanged();
        if (_unitDepth > 0)
            _unitChanges.Add(change);
        TextChanged?.Invoke(change);
        if (_unitDepth == 0)
            EditApplied?.Invoke([change]);
    }

    /// <summary>Raised after each change to the document — typing, paste, each edit of a multi-caret group, undo,
    /// redo, <see cref="ReplaceLines"/> — and as a reset when <see cref="Code"/> is set. The search matches and the
    /// scroll range are brought up to date once per undo unit, so a handler reads them as they were before it;
    /// <see cref="EditApplied"/> follows them.</summary>
    public event Action<TextChange>? TextChanged;

    /// <summary>
    /// Raised once per undo unit — a single edit, a multi-caret group, <see cref="ReplaceLines"/>,
    /// <see cref="ReplaceLinesBatch"/>, an undo, a redo — after its last <see cref="TextChanged"/> and once the edit has
    /// placed its caret. The list holds the unit's changes in the order the document applied them, each in the
    /// coordinates of the document just before it. Setting <see cref="Code"/> raises it with one reset. A command that
    /// moves the caret again after its edit (an auto-closed pair, a wrapped selection, a reindent, a search replace) does
    /// so after this event; <see cref="StateChanged"/> reports the caret's last position.
    /// </summary>
    public event Action<IReadOnlyList<TextChange>>? EditApplied;

    /// <summary>The control's document, for reading lines without joining the whole text.</summary>
    internal CodeDocument TextDocument => _document;

    protected internal override void OnResize()
    {
        base.OnResize();
        Invalidate();
    }

    protected override void OnDisposing()
    {
        _document.Changed -= OnDocumentChanged;
        CancelAsyncCompletion();
        CancelAsyncHover();
        CancelAsyncSignature();
        CancelAsyncDefinition();
        CancelPendingPrefix(); // also the arbiter subscription an armed prefix holds
        // Make BlinkTick a no-op for any callback already queued (via BeginInvoke) before disposal: its
        // gate checks _caretBlink first, so clearing it here is reliable even though IsFocused may not be
        // cleared at teardown. Then stop and release the timer.
        _caretBlink = false;
        _blinkTimer?.Dispose();
        _blinkTimer = null;
        _hoverActive = false; // gate any queued HoverTick before teardown
        _hoverTimer?.Dispose();
        _hoverTimer = null;
        DisposeFindBar();
        base.OnDisposing();
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        bool v = _vScroller.Tick(deltaMs, _maxScrollY);
        bool h = _hScroller.Tick(deltaMs, _maxScrollX);
        bool popupsAnimating = TickPopupMotions(deltaMs);
        Invalidate();
        if (!v && !h && !popupsAnimating)
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
    }

    // code.md:131-133 — "editor overlays" Pop 150ms in / 90ms out through the Entrance/Exit curves; the
    // six intelligence popups share one PopupMotion state machine instead of six bespoke copies. Ticked
    // from the same per-window frame timer the scroll momentum above already rides. Durations are read
    // live from Tokens every tick (never snapshotted), so a later reduced-motion phase (Task 5.3) applies
    // immediately to whatever popup is mid-flight.
    private bool TickPopupMotions(float deltaMs)
    {
        float enterMs = ThemeTokens.MotionStateMs;
        float exitMs = enterMs * ThemeTokens.MotionExitFactor;

        if (_completionMotion.Tick(deltaMs, enterMs, exitMs))
            _completionItems = [];
        if (_hoverMotion.Tick(deltaMs, enterMs, exitMs))
        {
            _hoverInfo = null;
            _hoverAnchorLine = _hoverAnchorStart = -1;
        }
        if (_signatureMotion.Tick(deltaMs, enterMs, exitMs))
            _signatureHelp = null;
        if (_codeActionMotion.Tick(deltaMs, enterMs, exitMs))
            _codeActionItems = [];
        if (_symbolPickerMotion.Tick(deltaMs, enterMs, exitMs))
            _symbolPickerItems = [];
        if (_diffPeekMotion.Tick(deltaMs, enterMs, exitMs))
            _peekLine = -1;

        // code.md:132 — the find bar Slides 180ms in / ~110ms out (ThemeTokens.MotionOpenMs / MotionExitFactor),
        // NOT the shared 150ms/90ms enterMs/exitMs the six popups above use.
        float barEnterMs = ThemeTokens.MotionOpenMs;
        float barExitMs = barEnterMs * ThemeTokens.MotionExitFactor;
        if (_findBarMotion.Tick(deltaMs, barEnterMs, barExitMs) && _findBar is not null)
            _findBar.Visible = false;

        return _completionMotion.IsAnimating
            || _hoverMotion.IsAnimating
            || _signatureMotion.IsAnimating
            || _codeActionMotion.IsAnimating
            || _symbolPickerMotion.IsAnimating
            || _diffPeekMotion.IsAnimating
            || _findBarMotion.IsAnimating;
    }

    // Start (or resume) a popup's Pop entrance/exit and make sure the owner window's FrameScheduler is
    // ticking it — mirrors the scroll-momentum registration in IScrollable.HandleScroll above
    // (RegisterContinuous is idempotent, so redundant calls are harmless).
    private void OpenPopupMotion(PopupMotion motion)
    {
        motion.Open();
        (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
    }

    private void ClosePopupMotion(PopupMotion motion)
    {
        motion.Close();
        (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
    }

    internal int ScrollYForTest => _vScroller.Offset;
    internal int MaxScrollYForTest => _maxScrollY;

    /// <summary>The document line at the top of the view, and which of its wrap segments.</summary>
    internal (int Line, int Segment) TopVisibleAnchorForTest => CurrentTopAnchor();

    private (int Line, int Segment) CurrentTopAnchor()
    {
        if (_lineHeight <= 0)
            return (0, 0);
        int row = _vScroller.Offset / _lineHeight;
        int line = RowToLine(row);
        return (line, Math.Max(0, row - LineToRow(line)));
    }

    protected internal override void OnUiScaleChanged()
    {
        base.OnUiScaleChanged();
        // Read the anchor while the OLD row table still stands: UpdateLayout rebuilds it on the next
        // paint, and by then this offset means a different line. No metrics yet means nothing to
        // anchor and a division by zero if we tried.
        if (_lineHeight > 0)
            _scaleAnchor = CurrentTopAnchor();
        // Drawn at the old scale, with no reopen path of their own.
        DismissCompletion();
        DismissCodeActions();
        DismissSignature();
        DismissHover();
    }

    /// <summary>Records what each whole-document pass costs; null, the default, records nothing.</summary>
    internal CodePassTimings? PassTimingsForTest { get; set; }

    internal bool IsScrollAnimatingForTest => _vScroller.IsAnimating || _hScroller.IsAnimating;

    /// <summary>The copy-button "copied" confirmation state — set only when the clipboard write succeeded.</summary>
    internal bool CopiedForTest => _copied;

    internal void LayoutForTest() => EnsureInputLayout();
}

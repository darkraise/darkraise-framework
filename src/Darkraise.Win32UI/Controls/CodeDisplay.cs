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
/// </remarks>
public class CodeDisplay : Control, IScrollable
{
    // ── Layout constants ──
    private const int BorderW = 1;
    private const int TopPad = 6;
    private const int BottomPad = 6;
    private const int GutterLeftPad = 10;
    private const int GutterRightPad = 12;
    private const int TextLeftPad = 10;
    private const int ScrollbarSize = 10;
    private const int ScrollbarMinThumb = 24;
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
    private string _fontFamily = "Consolas";
    private float _fontSize = 13f;
    private int _tabSize = 4;
    private bool _showLineNumbers = true;
    private bool _showCopyButton = true;
    private bool _highlightCurrentLine = true;
    private bool _showBorder = true;
    private int _cornerRadius = -1; // -1 → theme RadiusMd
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

    // Nesting depth at the START of each line, counting only code-position brackets. Rebuilt lazily when the
    // document or language changes; drives bracket-pair colorization.
    private readonly List<int> _lineStartDepth = [];
    private bool _bracketDepthsDirty = true;

    // Per-line caches, kept in sync line-for-line with the document. _lineEndStates[i] is the tokenizer
    // carry-state AFTER line i — the seam that lets an edit re-tokenize only the changed line and the
    // following lines whose start-state changed, instead of the whole document.
    private readonly List<List<CodeToken>> _lineTokens = [];
    private readonly List<TokenizerState> _lineEndStates = [];
    private readonly List<int> _lineCols = [];
    private int _maxLineCols = 1;
    private bool _tokensDirty = true;

    // Metrics (monospace).
    private float _charWidth;
    private int _lineHeight;
    private bool _metricsDirty = true;

    // Scroll offsets (pixels).
    private int _scrollX;
    private int _scrollY;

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

    // Undo / redo. Each entry is one logically-undoable edit; consecutive typing or deletes coalesce.
    private readonly List<EditRecord> _undo = [];
    private readonly List<EditRecord> _redo = [];
    private bool _coalesceBroken;

    // Drag-select auto-scroll throttle.
    private long _lastAutoScrollTick;

    // Scrollbar drag.
    private bool _draggingV,
        _draggingH;
    private int _dragStart,
        _dragStartScroll;

    // Copy button.
    private bool _copyHover;
    private bool _copied;

    // Clipboard access, indirected so editing tests can substitute an in-memory clipboard.
    internal Func<string?> ClipboardGet { get; set; } = CodeClipboard.GetText;
    internal Action<string> ClipboardSet { get; set; } = t => CodeClipboard.SetText(t);

    // Search state. Matches are line-local (the query never contains a newline) and kept sorted by
    // (line, col); they are recomputed on every document change while a query is active.
    private string _searchQuery = "";
    private bool _searchCaseSensitive;
    private bool _searchWholeWord;
    private bool _searchRegex;
    private readonly List<(int Line, int Col, int Length)> _matches = [];
    private int _currentMatch = -1;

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

    // Change (diff) gutter: line-level diff of the document against an optional baseline, shown as gutter bars
    // (added/modified) and deletion carets, navigable with Alt+F5 / Shift+Alt+F5, with a click-to-peek popup.
    private string[]? _baseline;
    private readonly List<DiffHunk> _hunks = [];
    private readonly HashSet<int> _deletionLines = []; // current lines with removed baseline lines just above
    private DocLineView? _docLineView;
    private bool _diffDirty = true;
    private int _peekLine = -1; // current line whose original-text peek is shown (-1 = none)

    // Signature help: providers queried while the caret is inside a call's argument list (triggered on '(' / ',').
    private readonly List<ISignatureHelpProvider> _signatureProviders = [];
    private bool _signatureActive;
    private SignatureHelp? _signatureHelp;
    private int _signatureActiveParam;
    private int _signatureLine,
        _signatureCol;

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
        _document.Changed += OnDocumentChanged;
    }

    // ── Public API ──

    /// <summary>The source code shown. Replacing it resets scroll, selection, history, and re-tokenizes.</summary>
    public string Code
    {
        get => _document.Text;
        set => _document.SetText(value);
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
            _bracketDepthsDirty = true;
            _symbolsDirty = true; // language-aware symbol providers may produce different outlines
            Invalidate();
        }
    }

    /// <summary>A custom palette, or <c>null</c> to follow the active light/dark theme.</summary>
    public SyntaxTheme? SyntaxTheme
    {
        get => _customTheme;
        set
        {
            _customTheme = value;
            Invalidate();
        }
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
        }
    }

    /// <summary>Corner radius of the code surface; -1 (default) uses the theme's medium radius.</summary>
    public int CornerRadius
    {
        get => _cornerRadius;
        set
        {
            if (_cornerRadius == value)
                return;
            _cornerRadius = value;
            InvalidateBoxStyle(animate: false);
            Invalidate();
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
            _scrollX = 0;
            _visibleDirty = true;
            InvalidateAndRelayout();
        }
    }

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
    /// comment toggling, and undo/redo.
    /// </summary>
    public bool ReadOnly { get; set; } = true;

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

    /// <summary>Monospace font family (default <c>Consolas</c>).</summary>
    public string FontFamily
    {
        get => _fontFamily;
        set
        {
            value = string.IsNullOrWhiteSpace(value) ? "Consolas" : value;
            if (_fontFamily == value)
                return;
            _fontFamily = value;
            _metricsDirty = true;
            Invalidate();
        }
    }

    /// <summary>Font size in DIPs (default 13).</summary>
    public float FontSize
    {
        get => _fontSize;
        set
        {
            value = Math.Clamp(value, 6f, 96f);
            if (Math.Abs(_fontSize - value) < 0.01f)
                return;
            _fontSize = value;
            _metricsDirty = true;
            Invalidate();
        }
    }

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

    private SyntaxTheme Palette => _customTheme ?? SyntaxTheme.ForTheme(ThemeManager.Theme);

    protected internal override bool WantsTabKey => !ReadOnly && IsFocused;

    // ── Box model ──

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.SurfaceSunken,
            BorderColor = Tokens.Border,
            BorderWidth = _showBorder ? BorderW : 0,
            Radius = new CornerRadius(_cornerRadius >= 0 ? _cornerRadius : Tokens.RadiusMd),
            ClipChildren = true,
        };

    // ── Measurement / layout ──

    public override Size MeasureOverride(Size available)
    {
        EnsureMetrics();
        EnsureTokens();

        int gutterW = GutterWidth();
        int desiredW = gutterW + TextLeftPad + (int)Math.Ceiling(_maxLineCols * _charWidth) + ScrollbarSize + BorderW * 2;
        int desiredH = VisibleRowCount() * _lineHeight + TopPad + BottomPad + BorderW * 2;

        int w =
            HasExplicitWidth ? Width
            : available.Width is > 0 and < int.MaxValue / 2 ? Math.Min(desiredW, available.Width)
            : desiredW;
        int h =
            HasExplicitHeight ? Height
            : available.Height is > 0 and < int.MaxValue / 2 ? Math.Min(desiredH, available.Height)
            : desiredH;
        return new Size(w, h);
    }

    private int GutterWidth()
    {
        if (!_showLineNumbers)
            return 0;
        int digits = Math.Max(2, _document.LineCount.ToString().Length);
        return (int)Math.Ceiling(digits * _charWidth) + GutterLeftPad + GutterRightPad;
    }

    private Rectangle InnerBox() => new(BorderW, BorderW, Math.Max(0, Width - BorderW * 2), Math.Max(0, Height - BorderW * 2));

    private static bool Contains(Rectangle r, int x, int y) => x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;

    private void UpdateLayout(Rectangle content)
    {
        _contentRect = content;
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
            int cols = Math.Max(1, (int)(Math.Max(0, viewW0 - ScrollbarSize) / Math.Max(1f, _charWidth)));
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

        _maxScrollX = Math.Max(0, contentPixelW - _viewTextW);
        _maxScrollY = Math.Max(0, contentPixelH - _viewTextH);
        _scrollX = Math.Clamp(_scrollX, 0, _maxScrollX);
        _scrollY = Math.Clamp(_scrollY, 0, _maxScrollY);
    }

    private void EnsureMetrics()
    {
        if (!_metricsDirty && _charWidth > 0)
            return;
        var (w, h) = DWriteTextMeasurer.Instance.MeasureText("0", _fontFamily, _fontSize, 0);
        _charWidth = w > 0 ? w : _fontSize * 0.6f;
        _lineHeight = Math.Max((int)Math.Ceiling(h), (int)Math.Ceiling(_fontSize * 1.3f));
        _metricsDirty = false;
    }

    // ── Tokenization ──

    private void EnsureTokens()
    {
        if (!_tokensDirty)
            return;
        FullRetokenize();
    }

    private void FullRetokenize()
    {
        var tokenizer = SyntaxTokenizers.For(_language);
        int n = _document.LineCount;
        _lineTokens.Clear();
        _lineEndStates.Clear();
        _lineCols.Clear();
        _maxLineCols = 1;

        var state = default(TokenizerState);
        for (int i = 0; i < n; i++)
        {
            var list = new List<CodeToken>();
            int cols = TokenizeLine(tokenizer, i, ref state, list);
            _lineTokens.Add(list);
            _lineEndStates.Add(state);
            _lineCols.Add(cols);
            _maxLineCols = Math.Max(_maxLineCols, cols);
        }
        _tokensDirty = false;
    }

    /// <summary>
    /// Splice the per-line caches to match an edit and re-tokenize only from the changed line forward,
    /// stopping once a line's carry-state matches what it was before the edit (downstream is untouched).
    /// </summary>
    private void IncrementalRetokenize(TextChange change)
    {
        if (_tokensDirty || change.IsReset || _lineEndStates.Count == 0)
        {
            _tokensDirty = true;
            FullRetokenize();
            return;
        }

        int start = Math.Clamp(change.StartLine, 0, _lineTokens.Count - 1);
        int removeCount = Math.Min(change.OldLineCount, _lineTokens.Count - start);
        _lineTokens.RemoveRange(start, removeCount);
        _lineEndStates.RemoveRange(start, removeCount);
        _lineCols.RemoveRange(start, removeCount);
        for (int i = 0; i < change.NewLineCount; i++)
        {
            _lineTokens.Insert(start + i, []);
            _lineEndStates.Insert(start + i, default);
            _lineCols.Insert(start + i, 0);
        }

        var tokenizer = SyntaxTokenizers.For(_language);
        int firstStable = start + change.NewLineCount; // first line that existed before the edit
        var state = start == 0 ? default : _lineEndStates[start - 1];
        int n = _document.LineCount;
        for (int i = start; i < n; i++)
        {
            TokenizerState? prevEnd = i >= firstStable ? _lineEndStates[i] : null;
            var list = _lineTokens[i];
            list.Clear();
            int cols = TokenizeLine(tokenizer, i, ref state, list);
            _lineEndStates[i] = state;
            _lineCols[i] = cols;
            if (i >= firstStable && prevEnd is { } pe && state == pe)
                break; // carry-state converged — following lines are unaffected
        }
        RecomputeMaxCols();
    }

    private int TokenizeLine(ISyntaxTokenizer tokenizer, int index, ref TokenizerState state, List<CodeToken> into)
    {
        string line = _document.GetLine(index);
        try
        {
            tokenizer.Tokenize(line, ref state, into);
        }
        catch
        {
            // A misbehaving tokenizer must never break rendering — fall back to plain text.
            into.Clear();
            if (line.Length > 0)
                into.Add(new CodeToken(0, line.Length, TokenKind.Default));
        }
        return VisualColumn(line, line.Length);
    }

    private void RecomputeMaxCols()
    {
        int max = 1;
        for (int i = 0; i < _lineCols.Count; i++)
            if (_lineCols[i] > max)
                max = _lineCols[i];
        _maxLineCols = max;
    }

    /// <summary>Canonical dump of every line's tokens and carry-state — lets tests compare the
    /// incrementally-maintained cache against a fresh full rebuild.</summary>
    internal string DebugTokenSnapshot()
    {
        EnsureTokens();
        var sb = new StringBuilder();
        for (int i = 0; i < _lineTokens.Count; i++)
        {
            sb.Append(i).Append(':');
            foreach (var t in _lineTokens[i])
                sb.Append(t.Start).Append(',').Append(t.Length).Append(',').Append((int)t.Kind).Append(';');
            sb.Append('|').Append(_lineEndStates[i].Context).Append(',').Append(_lineEndStates[i].Data);
            sb.Append('/').Append(_lineCols[i]).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>Force a from-scratch retokenization (ground truth for incremental-parity tests).</summary>
    internal void DebugForceFullRetokenize()
    {
        _tokensDirty = true;
        FullRetokenize();
    }

    /// <summary>Resolve the bracket pair adjacent to the caret (test hook for bracket matching).</summary>
    internal bool DebugBracketMatch(out (int Line, int Col) a, out (int Line, int Col) b)
    {
        EnsureTokens();
        return TryGetBracketMatch(out a, out b);
    }

    // ── Tab-aware column math (monospace ⇒ exact, no DirectWrite hit-testing needed) ──

    private int VisualColumn(string line, int rawIndex)
    {
        int col = 0;
        int end = Math.Min(rawIndex, line.Length);
        for (int i = 0; i < end; i++)
            col += line[i] == '\t' ? _tabSize - col % _tabSize : 1;
        return col;
    }

    private int RawIndexFromVisualColumn(string line, int targetCol)
    {
        int col = 0;
        for (int i = 0; i < line.Length; i++)
        {
            if (col >= targetCol)
                return i;
            col += line[i] == '\t' ? _tabSize - col % _tabSize : 1;
        }
        return line.Length;
    }

    // ── Painting ──

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        EnsureMetrics();
        EnsureTokens();
        UpdateLayout(contentArea);

        var palette = Palette;

        // Iterate VISUAL ROWS; map each to a document line (identity when nothing is folded). firstLine/lastLine
        // are the document-line range currently visible, used by the line-filtered painters.
        int rowCount = VisibleRowCount();
        int firstRow = Math.Max(0, _scrollY / _lineHeight);
        int lastRow = Math.Min(rowCount - 1, (_scrollY + _viewTextH) / _lineHeight);
        int firstLine = RowToLine(firstRow);
        int lastLine = RowToLine(lastRow);

        // Text region (clipped so long lines and selection never bleed into the gutter/scrollbars).
        if (_viewTextW > 0 && _viewTextH > 0)
        {
            ctx.SetClip(_textX, _textTop, _viewTextW, _viewTextH);

            // Multi-cursor: paint every caret and its selection. These single-caret affordances (current-line
            // glow, occurrence highlight, bracket match) are suppressed while multiple carets are active.
            var multiCarets = HasMultipleCarets ? AllCarets() : null;

            bool bracketColors = _bracketColorization && Palette.BracketColors is { Length: > 0 };
            if (bracketColors)
                EnsureBracketDepths();

            if (
                HighlightCurrentLine
                && IsFocused
                && !_hasSelection
                && !HasMultipleCarets
                && _caretLine >= firstLine
                && _caretLine <= lastLine
            )
            {
                int hy = LineYCol(_caretLine, _caretCol);
                ctx.FillRectangle(_textX, hy, _viewTextW, _lineHeight, palette.CurrentLine);
            }

            if (IsFocused && !HasMultipleCarets && GetOccurrences().Count > 0)
                PaintOccurrences(ctx, firstLine, lastLine, palette);

            PaintMatches(ctx, firstLine, lastLine, palette);

            for (int row = firstRow; row <= lastRow; row++)
            {
                int line = RowToLine(row);
                int y = _textTop - _scrollY + row * _lineHeight;
                if (IsLensRow(row))
                {
                    PaintCodeLensRow(ctx, line, y, palette); // reserved annotation row above the line
                    continue;
                }
                int segStart = _rowStart[row];
                // Horizontal origin offset for a wrapped continuation row (0 for a normal/first-segment row).
                // The text clip then naturally shows only this segment's slice of the line.
                int segBase = segStart == 0 ? 0 : VisualColumn(_document.GetLine(line), segStart);
                if (multiCarets is null)
                {
                    PaintSelection(ctx, line, y, palette, segBase);
                }
                else
                {
                    foreach (var c in multiCarets)
                        if (c.HasSelection)
                        {
                            var (sL, sC, eL, eC) = c.Ordered();
                            PaintSelectionRange(ctx, line, y, palette, sL, sC, eL, eC, segBase);
                        }
                }
                if (_showIndentGuides && segStart == 0)
                    PaintIndentGuides(ctx, line, y, palette);
                PaintLine(ctx, line, y, palette, segBase);
                if (bracketColors)
                    PaintBracketColors(ctx, line, y, palette, segBase);
                if (_inlayProviders.Count > 0)
                    PaintInlayHints(ctx, line, y, segStart, _rowEnd[row], segBase);
                if (_showWhitespace)
                    PaintWhitespace(ctx, line, y, palette, segBase);
                if (_diagnostics.Count > 0)
                    PaintDiagnosticSquiggles(ctx, line, y, segStart, _rowEnd[row]);
                if (IsFolded(line))
                    PaintFoldIndicator(ctx, line, y, palette);
            }
            if (_rulers.Length > 0)
                PaintRulers(ctx, palette);
            if (IsFocused && !_hasSelection && !HasMultipleCarets && GetBracketMatch(out var bracketA, out var bracketB))
            {
                DrawBracketOutline(ctx, bracketA, firstLine, lastLine, palette);
                DrawBracketOutline(ctx, bracketB, firstLine, lastLine, palette);
            }
            if (IsFocused && _caretBlinkOn)
            {
                if (multiCarets is null)
                {
                    DrawCaret(ctx, _caretLine, _caretCol, firstLine, lastLine, palette);
                }
                else
                {
                    foreach (var c in multiCarets)
                        DrawCaret(ctx, c.CaretLine, c.CaretCol, firstLine, lastLine, palette);
                }
            }
            ctx.ResetClip();
        }

        // Gutter (pinned — unaffected by horizontal scroll).
        if (_showLineNumbers && _gutterW > 0)
        {
            ctx.SetClip(contentArea.X, contentArea.Y, _gutterW, contentArea.Height);
            int numRight = contentArea.X + _gutterW - GutterRightPad;
            int numLeft = contentArea.X + GutterLeftPad;
            for (int row = firstRow; row <= lastRow; row++)
            {
                if (IsLensRow(row))
                    continue; // the annotation row borrows no gutter (no line number / marker)
                int line = RowToLine(row);
                int y = _textTop - _scrollY + row * _lineHeight;
                bool active = IsFocused && line == _caretLine;
                if (_baseline is not null)
                    PaintChangeGutter(ctx, line, y, contentArea, palette); // change bar first; markers draw on top
                if (_bookmarks.Count > 0 && _bookmarks.Contains(line))
                {
                    int mh = Math.Min(_lineHeight - 4, 12);
                    int my = y + (_lineHeight - mh) / 2;
                    ctx.FillRoundedRect(contentArea.X + 2, my, 3, mh, 1.5f, Tokens.Primary.Base);
                }
                if (_diagnostics.Count > 0 && TryLineSeverity(line, out var lineSev))
                {
                    int dia = Math.Min(_lineHeight - 6, 8);
                    int dy = y + (_lineHeight - dia) / 2;
                    ctx.FillEllipse(contentArea.X + 5, dy, dia, dia, SeverityColor(lineSev));
                }
                if (IsFoldable(line))
                {
                    const int chev = 9;
                    float fx = contentArea.X + _gutterW - GutterRightPad + 2;
                    float fy = y + (_lineHeight - chev) / 2f;
                    IconPainter.Stroke(
                        ctx,
                        IsFolded(line) ? IconKind.ChevronRight : IconKind.ChevronDown,
                        fx,
                        fy,
                        chev,
                        palette.Gutter,
                        1.5f
                    );
                }
                ctx.DrawText(
                    (line + 1).ToString(),
                    _fontFamily,
                    _fontSize,
                    0,
                    active ? palette.GutterActive : palette.Gutter,
                    numLeft,
                    y,
                    numRight - numLeft,
                    _lineHeight,
                    hAlign: 2,
                    vAlign: 1
                );
            }
            ctx.ResetClip();

            // Subtle separator between gutter and text.
            ctx.FillRectangle(contentArea.X + _gutterW, contentArea.Y, 1, contentArea.Height, Tokens.BorderSubtle);
        }

        if (_stickyScroll)
            PaintStickyHeaders(ctx, contentArea, palette);
        if (_showBreadcrumbs)
            PaintBreadcrumbs(ctx, contentArea);
    }

    // ── Bracket-pair colorization ──

    private static bool IsOpenBracket(char c) => c is '(' or '[' or '{';

    private static bool IsCloseBracket(char c) => c is ')' or ']' or '}';

    // Nesting depth (code-position brackets only) at the start of each line. Recomputed lazily once per
    // edit/language change; reused across repaints.
    private void EnsureBracketDepths()
    {
        if (!_bracketDepthsDirty)
            return;
        EnsureTokens();
        _lineStartDepth.Clear();
        int depth = 0;
        int n = _document.LineCount;
        for (int line = 0; line < n; line++)
        {
            _lineStartDepth.Add(depth);
            string s = _document.GetLine(line);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (IsOpenBracket(c) && IsCodePosition(line, i))
                    depth++;
                else if (IsCloseBracket(c) && IsCodePosition(line, i))
                    depth = Math.Max(0, depth - 1);
            }
        }
        _bracketDepthsDirty = false;
    }

    // Overdraw each code-position bracket on the line in its nesting-depth colour (matching opener/closer
    // share a colour). Drawn on top of the normal token glyph, so it never disturbs layout.
    private void PaintBracketColors(IDrawingContext ctx, int lineIndex, int y, SyntaxTheme palette, int segBase = 0)
    {
        var colors = palette.BracketColors;
        if (colors is null || colors.Length == 0 || (uint)lineIndex >= (uint)_lineStartDepth.Count)
            return;

        string s = _document.GetLine(lineIndex);
        float right = _textX + _viewTextW;
        int depth = _lineStartDepth[lineIndex];
        int visCol = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\t')
            {
                visCol += _tabSize - visCol % _tabSize;
                continue;
            }
            bool open = IsOpenBracket(c);
            bool close = IsCloseBracket(c);
            if ((open || close) && IsCodePosition(lineIndex, i))
            {
                int colorIdx;
                if (open)
                {
                    colorIdx = depth;
                    depth++;
                }
                else
                {
                    depth = Math.Max(0, depth - 1);
                    colorIdx = depth;
                }
                float x = _textX - _scrollX + (visCol - segBase) * _charWidth + InlayShift(lineIndex, i);
                if (x + _charWidth >= _textX && x <= right)
                    ctx.DrawText(
                        c.ToString(),
                        _fontFamily,
                        _fontSize,
                        0,
                        colors[colorIdx % colors.Length],
                        x,
                        y,
                        _charWidth,
                        _lineHeight,
                        0,
                        1
                    );
            }
            visCol++;
        }
    }

    /// <summary>Bracket nesting depth at the start of each line (test hook for colorization).</summary>
    internal IReadOnlyList<int> DebugLineStartDepths()
    {
        EnsureBracketDepths();
        return _lineStartDepth;
    }

    private void PaintLine(IDrawingContext ctx, int lineIndex, int y, SyntaxTheme palette, int segBase = 0)
    {
        string line = _document.GetLine(lineIndex);
        var tokens = _lineTokens[lineIndex];
        int rawPos = 0;
        int visCol = 0;
        float right = _textX + _viewTextW;

        foreach (var t in tokens)
        {
            for (int i = rawPos; i < t.Start && i < line.Length; i++)
                visCol += line[i] == '\t' ? _tabSize - visCol % _tabSize : 1;
            rawPos = t.Start;

            float x = _textX - _scrollX + (visCol - segBase) * _charWidth + InlayShift(lineIndex, t.Start);
            // Advance through the token's own characters, expanding any tabs — multi-line continuation
            // tokens (block comments, verbatim/triple-quoted strings) can legitimately contain them.
            int tokenVisStart = visCol;
            for (int i = t.Start; i < t.End && i < line.Length; i++)
                visCol += line[i] == '\t' ? _tabSize - visCol % _tabSize : 1;
            float runW = (visCol - tokenVisStart) * _charWidth;

            if (x + runW >= _textX && x <= right && t.Start >= 0 && t.End <= line.Length && t.Length > 0)
            {
                string text = line.Substring(t.Start, t.Length);
                int style = t.Kind is TokenKind.Comment or TokenKind.DocComment ? 2 : 0; // italic comments
                ctx.DrawText(text, _fontFamily, _fontSize, style, palette.Resolve(t.Kind), x, y, right - x, _lineHeight, 0, 1);
            }

            rawPos = t.End;
        }
    }

    private void PaintSelection(IDrawingContext ctx, int lineIndex, int y, SyntaxTheme palette, int segBase = 0)
    {
        if (!_hasSelection)
            return;
        var (sL, sC, eL, eC) = OrderedSelection();
        PaintSelectionRange(ctx, lineIndex, y, palette, sL, sC, eL, eC, segBase);
    }

    private void PaintSelectionRange(
        IDrawingContext ctx,
        int lineIndex,
        int y,
        SyntaxTheme palette,
        int sL,
        int sC,
        int eL,
        int eC,
        int segBase = 0
    )
    {
        if (lineIndex < sL || lineIndex > eL)
            return;

        string line = _document.GetLine(lineIndex);
        int startCol = lineIndex == sL ? sC : 0;
        int endCol = lineIndex == eL ? eC : line.Length;
        int vStart = VisualColumn(line, startCol);
        int vEnd = VisualColumn(line, endCol);

        float shiftStart = InlayShift(lineIndex, startCol);
        float x = _textX - _scrollX + (vStart - segBase) * _charWidth + shiftStart;
        float w = (vEnd - vStart) * _charWidth + (InlayShift(lineIndex, endCol) - shiftStart);
        if (lineIndex < eL)
            w += _charWidth * 0.4f; // hint that the trailing newline is part of the selection
        ctx.FillRectangle(x, y, w, _lineHeight, palette.Selection);
    }

    private void DrawCaret(IDrawingContext ctx, int caretLine, int caretCol, int firstLine, int lastLine, SyntaxTheme palette)
    {
        if (caretLine < firstLine || caretLine > lastLine || !IsLineVisible(caretLine))
            return;
        int cy = LineYCol(caretLine, caretCol);
        float cx = ColX(caretLine, caretCol);
        ctx.FillRectangle(cx, cy, CaretWidth, _lineHeight, palette.Default);
    }

    // Draw a faint glyph in each whitespace cell: a centred middot for a space, a left-aligned arrow at the
    // start of a tab. Each glyph is positioned by exact column math (like the caret), so alignment holds
    // regardless of the marker glyph's own advance width.
    private void PaintWhitespace(IDrawingContext ctx, int lineIndex, int y, SyntaxTheme palette, int segBase = 0)
    {
        string line = _document.GetLine(lineIndex);
        float right = _textX + _viewTextW;
        int visCol = 0;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '\t')
            {
                float x = _textX - _scrollX + (visCol - segBase) * _charWidth + InlayShift(lineIndex, i);
                if (x + _charWidth >= _textX && x <= right)
                    ctx.DrawText("→", _fontFamily, _fontSize, 0, palette.Whitespace, x, y, _charWidth, _lineHeight, 0, 1);
                visCol += _tabSize - visCol % _tabSize;
            }
            else if (c == ' ')
            {
                float x = _textX - _scrollX + (visCol - segBase) * _charWidth + InlayShift(lineIndex, i);
                if (x + _charWidth >= _textX && x <= right)
                    ctx.DrawText("·", _fontFamily, _fontSize, 0, palette.Whitespace, x, y, _charWidth, _lineHeight, 1, 1);
                visCol++;
            }
            else
            {
                visCol++;
            }
        }
    }

    private void PaintIndentGuides(IDrawingContext ctx, int lineIndex, int y, SyntaxTheme palette)
    {
        int width = IndentGuideWidth(lineIndex);
        float left = _textX;
        float right = _textX + _viewTextW;
        // A guide marks the start of each indent level: columns 0, tabSize, 2·tabSize, … up to (not
        // including) the content column, so a line indented k levels shows k guides.
        for (int col = 0; col < width; col += _tabSize)
        {
            float x = _textX - _scrollX + col * _charWidth;
            if (x >= left && x <= right)
                ctx.FillRectangle(x, y, 1f, _lineHeight, palette.IndentGuide);
        }
    }

    // Indentation depth (in visual columns) used to draw a line's guides. A blank line continues the
    // indentation shared by its nearest non-blank neighbours above and below, so guides don't break across
    // empty lines inside a block.
    private int IndentGuideWidth(int lineIndex)
    {
        string line = _document.GetLine(lineIndex);
        if (!IsLeadingWhitespaceOnly(line, line.Length))
            return VisualColumn(line, LeadingWhitespace(line));

        // The scan is bounded so a pathological run of blank lines can't make every blank visible line
        // walk the whole region each paint; past the cap a blank line simply shows no continuing guides.
        int upW = NearestIndent(lineIndex, step: -1);
        int downW = NearestIndent(lineIndex, step: +1);
        return Math.Min(upW, downW);
    }

    private const int IndentGuideScanMaxLines = 500;

    // Leading visual width of the nearest non-blank line in the given direction, within the scan cap; 0 if
    // none is found in range.
    private int NearestIndent(int from, int step)
    {
        int n = _document.LineCount;
        for (int i = from + step, scanned = 0; i >= 0 && i < n && scanned < IndentGuideScanMaxLines; i += step, scanned++)
        {
            string s = _document.GetLine(i);
            if (!IsLeadingWhitespaceOnly(s, s.Length))
                return VisualColumn(s, LeadingWhitespace(s));
        }
        return 0;
    }

    /// <summary>The indentation depth (visual columns) used to draw a line's guides (test hook).</summary>
    internal int DebugIndentGuideWidth(int line) => IndentGuideWidth(line);

    private void PaintRulers(IDrawingContext ctx, SyntaxTheme palette)
    {
        float left = _textX;
        float right = _textX + _viewTextW;
        foreach (int col in _rulers)
        {
            float x = _textX - _scrollX + col * _charWidth;
            if (x >= left && x <= right)
                ctx.FillRectangle(x, _textTop, 1f, _viewTextH, palette.Ruler);
        }
    }

    private void PaintMatches(IDrawingContext ctx, int firstLine, int lastLine, SyntaxTheme palette)
    {
        if (_matches.Count == 0)
            return;
        // _matches is sorted by (line, col); skip to the first one in view, then draw until past it.
        int i = FirstMatchInLine(firstLine);
        for (; i < _matches.Count; i++)
        {
            var m = _matches[i];
            if (m.Line > lastLine)
                break;
            if (!IsLineVisible(m.Line))
                continue;
            string line = _document.GetLine(m.Line);
            int vStart = VisualColumn(line, m.Col);
            int vEnd = VisualColumn(line, m.Col + m.Length);
            int my = LineYCol(m.Line, m.Col);
            float mx = ColX(m.Line, m.Col);
            float mw = (vEnd - vStart) * _charWidth;
            ctx.FillRectangle(mx, my, mw, _lineHeight, i == _currentMatch ? palette.MatchCurrent : palette.MatchHighlight);
        }
    }

    private int FirstMatchInLine(int line)
    {
        int lo = 0,
            hi = _matches.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (_matches[mid].Line < line)
                lo = mid + 1;
            else
                hi = mid;
        }
        return lo;
    }

    // ── Occurrence highlight ──

    /// <summary>The current occurrences (recomputed only when the caret/selection/document/search state
    /// changes). Empty when there is nothing to highlight or fewer than two instances exist.</summary>
    private List<(int Line, int Col, int Length)> GetOccurrences()
    {
        var sig = (
            _caretLine,
            _caretCol,
            _anchorLine,
            _anchorCol,
            _hasSelection,
            _searchQuery.Length > 0,
            _docGeneration,
            _highlightOccurrences
        );
        if (sig != _occSig)
        {
            _occSig = sig;
            ComputeOccurrences();
        }
        return _occurrences;
    }

    /// <summary>The text whose occurrences to highlight, and whether to require whole-word matches, or
    /// <c>null</c> when nothing should be highlighted (feature off, search active, multi-line/blank
    /// selection, or caret not on a word). Focus is checked by the caller, not here, so it stays testable.</summary>
    private (string Text, bool WholeWord)? OccurrenceQuery()
    {
        if (!_highlightOccurrences || _searchQuery.Length > 0)
            return null;

        if (_hasSelection)
        {
            var (sL, sC, eL, eC) = OrderedSelection();
            if (sL != eL)
                return null; // only single-line selections highlight
            string text = _document.GetLine(sL)[sC..eC];
            if (text.Length == 0 || IsAllWhitespace(text))
                return null;
            return (text, false); // exact substring, case-sensitive
        }

        var (ws, we) = WordRangeAt(_caretLine, _caretCol);
        if (ws == we)
            return null;
        return (_document.GetLine(_caretLine)[ws..we], true); // whole word, case-sensitive
    }

    private void ComputeOccurrences()
    {
        _occurrences.Clear();
        var query = OccurrenceQuery();
        if (query is null)
            return;
        var (text, wholeWord) = query.Value;

        int n = _document.LineCount;
        for (int line = 0; line < n; line++)
        {
            string s = _document.GetLine(line);
            int from = 0;
            while (from <= s.Length - text.Length)
            {
                int idx = s.IndexOf(text, from, StringComparison.Ordinal);
                if (idx < 0)
                    break;
                if (!wholeWord || IsWholeWord(s, idx, text.Length))
                    _occurrences.Add((line, idx, text.Length));
                from = idx + text.Length;
            }
        }

        if (_occurrences.Count < 2)
            _occurrences.Clear(); // a unique token has nothing to "highlight against"
    }

    private static bool IsAllWhitespace(string s)
    {
        foreach (char c in s)
            if (!char.IsWhiteSpace(c))
                return false;
        return true;
    }

    private void PaintOccurrences(IDrawingContext ctx, int firstLine, int lastLine, SyntaxTheme palette)
    {
        int i = FirstOccurrenceInLine(firstLine);
        for (; i < _occurrences.Count; i++)
        {
            var m = _occurrences[i];
            if (m.Line > lastLine)
                break;
            if (!IsLineVisible(m.Line))
                continue;
            string line = _document.GetLine(m.Line);
            int vStart = VisualColumn(line, m.Col);
            int vEnd = VisualColumn(line, m.Col + m.Length);
            int my = LineYCol(m.Line, m.Col);
            float mx = ColX(m.Line, m.Col);
            float mw = (vEnd - vStart) * _charWidth;
            ctx.FillRectangle(mx, my, mw, _lineHeight, palette.OccurrenceHighlight);
        }
    }

    private int FirstOccurrenceInLine(int line)
    {
        int lo = 0,
            hi = _occurrences.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (_occurrences[mid].Line < line)
                lo = mid + 1;
            else
                hi = mid;
        }
        return lo;
    }

    /// <summary>The current occurrence-highlight spans (test hook; ignores the focus gate).</summary>
    internal IReadOnlyList<(int Line, int Col, int Length)> DebugOccurrences()
    {
        EnsureTokens();
        return GetOccurrences();
    }

    private void DrawBracketOutline(
        IDrawingContext ctx,
        (int Line, int Col) pos,
        int firstLine,
        int lastLine,
        SyntaxTheme palette
    )
    {
        if (pos.Line < firstLine || pos.Line > lastLine || !IsLineVisible(pos.Line))
            return;
        float x = ColX(pos.Line, pos.Col);
        int by = LineYCol(pos.Line, pos.Col);
        ctx.DrawRectangle(x, by, _charWidth, _lineHeight, palette.BracketMatch, 1f);
    }

    // ── Bracket matching ──

    private const int BracketScanMaxLines = 5000;

    // The match is recomputed only when the caret position or the document changes, not on every repaint
    // (a repaint with the caret next to an unmatched bracket would otherwise re-scan up to 5000 lines).
    private bool _bracketCacheValid;
    private int _bracketCacheLine = -1,
        _bracketCacheCol = -1,
        _bracketCacheGen = -1;
    private int _docGeneration;
    private bool _bracketHasMatch;
    private (int Line, int Col) _bracketA,
        _bracketB;

    private bool GetBracketMatch(out (int Line, int Col) a, out (int Line, int Col) b)
    {
        if (
            !_bracketCacheValid
            || _bracketCacheLine != _caretLine
            || _bracketCacheCol != _caretCol
            || _bracketCacheGen != _docGeneration
        )
        {
            _bracketHasMatch = TryGetBracketMatch(out _bracketA, out _bracketB);
            _bracketCacheValid = true;
            _bracketCacheLine = _caretLine;
            _bracketCacheCol = _caretCol;
            _bracketCacheGen = _docGeneration;
        }
        a = _bracketA;
        b = _bracketB;
        return _bracketHasMatch;
    }

    /// <summary>
    /// When the caret is adjacent to a bracket, find that bracket and its match (skipping brackets inside
    /// strings/comments). Prefers the bracket immediately before the caret, then the one at the caret.
    /// </summary>
    private bool TryGetBracketMatch(out (int Line, int Col) a, out (int Line, int Col) b)
    {
        a = default;
        b = default;
        string line = _document.GetLine(_caretLine);

        if (_caretCol > 0 && IsBracketChar(line[_caretCol - 1]) && IsCodePosition(_caretLine, _caretCol - 1))
        {
            a = (_caretLine, _caretCol - 1);
            return TryMatchBracket(a, line[_caretCol - 1], out b);
        }
        if (_caretCol < line.Length && IsBracketChar(line[_caretCol]) && IsCodePosition(_caretLine, _caretCol))
        {
            a = (_caretLine, _caretCol);
            return TryMatchBracket(a, line[_caretCol], out b);
        }
        return false;
    }

    private bool TryMatchBracket((int Line, int Col) start, char bracket, out (int Line, int Col) match)
    {
        match = default;
        (char open, char close, int dir) = bracket switch
        {
            '(' => ('(', ')', 1),
            '[' => ('[', ']', 1),
            '{' => ('{', '}', 1),
            ')' => ('(', ')', -1),
            ']' => ('[', ']', -1),
            '}' => ('{', '}', -1),
            _ => ('\0', '\0', 0),
        };
        if (dir == 0)
            return false;

        int depth = 1;
        if (dir > 0)
        {
            int limit = Math.Min(_document.LineCount, start.Line + BracketScanMaxLines);
            for (int ln = start.Line; ln < limit; ln++)
            {
                string s = _document.GetLine(ln);
                for (int c = ln == start.Line ? start.Col + 1 : 0; c < s.Length; c++)
                {
                    char ch = s[c];
                    if ((ch != open && ch != close) || !IsCodePosition(ln, c))
                        continue;
                    if (ch == open)
                        depth++;
                    else if (--depth == 0)
                    {
                        match = (ln, c);
                        return true;
                    }
                }
            }
        }
        else
        {
            int limit = Math.Max(-1, start.Line - BracketScanMaxLines);
            for (int ln = start.Line; ln > limit; ln--)
            {
                string s = _document.GetLine(ln);
                for (int c = ln == start.Line ? start.Col - 1 : s.Length - 1; c >= 0; c--)
                {
                    char ch = s[c];
                    if ((ch != open && ch != close) || !IsCodePosition(ln, c))
                        continue;
                    if (ch == close)
                        depth++;
                    else if (--depth == 0)
                    {
                        match = (ln, c);
                        return true;
                    }
                }
            }
        }
        return false;
    }

    /// <summary>True unless the position falls inside a string or comment token (where brackets are literal).</summary>
    private bool IsCodePosition(int line, int col)
    {
        if ((uint)line >= (uint)_lineTokens.Count)
            return true;
        foreach (var t in _lineTokens[line])
        {
            if (t.Start > col)
                break;
            if (col < t.End)
                return t.Kind
                    is not (
                        TokenKind.String
                        or TokenKind.StringEscape
                        or TokenKind.Comment
                        or TokenKind.DocComment
                        or TokenKind.Regex
                    );
        }
        return true;
    }

    protected internal override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea)
    {
        if (_showMinimap)
            PaintMinimap(ctx);
        if (_vbar)
            PaintVScrollbar(ctx);
        if (_hbar)
            PaintHScrollbar(ctx);
        if (ShowCopyButton)
            PaintCopyButton(ctx);
        _lightbulbVisibleNow = false;
        if (_codeActionProviders.Count > 0)
            PaintLightbulb(ctx); // sits under the popups; self-gates on whether actions exist at the caret
        if (_peekLine >= 0)
            PaintDiffPeek(ctx);
        if (_hoverActive)
            PaintHover(ctx);
        if (_signatureActive)
            PaintSignature(ctx);
        if (_completionActive && _completionItems.Count > 0)
            PaintCompletion(ctx); // completion takes visual precedence over hover/signature
        if (_codeActionMenuActive)
            PaintCodeActionMenu(ctx);
        if (_renameActive)
            PaintRenameBox(ctx);
        if (_symbolPickerActive)
            PaintSymbolPicker(ctx);
    }

    private Rectangle MinimapRect() => new(_contentRect.X + _contentRect.Width - _minimapW, _textTop, _minimapW, _viewTextH);

    private float MinimapScale() => Math.Min(3f, (float)_viewTextH / Math.Max(1, _document.LineCount));

    // A scaled overview: one faint bar per line (length ∝ content, offset ∝ indent), plus a viewport box.
    private void PaintMinimap(IDrawingContext ctx)
    {
        var r = MinimapRect();
        if (r.Width <= 2 || r.Height <= 0)
            return;
        ctx.FillRectangle(r.X, r.Y, r.Width, r.Height, Tokens.SurfaceSunken);

        int total = _document.LineCount;
        float scale = MinimapScale();
        var bar = Tokens.ForegroundMuted;
        int stride = Math.Max(1, (int)(total / Math.Max(1f, r.Height)));
        for (int line = 0; line < total; line += stride)
        {
            string s = _document.GetLine(line);
            int lead = LeadingWhitespace(s);
            int len = s.Length - lead;
            float by = r.Y + line * scale;
            if (by >= r.Y + r.Height)
                break;
            if (len <= 0)
                continue;
            float indent = Math.Min(r.Width * 0.4f, VisualColumn(s, lead) * 0.7f);
            float bw = Math.Min(r.Width - 3 - indent, len * 0.7f);
            ctx.FillRectangle(r.X + 2 + indent, by, Math.Max(1f, bw), Math.Max(1f, scale * 0.8f), bar);
        }

        int topRow = _scrollY / Math.Max(1, _lineHeight);
        int topLine = RowToLine(topRow);
        int botLine = RowToLine(Math.Min(VisibleRowCount() - 1, topRow + _viewTextH / Math.Max(1, _lineHeight)));
        float vy = r.Y + topLine * scale;
        float vh = Math.Max(6f, (botLine - topLine + 1) * scale);
        var fg = Tokens.Foreground;
        ctx.FillRectangle(r.X, vy, r.Width, vh, new Color(fg.R, fg.G, fg.B, 32));
    }

    private void MinimapScrollTo(int y)
    {
        var r = MinimapRect();
        int total = Math.Max(1, _document.LineCount);
        float scale = MinimapScale();
        int targetLine = Math.Clamp((int)((y - r.Y) / Math.Max(0.001f, scale)), 0, total - 1);
        _scrollY = Math.Clamp(LineToRow(targetLine) * _lineHeight - _viewTextH / 2, 0, _maxScrollY);
        Invalidate();
    }

    /// <summary>The document line the minimap maps a y-coordinate to (test hook).</summary>
    internal int DebugMinimapLineAt(int y)
    {
        EnsureInputLayout();
        var r = MinimapRect();
        return Math.Clamp((int)((y - r.Y) / Math.Max(0.001f, MinimapScale())), 0, Math.Max(0, _document.LineCount - 1));
    }

    private Color ThumbColor(bool dragging) =>
        dragging
            ? Tokens.ForegroundMuted
            : new Color(Tokens.ForegroundMuted.R, Tokens.ForegroundMuted.G, Tokens.ForegroundMuted.B, 150);

    private void PaintVScrollbar(IDrawingContext ctx)
    {
        int contentH = _document.LineCount * _lineHeight;
        if (contentH <= _viewTextH)
            return;
        int trackX = _contentRect.X + _contentRect.Width - _minimapW - ScrollbarSize;
        int trackY = _textTop;
        int thumbH = Math.Max(ScrollbarMinThumb, (int)((double)_viewTextH * _viewTextH / contentH));
        int space = _viewTextH - thumbH;
        int thumbY = _maxScrollY > 0 ? trackY + (int)((double)_scrollY / _maxScrollY * space) : trackY;
        ctx.FillRoundedRect(trackX + 1, thumbY, ScrollbarSize - 2, thumbH, (ScrollbarSize - 2) / 2f, ThumbColor(_draggingV));
    }

    private void PaintHScrollbar(IDrawingContext ctx)
    {
        int contentW = (int)Math.Ceiling(_maxLineCols * _charWidth);
        if (contentW <= _viewTextW)
            return;
        int trackY = _contentRect.Y + _contentRect.Height - ScrollbarSize;
        int trackX = _textX;
        int thumbW = Math.Max(ScrollbarMinThumb, (int)((double)_viewTextW * _viewTextW / contentW));
        int space = _viewTextW - thumbW;
        int thumbX = _maxScrollX > 0 ? trackX + (int)((double)_scrollX / _maxScrollX * space) : trackX;
        ctx.FillRoundedRect(thumbX, trackY + 1, thumbW, ScrollbarSize - 2, (ScrollbarSize - 2) / 2f, ThumbColor(_draggingH));
    }

    private Rectangle CopyButtonRect()
    {
        int bx = _contentRect.X + _contentRect.Width - _minimapW - CopyBtnSize - CopyBtnMargin - (_vbar ? ScrollbarSize : 0);
        int by = _contentRect.Y + CopyBtnMargin;
        return new Rectangle(bx, by, CopyBtnSize, CopyBtnSize);
    }

    private void PaintCopyButton(IDrawingContext ctx)
    {
        var r = CopyButtonRect();
        var bg = _copyHover ? Tokens.Surface3 : Tokens.Surface2;
        ctx.FillRoundedRectWithBorder(r.X, r.Y, r.Width, r.Height, Tokens.RadiusSm, bg, Tokens.Border, 1f);

        var kind = _copied ? IconKind.Check : IconKind.Copy;
        var color =
            _copied ? Tokens.Success.Base
            : _copyHover ? Tokens.Foreground
            : Tokens.ForegroundMuted;
        float ix = r.X + (r.Width - CopyIconSize) / 2f;
        float iy = r.Y + (r.Height - CopyIconSize) / 2f;
        IconPainter.Stroke(ctx, kind, ix, iy, CopyIconSize, color, 2f);
    }

    // ── Input ──

    private void EnsureInputLayout()
    {
        EnsureMetrics();
        EnsureTokens();
        if (_contentRect.Width <= 0 || _contentRect.Height <= 0)
            UpdateLayout(InnerBox());
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        EnsureInputLayout();

        if (_boxSelecting)
        {
            AutoScrollForDrag(x, y);
            var (vl, vc) = VisualPositionFromPoint(x, y);
            ApplyBoxSelection(vl, vc);
            return;
        }
        if (_selecting)
        {
            AutoScrollForDrag(x, y);
            ExtendSelectionTo(x, y);
            return;
        }
        if (_draggingV)
        {
            DragVTo(y);
            return;
        }
        if (_draggingH)
        {
            DragHTo(x);
            return;
        }

        bool overCopy = ShowCopyButton && Contains(CopyButtonRect(), x, y);
        if (overCopy != _copyHover)
        {
            _copyHover = overCopy;
            if (!overCopy)
                _copied = false;
            Invalidate();
        }

        bool overBulb = _lightbulbVisibleNow && Contains(LightbulbRect(), x, y);
        if (overBulb != _lightbulbHover)
        {
            _lightbulbHover = overBulb;
            Invalidate();
        }

        // Hover tooltips: arm a dwell timer over the word under the pointer (only in the text area).
        if (
            (_hoverProviders.Count > 0 || _diagnostics.Count > 0)
            && !_completionActive
            && x >= _textX
            && x < _textX + _viewTextW
            && y >= _textTop
            && y < _textTop + _viewTextH
        )
            UpdateHoverTarget(x, y);
        else if (_hoverActive || _hoverWordLine >= 0)
            DismissHover();
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        if (button != MouseButton.Left)
            return;
        EnsureInputLayout();
        DismissHover();
        DismissSymbolPicker();

        // A click on the lightbulb opens the quick-fix menu; a click anywhere else dismisses an open menu /
        // rename box first, then proceeds as a normal text click.
        if (_lightbulbVisibleNow && Contains(LightbulbRect(), x, y))
        {
            ShowCodeActions();
            return;
        }
        if (_codeActionMenuActive)
            DismissCodeActions();
        if (_renameActive)
            CancelRename();

        if (ShowCopyButton && Contains(CopyButtonRect(), x, y))
        {
            CopyAll();
            return;
        }

        if (_showMinimap && Contains(MinimapRect(), x, y))
        {
            MinimapScrollTo(y);
            return;
        }

        // Click a fold chevron in the gutter to collapse/expand that region.
        if (_showLineNumbers && _gutterW > 0 && x >= _contentRect.X && x < _contentRect.X + _gutterW && y >= _textTop)
        {
            int gutterRow = Math.Clamp(
                (y - _textTop + _scrollY) / Math.Max(1, _lineHeight),
                0,
                Math.Max(0, VisibleRowCount() - 1)
            );
            int gutterLine = RowToLine(gutterRow);
            // Click the change bar (left edge) to peek the original text of that change.
            if (
                _baseline is not null
                && x < _contentRect.X + 8
                && (ChangeKindAt(gutterLine) != ChangeKind.None || HasDeletionAbove(gutterLine))
            )
            {
                TogglePeek(gutterLine);
                return;
            }
            if (IsFoldable(gutterLine))
            {
                ToggleFold(gutterLine);
                return;
            }
        }

        if (
            _vbar
            && x >= _contentRect.X + _contentRect.Width - _minimapW - ScrollbarSize
            && x < _contentRect.X + _contentRect.Width - _minimapW
            && y >= _textTop
            && y <= _textTop + _viewTextH
        )
        {
            _draggingV = true;
            _dragStart = y;
            _dragStartScroll = _scrollY;
            CaptureMouse();
            return;
        }
        if (_hbar && y >= _contentRect.Y + _contentRect.Height - ScrollbarSize && x >= _textX && x <= _textX + _viewTextW)
        {
            _draggingH = true;
            _dragStart = x;
            _dragStartScroll = _scrollX;
            CaptureMouse();
            return;
        }

        // A click on a code-lens annotation row runs that lens's command instead of moving the caret.
        if (_codeLensByLine.Count > 0 && y >= _textTop && x >= _textX)
        {
            int lensRow = Math.Clamp((y - _textTop + _scrollY) / Math.Max(1, _lineHeight), 0, Math.Max(0, VisibleRowCount() - 1));
            if (IsLensRow(lensRow))
            {
                InvokeCodeLensAt(RowToLine(lensRow), x);
                return;
            }
        }

        _coalesceBroken = true;
        DismissPeek(); // a click in the text area dismisses the original-text peek
        bool altDown = (NativeMethods.GetKeyState(0x12) & 0x8000) != 0;
        bool shiftDown = (NativeMethods.GetKeyState(0x10) & 0x8000) != 0;
        var (line, col) = PositionFromPoint(x, y);

        if (altDown && shiftDown)
        {
            // Shift+Alt+drag → column (box) selection: a caret per line across the dragged rectangle.
            var (vl, vc) = VisualPositionFromPoint(x, y);
            _boxAnchorLine = vl;
            _boxAnchorVisCol = vc;
            _boxSelecting = true;
            _secondaryCarets.Clear();
            CaptureMouse();
            ApplyBoxSelection(vl, vc);
            return;
        }

        if (altDown)
        {
            // Alt+Click adds a caret at the clicked position; it becomes primary and a drag extends it.
            _secondaryCarets.Add(PrimaryCaret());
            (_anchorLine, _anchorCol) = (line, col);
            (_caretLine, _caretCol) = (line, col);
            _hasSelection = false;
            _wordAnchorStart = _wordAnchorEnd = -1;
            _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
            MergeCarets();
            _selecting = true;
            CaptureMouse();
            Invalidate();
            RaiseStateChanged();
            return;
        }

        _secondaryCarets.Clear(); // a plain click collapses any multi-cursor state

        long now = Environment.TickCount64;
        bool near = Math.Abs(x - _lastClickX) <= 4 && Math.Abs(y - _lastClickY) <= 4;
        _clickCount = now - _lastClickTick <= MultiClickMs && near ? _clickCount + 1 : 1;
        _lastClickTick = now;
        _lastClickX = x;
        _lastClickY = y;

        int mode = (_clickCount - 1) % 3; // 0 = caret, 1 = word, 2 = line

        if (mode == 1)
        {
            SelectWordAt(line, col);
        }
        else if (mode == 2)
        {
            SelectLineAt(line);
        }
        else
        {
            (_anchorLine, _anchorCol) = (line, col);
            (_caretLine, _caretCol) = (line, col);
            _hasSelection = false;
            _wordAnchorStart = _wordAnchorEnd = -1;
            _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
            Invalidate();
            RaiseStateChanged();
        }

        _selecting = true;
        CaptureMouse();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        if (button != MouseButton.Left)
            return;
        if (_selecting || _draggingV || _draggingH || _boxSelecting)
            ReleaseMouseCapture();
        _selecting = false;
        _draggingV = false;
        _draggingH = false;
        _boxSelecting = false;
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        DismissHover();
        if (_copyHover || _copied)
        {
            _copyHover = false;
            _copied = false;
            Invalidate();
        }
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        _caretBlinkOn = true;
        RestartBlink();
        Invalidate(); // show the caret
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        _coalesceBroken = true;
        StopBlink();
        DismissCompletion();
        DismissHover();
        DismissSignature();
        DismissSymbolPicker();
        Invalidate(); // hide the caret
    }

    // ── Caret blink ──

    // Show the caret solid and (re)start the blink interval. Called on focus and on any caret activity so
    // the caret never blinks mid-keystroke. No-op without focus or before the message loop exists (tests).
    private void RestartBlink()
    {
        _caretBlinkOn = true;
        if (!_caretBlink || !IsFocused || !MessageLoop.IsInitialized)
            return;
        _blinkTimer ??= new System.Threading.Timer(
            _ => MessageLoop.BeginInvoke(BlinkTick),
            null,
            System.Threading.Timeout.Infinite,
            System.Threading.Timeout.Infinite
        );
        _blinkTimer.Change(CaretBlinkMs, CaretBlinkMs);
    }

    private void StopBlink()
    {
        _blinkTimer?.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
        _caretBlinkOn = true; // steady (and visible) whenever blinking is paused
    }

    // Runs on the UI thread (posted from the timer thread). Flips the caret and repaints just this control.
    private void BlinkTick()
    {
        if (!_caretBlink || !IsFocused)
            return;
        _caretBlinkOn = !_caretBlinkOn;
        Invalidate();
    }

    /// <summary>Whether the caret is currently in its visible blink phase (test hook).</summary>
    internal bool DebugCaretOn => _caretBlinkOn;

    /// <summary>Flip the blink phase as the timer would, without needing focus or a running loop (test hook).</summary>
    internal void DebugBlinkTick() => _caretBlinkOn = !_caretBlinkOn;

    /// <summary>Invoke the real focus-gated blink tick (test hook — exercises the IsFocused/CaretBlink gate).</summary>
    internal void DebugRealBlinkTick() => BlinkTick();

    protected internal override void OnChar(char c)
    {
        // Printable text only; editing keys (backspace, delete, enter, tab) are handled in HandleKey.
        if (c < ' ' || c == (char)127)
            return;
        if (_symbolPickerActive)
        {
            _symbolPickerFilter += c; // type to filter the Go-to-Symbol list (not into the document)
            RefreshSymbolPicker();
            Invalidate();
            return;
        }
        if (_renameActive)
        {
            RenameTypeChar(c); // type into the rename box, not the document
            return;
        }
        if (ReadOnly)
            return;
        // Typing at an active snippet stop is mirrored across its linked placeholders; if the caret has left
        // the stop, end the session and type normally.
        if (_snippetActive && !HasMultipleCarets)
        {
            if (SnippetTypeChar(c))
                return;
            EndSnippetSession();
        }
        if (HasMultipleCarets)
            InsertAtAllCarets(c.ToString());
        else
            TypeChar(c);
        if (c is '(' or ',')
            UpdateSignatureHelp(trigger: true); // typing into a call shows / advances signature help
        else if (c is ')')
            UpdateSignatureHelp(trigger: false); // closing a call re-evaluates (dismiss or outer signature)
    }

    protected internal override void OnKeyDown(int keyCode)
    {
        DismissHover(); // any keystroke dismisses a hover tooltip
        DismissPeek();
        bool ctrl = (NativeMethods.GetKeyState(0x11) & 0x8000) != 0;
        bool shift = (NativeMethods.GetKeyState(0x10) & 0x8000) != 0;
        bool alt = (NativeMethods.GetKeyState(0x12) & 0x8000) != 0;
        HandleKey(keyCode, ctrl, shift, alt);
    }

    /// <summary>Key handling split from the Win32 modifier read so navigation and editing are unit-testable.</summary>
    internal void HandleKey(int keyCode, bool ctrl, bool shift, bool alt = false)
    {
        EnsureInputLayout();
        int last = _document.LineCount - 1;

        // The inline rename box owns every key while it's open (printable chars arrive via OnChar).
        if (_renameActive)
        {
            HandleRenameKey(keyCode);
            return;
        }

        // The Go-to-Symbol quick-pick owns navigation/accept/dismiss/filter keys while it's open.
        if (_symbolPickerActive)
        {
            switch (keyCode)
            {
                case 0x26: // Up
                    MoveSymbolPicker(-1);
                    return;
                case 0x28: // Down
                    MoveSymbolPicker(1);
                    return;
                case 0x0D: // Enter
                    AcceptSymbolPicker();
                    return;
                case 0x1B: // Esc
                    DismissSymbolPicker();
                    return;
                case 0x08: // Backspace — trim the filter
                    if (_symbolPickerFilter.Length > 0)
                    {
                        _symbolPickerFilter = _symbolPickerFilter[..^1];
                        RefreshSymbolPicker();
                        Invalidate();
                    }
                    return;
            }
            return; // swallow other keys while the picker is open (printable chars arrive via OnChar)
        }

        // Autocomplete owns the arrow/accept/dismiss keys while its list is open. Other keys fall through
        // (typing extends the prefix and re-filters; navigating away dismisses via RefreshCompletion).
        if (_completionActive)
        {
            switch (keyCode)
            {
                case 0x26: // Up
                    MoveCompletionSelection(-1);
                    return;
                case 0x28: // Down
                    MoveCompletionSelection(1);
                    return;
                case 0x09: // Tab
                case 0x0D: // Enter
                    AcceptCompletion();
                    return;
                case 0x1B: // Esc
                    DismissCompletion();
                    return;
            }
        }

        // The code-action menu owns navigation/accept/dismiss while it's open.
        if (_codeActionMenuActive)
        {
            switch (keyCode)
            {
                case 0x26: // Up
                    MoveCodeActionSelection(-1);
                    return;
                case 0x28: // Down
                    MoveCodeActionSelection(1);
                    return;
                case 0x0D: // Enter
                    AcceptCodeAction();
                    return;
                case 0x1B: // Esc
                    DismissCodeActions();
                    return;
            }
            return; // swallow other keys while the menu is open
        }

        // A snippet session claims Tab / Shift+Tab (move between stops), Esc (end), and mirrors Backspace/Delete.
        // Caret navigation and ctrl/alt commands leave snippet mode, then run normally. Plain printable keydowns
        // fall through untouched — their character arrives via OnChar, which does the linked-edit mirroring.
        if (_snippetActive)
        {
            switch (keyCode)
            {
                case 0x09 when shift: // Shift+Tab — previous stop
                    SnippetPreviousStop();
                    return;
                case 0x09: // Tab — next stop
                    SnippetNextStop();
                    return;
                case 0x1B: // Esc — end session
                    EndSnippetSession();
                    return;
                case 0x08 when !ReadOnly && !ctrl: // Backspace (mirrored within the stop)
                    if (SnippetDelete(forward: false))
                        return;
                    EndSnippetSession();
                    break;
                case 0x2E when !ReadOnly && !ctrl: // Delete (mirrored within the stop)
                    if (SnippetDelete(forward: true))
                        return;
                    EndSnippetSession();
                    break;
                case 0x0D // Enter
                or 0x21 // PageUp
                or 0x22 // PageDown
                or 0x23 // End
                or 0x24 // Home
                or 0x25 // Left
                or 0x26 // Up
                or 0x27 // Right
                or 0x28: // Down — any caret navigation leaves snippet mode
                    EndSnippetSession();
                    break;
                default:
                    if (ctrl || alt)
                        EndSnippetSession(); // any ctrl/alt command ends the session
                    break;
            }
        }

        // Multi-cursor: plain movement keys move every caret. The add-caret commands (Ctrl+Alt+Up/Down,
        // Ctrl+D, Ctrl+Shift+L) and Esc-collapse are handled in the switch below; this only claims pure nav.
        if (HasMultipleCarets && TryHandleMultiCaretNav(keyCode, ctrl, shift, alt))
            return;

        switch (keyCode)
        {
            case 0x20 when ctrl && shift: // Ctrl+Shift+Space — trigger signature help
                ShowSignatureHelp();
                return;
            case 0x4F when ctrl && shift: // Ctrl+Shift+O — Go to Symbol
                ShowGoToSymbol();
                return;
            case 0x77 when shift: // Shift+F8 — previous diagnostic
                PreviousDiagnostic();
                return;
            case 0x77: // F8 — next diagnostic
                NextDiagnostic();
                return;
            case 0x74 when alt && shift: // Shift+Alt+F5 — previous change
                PreviousChange();
                return;
            case 0x74 when alt: // Alt+F5 — next change
                NextChange();
                return;
            case 0x20 when ctrl && !ReadOnly: // Ctrl+Space — trigger autocomplete
                TriggerCompletion();
                return;
            case 0xBE when ctrl && !ReadOnly: // Ctrl+. — quick fixes / code actions
                ShowCodeActions();
                return;
            case 0x71 when !ReadOnly: // F2 — rename the symbol under the caret
                BeginRename();
                return;
            case 0x43 when ctrl: // Ctrl+C — copy
                CopySelectionOrAll();
                return;
            case 0x58 when ctrl && !ReadOnly: // Ctrl+X — cut
                Cut();
                return;
            case 0x56 when ctrl && !ReadOnly: // Ctrl+V — paste
                Paste();
                return;
            case 0x5A when ctrl && !ReadOnly && !shift: // Ctrl+Z — undo
                Undo();
                return;
            case 0x59 when ctrl && !ReadOnly: // Ctrl+Y — redo
            case 0x5A when ctrl && !ReadOnly && shift: // Ctrl+Shift+Z — redo
                Redo();
                return;
            case 0x41 when ctrl: // Ctrl+A — select all
                SelectAll();
                return;
            case 0xBB when ctrl: // Ctrl++ — zoom in
            case 0x6B when ctrl: // Ctrl+NumpadAdd
                ZoomIn();
                return;
            case 0xBD when ctrl: // Ctrl+- — zoom out
            case 0x6D when ctrl: // Ctrl+NumpadSubtract
                ZoomOut();
                return;
            case 0x30 when ctrl: // Ctrl+0 — reset zoom
                ResetZoom();
                return;
            case 0x5A when alt: // Alt+Z — toggle word wrap
                WordWrap = !WordWrap;
                return;
            case 0xBF when ctrl && !ReadOnly: // Ctrl+/ — toggle line comment
                ToggleLineComment();
                return;
            case 0x41 when alt && shift && !ReadOnly: // Shift+Alt+A — toggle block comment
                ToggleBlockComment();
                return;

            case 0x46 when ctrl: // Ctrl+F — request find
                FindRequested?.Invoke();
                return;
            case 0x48 when ctrl && !ReadOnly: // Ctrl+H — request replace
                ReplaceRequested?.Invoke();
                return;
            case 0x47 when ctrl: // Ctrl+G — request go-to-line
                GoToLineRequested?.Invoke();
                return;
            case 0x44 when ctrl && !ReadOnly: // Ctrl+D — select word / add caret at next occurrence
                AddNextOccurrence();
                return;
            case 0x4C when ctrl && shift && !ReadOnly: // Ctrl+Shift+L — caret on every occurrence
                SelectAllOccurrences();
                return;
            case 0x4C when ctrl && !shift: // Ctrl+L — select the current line
                SelectCurrentLine();
                return;
            case 0x72 when _matches.Count > 0: // F3 — next / previous match
                if (shift)
                    FindPrevious();
                else
                    FindNext();
                return;
            case 0x1B when _signatureActive: // Esc — dismiss signature help
                DismissSignature();
                return;
            case 0x1B when HasMultipleCarets: // Esc — collapse multi-cursor to one caret
                CollapseCarets();
                return;
            case 0x1B when _searchQuery.Length > 0: // Esc — clear active search
                ClearSearch();
                return;

            case 0xDD when ctrl: // Ctrl+] — jump to (Shift: select to) the matching bracket
                if (shift)
                    SelectToMatchingBracket();
                else
                    JumpToMatchingBracket();
                return;

            case 0x09 when !ReadOnly: // Tab / Shift+Tab — indent / outdent
                if (shift)
                    Outdent();
                else
                    Indent();
                return;

            case 0x08 when !ReadOnly: // Backspace (Ctrl: delete the previous word)
                if (ctrl)
                    DeleteWord(forward: false);
                else
                    DeleteSelectionOrChar(forward: false);
                return;
            case 0x2E when !ReadOnly: // Delete (Ctrl: delete the next word)
                if (ctrl)
                    DeleteWord(forward: true);
                else
                    DeleteSelectionOrChar(forward: true);
                return;
            case 0x0D when ctrl && shift && !ReadOnly: // Ctrl+Shift+Enter — open a line above
                InsertLineAbove();
                return;
            case 0x0D when ctrl && !ReadOnly: // Ctrl+Enter — open a line below
                InsertLineBelow();
                return;
            case 0x0D when !ReadOnly: // Enter
                InsertNewLine();
                return;
            case 0x54 when ctrl && !ReadOnly: // Ctrl+T — transpose characters
                TransposeChars();
                return;

            case 0x26 when ctrl && alt && !ReadOnly: // Ctrl+Alt+Up — add a caret above
                AddCaretAbove();
                return;
            case 0x28 when ctrl && alt && !ReadOnly: // Ctrl+Alt+Down — add a caret below
                AddCaretBelow();
                return;
            case 0x26 when alt && !ReadOnly: // Alt+Up — move line up / Shift+Alt+Up — duplicate up
                if (shift)
                    DuplicateLines(below: false);
                else
                    MoveLines(down: false);
                return;
            case 0x28 when alt && !ReadOnly: // Alt+Down — move line down / Shift+Alt+Down — duplicate down
                if (shift)
                    DuplicateLines(below: true);
                else
                    MoveLines(down: true);
                return;
            case 0x4B when ctrl && shift && !ReadOnly: // Ctrl+Shift+K — delete line(s)
                DeleteLines();
                return;
            case 0x4A when ctrl && !ReadOnly: // Ctrl+J — join lines
                JoinLines();
                return;

            case 0x27 when alt && shift: // Shift+Alt+Right — expand selection
                ExpandSelection();
                return;
            case 0x25 when alt && shift: // Shift+Alt+Left — shrink selection
                ShrinkSelection();
                return;

            case 0x25: // Left
                _coalesceBroken = true;
                if (ctrl)
                    MoveCaret(PrevWord(_caretLine, _caretCol), shift);
                else if (!shift && _hasSelection)
                {
                    var (sL, sC, _, _) = OrderedSelection();
                    MoveCaret(sL, sC, false);
                }
                else
                    MoveCaret(StepLeft(_caretLine, _caretCol), shift);
                return;

            case 0x27: // Right
                _coalesceBroken = true;
                if (ctrl)
                    MoveCaret(NextWord(_caretLine, _caretCol), shift);
                else if (!shift && _hasSelection)
                {
                    var (_, _, eL, eC) = OrderedSelection();
                    MoveCaret(eL, eC, false);
                }
                else
                    MoveCaret(StepRight(_caretLine, _caretCol), shift);
                return;

            case 0x26: // Up
                _coalesceBroken = true;
                MoveVertical(-1, shift);
                return;
            case 0x28: // Down
                _coalesceBroken = true;
                MoveVertical(1, shift);
                return;
            case 0x21: // PageUp
                _coalesceBroken = true;
                MoveVertical(-VisibleLineCount(), shift);
                return;
            case 0x22: // PageDown
                _coalesceBroken = true;
                MoveVertical(VisibleLineCount(), shift);
                return;

            case 0x24: // Home — smart: first non-whitespace, then column 0
                _coalesceBroken = true;
                MoveCaret(ctrl ? 0 : _caretLine, ctrl ? 0 : SmartHomeColumn(_caretLine), shift);
                return;
            case 0x23: // End
                _coalesceBroken = true;
                if (ctrl)
                    MoveCaret(last, _document.GetLine(last).Length, shift);
                else
                    MoveCaret(_caretLine, _document.GetLine(_caretLine).Length, shift);
                return;
        }
    }

    // ── Scrolling ──

    bool IScrollable.HandleScroll(int delta, bool horizontal)
    {
        EnsureInputLayout();
        DismissHover();
        DismissPeek();
        if (horizontal)
        {
            if (_maxScrollX <= 0)
                return false;
            int amt = (int)Math.Round((double)delta / 120 * 3 * _charWidth);
            int next = Math.Clamp(_scrollX - amt, 0, _maxScrollX);
            if (next == _scrollX)
                return false;
            _scrollX = next;
            Invalidate();
            return true;
        }
        if (_maxScrollY <= 0)
            return false;
        int amtY = (int)Math.Round((double)delta / 120 * 3 * _lineHeight);
        int nextY = Math.Clamp(_scrollY - amtY, 0, _maxScrollY);
        if (nextY == _scrollY)
            return false;
        _scrollY = nextY;
        Invalidate();
        return true;
    }

    private void AutoScrollForDrag(int x, int y)
    {
        bool outside = y < _textTop || y > _textTop + _viewTextH || x < _textX || x > _textX + _viewTextW;
        if (!outside)
            return;

        // Throttle so the scroll speed is bounded by wall-clock, not the mouse-message rate.
        long now = Environment.TickCount64;
        if (now - _lastAutoScrollTick < AutoScrollIntervalMs)
            return;
        _lastAutoScrollTick = now;

        int step = Math.Max(1, _lineHeight);
        if (y < _textTop)
            _scrollY = Math.Max(0, _scrollY - step);
        else if (y > _textTop + _viewTextH)
            _scrollY = Math.Min(_maxScrollY, _scrollY + step);
        if (x < _textX)
            _scrollX = Math.Max(0, _scrollX - (int)(_charWidth * 4));
        else if (x > _textX + _viewTextW)
            _scrollX = Math.Min(_maxScrollX, _scrollX + (int)(_charWidth * 4));
    }

    // ── Caret navigation ──

    /// <summary>Current caret line (0-based).</summary>
    public int CaretLine => _caretLine;

    /// <summary>Current caret column (0-based raw character index).</summary>
    public int CaretColumn => _caretCol;

    /// <summary>Whether a non-empty selection currently exists.</summary>
    public bool HasSelection => _hasSelection;

    /// <summary>The selected text, or empty when there is no selection.</summary>
    public string SelectedText => _hasSelection ? ExtractSelection() : string.Empty;

    /// <summary>Number of characters currently selected (0 when there is no selection).</summary>
    public int SelectionLength
    {
        get
        {
            if (!_hasSelection)
                return 0;
            // Count from the ordered coordinates without materializing the selected text.
            var (sL, sC, eL, eC) = OrderedSelection();
            if (sL == eL)
                return eC - sC;
            int len = _document.GetLine(sL).Length - sC + 1; // +1 for the line's trailing newline
            for (int i = sL + 1; i < eL; i++)
                len += _document.GetLine(i).Length + 1;
            return len + eC;
        }
    }

    private int VisibleLineCount() => Math.Max(1, _viewTextH / Math.Max(1, _lineHeight));

    private void MoveCaret((int Line, int Col) pos, bool extend) => MoveCaret(pos.Line, pos.Col, extend);

    private void MoveCaret(int line, int col, bool extend, bool updateDesired = true)
    {
        int lc = _document.LineCount;
        _caretLine = Math.Clamp(line, 0, lc - 1);
        _caretCol = Math.Clamp(col, 0, _document.GetLine(_caretLine).Length);
        if (!extend)
        {
            _anchorLine = _caretLine;
            _anchorCol = _caretCol;
        }
        _hasSelection = _anchorLine != _caretLine || _anchorCol != _caretCol;
        if (updateDesired)
            _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        RestartBlink(); // any caret activity shows the caret solid, then resumes blinking after a pause
        DismissHover(); // a moving caret dismisses any hover tooltip
        if (_completionActive)
            RefreshCompletion(); // re-filter as the prefix grows/shrinks, or dismiss when the caret leaves
        if (_signatureActive)
            UpdateSignatureHelp(trigger: false); // re-count the active argument, or dismiss when the caret leaves the call
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private void MoveVertical(int deltaLines, bool extend)
    {
        // Move by VISUAL rows: skips folded regions and steps between wrap segments, preserving screen column.
        int curRow = LineColToRow(_caretLine, _caretCol);
        int screenCol = Math.Max(0, _desiredCol - RowSegBase(curRow)); // desired column relative to the row's start
        int targetRow = Math.Clamp(curRow + deltaLines, 0, Math.Max(0, VisibleRowCount() - 1));
        if (IsLensRow(targetRow))
        {
            // A code-lens annotation row holds no caret-addressable text. Step past it in the travel direction,
            // then reverse off a boundary (e.g. a lens on the first line when moving up) to a real text row.
            int dir = deltaLines < 0 ? -1 : 1;
            while (IsLensRow(targetRow) && targetRow + dir >= 0 && targetRow + dir < VisibleRowCount())
                targetRow += dir;
            while (IsLensRow(targetRow) && targetRow - dir >= 0 && targetRow - dir < VisibleRowCount())
                targetRow -= dir;
        }
        int target = RowToLine(targetRow);
        int col = RawIndexFromVisualColumn(_document.GetLine(target), RowSegBase(targetRow) + screenCol);
        col = Math.Clamp(col, RowStart(targetRow), RowEnd(targetRow));
        MoveCaret(target, col, extend, updateDesired: false);
    }

    private int SmartHomeColumn(int line)
    {
        string s = _document.GetLine(line);
        int firstNonWs = 0;
        while (firstNonWs < s.Length && (s[firstNonWs] == ' ' || s[firstNonWs] == '\t'))
            firstNonWs++;
        if (firstNonWs == s.Length)
            return 0; // blank/whitespace-only line
        return _caretCol == firstNonWs ? 0 : firstNonWs;
    }

    private (int Line, int Col) StepLeft(int line, int col)
    {
        if (col > 0)
            return (line, col - 1);
        if (line > 0)
            return (line - 1, _document.GetLine(line - 1).Length);
        return (0, 0);
    }

    private (int Line, int Col) StepRight(int line, int col)
    {
        int len = _document.GetLine(line).Length;
        if (col < len)
            return (line, col + 1);
        if (line < _document.LineCount - 1)
            return (line + 1, 0);
        return (line, len);
    }

    private (int Line, int Col) PrevWord(int line, int col)
    {
        if (col == 0)
            return StepLeft(line, col);
        string s = _document.GetLine(line);
        int i = col;
        while (i > 0 && char.IsWhiteSpace(s[i - 1]))
            i--;
        while (i > 0 && IsWordChar(s[i - 1]))
            i--;
        return (line, i == col ? Math.Max(0, col - 1) : i);
    }

    private (int Line, int Col) NextWord(int line, int col)
    {
        string s = _document.GetLine(line);
        if (col >= s.Length)
            return StepRight(line, col);
        int i = col;
        while (i < s.Length && IsWordChar(s[i]))
            i++;
        while (i < s.Length && char.IsWhiteSpace(s[i]))
            i++;
        return (line, i == col ? Math.Min(s.Length, col + 1) : i);
    }

    private static bool IsWordChar(char ch) => char.IsLetterOrDigit(ch) || ch == '_';

    private void EnsureCaretVisible()
    {
        // Skip until a real layout exists; the first paint computes the viewport and re-checks.
        if (_lineHeight <= 0 || _charWidth <= 0 || _viewTextW <= 0 || _viewTextH <= 0)
            return;

        int top = LineColToRow(_caretLine, _caretCol) * _lineHeight;
        if (top < _scrollY)
            _scrollY = top;
        else if (top + _lineHeight > _scrollY + _viewTextH)
            _scrollY = top + _lineHeight - _viewTextH;

        int cx = (int)(VisualColumn(_document.GetLine(_caretLine), _caretCol) * _charWidth);
        int margin = (int)(_charWidth * 2);
        if (cx - margin < _scrollX)
            _scrollX = cx - margin;
        else if (cx + margin > _scrollX + _viewTextW)
            _scrollX = cx + margin - _viewTextW;

        // Clamp against freshly-computed content extents (an edit may have changed line count / width).
        int maxY = Math.Max(0, VisibleRowCount() * _lineHeight - _viewTextH);
        int maxX = Math.Max(0, (int)Math.Ceiling(_maxLineCols * _charWidth) - _viewTextW);
        _scrollX = Math.Clamp(_scrollX, 0, maxX);
        _scrollY = Math.Clamp(_scrollY, 0, maxY);
    }

    // ── Multi-cursor ──

    private sealed class Caret
    {
        public int AnchorLine,
            AnchorCol,
            CaretLine,
            CaretCol,
            DesiredCol;

        public bool HasSelection => AnchorLine != CaretLine || AnchorCol != CaretCol;

        public (int sL, int sC, int eL, int eC) Ordered() =>
            AnchorLine < CaretLine || (AnchorLine == CaretLine && AnchorCol <= CaretCol)
                ? (AnchorLine, AnchorCol, CaretLine, CaretCol)
                : (CaretLine, CaretCol, AnchorLine, AnchorCol);
    }

    /// <summary>Number of active carets — 1 in normal single-cursor mode, more during multi-cursor editing.</summary>
    public int CaretCount => 1 + _secondaryCarets.Count;

    private bool HasMultipleCarets => _secondaryCarets.Count > 0;

    private Caret PrimaryCaret() =>
        new()
        {
            AnchorLine = _anchorLine,
            AnchorCol = _anchorCol,
            CaretLine = _caretLine,
            CaretCol = _caretCol,
            DesiredCol = _desiredCol,
        };

    private void WritePrimary(Caret c)
    {
        _anchorLine = c.AnchorLine;
        _anchorCol = c.AnchorCol;
        _caretLine = c.CaretLine;
        _caretCol = c.CaretCol;
        _desiredCol = c.DesiredCol;
        _hasSelection = c.HasSelection;
    }

    // Primary first, then secondaries; each a fresh independent Caret. The primary mirrors the _caret*/_anchor* fields.
    private List<Caret> AllCarets()
    {
        var list = new List<Caret>(_secondaryCarets.Count + 1) { PrimaryCaret() };
        list.AddRange(_secondaryCarets);
        return list;
    }

    /// <summary>Drop all secondary carets, leaving only the primary. Returns true if anything changed.</summary>
    public bool CollapseCarets()
    {
        if (_secondaryCarets.Count == 0)
            return false;
        _secondaryCarets.Clear();
        _coalesceBroken = true;
        Invalidate();
        RaiseStateChanged();
        return true;
    }

    private static int ComparePos(int l1, int c1, int l2, int c2) => l1 != l2 ? l1.CompareTo(l2) : c1.CompareTo(c2);

    // Two carets overlap if their ordered ranges intersect (touching counts, so duplicate zero-width carets merge).
    private static bool CaretsOverlap(Caret a, Caret b)
    {
        var (asl, asc, ael, aec) = a.Ordered();
        var (bsl, bsc, bel, bec) = b.Ordered();
        // Merge on a true interior overlap (a point strictly inside both, which also covers a zero-width
        // caret inside the other's selection) OR identical ranges (dedup of coincident carets/selections).
        // Selections that merely TOUCH at one endpoint (e.g. adjacent single-char occurrences) do not merge.
        bool interior = ComparePos(asl, asc, bel, bec) < 0 && ComparePos(bsl, bsc, ael, aec) < 0;
        bool identical = ComparePos(asl, asc, bsl, bsc) == 0 && ComparePos(ael, aec, bel, bec) == 0;
        return interior || identical;
    }

    // Dedupe identical carets and merge overlapping ones into a single spanning selection, keeping the
    // primary's identity (the merged caret covering the old primary position stays primary).
    private void MergeCarets()
    {
        if (_secondaryCarets.Count == 0)
            return;

        var all = AllCarets();
        var primary = all[0];
        all.Sort(
            (x, y) =>
            {
                var (xs, xsc, _, _) = x.Ordered();
                var (ys, ysc, _, _) = y.Ordered();
                return ComparePos(xs, xsc, ys, ysc);
            }
        );

        var merged = new List<Caret>();
        foreach (var c in all)
        {
            if (merged.Count > 0 && CaretsOverlap(merged[^1], c))
            {
                var prev = merged[^1];
                var (psl, psc, pel, pec) = prev.Ordered();
                var (csl, csc, cel, cec) = c.Ordered();
                int sl = ComparePos(psl, psc, csl, csc) <= 0 ? psl : csl;
                int sc = ComparePos(psl, psc, csl, csc) <= 0 ? psc : csc;
                int el = ComparePos(pel, pec, cel, cec) >= 0 ? pel : cel;
                int ec = ComparePos(pel, pec, cel, cec) >= 0 ? pec : cec;
                merged[^1] = new Caret
                {
                    AnchorLine = sl,
                    AnchorCol = sc,
                    CaretLine = el,
                    CaretCol = ec,
                    DesiredCol = VisualColumn(_document.GetLine(el), ec),
                };
            }
            else
            {
                merged.Add(c);
            }
        }

        Caret newPrimary = merged.Find(m => CaretContains(m, primary.CaretLine, primary.CaretCol)) ?? merged[^1];
        merged.Remove(newPrimary);
        WritePrimary(newPrimary);
        _secondaryCarets.Clear();
        _secondaryCarets.AddRange(merged);
    }

    private static bool CaretContains(Caret c, int line, int col)
    {
        var (sl, sc, el, ec) = c.Ordered();
        return ComparePos(sl, sc, line, col) <= 0 && ComparePos(line, col, el, ec) <= 0;
    }

    /// <summary>Add a caret on the line above the topmost caret (VS Code Ctrl+Alt+Up). No-op when read-only.</summary>
    public void AddCaretAbove() => AddCaretVertical(down: false);

    /// <summary>Add a caret on the line below the bottommost caret (VS Code Ctrl+Alt+Down). No-op when read-only.</summary>
    public void AddCaretBelow() => AddCaretVertical(down: true);

    private void AddCaretVertical(bool down)
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        var all = AllCarets();
        Caret edge = all[0];
        foreach (var c in all)
        {
            int cmp = ComparePos(c.CaretLine, c.CaretCol, edge.CaretLine, edge.CaretCol);
            if (down ? cmp > 0 : cmp < 0)
                edge = c;
        }
        int targetLine = edge.CaretLine + (down ? 1 : -1);
        if (targetLine < 0 || targetLine >= _document.LineCount)
            return; // no room above/below

        int col = RawIndexFromVisualColumn(_document.GetLine(targetLine), edge.DesiredCol);
        _secondaryCarets.Add(PrimaryCaret()); // demote the current primary; the new caret becomes primary
        _anchorLine = _caretLine = targetLine;
        _anchorCol = _caretCol = col;
        _desiredCol = edge.DesiredCol;
        _hasSelection = false;
        _coalesceBroken = true;
        MergeCarets();
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    // Case-sensitive, non-overlapping substring occurrences across the whole document.
    private List<(int Line, int Col)> FindLiteral(string pattern)
    {
        var result = new List<(int, int)>();
        if (pattern.Length == 0 || pattern.Contains('\n'))
            return result;
        for (int line = 0; line < _document.LineCount; line++)
        {
            string s = _document.GetLine(line);
            int from = 0;
            while (from <= s.Length - pattern.Length)
            {
                int idx = s.IndexOf(pattern, from, StringComparison.Ordinal);
                if (idx < 0)
                    break;
                result.Add((line, idx));
                from = idx + pattern.Length;
            }
        }
        return result;
    }

    // The single-line text the multi-cursor occurrence commands match on: the selection, or the word at the
    // primary caret (which it selects as a side effect). Null when there is nothing to match.
    private string? OccurrencePattern()
    {
        if (!_hasSelection)
        {
            var (ws, we) = WordRangeAt(_caretLine, _caretCol);
            if (ws == we)
                return null;
            _anchorLine = _caretLine;
            _anchorCol = ws;
            _caretCol = we;
            _hasSelection = true;
            _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
            return _document.GetLine(_caretLine)[ws..we];
        }
        var (sL, sC, eL, eC) = OrderedSelection();
        if (sL != eL)
            return null; // a multi-line selection isn't a single occurrence pattern
        return _document.GetLine(sL)[sC..eC];
    }

    /// <summary>
    /// VS Code Ctrl+D: with no selection, select the word at the caret; otherwise add a caret selecting the
    /// next occurrence of the selected text (wrapping). No-op when read-only.
    /// </summary>
    public void AddNextOccurrence()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        bool hadSelection = _hasSelection;
        string? pattern = OccurrencePattern();
        if (pattern is null || pattern.Length == 0)
            return;
        if (!hadSelection)
        {
            // First press just selects the word; the caret/selection change is enough.
            _coalesceBroken = true;
            EnsureCaretVisible();
            Invalidate();
            RaiseStateChanged();
            return;
        }

        var occ = FindLiteral(pattern);
        if (occ.Count == 0)
            return;

        var taken = new HashSet<(int, int)>();
        Caret edge = null!;
        foreach (var c in AllCarets())
        {
            var (csl, csc, _, _) = c.Ordered();
            taken.Add((csl, csc));
            if (edge is null || ComparePos(c.CaretLine, c.CaretCol, edge.CaretLine, edge.CaretCol) > 0)
                edge = c;
        }

        (int Line, int Col)? pick = null;
        foreach (var o in occ) // occ is in document order; first one strictly after the bottommost caret
            if (ComparePos(o.Line, o.Col, edge.CaretLine, edge.CaretCol) > 0 && !taken.Contains(o))
            {
                pick = o;
                break;
            }
        if (pick is null)
            foreach (var o in occ) // wrap: first not-yet-taken occurrence
                if (!taken.Contains(o))
                {
                    pick = o;
                    break;
                }
        if (pick is not { } p)
            return; // every occurrence already has a caret

        _secondaryCarets.Add(PrimaryCaret());
        _anchorLine = p.Line;
        _anchorCol = p.Col;
        _caretLine = p.Line;
        _caretCol = p.Col + pattern.Length;
        _hasSelection = true;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        _coalesceBroken = true;
        MergeCarets();
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>VS Code Ctrl+Shift+L: put a caret on every occurrence of the selection (or word at caret).</summary>
    public void SelectAllOccurrences()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        string? pattern = OccurrencePattern();
        if (pattern is null || pattern.Length == 0)
            return;
        var occ = FindLiteral(pattern);
        if (occ.Count <= 1)
        {
            Invalidate();
            RaiseStateChanged();
            return; // only the current one — leave it selected
        }

        _secondaryCarets.Clear();
        for (int i = 0; i < occ.Count - 1; i++)
            _secondaryCarets.Add(
                new Caret
                {
                    AnchorLine = occ[i].Line,
                    AnchorCol = occ[i].Col,
                    CaretLine = occ[i].Line,
                    CaretCol = occ[i].Col + pattern.Length,
                    DesiredCol = VisualColumn(_document.GetLine(occ[i].Line), occ[i].Col + pattern.Length),
                }
            );
        var last = occ[^1];
        _anchorLine = last.Line;
        _anchorCol = last.Col;
        _caretLine = last.Line;
        _caretCol = last.Col + pattern.Length;
        _hasSelection = true;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        _coalesceBroken = true;
        MergeCarets();
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    // Apply a per-caret movement to every caret (plain/Shift navigation in multi-cursor mode), then merge.
    private void MoveAllCarets(Func<Caret, (int Line, int Col)> step, bool extend, bool updateDesired = true)
    {
        var all = AllCarets();
        foreach (var c in all)
        {
            var (nl, nc) = step(c);
            c.CaretLine = Math.Clamp(nl, 0, _document.LineCount - 1);
            c.CaretCol = Math.Clamp(nc, 0, _document.GetLine(c.CaretLine).Length);
            if (!extend)
            {
                c.AnchorLine = c.CaretLine;
                c.AnchorCol = c.CaretCol;
            }
            if (updateDesired)
                c.DesiredCol = VisualColumn(_document.GetLine(c.CaretLine), c.CaretCol);
        }
        WritePrimary(all[0]);
        _secondaryCarets.Clear();
        for (int i = 1; i < all.Count; i++)
            _secondaryCarets.Add(all[i]);
        _coalesceBroken = true;
        MergeCarets();
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    // Plain navigation keys in multi-cursor mode: move every caret. Returns false for non-nav keys (and any
    // Alt combo) so they fall through to the normal single-caret switch.
    private bool TryHandleMultiCaretNav(int keyCode, bool ctrl, bool shift, bool alt)
    {
        if (alt)
            return false;
        switch (keyCode)
        {
            case 0x25: // Left
                MoveAllCarets(c => ctrl ? PrevWord(c.CaretLine, c.CaretCol) : StepLeft(c.CaretLine, c.CaretCol), shift);
                return true;
            case 0x27: // Right
                MoveAllCarets(c => ctrl ? NextWord(c.CaretLine, c.CaretCol) : StepRight(c.CaretLine, c.CaretCol), shift);
                return true;
            case 0x26 when !ctrl: // Up
                MoveAllCarets(c => VerticalTargetFor(c, -1), shift, updateDesired: false);
                return true;
            case 0x28 when !ctrl: // Down
                MoveAllCarets(c => VerticalTargetFor(c, 1), shift, updateDesired: false);
                return true;
            case 0x21 when !ctrl: // PageUp
                MoveAllCarets(c => VerticalTargetFor(c, -VisibleLineCount()), shift, updateDesired: false);
                return true;
            case 0x22 when !ctrl: // PageDown
                MoveAllCarets(c => VerticalTargetFor(c, VisibleLineCount()), shift, updateDesired: false);
                return true;
            case 0x24: // Home
                MoveAllCarets(c => ctrl ? (0, 0) : (c.CaretLine, FirstNonWsColumn(c.CaretLine)), shift);
                return true;
            case 0x23: // End
                MoveAllCarets(
                    c =>
                        ctrl
                            ? (_document.LineCount - 1, _document.GetLine(_document.LineCount - 1).Length)
                            : (c.CaretLine, _document.GetLine(c.CaretLine).Length),
                    shift
                );
                return true;
            default:
                return false;
        }
    }

    private (int Line, int Col) VerticalTargetFor(Caret c, int deltaLines)
    {
        int target = Math.Clamp(c.CaretLine + deltaLines, 0, _document.LineCount - 1);
        int col = RawIndexFromVisualColumn(_document.GetLine(target), c.DesiredCol);
        return (target, col);
    }

    private int FirstNonWsColumn(int line)
    {
        string s = _document.GetLine(line);
        int i = 0;
        while (i < s.Length && (s[i] == ' ' || s[i] == '\t'))
            i++;
        return i == s.Length ? 0 : i;
    }

    /// <summary>Caret positions (primary first) for tests, as (line, col) of each caret head.</summary>
    internal IReadOnlyList<(int Line, int Col)> DebugCaretPositions()
    {
        var list = new List<(int, int)> { (_caretLine, _caretCol) };
        foreach (var c in _secondaryCarets)
            list.Add((c.CaretLine, c.CaretCol));
        return list;
    }

    // A mouse point as (line, visual column) — the visual column is NOT clamped to the line length, so a box
    // selection can extend a rectangle past the end of short lines.
    private (int Line, int VisCol) VisualPositionFromPoint(int x, int y)
    {
        int line = Math.Clamp((y - _textTop + _scrollY) / Math.Max(1, _lineHeight), 0, _document.LineCount - 1);
        float relX = x - _textX + _scrollX;
        int visCol = relX <= 0 ? 0 : (int)Math.Round(relX / _charWidth);
        return (line, visCol);
    }

    // Build a caret per line across the visual-column rectangle [anchor, current]. Carets on lines shorter
    // than the rectangle clamp to the line end (a zero-width caret there).
    private void ApplyBoxSelection(int curLine, int curVisCol)
    {
        int minLine = Math.Min(_boxAnchorLine, curLine);
        int maxLine = Math.Max(_boxAnchorLine, curLine);
        int leftVis = Math.Min(_boxAnchorVisCol, curVisCol);
        int rightVis = Math.Max(_boxAnchorVisCol, curVisCol);
        bool caretOnRight = curVisCol >= _boxAnchorVisCol;
        int headVis = caretOnRight ? rightVis : leftVis;
        int tailVis = caretOnRight ? leftVis : rightVis;

        _secondaryCarets.Clear();
        Caret primary = PrimaryCaret();
        for (int L = minLine; L <= maxLine; L++)
        {
            string s = _document.GetLine(L);
            var caret = new Caret
            {
                AnchorLine = L,
                AnchorCol = RawIndexFromVisualColumn(s, tailVis),
                CaretLine = L,
                CaretCol = RawIndexFromVisualColumn(s, headVis),
                DesiredCol = headVis,
            };
            if (L == curLine)
                primary = caret;
            else
                _secondaryCarets.Add(caret);
        }
        WritePrimary(primary);
        _coalesceBroken = true;
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>Run a column (box) selection from an anchor to a point, in visual columns (test hook).</summary>
    internal void DebugBoxSelect(int anchorLine, int anchorVisCol, int line, int visCol)
    {
        EnsureInputLayout();
        _boxAnchorLine = anchorLine;
        _boxAnchorVisCol = anchorVisCol;
        ApplyBoxSelection(line, visCol);
    }

    // ── Editing core (every mutation flows through ApplyEdit so undo/redo stays consistent) ──

    private enum EditKind
    {
        Other,
        Typing,
        DeleteBack,
        DeleteForward,
    }

    private sealed class EditRecord
    {
        public int StartLine,
            StartCol;
        public int AfterLine,
            AfterCol;
        public string Removed = "";
        public string Inserted = "";
        public int SelAnchorLine,
            SelAnchorCol,
            SelCaretLine,
            SelCaretCol;
        public bool HadSelection;
        public EditKind Kind;
        public bool Coalescable;

        // When set, this is a composite (multi-caret) edit: a list of child edits applied as one unit.
        // Undo replays the children's inverses in reverse order; redo replays them forward.
        public List<EditRecord>? Children;
    }

    // Multi-caret edit grouping. While _group is non-null, ApplyGroupedEdit appends to it instead of pushing
    // an individual undo record; EndEditGroup wraps the lot into one composite EditRecord.
    private List<EditRecord>? _group;
    private int _grpAnchorLine,
        _grpAnchorCol,
        _grpCaretLine,
        _grpCaretCol;
    private bool _grpHadSelection;

    private void BeginEditGroup()
    {
        _group = [];
        _grpAnchorLine = _anchorLine;
        _grpAnchorCol = _anchorCol;
        _grpCaretLine = _caretLine;
        _grpCaretCol = _caretCol;
        _grpHadSelection = _hasSelection;
    }

    private void EndEditGroup()
    {
        var children = _group;
        _group = null;
        if (children is null || children.Count == 0)
            return;
        _undo.Add(
            new EditRecord
            {
                Children = children,
                SelAnchorLine = _grpAnchorLine,
                SelAnchorCol = _grpAnchorCol,
                SelCaretLine = _grpCaretLine,
                SelCaretCol = _grpCaretCol,
                HadSelection = _grpHadSelection,
                Kind = EditKind.Other,
            }
        );
        if (_undo.Count > MaxUndo)
            _undo.RemoveAt(0);
        _redo.Clear();
        _coalesceBroken = true;
    }

    // A single edit performed as part of a multi-caret group: mutates the document and records the edit into
    // the current group without touching carets or the undo coalescing logic. Returns the after-position.
    private (int Line, int Col) ApplyGroupedEdit(int sL, int sC, int eL, int eC, string insert)
    {
        var record = new EditRecord
        {
            StartLine = sL,
            StartCol = sC,
            Removed = _document.GetTextRange(sL, sC, eL, eC),
            Inserted = insert,
            Kind = EditKind.Other,
        };
        if (sL > eL || (sL == eL && sC > eC))
        {
            record.StartLine = eL;
            record.StartCol = eC;
        }
        _editing = true;
        var (l, c) = _document.ReplaceRange(sL, sC, eL, eC, insert);
        _editing = false;
        record.AfterLine = l;
        record.AfterCol = c;
        _group!.Add(record);
        return (l, c);
    }

    // Insert text at every caret as one undo unit. Carets are edited bottom-to-top so an edit never shifts the
    // recorded position of a not-yet-applied caret above it; each caret collapses to just after its insertion.
    private void InsertAtAllCarets(string text)
    {
        var all = AllCarets();
        var primary = all[0];
        var ordered = new List<Caret>(all);
        ordered.Sort(
            (x, y) =>
            {
                var (xs, xsc, _, _) = x.Ordered();
                var (ys, ysc, _, _) = y.Ordered();
                return -ComparePos(xs, xsc, ys, ysc); // descending (bottom first)
            }
        );

        BeginEditGroup();
        foreach (var caret in ordered)
        {
            var (sL, sC, eL, eC) = caret.Ordered();
            var (l, c) = ApplyGroupedEdit(sL, sC, eL, eC, text);
            caret.AnchorLine = caret.CaretLine = l;
            caret.AnchorCol = caret.CaretCol = c;
            caret.DesiredCol = VisualColumn(_document.GetLine(l), c);
        }
        EndEditGroup();
        WriteCaretsBack(all, primary);
    }

    // Delete at every caret (selection, or one char/step before/after) as one undo unit; bottom-to-top.
    private void DeleteAtAllCarets(bool forward)
    {
        var all = AllCarets();
        var primary = all[0];
        var ordered = new List<Caret>(all);
        ordered.Sort(
            (x, y) =>
            {
                var (xs, xsc, _, _) = x.Ordered();
                var (ys, ysc, _, _) = y.Ordered();
                return -ComparePos(xs, xsc, ys, ysc);
            }
        );

        BeginEditGroup();
        foreach (var caret in ordered)
        {
            int sL,
                sC,
                eL,
                eC;
            if (caret.HasSelection)
            {
                (sL, sC, eL, eC) = caret.Ordered();
            }
            else if (forward)
            {
                (sL, sC) = (caret.CaretLine, caret.CaretCol);
                (eL, eC) = StepRight(caret.CaretLine, caret.CaretCol);
                if (sL == eL && sC == eC)
                    continue; // at document end
            }
            else
            {
                (eL, eC) = (caret.CaretLine, caret.CaretCol);
                (sL, sC) = StepLeft(caret.CaretLine, caret.CaretCol);
                if (sL == eL && sC == eC)
                    continue; // at document start
            }
            var (l, c) = ApplyGroupedEdit(sL, sC, eL, eC, "");
            caret.AnchorLine = caret.CaretLine = l;
            caret.AnchorCol = caret.CaretCol = c;
            caret.DesiredCol = VisualColumn(_document.GetLine(l), c);
        }
        EndEditGroup();
        WriteCaretsBack(all, primary);
    }

    private void WriteCaretsBack(List<Caret> all, Caret primary)
    {
        WritePrimary(primary);
        _secondaryCarets.Clear();
        foreach (var c in all)
            if (!ReferenceEquals(c, primary))
                _secondaryCarets.Add(c);
        _coalesceBroken = true;
        MergeCarets();
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private (int Line, int Col) ApplyEdit(int sL, int sC, int eL, int eC, string insert, EditKind kind)
    {
        // A normal single-caret edit collapses any multi-cursor state: commands that aren't multi-caret-aware
        // (indent, comment, line ops, etc.) run on the primary caret only. Multi-caret edits use the grouped
        // path (ApplyGroupedEdit) instead, which leaves _group non-null and skips this.
        if (_group is null && _secondaryCarets.Count > 0)
            _secondaryCarets.Clear();

        EnsureMetrics();
        EnsureTokens();

        // Snapshot pre-edit selection so undo can restore the caret/selection exactly.
        var record = new EditRecord
        {
            StartLine = sL,
            StartCol = sC,
            Removed = _document.GetTextRange(sL, sC, eL, eC),
            Inserted = insert,
            SelAnchorLine = _anchorLine,
            SelAnchorCol = _anchorCol,
            SelCaretLine = _caretLine,
            SelCaretCol = _caretCol,
            HadSelection = _hasSelection,
            Kind = kind,
            Coalescable = kind != EditKind.Other && !_hasSelection,
        };

        // Normalize the record start to the ordered range so undo math is unambiguous.
        if (sL > eL || (sL == eL && sC > eC))
        {
            record.StartLine = eL;
            record.StartCol = eC;
        }

        _editing = true;
        var (l, c) = _document.ReplaceRange(sL, sC, eL, eC, insert);
        _editing = false;
        record.AfterLine = l;
        record.AfterCol = c;

        PushUndo(record);
        _redo.Clear();

        _hasSelection = false;
        MoveCaret(l, c, false);
        return (l, c);
    }

    private void PushUndo(EditRecord record)
    {
        bool merge = record.Coalescable && !_coalesceBroken && _undo.Count > 0;
        _coalesceBroken = false;

        if (merge)
        {
            var top = _undo[^1];
            if (top.Coalescable && top.Kind == record.Kind && TryCoalesce(top, record))
                return;
        }

        _undo.Add(record);
        if (_undo.Count > MaxUndo)
            _undo.RemoveAt(0);
    }

    private bool TryCoalesce(EditRecord top, EditRecord next)
    {
        switch (next.Kind)
        {
            case EditKind.Typing when top.AfterLine == next.StartLine && top.AfterCol == next.StartCol:
                top.Inserted += next.Inserted;
                top.AfterLine = next.AfterLine;
                top.AfterCol = next.AfterCol;
                return true;

            case EditKind.DeleteBack:
            {
                var (endL, endC) = EndOfText(next.StartLine, next.StartCol, next.Removed);
                if (top.StartLine == endL && top.StartCol == endC)
                {
                    top.Removed = next.Removed + top.Removed;
                    top.StartLine = next.StartLine;
                    top.StartCol = next.StartCol;
                    top.AfterLine = next.StartLine;
                    top.AfterCol = next.StartCol;
                    return true;
                }
                return false;
            }

            case EditKind.DeleteForward when top.StartLine == next.StartLine && top.StartCol == next.StartCol:
                top.Removed += next.Removed;
                return true;

            default:
                return false;
        }
    }

    private static (int Line, int Col) EndOfText(int startLine, int startCol, string text)
    {
        int nl = 0;
        int lastNl = -1;
        for (int i = 0; i < text.Length; i++)
            if (text[i] == '\n')
            {
                nl++;
                lastNl = i;
            }
        return nl == 0 ? (startLine, startCol + text.Length) : (startLine + nl, text.Length - lastNl - 1);
    }

    /// <summary>Undo the most recent edit, restoring the caret/selection that preceded it.</summary>
    public void Undo()
    {
        if (_snippetActive)
            EndSnippetSession(); // the snippet's live stop positions don't survive an undo
        if (_undo.Count == 0)
            return;
        var r = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);

        _editing = true;
        if (r.Children is { } children)
        {
            // Composite (multi-caret) edit: undo each child's inverse in reverse application order.
            for (int i = children.Count - 1; i >= 0; i--)
            {
                var ch = children[i];
                _document.ReplaceRange(ch.StartLine, ch.StartCol, ch.AfterLine, ch.AfterCol, ch.Removed);
            }
        }
        else
        {
            _document.ReplaceRange(r.StartLine, r.StartCol, r.AfterLine, r.AfterCol, r.Removed);
        }
        _editing = false;
        _redo.Add(r);
        _secondaryCarets.Clear(); // undo collapses multi-cursor back to a single caret

        _anchorLine = Math.Clamp(r.SelAnchorLine, 0, _document.LineCount - 1);
        _anchorCol = Math.Clamp(r.SelAnchorCol, 0, _document.GetLine(_anchorLine).Length);
        _caretLine = Math.Clamp(r.SelCaretLine, 0, _document.LineCount - 1);
        _caretCol = Math.Clamp(r.SelCaretCol, 0, _document.GetLine(_caretLine).Length);
        _hasSelection = r.HadSelection && (_anchorLine != _caretLine || _anchorCol != _caretCol);
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        _coalesceBroken = true;
        ReanchorCurrentMatch();
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>Redo the most recently undone edit.</summary>
    public void Redo()
    {
        if (_snippetActive)
            EndSnippetSession();
        if (_redo.Count == 0)
            return;
        var r = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);

        int l,
            c;
        _editing = true;
        if (r.Children is { } children)
        {
            // Composite (multi-caret) edit: redo each child forward.
            (l, c) = (children[^1].AfterLine, children[^1].AfterCol);
            foreach (var ch in children)
            {
                var (cEndL, cEndC) = EndOfText(ch.StartLine, ch.StartCol, ch.Removed);
                (l, c) = _document.ReplaceRange(ch.StartLine, ch.StartCol, cEndL, cEndC, ch.Inserted);
            }
        }
        else
        {
            var (endL, endC) = EndOfText(r.StartLine, r.StartCol, r.Removed);
            (l, c) = _document.ReplaceRange(r.StartLine, r.StartCol, endL, endC, r.Inserted);
        }
        _editing = false;
        _undo.Add(r);
        _secondaryCarets.Clear();

        _hasSelection = false;
        _coalesceBroken = true;
        MoveCaret(l, c, false);
        ReanchorCurrentMatch();
    }

    // After an undo/redo recomputed the match list, point the active-match highlight at the match
    // nearest the restored caret (the list was rebuilt during the edit, before the caret was final).
    private void ReanchorCurrentMatch()
    {
        if (_searchQuery.Length > 0 && _matches.Count > 0)
            _currentMatch = MatchIndexAtOrAfter(_caretLine, _caretCol);
    }

    /// <summary>Indent the selected lines, or insert one indent unit at the caret. No-op when read-only.</summary>
    public void Indent()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        if (_hasSelection && OrderedSelection() is var (s0, _, e0, _) && s0 != BlockEndLine(s0, e0))
            ReindentBlock(indent: true);
        else
            InsertIndentAtCaret();
    }

    /// <summary>Outdent the selected lines (or the caret's line). No-op when read-only.</summary>
    public void Outdent()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        ReindentBlock(indent: false);
    }

    /// <summary>Duplicate the selected lines (or the caret's line) below. No-op when read-only.</summary>
    public void DuplicateLine()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        DuplicateLines(below: true);
    }

    /// <summary>Move the selected lines (or the caret's line) up by one. No-op when read-only.</summary>
    public void MoveLineUp()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        MoveLines(down: false);
    }

    /// <summary>Move the selected lines (or the caret's line) down by one. No-op when read-only.</summary>
    public void MoveLineDown()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        MoveLines(down: true);
    }

    /// <summary>Delete the selected lines (or the caret's line). No-op when read-only.</summary>
    public void DeleteLine()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        DeleteLines();
    }

    /// <summary>Give this editor keyboard focus so the caret shows and typing is routed here.</summary>
    public void Focus() => (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(this, focusVisible: true);

    private const float DefaultFontSize = 13f;

    /// <summary>Increase the font size by one DIP (Ctrl++); clamped to the valid range.</summary>
    public void ZoomIn() => FontSize += 1f;

    /// <summary>Decrease the font size by one DIP (Ctrl+-); clamped to the valid range.</summary>
    public void ZoomOut() => FontSize -= 1f;

    /// <summary>Reset the font size to the default (Ctrl+0).</summary>
    public void ResetZoom() => FontSize = DefaultFontSize;

    /// <summary>Select the caret's whole line (VS Code Ctrl+L). Collapses any multi-cursor state.</summary>
    public void SelectCurrentLine()
    {
        EnsureInputLayout();
        _secondaryCarets.Clear();
        SelectLineAt(_caretLine);
    }

    /// <summary>
    /// Grow the selection one step up the ladder caret→word→line→document (VS Code Shift+Alt+Right), pushing
    /// the prior selection so <see cref="ShrinkSelection"/> can step back. Allowed while read-only.
    /// </summary>
    public void ExpandSelection()
    {
        EnsureInputLayout();
        _secondaryCarets.Clear();

        // If the current selection isn't the one we last produced, the user changed it manually — reset.
        var ordered = OrderedSelection();
        if (_lastExpand is not { } le || le != ordered)
            _expandStack.Clear();

        (int sL, int sC, int eL, int eC) next;
        if (!_hasSelection)
        {
            var (ws, we) = WordRangeAt(_caretLine, _caretCol);
            next = ws != we ? (_caretLine, ws, _caretLine, we) : FullLineRange(_caretLine, _caretLine);
        }
        else
        {
            var (sL, sC, eL, eC) = ordered;
            var lineRange = FullLineRange(sL, eL);
            if ((sL, sC, eL, eC) != lineRange)
                next = lineRange; // word/partial → whole line(s)
            else
            {
                int last = _document.LineCount - 1;
                next = (0, 0, last, _document.GetLine(last).Length); // whole line(s) → whole document
            }
        }

        if (_hasSelection && next == ordered)
            return; // nothing larger to select

        _expandStack.Add((_anchorLine, _anchorCol, _caretLine, _caretCol, _hasSelection));
        ApplyExpandRange(next);
    }

    /// <summary>Step the selection back to the previous expand level (VS Code Shift+Alt+Left).</summary>
    public void ShrinkSelection()
    {
        if (_expandStack.Count == 0)
            return;
        EnsureInputLayout();
        var prev = _expandStack[^1];
        _expandStack.RemoveAt(_expandStack.Count - 1);
        _anchorLine = Math.Clamp(prev.AnchorLine, 0, _document.LineCount - 1);
        _anchorCol = Math.Clamp(prev.AnchorCol, 0, _document.GetLine(_anchorLine).Length);
        _caretLine = Math.Clamp(prev.CaretLine, 0, _document.LineCount - 1);
        _caretCol = Math.Clamp(prev.CaretCol, 0, _document.GetLine(_caretLine).Length);
        _hasSelection = prev.HadSelection && (_anchorLine != _caretLine || _anchorCol != _caretCol);
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        _lastExpand = OrderedSelection();
        _coalesceBroken = true;
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private (int sL, int sC, int eL, int eC) FullLineRange(int sL, int eL) => (sL, 0, eL, _document.GetLine(eL).Length);

    private void ApplyExpandRange((int sL, int sC, int eL, int eC) r)
    {
        _anchorLine = r.sL;
        _anchorCol = r.sC;
        _caretLine = r.eL;
        _caretCol = r.eC;
        _hasSelection = r.sL != r.eL || r.sC != r.eC;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        _lastExpand = r;
        _coalesceBroken = true;
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    // ── Bookmarks ──

    /// <summary>The bookmarked line numbers (0-based), in ascending order.</summary>
    public IReadOnlyCollection<int> Bookmarks => _bookmarks;

    /// <summary>Toggle a bookmark on the caret's line.</summary>
    public void ToggleBookmark()
    {
        if (!_bookmarks.Remove(_caretLine))
            _bookmarks.Add(_caretLine);
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>Remove all bookmarks.</summary>
    public void ClearBookmarks()
    {
        if (_bookmarks.Count == 0)
            return;
        _bookmarks.Clear();
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>Move the caret to the next bookmark below it, wrapping to the first.</summary>
    public void NextBookmark() => GoToBookmark(forward: true);

    /// <summary>Move the caret to the previous bookmark above it, wrapping to the last.</summary>
    public void PreviousBookmark() => GoToBookmark(forward: false);

    private void GoToBookmark(bool forward)
    {
        if (_bookmarks.Count == 0)
            return;
        EnsureInputLayout();
        int target = -1;
        if (forward)
        {
            foreach (int l in _bookmarks)
                if (l > _caretLine)
                {
                    target = l;
                    break;
                }
            if (target < 0)
                target = _bookmarks.Min; // wrap to first
        }
        else
        {
            foreach (int l in _bookmarks)
                if (l < _caretLine)
                    target = l; // last one still below the caret
                else
                    break;
            if (target < 0)
                target = _bookmarks.Max; // wrap to last
        }
        _secondaryCarets.Clear();
        MoveCaret(target, 0, false);
    }

    // Keep bookmark line numbers correct across edits that add/remove lines.
    private void AdjustBookmarks(TextChange change) => AdjustLineSet(_bookmarks, change);

    // Keep a set of line indices (bookmarks, fold starts) correct across an edit that adds/removes lines:
    // drop indices strictly inside the replaced span, shift those below by the line delta, clear on reset.
    private void AdjustLineSet(SortedSet<int> set, TextChange change)
    {
        if (set.Count == 0)
            return;
        if (change.IsReset)
        {
            set.Clear();
            return;
        }
        int delta = change.NewLineCount - change.OldLineCount;
        if (delta == 0)
            return;
        int spanEnd = change.StartLine + change.OldLineCount; // exclusive
        var updated = new List<int>(set.Count);
        foreach (int l in set)
        {
            if (l > change.StartLine && l < spanEnd)
                continue;
            updated.Add(l >= spanEnd ? l + delta : l);
        }
        set.Clear();
        int n = _document.LineCount;
        foreach (int l in updated)
            if (l >= 0 && l < n)
                set.Add(l);
    }

    // ── Code folding ──

    // The end line of the indentation-based foldable region starting at `start` — the last non-blank line
    // more indented than `start`. Returns `start` itself when the line isn't a foldable header.
    private int FoldableRegionEnd(int start)
    {
        int n = _document.LineCount;
        if ((uint)start >= (uint)n)
            return start;
        string s = _document.GetLine(start);
        if (IsLeadingWhitespaceOnly(s, s.Length))
            return start;
        int baseIndent = VisualColumn(s, LeadingWhitespace(s));
        int end = start;
        for (int i = start + 1; i < n; i++)
        {
            string t = _document.GetLine(i);
            if (IsLeadingWhitespaceOnly(t, t.Length))
                continue; // blank lines stay with the region only if a deeper line follows
            if (VisualColumn(t, LeadingWhitespace(t)) > baseIndent)
                end = i;
            else
                break;
        }
        return end;
    }

    /// <summary>Whether the line begins a foldable region (has more-indented lines beneath it).</summary>
    public bool IsFoldable(int line) => FoldableRegionEnd(line) > line;

    /// <summary>Whether the region starting at the line is currently collapsed.</summary>
    public bool IsFolded(int line) => _foldedStarts.Contains(line) && FoldableRegionEnd(line) > line;

    /// <summary>Collapse or expand the foldable region starting at the caret's line (or the given line).</summary>
    public void ToggleFold() => ToggleFold(_caretLine);

    /// <summary>Collapse or expand the foldable region starting at <paramref name="line"/>.</summary>
    public void ToggleFold(int line)
    {
        if (!IsFoldable(line))
            return;
        if (!_foldedStarts.Remove(line))
            _foldedStarts.Add(line);
        _visibleDirty = true;
        // If the caret is now hidden inside a collapsed region, pull it to the fold header.
        if (!IsLineVisible(_caretLine))
            MoveCaret(NearestVisibleLine(_caretLine), _caretCol, false);
        else
        {
            EnsureCaretVisible();
            Invalidate();
            RaiseStateChanged();
        }
    }

    /// <summary>Collapse every foldable region.</summary>
    public void FoldAll()
    {
        int n = _document.LineCount;
        for (int i = 0; i < n; i++)
            if (IsFoldable(i))
                _foldedStarts.Add(i);
        _visibleDirty = true;
        if (!IsLineVisible(_caretLine))
            MoveCaret(NearestVisibleLine(_caretLine), 0, false);
        else
        {
            EnsureCaretVisible();
            Invalidate();
            RaiseStateChanged();
        }
    }

    /// <summary>Expand every collapsed region.</summary>
    public void UnfoldAll()
    {
        if (_foldedStarts.Count == 0)
            return;
        _foldedStarts.Clear();
        _visibleDirty = true;
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private void EnsureVisibleLines()
    {
        EnsureCodeLenses(); // may flag _visibleDirty when the set of reserved annotation rows changed
        if (!_visibleDirty)
            return;
        _visibleLines.Clear();
        _rowStart.Clear();
        _rowEnd.Clear();
        int n = _document.LineCount;
        int i = 0;
        while (i < n)
        {
            EmitLineRows(i);
            if (_foldedStarts.Count > 0 && _foldedStarts.Contains(i))
            {
                int end = FoldableRegionEnd(i);
                if (end > i)
                {
                    i = end + 1;
                    continue;
                }
            }
            i++;
        }
        _visibleDirty = false;
    }

    // Append one visual row per wrap segment of a line (a single full-width row when wrap is off → identity),
    // preceded by a reserved code-lens annotation row (segment start -1) when the line carries any lens.
    private void EmitLineRows(int line)
    {
        if (_codeLensByLine.Count > 0 && _codeLensByLine.ContainsKey(line))
        {
            _visibleLines.Add(line);
            _rowStart.Add(-1); // sentinel: a lens annotation row sits directly above this line's first text row
            _rowEnd.Add(-1);
        }
        string s = _document.GetLine(line);
        if (!_wordWrap || _wrapColumns == int.MaxValue || s.Length == 0)
        {
            _visibleLines.Add(line);
            _rowStart.Add(0);
            _rowEnd.Add(s.Length);
            return;
        }
        int pos = 0;
        while (pos < s.Length)
        {
            int end = WrapSegmentEnd(s, pos, _wrapColumns);
            _visibleLines.Add(line);
            _rowStart.Add(pos);
            _rowEnd.Add(end);
            pos = end;
        }
    }

    // The raw index where the wrap segment starting at `start` ends, fitting ≤ cols visual columns and
    // preferring a break just after the last whitespace (word wrap); falls back to a hard break for a long word.
    private int WrapSegmentEnd(string s, int start, int cols)
    {
        int vis = 0,
            i = start,
            lastBreak = -1;
        while (i < s.Length)
        {
            int w = s[i] == '\t' ? _tabSize - vis % _tabSize : 1;
            if (vis + w > cols && i > start)
                break; // would overflow this row (always keep ≥1 char to make progress)
            vis += w;
            i++;
            if (i < s.Length && (s[i - 1] == ' ' || s[i - 1] == '\t'))
                lastBreak = i; // a break opportunity sits just after this whitespace
        }
        if (i >= s.Length)
            return s.Length;
        return lastBreak > start ? lastBreak : i;
    }

    private int VisibleRowCount()
    {
        EnsureVisibleLines();
        return _visibleLines.Count;
    }

    // Visual row → document line.
    private int RowToLine(int row)
    {
        EnsureVisibleLines();
        if (_visibleLines.Count == 0)
            return 0;
        return _visibleLines[Math.Clamp(row, 0, _visibleLines.Count - 1)];
    }

    private int RowStart(int row)
    {
        EnsureVisibleLines();
        return _rowStart.Count == 0 ? 0 : _rowStart[Math.Clamp(row, 0, _rowStart.Count - 1)];
    }

    private int RowEnd(int row)
    {
        EnsureVisibleLines();
        return _rowEnd.Count == 0 ? 0 : _rowEnd[Math.Clamp(row, 0, _rowEnd.Count - 1)];
    }

    // Visual column of a row's segment start — the horizontal origin offset (0 unless this is a wrapped row).
    private int RowSegBase(int row) => VisualColumn(_document.GetLine(RowToLine(row)), RowStart(row));

    // Document line → its FIRST visual row. A hidden (folded) line maps to its fold header's row.
    private int LineToRow(int line)
    {
        EnsureVisibleLines();
        if (_visibleLines.Count == 0)
            return 0;
        int lo = 0,
            hi = _visibleLines.Count; // lower bound: first row with _visibleLines[row] >= line
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (_visibleLines[mid] < line)
                lo = mid + 1;
            else
                hi = mid;
        }
        if (lo < _visibleLines.Count && _visibleLines[lo] == line)
        {
            // Skip the reserved code-lens annotation row(s) to reach the line's first text row.
            while (lo < _visibleLines.Count - 1 && _rowStart[lo] < 0 && _visibleLines[lo] == line)
                lo++;
            return lo; // first text segment of the line
        }
        return Math.Max(0, lo - 1); // line hidden → its fold header row
    }

    // Document (line, col) → the visual row containing that column (its wrap segment).
    private int LineColToRow(int line, int col)
    {
        int row = LineToRow(line);
        EnsureVisibleLines();
        while (row + 1 < _visibleLines.Count && _visibleLines[row + 1] == line && col >= _rowEnd[row])
            row++;
        return row;
    }

    private bool IsLineVisible(int line)
    {
        EnsureVisibleLines();
        return _visibleLines.Count > 0 && _visibleLines[LineToRow(line)] == line;
    }

    private int NearestVisibleLine(int line) => RowToLine(LineToRow(line));

    // Screen Y of the row containing (line, col). Identity with line*lineHeight when nothing is folded/wrapped.
    private int LineYCol(int line, int col) => _textTop - _scrollY + LineColToRow(line, col) * _lineHeight;

    // Screen X of a column, relative to its wrap segment's start (so wrapped continuations align to the left).
    private float ColX(int line, int col)
    {
        int row = LineColToRow(line, col);
        int segBase = VisualColumn(_document.GetLine(line), RowStart(row));
        return _textX - _scrollX + (VisualColumn(_document.GetLine(line), col) - segBase) * _charWidth + InlayShift(line, col);
    }

    private int LineIndentVisual(int line)
    {
        string s = _document.GetLine(line);
        return IsLeadingWhitespaceOnly(s, s.Length) ? int.MaxValue : VisualColumn(s, LeadingWhitespace(s));
    }

    // The enclosing scope headers (outermost first) for the top visible line: less-indented lines above it
    // whose region contains it. Drives sticky scroll.
    private List<int> StickyHeaders() => StickyHeadersFor(RowToLine(_scrollY / Math.Max(1, _lineHeight)));

    private List<int> StickyHeadersFor(int topLine)
    {
        var result = new List<int>();
        int minIndent = LineIndentVisual(topLine);
        for (int i = topLine - 1; i >= 0 && result.Count < StickyMaxHeaders; i--)
        {
            string s = _document.GetLine(i);
            if (IsLeadingWhitespaceOnly(s, s.Length))
                continue;
            int ind = VisualColumn(s, LeadingWhitespace(s));
            if (ind < minIndent && FoldableRegionEnd(i) >= topLine)
            {
                result.Add(StickyDisplayLine(i));
                minIndent = ind;
                if (ind == 0)
                    break;
            }
        }
        result.Reverse();
        return result;
    }

    // The line to PIN for a region. When the region opens with a brace on its own line (Allman style), the
    // declaration sits above it — show that ("public sealed class Foo"), not the bare "{". Handles both
    // more-indented signature continuations and same-indent multi-line signatures (climbing trailing ','/'(').
    private int StickyDisplayLine(int headerLine)
    {
        string h = _document.GetLine(headerLine);
        int t = LeadingWhitespace(h);
        if (t >= h.Length || h[t] != '{')
            return headerLine; // already a declaration (e.g. "class Foo {" or "def m:")
        int braceIndent = VisualColumn(h, t);
        for (int i = headerLine - 1; i >= 0; i--)
        {
            string s = _document.GetLine(i);
            if (IsLeadingWhitespaceOnly(s, s.Length))
                continue;
            int ind = VisualColumn(s, LeadingWhitespace(s));
            if (ind > braceIndent)
                continue; // an indented wrapped-signature continuation → keep scanning upward
            if (ind < braceIndent)
                break; // reached an outer scope without a declaration → keep the brace line
            // ind == braceIndent: the declaration, or the last line of a same-indent multi-line signature.
            // Climb past further signature lines (each opened by a trailing ',' or '(') to the first line.
            int decl = i;
            for (int j = i - 1; j >= 0; j--)
            {
                string above = _document.GetLine(j);
                if (IsLeadingWhitespaceOnly(above, above.Length))
                    break;
                if (VisualColumn(above, LeadingWhitespace(above)) < braceIndent)
                    break;
                string trimmed = above.TrimEnd();
                char last = trimmed.Length > 0 ? trimmed[^1] : ' ';
                if (last != ',' && last != '(')
                    break; // a complete prior line → `decl` is the declaration's first line
                decl = j;
            }
            return decl;
        }
        return headerLine;
    }

    /// <summary>The pinned scope-header lines if <paramref name="topLine"/> were the top visible line (test hook).</summary>
    internal IReadOnlyList<int> DebugStickyHeadersAt(int topLine) => StickyHeadersFor(topLine);

    private void PaintStickyHeaders(IDrawingContext ctx, Rectangle contentArea, SyntaxTheme palette)
    {
        var headers = StickyHeaders();
        headers.RemoveAll(h => !IsLineVisible(h)); // never pin a line that a fold has hidden
        if (headers.Count == 0)
            return;
        int bandH = headers.Count * _lineHeight;
        // Span the full content width; the v-scrollbar and minimap repaint over their own strips afterward.
        int bandW = contentArea.Width;
        for (int k = 0; k < headers.Count; k++)
        {
            int y = _textTop + k * _lineHeight;
            ctx.FillRectangle(contentArea.X, y, bandW, _lineHeight, Tokens.Surface2);
            if (_showLineNumbers && _gutterW > 0)
                ctx.DrawText(
                    (headers[k] + 1).ToString(),
                    _fontFamily,
                    _fontSize,
                    0,
                    palette.Gutter,
                    contentArea.X + GutterLeftPad,
                    y,
                    _gutterW - GutterLeftPad - GutterRightPad,
                    _lineHeight,
                    2,
                    1
                );
        }
        ctx.SetClip(_textX, _textTop, _viewTextW, bandH);
        for (int k = 0; k < headers.Count; k++)
            PaintLine(ctx, headers[k], _textTop + k * _lineHeight, palette);
        ctx.ResetClip();
        if (_showLineNumbers && _gutterW > 0) // keep the gutter separator visible through the band
            ctx.FillRectangle(contentArea.X + _gutterW, _textTop, 1, bandH, Tokens.BorderSubtle);
        ctx.FillRectangle(contentArea.X, _textTop + bandH, bandW, 1, Tokens.BorderSubtle);
    }

    // A faint "⋯" after a collapsed region's header line, marking the hidden content.
    private void PaintFoldIndicator(IDrawingContext ctx, int line, int y, SyntaxTheme palette)
    {
        string s = _document.GetLine(line);
        int vc = VisualColumn(s, s.Length);
        float x = _textX - _scrollX + (vc + 1) * _charWidth;
        if (x > _textX + _viewTextW)
            return;
        ctx.DrawText("⋯", _fontFamily, _fontSize, 0, palette.Gutter, x, y, _charWidth * 2, _lineHeight, 0, 1);
    }

    /// <summary>The document line shown at each visual row (test hook for folding).</summary>
    internal IReadOnlyList<int> DebugVisibleLines()
    {
        EnsureVisibleLines();
        return _visibleLines;
    }

    /// <summary>Force word wrap at a fixed visual-column width (test hook; viewport-derived width is non-deterministic).</summary>
    internal void DebugForceWrap(int columns)
    {
        _wordWrap = true;
        _debugWrapOverride = true;
        _wrapColumns = columns;
        _visibleDirty = true;
    }

    /// <summary>Each visual row's (line, segment-start, segment-end) for word-wrap tests.</summary>
    internal IReadOnlyList<(int Line, int Start, int End)> DebugVisualRows()
    {
        EnsureVisibleLines();
        var rows = new List<(int, int, int)>(_visibleLines.Count);
        for (int r = 0; r < _visibleLines.Count; r++)
            rows.Add((_visibleLines[r], _rowStart[r], _rowEnd[r]));
        return rows;
    }

    // ── Autocomplete (document words) ──

    private const int CompletionMaxItems = 200;

    /// <summary>Whether the autocomplete list is currently shown.</summary>
    public bool IsCompletionActive => _completionActive;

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
        string prefix = _document.GetLine(_caretLine)[start.._caretCol];
        var items = GatherCompletions(prefix);
        if (items.Count == 0)
        {
            DismissCompletion();
            return;
        }
        _completionActive = true;
        _completionLine = _caretLine;
        _completionStartCol = start;
        _completionItems = items;
        _completionIndex = 0;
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
            start = _completionStartCol;
        DismissCompletion(); // before the edit so the edit's caret move doesn't re-trigger a refresh
        if (_caretLine != line || _caretCol < start)
            return;
        if (item.IsSnippet)
            InsertSnippetOver(line, start, _caretLine, _caretCol, SnippetParser.Parse(item.Snippet!));
        else
            ApplyEdit(line, start, _caretLine, _caretCol, item.Insert, EditKind.Other);
    }

    /// <summary>Dismiss the completion list.</summary>
    public void DismissCompletion()
    {
        if (!_completionActive)
            return;
        _completionActive = false;
        _completionItems = [];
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

    // Merge every provider's candidates for the prefix: de-duplicate by insert text (first provider wins),
    // sort by priority then label, and cap the list.
    private List<CompletionItem> GatherCompletions(string prefix)
    {
        var context = new CompletionContext
        {
            Prefix = prefix,
            Line = _caretLine,
            Column = _caretCol,
            LineText = _document.GetLine(_caretLine),
            Language = _language,
            LineCount = _document.LineCount,
            GetLine = _document.GetLine,
        };
        var byInsert = new Dictionary<string, CompletionItem>(StringComparer.Ordinal);
        foreach (var provider in _completionProviders)
        {
            foreach (var item in provider.GetCompletions(context))
                byInsert.TryAdd(item.Insert, item);
            if (byInsert.Count >= CompletionMaxItems * 2)
                break; // enough gathered — stop querying further providers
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

    private void PaintCompletion(IDrawingContext ctx)
    {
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

        int caretVis = VisualColumn(_document.GetLine(_completionLine), _completionStartCol);
        int px = (int)(_textX - _scrollX + caretVis * _charWidth);
        int py = _textTop - _scrollY + (_completionLine + 1) * _lineHeight;
        if (py + boxH > _contentRect.Y + _contentRect.Height)
            py = _textTop - _scrollY + _completionLine * _lineHeight - boxH; // flip above when no room below
        ClampPopup(ref px, ref py, ref boxW, boxH);

        int labelX = px + 6 + glyphW;
        int labelW = Math.Max(0, boxW - glyphW - 12 - detailReserveW);
        ctx.FillRoundedRectWithBorder(px, py, boxW, boxH, Tokens.RadiusSm, Tokens.Surface3, Tokens.Border, 1f);
        for (int i = 0; i < shown; i++)
        {
            int idx = start + i;
            var item = _completionItems[idx];
            int iy = py + 2 + i * itemH;
            if (idx == _completionIndex)
                ctx.FillRectangle(px + 2, iy, boxW - 4, itemH, Palette.Selection);
            var (glyph, glyphColor) = CompletionGlyph(item.Kind);
            ctx.DrawText(glyph, _fontFamily, _fontSize, 0, glyphColor, px + 6, iy, glyphW, itemH, 0, 1);
            ctx.DrawText(item.Label, _fontFamily, _fontSize, 0, Tokens.Foreground, labelX, iy, labelW, itemH, 0, 1);
            if (!string.IsNullOrEmpty(item.Detail) && detailReserveW > 0)
            {
                int dW = Math.Min((int)(item.Detail.Length * _charWidth), detailReserveW - 8);
                ctx.DrawText(
                    item.Detail,
                    _fontFamily,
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
    }

    // A one-letter badge + colour per completion kind, coloured from the active syntax palette.
    private (string Glyph, Color Color) CompletionGlyph(CompletionItemKind kind)
    {
        var p = Palette;
        return kind switch
        {
            CompletionItemKind.Keyword => ("K", p.Keyword),
            CompletionItemKind.Snippet => ("S", p.String),
            CompletionItemKind.Function => ("F", p.Function),
            CompletionItemKind.Method => ("M", p.Function),
            CompletionItemKind.Variable => ("V", p.Variable),
            CompletionItemKind.Field => ("F", p.Variable),
            CompletionItemKind.Property => ("P", p.Property),
            CompletionItemKind.Class => ("C", p.Type),
            CompletionItemKind.Type => ("T", p.Type),
            CompletionItemKind.Constant => ("#", p.Constant),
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

    private void UpdateHoverTarget(int x, int y)
    {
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
        if (!MessageLoop.IsInitialized)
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
        if (
            (_hoverProviders.Count == 0 && _diagnostics.Count == 0)
            || _completionActive
            || _hoverWordLine < 0
            || _hoverWordLine >= _document.LineCount
        )
            return;
        var (line, col) = PositionFromPoint(_hoverPointerX, _hoverPointerY);
        ShowHoverAt(line, col);
    }

    private void ShowHoverAt(int line, int col)
    {
        if ((_hoverProviders.Count == 0 && _diagnostics.Count == 0) || (uint)line >= (uint)_document.LineCount)
            return;
        var (start, end) = WordRangeAt(line, col);
        // A diagnostic under the pointer takes precedence; otherwise query hover providers for the word.
        HoverInfo? info = DiagnosticHover(line, col);
        if (info is null && end > start)
        {
            string s = _document.GetLine(line);
            info = QueryHover(
                new HoverContext
                {
                    Line = line,
                    Column = col,
                    Word = s[start..end],
                    LineText = s,
                    Language = _language,
                }
            );
        }
        if (info is null)
        {
            DismissHover();
            return;
        }
        _hoverActive = true;
        _hoverInfo = info;
        _hoverWordLine = line;
        _hoverWordStart = end > start ? start : col; // anchor at the word, or the pointer column for a diagnostic on whitespace
        _hoverWordEnd = end > start ? end : col;
        Invalidate();
    }

    private HoverInfo? DiagnosticHover(int line, int col)
    {
        var d = DiagnosticAt(line, col);
        if (d is null)
            return null;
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
        bool was = _hoverActive;
        _hoverActive = false;
        _hoverInfo = null;
        _hoverWordLine = _hoverWordStart = _hoverWordEnd = -1;
        if (was)
            Invalidate();
    }

    private void PaintHover(IDrawingContext ctx)
    {
        if (!_hoverActive || _hoverInfo is null)
            return;
        var rows = new List<(string Text, bool Strong)>();
        if (!string.IsNullOrEmpty(_hoverInfo.Title))
            rows.Add((_hoverInfo.Title!, true));
        foreach (var ln in _hoverInfo.Content.Split('\n'))
            rows.Add((ln, false));

        int maxLen = 1;
        foreach (var (t, _) in rows)
            maxLen = Math.Max(maxLen, t.Length);
        int boxW = Math.Clamp((int)(maxLen * _charWidth) + 16, (int)(_charWidth * 8), 480);
        int boxH = rows.Count * _lineHeight + 8;

        int wy = LineYCol(_hoverWordLine, _hoverWordStart);
        int px = (int)ColX(_hoverWordLine, _hoverWordStart);
        int py = wy + _lineHeight + 2;
        if (py + boxH > _contentRect.Y + _contentRect.Height)
            py = wy - boxH - 2; // flip above the word when no room below
        ClampPopup(ref px, ref py, ref boxW, boxH);

        ctx.FillRoundedRectWithBorder(px, py, boxW, boxH, Tokens.RadiusSm, Tokens.Surface3, Tokens.Border, 1f);
        int ty = py + 4;
        foreach (var (t, strong) in rows)
        {
            ctx.DrawText(
                t,
                _fontFamily,
                _fontSize,
                0,
                strong ? Tokens.Foreground : Tokens.ForegroundMuted,
                px + 8,
                ty,
                boxW - 16,
                _lineHeight,
                0,
                1
            );
            ty += _lineHeight;
        }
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
            }
        );
    }

    /// <summary>Whether a hover tooltip is currently shown (test hook).</summary>
    internal bool DebugHoverActive => _hoverActive;

    /// <summary>Force-show a hover at (line, col), bypassing the dwell timer (test hook).</summary>
    internal void DebugShowHover(int line, int col)
    {
        EnsureInputLayout();
        ShowHoverAt(line, col);
    }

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
            commas = 0,
            line = _caretLine,
            scanned = 0;
        while (line >= 0 && scanned < SignatureScanMaxLines && parenLine < 0)
        {
            string s = _document.GetLine(line);
            int from = line == _caretLine ? Math.Min(_caretCol, s.Length) - 1 : s.Length - 1;
            for (int i = from; i >= 0; i--)
            {
                char c = s[i];
                if (!IsCodePosition(line, i))
                    continue; // ignore parens/commas inside strings & comments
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
                else if (c is ';' or '{' or '}')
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

    private void UpdateSignatureHelp(bool trigger)
    {
        if (_signatureProviders.Count == 0)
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
            DismissSignature();
            return;
        }
        _signatureActive = true;
        _signatureHelp = help;
        _signatureActiveParam = activeParam;
        _signatureLine = parenLine; // anchor the popup to the call's opening parenthesis
        _signatureCol = parenCol;
        Invalidate();
    }

    private void DismissSignature()
    {
        if (!_signatureActive)
            return;
        _signatureActive = false;
        _signatureHelp = null;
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
        if (!_signatureActive || _signatureHelp is null)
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

        ctx.FillRoundedRectWithBorder(px, py, boxW, boxH, Tokens.RadiusSm, Tokens.Surface3, Tokens.Border, 1f);
        ctx.DrawText(label, _fontFamily, _fontSize, 0, Tokens.ForegroundMuted, px + 8, py + 4, boxW - 16, _lineHeight, 0, 1);

        var (aStart, aLen) = ActiveParamSpan(label, _signatureActiveParam);
        if (aLen > 0)
        {
            float ax = px + 8 + aStart * _charWidth;
            ctx.DrawText(
                label.Substring(aStart, aLen),
                _fontFamily,
                _fontSize,
                0,
                Palette.Keyword,
                ax,
                py + 4,
                (int)(aLen * _charWidth) + 2,
                _lineHeight,
                0,
                1
            );
        }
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

    // ── Diagnostics ──

    /// <summary>The current diagnostics, sorted by line then start column.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics => _diagnostics;

    /// <summary>Replace all diagnostics (the LSP-style full-set publish model).</summary>
    public void SetDiagnostics(IEnumerable<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        _diagnostics.Clear();
        foreach (var d in diagnostics)
            if (d is not null)
                _diagnostics.Add(d);
        _diagnostics.Sort(
            static (a, b) =>
                a.Line != b.Line ? a.Line.CompareTo(b.Line)
                : a.StartColumn != b.StartColumn ? a.StartColumn.CompareTo(b.StartColumn)
                : a.EndColumn.CompareTo(b.EndColumn) // stable tie-break for equal positions
        );
        DismissHover(); // a re-publish can invalidate a shown diagnostic hover
        Invalidate();
    }

    // Index of the first diagnostic on or after `line` (binary search; _diagnostics is line-sorted).
    private int FirstDiagnosticIndex(int line)
    {
        int lo = 0,
            hi = _diagnostics.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (_diagnostics[mid].Line < line)
                lo = mid + 1;
            else
                hi = mid;
        }
        return lo;
    }

    // A diagnostic [Start, End) covers a column with End treated as EXCLUSIVE, widened to one cell when empty
    // (matching the squiggle which always underlines at least one character).
    private static bool Covers(Diagnostic d, int col) => col >= d.StartColumn && col < Math.Max(d.EndColumn, d.StartColumn + 1);

    /// <summary>Remove all diagnostics.</summary>
    public void ClearDiagnostics()
    {
        if (_diagnostics.Count == 0)
            return;
        _diagnostics.Clear();
        DismissHover();
        Invalidate();
    }

    private Color SeverityColor(DiagnosticSeverity severity)
    {
        var p = Palette;
        return severity switch
        {
            DiagnosticSeverity.Error => p.DiagnosticError,
            DiagnosticSeverity.Warning => p.DiagnosticWarning,
            DiagnosticSeverity.Info => p.DiagnosticInfo,
            _ => p.DiagnosticHint,
        };
    }

    // The most severe diagnostic covering (line, col), or null. Error is most severe (lowest enum value).
    private Diagnostic? DiagnosticAt(int line, int col)
    {
        Diagnostic? best = null;
        for (int i = FirstDiagnosticIndex(line); i < _diagnostics.Count && _diagnostics[i].Line == line; i++)
        {
            var d = _diagnostics[i];
            if (!Covers(d, col))
                continue;
            if (best is null || d.Severity < best.Severity)
                best = d;
        }
        return best;
    }

    private bool TryLineSeverity(int line, out DiagnosticSeverity severity)
    {
        severity = DiagnosticSeverity.Hint;
        bool any = false;
        for (int i = FirstDiagnosticIndex(line); i < _diagnostics.Count && _diagnostics[i].Line == line; i++)
        {
            var d = _diagnostics[i];
            if (!any || d.Severity < severity)
                severity = d.Severity;
            any = true;
        }
        return any;
    }

    // segStart/segEnd bound the raw columns of the wrap segment being painted (the whole line when not wrapped).
    private void PaintDiagnosticSquiggles(IDrawingContext ctx, int line, int y, int segStart, int segEnd)
    {
        string s = _document.GetLine(line);
        int segBase = segStart == 0 ? 0 : VisualColumn(s, segStart);
        float baseY = y + _lineHeight - 2f;
        float right = _textX + _viewTextW;
        for (int i = FirstDiagnosticIndex(line); i < _diagnostics.Count && _diagnostics[i].Line == line; i++)
        {
            var d = _diagnostics[i];
            int sc = Math.Clamp(d.StartColumn, 0, s.Length);
            int ec = Math.Clamp(Math.Max(d.EndColumn, d.StartColumn + 1), sc + 1, Math.Max(sc + 1, s.Length));
            sc = Math.Max(sc, segStart); // restrict to the wrap segment so phase/position stay correct
            ec = Math.Min(ec, segEnd);
            if (ec <= sc)
                continue; // diagnostic doesn't overlap this segment
            int vStart = VisualColumn(s, sc) - segBase;
            int vEnd = VisualColumn(s, ec) - segBase;
            if (vEnd <= vStart)
                vEnd = vStart + 1;
            float x0 = _textX - _scrollX + vStart * _charWidth + InlayShift(line, sc);
            float x1 = _textX - _scrollX + vEnd * _charWidth + InlayShift(line, ec);
            if (x1 < _textX || x0 > right)
                continue; // off-screen
            DrawSquiggle(ctx, Math.Max(x0, _textX), Math.Min(x1, right), baseY, SeverityColor(d.Severity));
        }
    }

    private static void DrawSquiggle(IDrawingContext ctx, float x0, float x1, float baseY, Color color)
    {
        const float period = 4f,
            amp = 2f;
        float x = x0;
        bool up = true;
        while (x < x1)
        {
            float nx = Math.Min(x + period / 2f, x1);
            ctx.DrawLine(x, up ? baseY : baseY - amp, nx, up ? baseY - amp : baseY, color, 1f);
            x = nx;
            up = !up;
        }
    }

    /// <summary>Move the caret to the next diagnostic, wrapping (VS Code F8).</summary>
    public void NextDiagnostic() => GoToDiagnostic(forward: true);

    /// <summary>Move the caret to the previous diagnostic, wrapping (VS Code Shift+F8).</summary>
    public void PreviousDiagnostic() => GoToDiagnostic(forward: false);

    private void GoToDiagnostic(bool forward)
    {
        if (_diagnostics.Count == 0)
            return;
        EnsureInputLayout();
        int n = _document.LineCount;
        Diagnostic? target = null;
        if (forward)
        {
            foreach (var d in _diagnostics) // ascending
            {
                if (d.Line >= n)
                    continue;
                if (d.Line > _caretLine || (d.Line == _caretLine && d.StartColumn > _caretCol))
                {
                    target = d;
                    break;
                }
            }
            target ??= FirstValidDiagnostic();
        }
        else
        {
            for (int i = _diagnostics.Count - 1; i >= 0; i--)
            {
                var d = _diagnostics[i];
                if (d.Line >= n)
                    continue;
                if (d.Line < _caretLine || (d.Line == _caretLine && d.StartColumn < _caretCol))
                {
                    target = d;
                    break;
                }
            }
            target ??= LastValidDiagnostic();
        }
        if (target is null)
            return;
        MoveCaret(target.Line, Math.Clamp(target.StartColumn, 0, _document.GetLine(target.Line).Length), false);
    }

    private Diagnostic? FirstValidDiagnostic()
    {
        foreach (var d in _diagnostics)
            if (d.Line < _document.LineCount)
                return d;
        return null;
    }

    private Diagnostic? LastValidDiagnostic()
    {
        for (int i = _diagnostics.Count - 1; i >= 0; i--)
            if (_diagnostics[i].Line < _document.LineCount)
                return _diagnostics[i];
        return null;
    }

    /// <summary>The most severe diagnostic covering (line, col) (test hook).</summary>
    internal Diagnostic? DebugDiagnosticAt(int line, int col) => DiagnosticAt(line, col);

    // ── Change (diff) gutter ──

    /// <summary>Whether a diff baseline is set (the change gutter is shown).</summary>
    public bool HasBaseline => _baseline is not null;

    /// <summary>The current diff hunks of the document against the baseline.</summary>
    public IReadOnlyList<DiffHunk> DiffHunks
    {
        get
        {
            EnsureDiff();
            return _hunks;
        }
    }

    /// <summary>Set the baseline the change gutter diffs against (e.g. last-saved or committed text).</summary>
    public void SetBaseline(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _baseline = SplitDocumentLines(text);
        _diffDirty = true;
        DismissPeek();
        Invalidate();
    }

    /// <summary>Clear the baseline and hide the change gutter.</summary>
    public void ClearBaseline()
    {
        if (_baseline is null)
            return;
        _baseline = null;
        _hunks.Clear();
        _diffDirty = true;
        DismissPeek();
        Invalidate();
    }

    private static string[] SplitDocumentLines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    private void EnsureDiff()
    {
        if (!_diffDirty)
            return;
        _diffDirty = false;
        _hunks.Clear();
        _deletionLines.Clear();
        if (_baseline is null)
            return;
        _docLineView ??= new DocLineView(_document); // avoids copying all lines into a temp array each recompute
        _hunks.AddRange(LineDiffer.Compute(_baseline, _docLineView));
        int last = Math.Max(0, _document.LineCount - 1);
        foreach (var h in _hunks)
            if (h.CurCount == 0)
                _deletionLines.Add(Math.Min(h.CurStart, last)); // deletions at EOF mark the last line
    }

    // Read-only view of the document's lines, so the differ can index lines without a temp-array copy per recompute.
    private sealed class DocLineView(CodeDocument document) : IReadOnlyList<string>
    {
        public int Count => document.LineCount;
        public string this[int index] => document.GetLine(index);

        public IEnumerator<string> GetEnumerator()
        {
            for (int i = 0; i < document.LineCount; i++)
                yield return document.GetLine(i);
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // Change kind of a current line (Added/Modified) or None. Hunks are ordered, non-overlapping by CurStart.
    private ChangeKind ChangeKindAt(int line)
    {
        EnsureDiff();
        int lo = 0,
            hi = _hunks.Count - 1,
            found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (_hunks[mid].CurStart <= line)
            {
                found = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }
        if (found >= 0)
        {
            var h = _hunks[found];
            if (h.CurCount > 0 && line < h.CurStart + h.CurCount)
                // within a replacement the extra inserted lines (past the replaced baseline lines) are additions.
                return h.BaseCount > 0 && line < h.CurStart + h.BaseCount ? ChangeKind.Modified : ChangeKind.Added;
        }
        return ChangeKind.None;
    }

    private bool HasDeletionAbove(int line)
    {
        EnsureDiff();
        return _deletionLines.Contains(line);
    }

    private DiffHunk? HunkForLine(int line)
    {
        EnsureDiff();
        foreach (var h in _hunks)
            if (h.CurCount == 0 ? h.CurStart == line : line >= h.CurStart && line < h.CurStart + h.CurCount)
                return h;
        return null;
    }

    private void PaintChangeGutter(IDrawingContext ctx, int line, int y, Rectangle contentArea, SyntaxTheme palette)
    {
        var kind = ChangeKindAt(line);
        if (kind != ChangeKind.None)
            ctx.FillRectangle(
                contentArea.X,
                y,
                3,
                _lineHeight,
                kind == ChangeKind.Added ? palette.DiffAdded : palette.DiffModified
            );
        if (HasDeletionAbove(line))
            ctx.FillRectangle(contentArea.X, Math.Max(y - 1, contentArea.Y), 6, 2, palette.DiffDeleted); // lines removed just above
    }

    /// <summary>Move the caret to the next change, wrapping (VS Code Alt+F5).</summary>
    public void NextChange() => GoToChange(forward: true);

    /// <summary>Move the caret to the previous change, wrapping (VS Code Shift+Alt+F5).</summary>
    public void PreviousChange() => GoToChange(forward: false);

    private void GoToChange(bool forward)
    {
        EnsureDiff();
        if (_hunks.Count == 0)
            return;
        EnsureInputLayout();
        int target = -1;
        if (forward)
        {
            foreach (var h in _hunks)
                if (h.CurStart > _caretLine)
                {
                    target = h.CurStart;
                    break;
                }
            if (target < 0)
                target = _hunks[0].CurStart; // wrap
        }
        else
        {
            for (int i = _hunks.Count - 1; i >= 0; i--)
                if (_hunks[i].CurStart < _caretLine)
                {
                    target = _hunks[i].CurStart;
                    break;
                }
            if (target < 0)
                target = _hunks[^1].CurStart; // wrap
        }
        MoveCaret(Math.Clamp(target, 0, _document.LineCount - 1), 0, false);
    }

    // Toggle the original-text peek for a changed line (shows the baseline lines the hunk replaced/removed).
    private void TogglePeek(int line)
    {
        if (_peekLine == line)
        {
            DismissPeek();
            return;
        }
        var h = HunkForLine(line);
        if (_baseline is null || h is null || h.Value.BaseCount == 0)
        {
            DismissPeek(); // a pure addition has no original text to show
            return;
        }
        _peekLine = line;
        Invalidate();
    }

    private void DismissPeek()
    {
        if (_peekLine < 0)
            return;
        _peekLine = -1;
        Invalidate();
    }

    private void PaintDiffPeek(IDrawingContext ctx)
    {
        if (_peekLine < 0 || _baseline is null)
            return;
        var hn = HunkForLine(_peekLine);
        if (hn is null || hn.Value.BaseCount == 0)
            return;
        var h = hn.Value;
        int count = Math.Min(h.BaseCount, 8);
        int maxLen = 1;
        for (int i = 0; i < count; i++)
        {
            int bi = h.BaseStart + i;
            if ((uint)bi < (uint)_baseline.Length)
                maxLen = Math.Max(maxLen, _baseline[bi].Length);
        }
        int boxW = Math.Clamp((int)(maxLen * _charWidth) + 16, (int)(_charWidth * 8), 480);
        int boxH = count * _lineHeight + 8;
        int row = LineToRow(_peekLine);
        int py = _textTop - _scrollY + row * _lineHeight + _lineHeight + 2;
        int px = _textX;
        if (py + boxH > _contentRect.Y + _contentRect.Height)
            py = _textTop - _scrollY + row * _lineHeight - boxH - 2;
        ClampPopup(ref px, ref py, ref boxW, boxH);
        ctx.FillRoundedRectWithBorder(px, py, boxW, boxH, Tokens.RadiusSm, Tokens.Surface3, Tokens.Border, 1f);
        int ty = py + 4;
        for (int i = 0; i < count; i++)
        {
            int bi = h.BaseStart + i;
            string text = (uint)bi < (uint)_baseline.Length ? _baseline[bi] : "";
            ctx.DrawText(text, _fontFamily, _fontSize, 0, Tokens.ForegroundMuted, px + 8, ty, boxW - 16, _lineHeight, 0, 1);
            ty += _lineHeight;
        }
    }

    /// <summary>The diff hunks against the baseline (test hook).</summary>
    internal IReadOnlyList<DiffHunk> DebugHunks()
    {
        EnsureDiff();
        return _hunks;
    }

    /// <summary>The change kind of a current line (test hook).</summary>
    internal ChangeKind DebugChangeKindAt(int line) => ChangeKindAt(line);

    /// <summary>Whether the original-text peek is shown (test hook).</summary>
    internal bool DebugPeekActive => _peekLine >= 0;

    /// <summary>Toggle the original-text peek for a line (test hook for the gutter-click behavior).</summary>
    internal void DebugTogglePeek(int line) => TogglePeek(line);

    /// <summary>Whether removed baseline lines sit just above a current line (test hook).</summary>
    internal bool DebugHasDeletionAbove(int line) => HasDeletionAbove(line);

    // ── Outline & breadcrumbs ──

    /// <summary>Register a custom document-symbol provider (the first to return a non-empty outline wins).</summary>
    public void AddDocumentSymbolProvider(IDocumentSymbolProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _symbolProviders.Add(provider);
        _symbolsDirty = true;
    }

    /// <summary>Remove all document-symbol providers (including the built-in indentation outline).</summary>
    public void ClearDocumentSymbolProviders()
    {
        _symbolProviders.Clear();
        _symbolsDirty = true;
    }

    /// <summary>The document outline (symbol tree) from the active provider.</summary>
    public IReadOnlyList<DocumentSymbol> DocumentSymbols
    {
        get
        {
            EnsureSymbols();
            return _symbols;
        }
    }

    /// <summary>Show a thin breadcrumb bar of the caret's enclosing scope at the top of the editor (default false).</summary>
    public bool ShowBreadcrumbs
    {
        get => _showBreadcrumbs;
        set
        {
            if (_showBreadcrumbs == value)
                return;
            _showBreadcrumbs = value;
            InvalidateAndRelayout();
        }
    }

    /// <summary>The enclosing scope chain (outermost → innermost) for a line — the breadcrumb path.</summary>
    public IReadOnlyList<DocumentSymbol> SymbolsAt(int line)
    {
        EnsureSymbols();
        var chain = new List<DocumentSymbol>();
        var level = _symbols;
        while (level.Count > 0)
        {
            DocumentSymbol? pick = null;
            foreach (var sym in level)
                if (line >= sym.Line && line <= sym.EndLine)
                {
                    pick = sym;
                    break;
                }
            if (pick is null)
                break;
            chain.Add(pick);
            level = pick.Children;
        }
        return chain;
    }

    private void EnsureSymbols()
    {
        if (!_symbolsDirty)
            return;
        _symbolsDirty = false;
        _symbols = [];
        if (_symbolProviders.Count == 0)
            return;
        var ctx = new SymbolContext
        {
            Language = _language,
            LineCount = _document.LineCount,
            GetLine = _document.GetLine,
        };
        foreach (var provider in _symbolProviders)
        {
            var syms = provider.GetSymbols(ctx);
            if (syms is { Count: > 0 })
            {
                _symbols = syms;
                break; // first non-empty outline wins
            }
        }
    }

    private static void FlattenSymbols(
        IReadOnlyList<DocumentSymbol> syms,
        int depth,
        List<(DocumentSymbol Symbol, int Depth)> output
    )
    {
        if (depth > 100)
            return; // guard against a cyclic / pathologically deep tree from a custom provider
        foreach (var s in syms)
        {
            output.Add((s, depth));
            FlattenSymbols(s.Children, depth + 1, output);
        }
    }

    /// <summary>Open the Go-to-Symbol quick-pick (VS Code Ctrl+Shift+O).</summary>
    public void ShowGoToSymbol()
    {
        EnsureInputLayout();
        DismissCompletion(); // only one overlay owns keyboard input at a time
        DismissHover();
        DismissSignature();
        EnsureSymbols();
        var flat = new List<(DocumentSymbol, int)>();
        FlattenSymbols(_symbols, 0, flat);
        if (flat.Count == 0)
            return;
        _symbolPickerActive = true;
        _symbolPickerFilter = "";
        _symbolPickerIndex = 0;
        RefreshSymbolPicker();
        Invalidate();
        RaiseStateChanged();
    }

    private void RefreshSymbolPicker()
    {
        EnsureSymbols(); // use fresh symbols even if the document changed since the picker opened
        var flat = new List<(DocumentSymbol, int)>();
        FlattenSymbols(_symbols, 0, flat);
        if (_symbolPickerFilter.Length == 0)
        {
            _symbolPickerItems = flat;
        }
        else
        {
            _symbolPickerItems = [];
            foreach (var t in flat)
                if (t.Item1.Name.Contains(_symbolPickerFilter, StringComparison.OrdinalIgnoreCase))
                    _symbolPickerItems.Add(t);
        }
        if (_symbolPickerIndex >= _symbolPickerItems.Count)
            _symbolPickerIndex = 0;
    }

    private void MoveSymbolPicker(int delta)
    {
        if (_symbolPickerItems.Count == 0)
            return;
        _symbolPickerIndex = (_symbolPickerIndex + delta + _symbolPickerItems.Count) % _symbolPickerItems.Count;
        Invalidate();
    }

    private void AcceptSymbolPicker()
    {
        if (!_symbolPickerActive)
            return;
        bool valid = _symbolPickerIndex >= 0 && _symbolPickerIndex < _symbolPickerItems.Count;
        var picked = valid ? _symbolPickerItems[_symbolPickerIndex].Symbol : null;
        DismissSymbolPicker();
        if (picked is not null)
        {
            int line = Math.Clamp(picked.Line, 0, _document.LineCount - 1);
            MoveCaret(line, Math.Clamp(picked.Column, 0, _document.GetLine(line).Length), false);
        }
    }

    private void DismissSymbolPicker()
    {
        if (!_symbolPickerActive)
            return;
        _symbolPickerActive = false;
        _symbolPickerItems = [];
        Invalidate();
        RaiseStateChanged();
    }

    private static (string Glyph, ThemeColorRole Role) SymbolGlyphRole(SymbolKind kind) =>
        kind switch
        {
            SymbolKind.Namespace => ("N", ThemeColorRole.Type),
            SymbolKind.Class => ("C", ThemeColorRole.Type),
            SymbolKind.Interface => ("I", ThemeColorRole.Type),
            SymbolKind.Enum => ("E", ThemeColorRole.Constant),
            SymbolKind.Struct => ("S", ThemeColorRole.Type),
            SymbolKind.Method => ("M", ThemeColorRole.Function),
            SymbolKind.Function => ("F", ThemeColorRole.Function),
            SymbolKind.Constructor => ("C", ThemeColorRole.Function),
            SymbolKind.Property => ("P", ThemeColorRole.Property),
            SymbolKind.Field => ("F", ThemeColorRole.Variable),
            SymbolKind.Variable => ("V", ThemeColorRole.Variable),
            _ => ("·", ThemeColorRole.Muted),
        };

    private enum ThemeColorRole
    {
        Type,
        Function,
        Property,
        Variable,
        Constant,
        Muted,
    }

    private Color SymbolColor(ThemeColorRole role)
    {
        var p = Palette;
        return role switch
        {
            ThemeColorRole.Type => p.Type,
            ThemeColorRole.Function => p.Function,
            ThemeColorRole.Property => p.Property,
            ThemeColorRole.Variable => p.Variable,
            ThemeColorRole.Constant => p.Constant,
            _ => Tokens.ForegroundMuted,
        };
    }

    private void PaintSymbolPicker(IDrawingContext ctx)
    {
        const int maxVisible = 10;
        int count = _symbolPickerItems.Count;
        int listRows = Math.Min(maxVisible, Math.Max(1, count));
        int boxW = Math.Min((int)(_contentRect.Width * 0.7f), 540);
        int boxH = (listRows + 1) * _lineHeight + 8;
        int px = _contentRect.X + (_contentRect.Width - boxW) / 2;
        int py = _contentRect.Y + 8;

        ctx.FillRoundedRectWithBorder(px, py, boxW, boxH, Tokens.RadiusSm, Tokens.Surface3, Tokens.Border, 1f);
        string filterText = _symbolPickerFilter.Length == 0 ? "Go to symbol…" : _symbolPickerFilter;
        ctx.DrawText(
            filterText,
            _fontFamily,
            _fontSize,
            0,
            _symbolPickerFilter.Length == 0 ? Tokens.ForegroundMuted : Tokens.Foreground,
            px + 8,
            py + 4,
            boxW - 16,
            _lineHeight,
            0,
            1
        );
        ctx.FillRectangle(px + 4, py + _lineHeight + 2, boxW - 8, 1, Tokens.BorderSubtle);

        if (count == 0)
        {
            ctx.DrawText(
                "No symbols",
                _fontFamily,
                _fontSize,
                0,
                Tokens.ForegroundMuted,
                px + 8,
                py + _lineHeight + 4,
                boxW - 16,
                _lineHeight,
                0,
                1
            );
            return;
        }
        int start = Math.Clamp(_symbolPickerIndex - maxVisible / 2, 0, Math.Max(0, count - maxVisible));
        int shown = Math.Min(maxVisible, count - start);
        for (int i = 0; i < shown; i++)
        {
            int idx = start + i;
            var (sym, depth) = _symbolPickerItems[idx];
            int iy = py + _lineHeight + 4 + i * _lineHeight;
            if (idx == _symbolPickerIndex)
                ctx.FillRectangle(px + 2, iy, boxW - 4, _lineHeight, Palette.Selection);
            int gx = px + 8 + depth * (int)(_charWidth * 1.5f);
            var (glyph, role) = SymbolGlyphRole(sym.Kind);
            ctx.DrawText(
                glyph,
                _fontFamily,
                _fontSize,
                0,
                SymbolColor(role),
                gx,
                iy,
                (int)(_charWidth * 1.8f),
                _lineHeight,
                0,
                1
            );
            int nameX = gx + (int)(_charWidth * 2);
            ctx.DrawText(
                sym.Name,
                _fontFamily,
                _fontSize,
                0,
                Tokens.Foreground,
                nameX,
                iy,
                px + boxW - nameX - 8,
                _lineHeight,
                0,
                1
            );
        }
    }

    private void PaintBreadcrumbs(IDrawingContext ctx, Rectangle contentArea)
    {
        int barY = contentArea.Y;
        ctx.FillRectangle(contentArea.X, barY, contentArea.Width, BreadcrumbHeight, Tokens.Surface2);
        ctx.FillRectangle(contentArea.X, barY + BreadcrumbHeight - 1, contentArea.Width, 1, Tokens.BorderSubtle);
        var chain = SymbolsAt(_caretLine);
        int x = contentArea.X + 8;
        int ty = barY + (BreadcrumbHeight - _lineHeight) / 2;
        if (chain.Count == 0)
        {
            ctx.DrawText("—", _fontFamily, _fontSize, 0, Tokens.ForegroundMuted, x, ty, 40, _lineHeight, 0, 1);
            return;
        }
        for (int i = 0; i < chain.Count; i++)
        {
            var (glyph, role) = SymbolGlyphRole(chain[i].Kind);
            ctx.DrawText(glyph, _fontFamily, _fontSize, 0, SymbolColor(role), x, ty, (int)(_charWidth * 1.6f), _lineHeight, 0, 1);
            x += (int)(_charWidth * 1.8f);
            int nameW = (int)(chain[i].Name.Length * _charWidth);
            ctx.DrawText(chain[i].Name, _fontFamily, _fontSize, 0, Tokens.Foreground, x, ty, nameW, _lineHeight, 0, 1);
            x += nameW + 4;
            if (i < chain.Count - 1)
            {
                ctx.DrawText(
                    "›",
                    _fontFamily,
                    _fontSize,
                    0,
                    Tokens.ForegroundMuted,
                    x,
                    ty,
                    (int)(_charWidth * 1.5f),
                    _lineHeight,
                    0,
                    1
                );
                x += (int)(_charWidth * 1.5f) + 4;
            }
        }
    }

    private const int BreadcrumbHeight = 24;

    /// <summary>The flattened Go-to-Symbol items (test hook).</summary>
    internal IReadOnlyList<string> DebugSymbolPickerItems()
    {
        var names = new List<string>(_symbolPickerItems.Count);
        foreach (var t in _symbolPickerItems)
            names.Add(t.Symbol.Name);
        return names;
    }

    /// <summary>Whether the Go-to-Symbol quick-pick is shown (test hook).</summary>
    internal bool DebugSymbolPickerActive => _symbolPickerActive;

    /// <summary>The breadcrumb scope-name chain for a line (test hook).</summary>
    internal IReadOnlyList<string> DebugBreadcrumb(int line)
    {
        var names = new List<string>();
        foreach (var s in SymbolsAt(line))
            names.Add(s.Name);
        return names;
    }

    // ── Insert-line / transpose ──

    /// <summary>Open a new (auto-indented) line below the caret's line and move there (VS Code Ctrl+Enter).</summary>
    public void InsertLineBelow()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        _secondaryCarets.Clear();
        string cur = _document.GetLine(_caretLine);
        string indent = cur[..LeadingWhitespace(cur)];
        ApplyEdit(_caretLine, cur.Length, _caretLine, cur.Length, "\n" + indent, EditKind.Other);
    }

    /// <summary>Open a new (auto-indented) line above the caret's line and move there (VS Code Ctrl+Shift+Enter).</summary>
    public void InsertLineAbove()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        _secondaryCarets.Clear();
        int line = _caretLine;
        string indent = _document.GetLine(line)[..LeadingWhitespace(_document.GetLine(line))];
        _deferStateChanged = true;
        try
        {
            ApplyEdit(line, 0, line, 0, indent + "\n", EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }
        MoveCaret(line, indent.Length, false); // sit on the newly opened line, not the pushed-down original
    }

    /// <summary>Swap the two characters on either side of the caret (VS Code Ctrl+T). No-op with a selection.</summary>
    public void TransposeChars()
    {
        if (ReadOnly || _hasSelection)
            return;
        EnsureInputLayout();
        _secondaryCarets.Clear();
        string s = _document.GetLine(_caretLine);
        if (s.Length < 2 || _caretCol == 0)
            return;
        int left = _caretCol >= s.Length ? s.Length - 2 : _caretCol - 1;
        int right = left + 1;
        _deferStateChanged = true;
        try
        {
            ApplyEdit(_caretLine, left, _caretLine, right + 1, $"{s[right]}{s[left]}", EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }
        MoveCaret(_caretLine, Math.Min(right + 1, _document.GetLine(_caretLine).Length), false);
    }

    // ── Editing commands (transform / sort / join / trim) ──

    /// <summary>Letter-casing modes for <see cref="TransformCase"/>.</summary>
    public enum LetterCase
    {
        /// <summary>UPPERCASE the affected text.</summary>
        Upper,

        /// <summary>lowercase the affected text.</summary>
        Lower,

        /// <summary>Capitalise The First Letter Of Each Word.</summary>
        Title,
    }

    /// <summary>
    /// Change the letter casing of the selection — or, when nothing is selected, the word under the caret.
    /// One undoable edit; the affected range stays selected. No-op when read-only, when the caret is not on
    /// a word, or when the text is already in the requested casing.
    /// </summary>
    public void TransformCase(LetterCase casing)
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();

        int sL,
            sC,
            eL,
            eC;
        if (_hasSelection)
        {
            (sL, sC, eL, eC) = OrderedSelection();
        }
        else
        {
            var (ws, we) = WordRangeAt(_caretLine, _caretCol);
            if (ws == we)
                return;
            (sL, sC, eL, eC) = (_caretLine, ws, _caretLine, we);
        }

        string original = _document.GetTextRange(sL, sC, eL, eC);
        string transformed = casing switch
        {
            LetterCase.Upper => original.ToUpperInvariant(),
            LetterCase.Lower => original.ToLowerInvariant(),
            _ => ToTitleCase(original),
        };
        if (transformed == original)
            return;

        _coalesceBroken = true;
        _deferStateChanged = true;
        try
        {
            ApplyEdit(sL, sC, eL, eC, transformed, EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }
        // The transform preserves length and newlines, so the original range still bounds the new text.
        _anchorLine = sL;
        _anchorCol = sC;
        _caretLine = eL;
        _caretCol = eC;
        _hasSelection = sL != eL || sC != eC;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private static string ToTitleCase(string s)
    {
        var chars = s.ToCharArray();
        bool inWord = false;
        for (int i = 0; i < chars.Length; i++)
        {
            if (char.IsLetterOrDigit(chars[i]))
            {
                chars[i] = inWord ? char.ToLowerInvariant(chars[i]) : char.ToUpperInvariant(chars[i]);
                inWord = true;
            }
            else
            {
                inWord = false;
            }
        }
        return new string(chars);
    }

    /// <summary>
    /// Join the selected lines into one — or the caret's line with the line below when nothing is selected —
    /// collapsing the whitespace between them to a single space. One undoable edit. No-op when read-only or
    /// when there is no following line to join.
    /// </summary>
    public void JoinLines()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();

        int sL,
            lastLine;
        if (_hasSelection)
        {
            var (a, _, b, _) = OrderedSelection();
            sL = a;
            lastLine = BlockEndLine(a, b);
            if (lastLine == sL)
                lastLine = Math.Min(sL + 1, _document.LineCount - 1); // a single-line selection still joins the next line
        }
        else
        {
            sL = _caretLine;
            lastLine = Math.Min(_caretLine + 1, _document.LineCount - 1);
        }
        if (lastLine <= sL)
            return; // already the last line — nothing below to join

        var sb = new StringBuilder(_document.GetLine(sL).TrimEnd());
        for (int i = sL + 1; i <= lastLine; i++)
        {
            string next = _document.GetLine(i).TrimStart();
            if (sb.Length > 0 && next.Length > 0)
                sb.Append(' ');
            sb.Append(next);
        }
        int caretCol = _document.GetLine(sL).TrimEnd().Length; // caret lands at the first join boundary

        _coalesceBroken = true;
        _deferStateChanged = true;
        try
        {
            ApplyEdit(sL, 0, lastLine, _document.GetLine(lastLine).Length, sb.ToString(), EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }
        MoveCaret(sL, Math.Min(caretCol, _document.GetLine(sL).Length), false);
    }

    /// <summary>
    /// Remove trailing spaces and tabs from every line, as a single undoable edit. The caret stays on its
    /// line (clamped to the trimmed length). No-op when read-only or when there is nothing to trim.
    /// </summary>
    public void TrimTrailingWhitespace()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();

        int n = _document.LineCount;
        var sb = new StringBuilder();
        bool changed = false;
        for (int i = 0; i < n; i++)
        {
            string line = _document.GetLine(i);
            string trimmed = line.TrimEnd(' ', '\t');
            if (trimmed.Length != line.Length)
                changed = true;
            sb.Append(trimmed);
            if (i < n - 1)
                sb.Append('\n');
        }
        if (!changed)
            return;

        int caretLine = _caretLine,
            caretCol = _caretCol;
        int last = n - 1;
        _coalesceBroken = true;
        _deferStateChanged = true;
        try
        {
            ApplyEdit(0, 0, last, _document.GetLine(last).Length, sb.ToString(), EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }
        MoveCaret(
            caretLine,
            Math.Min(caretCol, _document.GetLine(Math.Clamp(caretLine, 0, _document.LineCount - 1)).Length),
            false
        );
    }

    /// <summary>
    /// Move the caret to line <paramref name="lineNumber"/> (1-based; clamped to the document), at the first
    /// non-whitespace character, clear any selection, and centre the line in the viewport. Allowed while
    /// read-only (navigation only).
    /// </summary>
    public void GoToLine(int lineNumber)
    {
        EnsureInputLayout();
        int line = Math.Clamp(lineNumber - 1, 0, _document.LineCount - 1);
        string s = _document.GetLine(line);
        int col = LeadingWhitespace(s);
        if (col >= s.Length)
            col = 0; // a blank / whitespace-only line — sit at column 0
        _coalesceBroken = true;
        MoveCaret(line, col, false);

        // Centre the target line in the viewport when there is room to scroll.
        if (_viewTextH > 0 && _lineHeight > 0)
        {
            int maxY = Math.Max(0, _document.LineCount * _lineHeight - _viewTextH);
            _scrollY = Math.Clamp(line * _lineHeight - (_viewTextH - _lineHeight) / 2, 0, maxY);
            Invalidate();
        }
    }

    // ── Search / replace ──

    /// <summary>The number of matches for the active search query (0 when none / no query).</summary>
    public int MatchCount => _matches.Count;

    /// <summary>The 0-based index of the active match, or -1 when there is none.</summary>
    public int CurrentMatchIndex => _currentMatch;

    /// <summary>The active search query (empty when search is cleared).</summary>
    public string SearchQuery => _searchQuery;

    /// <summary>
    /// Search the document for <paramref name="query"/>, highlight every match, and select the first
    /// match at or after the caret. An empty query clears the search. Matches never span a newline; an
    /// invalid regex yields no matches.
    /// </summary>
    public void Find(string query, bool caseSensitive = false, bool wholeWord = false, bool regex = false)
    {
        _searchQuery = query ?? "";
        _searchCaseSensitive = caseSensitive;
        _searchWholeWord = wholeWord;
        _searchRegex = regex;

        if (_searchQuery.Length == 0)
        {
            ClearSearch();
            return;
        }

        EnsureInputLayout();
        RecomputeMatches();
        if (_matches.Count > 0)
        {
            _currentMatch = MatchIndexAtOrAfter(_caretLine, _caretCol);
            SelectMatch(_currentMatch);
        }
        else
        {
            _currentMatch = -1;
            Invalidate();
            RaiseStateChanged();
        }
    }

    /// <summary>Select the next match after the current one, wrapping around.</summary>
    public void FindNext() => StepMatch(+1);

    /// <summary>Select the previous match before the current one, wrapping around.</summary>
    public void FindPrevious() => StepMatch(-1);

    /// <summary>Clear the active search: drop the query, matches, and highlights.</summary>
    public void ClearSearch()
    {
        _searchQuery = "";
        if (_matches.Count == 0 && _currentMatch < 0)
            return;
        _matches.Clear();
        _currentMatch = -1;
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>
    /// Replace the active match with <paramref name="replacement"/> (literal text), then advance to the
    /// next match. No-op when read-only or when there is no active match.
    /// </summary>
    public void Replace(string replacement)
    {
        if (ReadOnly || _currentMatch < 0 || _currentMatch >= _matches.Count)
            return;
        EnsureInputLayout();
        var m = _matches[_currentMatch];
        _deferStateChanged = true;
        try
        {
            ApplyEdit(m.Line, m.Col, m.Line, m.Col + m.Length, replacement ?? "", EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }
        // The edit recomputed matches (via OnDocumentChanged). Move to the next match at/after the caret,
        // which sits just past the inserted replacement — so a replacement that itself matches is skipped.
        if (_matches.Count > 0)
        {
            _currentMatch = MatchIndexAtOrAfter(_caretLine, _caretCol);
            SelectMatch(_currentMatch);
        }
        else
        {
            _currentMatch = -1;
            Invalidate();
            RaiseStateChanged();
        }
    }

    /// <summary>
    /// Replace every match with <paramref name="replacement"/> as a single undoable edit. Returns the
    /// number of matches replaced. No-op (returns 0) when read-only or when there are no matches.
    /// </summary>
    public int ReplaceAll(string replacement)
    {
        if (ReadOnly || _matches.Count == 0)
            return 0;
        EnsureInputLayout();
        replacement ??= "";
        int count = _matches.Count;

        // Rebuild the whole document with every match replaced, then apply it as one edit so the entire
        // operation is a single undo unit. _matches is sorted by (line, col).
        var sb = new StringBuilder();
        int mi = 0;
        int lineCount = _document.LineCount;
        for (int line = 0; line < lineCount; line++)
        {
            string text = _document.GetLine(line);
            int pos = 0;
            while (mi < _matches.Count && _matches[mi].Line == line)
            {
                var m = _matches[mi];
                sb.Append(text, pos, m.Col - pos);
                sb.Append(replacement);
                pos = m.Col + m.Length;
                mi++;
            }
            sb.Append(text, pos, text.Length - pos);
            if (line < lineCount - 1)
                sb.Append('\n');
        }

        int lastLine = lineCount - 1;
        _coalesceBroken = true;
        _deferStateChanged = true;
        try
        {
            ApplyEdit(0, 0, lastLine, _document.GetLine(lastLine).Length, sb.ToString(), EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }

        _currentMatch = _matches.Count > 0 ? 0 : -1;
        if (_currentMatch >= 0)
            SelectMatch(_currentMatch);
        else
        {
            Invalidate();
            RaiseStateChanged();
        }
        return count;
    }

    private void RecomputeMatches()
    {
        _matches.Clear();
        if (_searchQuery.Length == 0)
        {
            _currentMatch = -1;
            return;
        }

        if (_searchRegex)
        {
            Regex rx;
            try
            {
                rx = new Regex(_searchQuery, _searchCaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
            }
            catch (ArgumentException)
            {
                _currentMatch = -1; // invalid pattern → no matches
                return;
            }
            for (int line = 0; line < _document.LineCount; line++)
            {
                string text = _document.GetLine(line);
                foreach (Match m in rx.Matches(text))
                    if (m.Length > 0) // skip zero-width matches (avoids overlap / non-advance)
                        _matches.Add((line, m.Index, m.Length));
            }
        }
        else
        {
            var comparison = _searchCaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            int qlen = _searchQuery.Length;
            for (int line = 0; line < _document.LineCount; line++)
            {
                string text = _document.GetLine(line);
                int from = 0;
                while (from <= text.Length - qlen)
                {
                    int idx = text.IndexOf(_searchQuery, from, comparison);
                    if (idx < 0)
                        break;
                    if (!_searchWholeWord || IsWholeWord(text, idx, qlen))
                        _matches.Add((line, idx, qlen));
                    from = idx + qlen;
                }
            }
        }

        // Re-anchor the active match to the caret when the old index is no longer valid (an edit may
        // have removed matches), rather than clamping to the tail — keeps the highlight near the caret.
        if (_matches.Count == 0)
            _currentMatch = -1;
        else if (_currentMatch < 0 || _currentMatch >= _matches.Count)
            _currentMatch = MatchIndexAtOrAfter(_caretLine, _caretCol);
    }

    private static bool IsWholeWord(string text, int start, int length)
    {
        bool leftOk = start == 0 || !IsWordChar(text[start - 1]);
        int end = start + length;
        bool rightOk = end >= text.Length || !IsWordChar(text[end]);
        return leftOk && rightOk;
    }

    private int MatchIndexAtOrAfter(int line, int col)
    {
        for (int i = 0; i < _matches.Count; i++)
        {
            var m = _matches[i];
            if (m.Line > line || (m.Line == line && m.Col >= col))
                return i;
        }
        return 0; // wrap to the first match
    }

    private void StepMatch(int direction)
    {
        if (_matches.Count == 0)
            return;
        EnsureInputLayout();
        if (_currentMatch < 0)
            _currentMatch = direction > 0 ? 0 : _matches.Count - 1;
        else
            _currentMatch = (_currentMatch + direction + _matches.Count) % _matches.Count;
        SelectMatch(_currentMatch);
    }

    private void SelectMatch(int index)
    {
        if (index < 0 || index >= _matches.Count)
            return;
        var m = _matches[index];
        _currentMatch = index;
        _anchorLine = m.Line;
        _anchorCol = m.Col;
        _caretLine = m.Line;
        _caretCol = m.Col + m.Length;
        _hasSelection = m.Length > 0;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        _coalesceBroken = true;
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private void TypeChar(char c)
    {
        if (AutoCloseBrackets && TryAutoClose(c))
            return;
        var (sL, sC, eL, eC) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        ApplyEdit(sL, sC, eL, eC, c.ToString(), EditKind.Typing);
    }

    // Bracket / quote pairs for auto-close.
    private static readonly (char Open, char Close)[] Pairs =
    [
        ('(', ')'),
        ('[', ']'),
        ('{', '}'),
        ('"', '"'),
        ('\'', '\''),
        ('`', '`'),
    ];

    private static bool IsBracketChar(char c) => c is '(' or ')' or '[' or ']' or '{' or '}';

    private static bool IsAutoPair(char open, char close)
    {
        foreach (var (o, c) in Pairs)
            if (o == open && c == close)
                return true;
        return false;
    }

    /// <summary>Handle a typed bracket/quote: wrap a selection, insert a pair, or type over. Returns true if handled.</summary>
    private bool TryAutoClose(char c)
    {
        // A selection plus an opener wraps the selection.
        if (_hasSelection)
        {
            foreach (var (open, close) in Pairs)
                if (c == open)
                {
                    WrapSelection(open, close);
                    return true;
                }
            return false;
        }

        string line = _document.GetLine(_caretLine);
        char next = _caretCol < line.Length ? line[_caretCol] : '\0';
        char prev = _caretCol > 0 ? line[_caretCol - 1] : '\0';

        // Type over a closer / quote that already sits just after the caret.
        foreach (var (_, close) in Pairs)
            if (c == close && next == close)
            {
                MoveCaret(_caretLine, _caretCol + 1, false);
                return true;
            }

        // Auto-dedent: typing a closing bracket on an otherwise-blank line re-aligns the line to the
        // indentation of the line that holds the matching opener. (Guard on the WHOLE line being
        // whitespace, not just up to the caret — at column 0 the prefix check is vacuously true.)
        if (c is ')' or ']' or '}' && IsLeadingWhitespaceOnly(line, line.Length) && TryDedentClosing(c))
            return true;

        foreach (var (open, close) in Pairs)
        {
            if (c != open)
                continue;
            if (open != close)
            {
                // Bracket: auto-close unless it would glue onto a following identifier.
                if (next == '\0' || !IsWordChar(next))
                {
                    InsertPair(open, close);
                    return true;
                }
                return false;
            }
            // Quote: only auto-close when starting a string (not inside or adjacent to a word/quote).
            if (!IsWordChar(prev) && !IsWordChar(next) && prev != open)
            {
                InsertPair(open, close);
                return true;
            }
            return false;
        }
        return false;
    }

    private void InsertPair(char open, char close)
    {
        _deferStateChanged = true;
        try
        {
            ApplyEdit(_caretLine, _caretCol, _caretLine, _caretCol, $"{open}{close}", EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }
        MoveCaret(_caretLine, _caretCol - 1, false); // place the caret between the pair
    }

    private void WrapSelection(char open, char close)
    {
        var (sL, sC, eL, eC) = OrderedSelection();
        string inner = ExtractSelection();
        _deferStateChanged = true;
        (int Line, int Col) after;
        try
        {
            after = ApplyEdit(sL, sC, eL, eC, open + inner + close, EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }
        // Re-select the wrapped text (between the inserted brackets).
        _anchorLine = sL;
        _anchorCol = sC + 1;
        _caretLine = after.Line;
        _caretCol = after.Col - 1;
        _hasSelection = inner.Length > 0;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private static bool IsLeadingWhitespaceOnly(string line, int upTo)
    {
        int end = Math.Min(upTo, line.Length);
        for (int i = 0; i < end; i++)
            if (line[i] != ' ' && line[i] != '\t')
                return false;
        return true;
    }

    /// <summary>
    /// Re-indent the current line (whose leading whitespace ends at the caret) so the closer
    /// <paramref name="closer"/> aligns with its matching opener's line, then insert the closer — as one
    /// edit. Returns false (and inserts nothing) when no opener is found or the indent already matches.
    /// </summary>
    private bool TryDedentClosing(char closer)
    {
        EnsureTokens(); // the backward scan is token-aware (skips brackets in strings/comments)
        // Treat the caret as the (not-yet-typed) closer position and scan back for its opener.
        if (!TryMatchBracket((_caretLine, _caretCol), closer, out var openPos))
            return false;
        string openerLine = _document.GetLine(openPos.Line);
        string targetIndent = openerLine[..LeadingWhitespace(openerLine)];
        string curLine = _document.GetLine(_caretLine);
        // Compare visual columns so the check is correct under mixed tabs/spaces.
        if (VisualColumn(targetIndent, targetIndent.Length) == VisualColumn(curLine, _caretCol))
            return false; // already aligned — fall through to a plain insert

        _deferStateChanged = true;
        try
        {
            ApplyEdit(_caretLine, 0, _caretLine, _caretCol, targetIndent + closer, EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }
        MoveCaret(_caretLine, targetIndent.Length + 1, false); // just after the closer
        return true;
    }

    /// <summary>Move the caret to just past the bracket matching the one adjacent to the caret.</summary>
    public void JumpToMatchingBracket()
    {
        EnsureInputLayout();
        if (TryGetBracketMatch(out _, out var b))
            MoveCaret(b.Line, b.Col + 1, false);
    }

    /// <summary>Extend the selection from the caret to just past the matching bracket.</summary>
    public void SelectToMatchingBracket()
    {
        EnsureInputLayout();
        if (!TryGetBracketMatch(out _, out var b))
            return;
        _anchorLine = _caretLine;
        _anchorCol = _caretCol;
        MoveCaret(b.Line, b.Col + 1, extend: true);
    }

    private void InsertText(string text, EditKind kind = EditKind.Other)
    {
        if (ReadOnly || string.IsNullOrEmpty(text))
            return;
        var (sL, sC, eL, eC) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        ApplyEdit(sL, sC, eL, eC, text, kind);
    }

    private void InsertNewLine()
    {
        if (HasMultipleCarets)
        {
            InsertAtAllCarets("\n"); // multi-caret newline (no smart-indent in multi mode)
            return;
        }
        // Auto-indent: carry the leading whitespace of the line where the break lands (the selection's
        // start line, or the caret line) onto the new line, trimmed to that position's column.
        var (sL, sC, _, _) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, 0, 0);
        string cur = _document.GetLine(sL);
        int ws = 0;
        while (ws < cur.Length && (cur[ws] == ' ' || cur[ws] == '\t'))
            ws++;
        string baseIndent = cur[..Math.Min(ws, sC)];

        // Smart indent: opening a block (caret right after a bracket) adds one indent level; pressing
        // Enter between a matched pair (e.g. {|}) splits it across three lines with the caret indented.
        char before = sC > 0 ? cur[sC - 1] : '\0';
        char after = sC < cur.Length ? cur[sC] : '\0';
        bool opener = before is '(' or '[' or '{';
        if (opener)
        {
            string unit = IndentWithSpaces ? new string(' ', _tabSize) : "\t";
            bool matched =
                !_hasSelection
                && ((before == '(' && after == ')') || (before == '[' && after == ']') || (before == '{' && after == '}'));
            if (matched)
            {
                _deferStateChanged = true;
                try
                {
                    InsertText("\n" + baseIndent + unit + "\n" + baseIndent);
                }
                finally
                {
                    _deferStateChanged = false;
                }
                MoveCaret(sL + 1, (baseIndent + unit).Length, false); // land on the indented middle line
                return;
            }
            InsertText("\n" + baseIndent + unit);
            return;
        }

        InsertText("\n" + baseIndent);
    }

    private void DeleteSelectionOrChar(bool forward)
    {
        if (ReadOnly)
            return;
        if (HasMultipleCarets)
        {
            DeleteAtAllCarets(forward);
            return;
        }
        if (_hasSelection)
        {
            var (sL, sC, eL, eC) = OrderedSelection();
            ApplyEdit(sL, sC, eL, eC, "", forward ? EditKind.DeleteForward : EditKind.DeleteBack);
            return;
        }
        if (forward)
        {
            var (eL, eC) = StepRight(_caretLine, _caretCol);
            if (eL == _caretLine && eC == _caretCol)
                return; // caret at end of document
            ApplyEdit(_caretLine, _caretCol, eL, eC, "", EditKind.DeleteForward);
        }
        else
        {
            // Backspace inside an empty auto-pair removes both characters.
            string line = _document.GetLine(_caretLine);
            if (AutoCloseBrackets && _caretCol > 0 && _caretCol < line.Length && IsAutoPair(line[_caretCol - 1], line[_caretCol]))
            {
                ApplyEdit(_caretLine, _caretCol - 1, _caretLine, _caretCol + 1, "", EditKind.Other);
                return;
            }
            var (sL, sC) = StepLeft(_caretLine, _caretCol);
            if (sL == _caretLine && sC == _caretCol)
                return; // caret at start of document
            ApplyEdit(sL, sC, _caretLine, _caretCol, "", EditKind.DeleteBack);
        }
    }

    /// <summary>
    /// Delete from the caret to the previous (or next) word boundary as one edit — Ctrl+Backspace /
    /// Ctrl+Delete. A selection deletes as normal. No-op when read-only or already at the document edge.
    /// </summary>
    private void DeleteWord(bool forward)
    {
        if (ReadOnly)
            return;
        if (_hasSelection)
        {
            DeleteSelectionOrChar(forward);
            return;
        }
        if (forward)
        {
            var (eL, eC) = NextWord(_caretLine, _caretCol);
            if (eL == _caretLine && eC == _caretCol)
                return; // already at the end of the document
            ApplyEdit(_caretLine, _caretCol, eL, eC, "", EditKind.Other);
        }
        else
        {
            var (sL, sC) = PrevWord(_caretLine, _caretCol);
            if (sL == _caretLine && sC == _caretCol)
                return; // already at the start of the document
            ApplyEdit(sL, sC, _caretLine, _caretCol, "", EditKind.Other);
        }
    }

    private string IndentUnit(int visualCol) => IndentWithSpaces ? new string(' ', _tabSize - visualCol % _tabSize) : "\t";

    private void InsertIndentAtCaret()
    {
        if (_hasSelection)
        {
            var (sL, sC, _, _) = OrderedSelection();
            int vc = VisualColumn(_document.GetLine(sL), sC);
            InsertText(IndentUnit(vc));
        }
        else
        {
            int vc = VisualColumn(_document.GetLine(_caretLine), _caretCol);
            InsertText(IndentUnit(vc));
        }
    }

    private int BlockEndLine(int sL, int eL) => eL > sL && OrderedSelection().eC == 0 ? eL - 1 : eL;

    private void ReindentBlock(bool indent)
    {
        var (sL, sC, eL, eC) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        int lastLine = BlockEndLine(sL, eL);
        string unit = IndentWithSpaces ? new string(' ', _tabSize) : "\t";

        var sb = new StringBuilder();
        for (int i = sL; i <= lastLine; i++)
        {
            string line = _document.GetLine(i);
            if (indent)
            {
                if (line.Length > 0 || sL == lastLine)
                    line = unit + line;
            }
            else
            {
                line = Outdent(line);
            }
            sb.Append(line);
            if (i < lastLine)
                sb.Append('\n');
        }

        _coalesceBroken = true;
        ApplyEdit(sL, 0, lastLine, _document.GetLine(lastLine).Length, sb.ToString(), EditKind.Other);

        // Re-select the affected block so repeated Tab/Shift+Tab keeps working.
        _anchorLine = sL;
        _anchorCol = 0;
        _caretLine = lastLine;
        _caretCol = _document.GetLine(lastLine).Length;
        _hasSelection = _anchorLine != _caretLine || _anchorCol != _caretCol;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private string Outdent(string line)
    {
        if (line.StartsWith('\t'))
            return line[1..];
        int spaces = 0;
        while (spaces < line.Length && spaces < _tabSize && line[spaces] == ' ')
            spaces++;
        return line[spaces..];
    }

    /// <summary>Insert the clipboard's text at the caret, replacing any selection. No-op when read-only.</summary>
    public void Paste()
    {
        if (ReadOnly)
            return;
        string? text = ClipboardGet();
        if (string.IsNullOrEmpty(text))
            return;
        if (HasMultipleCarets)
            InsertAtAllCarets(text);
        else
            InsertText(text);
    }

    /// <summary>Copy the selection (or the whole document when nothing is selected) to the clipboard.</summary>
    public void Copy() => CopySelectionOrAll();

    /// <summary>Cut the selection — or the current line when nothing is selected — to the clipboard.</summary>
    public void Cut()
    {
        if (ReadOnly)
            return;
        if (_hasSelection)
        {
            ClipboardSet(ExtractSelection());
            DeleteSelectionOrChar(forward: true);
        }
        else
        {
            // No selection: cut the whole line (including its newline), VS Code style.
            ClipboardSet(_document.GetLine(_caretLine) + "\n");
            int line = _caretLine;
            if (line < _document.LineCount - 1)
                ApplyEdit(line, 0, line + 1, 0, "", EditKind.Other); // consume the trailing newline
            else if (line > 0)
                ApplyEdit(line - 1, _document.GetLine(line - 1).Length, line, _document.GetLine(line).Length, "", EditKind.Other); // consume the leading newline
            else
                ApplyEdit(line, 0, line, _document.GetLine(line).Length, "", EditKind.Other); // only line: clear it
        }
    }

    // ── Line operations ──

    private void MoveLines(bool down)
    {
        var (sL, _, eL, eC) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        int lastLine = BlockEndLine(sL, eL);
        int lineCount = _document.LineCount;
        if (down ? lastLine >= lineCount - 1 : sL <= 0)
            return;

        int caretColInBlock = _caretCol;
        if (down)
        {
            string moved = _document.GetLine(lastLine + 1);
            var sb = new StringBuilder(moved).Append('\n');
            for (int i = sL; i <= lastLine; i++)
            {
                sb.Append(_document.GetLine(i));
                if (i < lastLine)
                    sb.Append('\n');
            }
            _coalesceBroken = true;
            ApplyEdit(sL, 0, lastLine + 1, _document.GetLine(lastLine + 1).Length, sb.ToString(), EditKind.Other);
            ReselectBlock(sL + 1, lastLine + 1, caretColInBlock);
        }
        else
        {
            var sb = new StringBuilder();
            for (int i = sL; i <= lastLine; i++)
                sb.Append(_document.GetLine(i)).Append('\n');
            sb.Append(_document.GetLine(sL - 1));
            _coalesceBroken = true;
            ApplyEdit(sL - 1, 0, lastLine, _document.GetLine(lastLine).Length, sb.ToString(), EditKind.Other);
            ReselectBlock(sL - 1, lastLine - 1, caretColInBlock);
        }
    }

    private void DuplicateLines(bool below)
    {
        var (sL, _, eL, _) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        int lastLine = BlockEndLine(sL, eL);
        var sb = new StringBuilder();
        for (int i = sL; i <= lastLine; i++)
        {
            sb.Append(_document.GetLine(i));
            if (i < lastLine)
                sb.Append('\n');
        }
        string block = sb.ToString();
        int span = lastLine - sL + 1;

        _coalesceBroken = true;
        if (below)
        {
            int endCol = _document.GetLine(lastLine).Length;
            ApplyEdit(lastLine, endCol, lastLine, endCol, "\n" + block, EditKind.Other);
            ReselectBlock(sL + span, lastLine + span, _caretCol);
        }
        else
        {
            ApplyEdit(sL, 0, sL, 0, block + "\n", EditKind.Other);
            ReselectBlock(sL, lastLine, _caretCol);
        }
    }

    private void DeleteLines()
    {
        var (sL, _, eL, _) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        int lastLine = BlockEndLine(sL, eL);
        int lineCount = _document.LineCount;
        _coalesceBroken = true;
        if (lastLine < lineCount - 1)
            ApplyEdit(sL, 0, lastLine + 1, 0, "", EditKind.Other);
        else if (sL > 0)
            ApplyEdit(sL - 1, _document.GetLine(sL - 1).Length, lastLine, _document.GetLine(lastLine).Length, "", EditKind.Other);
        else
            ApplyEdit(0, 0, lastLine, _document.GetLine(lastLine).Length, "", EditKind.Other);
    }

    private void ReselectBlock(int sL, int eL, int caretCol)
    {
        sL = Math.Clamp(sL, 0, _document.LineCount - 1);
        eL = Math.Clamp(eL, 0, _document.LineCount - 1);
        _anchorLine = sL;
        _anchorCol = 0;
        _caretLine = eL;
        _caretCol = Math.Clamp(caretCol, 0, _document.GetLine(eL).Length);
        _hasSelection = sL != eL;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    // ── Comment toggling ──

    /// <summary>Toggle line comments on the selected lines (or the caret's line) for languages that have a line-comment syntax.</summary>
    public void ToggleLineComment()
    {
        if (ReadOnly)
            return;
        string? prefix = LineCommentPrefix(_language);
        if (prefix is null)
            return;

        var (sL, _, eL, _) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        int lastLine = BlockEndLine(sL, eL);

        bool allCommented = true;
        for (int i = sL; i <= lastLine; i++)
        {
            string trimmed = _document.GetLine(i).TrimStart();
            if (trimmed.Length > 0 && !trimmed.StartsWith(prefix, StringComparison.Ordinal))
            {
                allCommented = false;
                break;
            }
        }

        // Track the column shift on the line the caret will land on so it stays on the same character.
        string lastOrig = _document.GetLine(lastLine);
        int lastWs = LeadingWhitespace(lastOrig);
        int lastDelta =
            allCommented ? Uncomment(lastOrig, prefix).Length - lastOrig.Length
            : !IsCommented(lastOrig, prefix) && lastOrig.Trim().Length > 0 ? AddComment(lastOrig, prefix).Length - lastOrig.Length
            : 0;

        var sb = new StringBuilder();
        for (int i = sL; i <= lastLine; i++)
        {
            string line = _document.GetLine(i);
            if (allCommented)
                line = Uncomment(line, prefix);
            else if (line.Trim().Length > 0 && !IsCommented(line, prefix))
                line = AddComment(line, prefix); // mixed selection: only comment the not-yet-commented lines
            sb.Append(line);
            if (i < lastLine)
                sb.Append('\n');
        }

        int caretCol = _caretCol;
        if (_caretLine == lastLine && caretCol >= lastWs)
            caretCol = Math.Max(lastWs, caretCol + lastDelta);

        _coalesceBroken = true;
        ApplyEdit(sL, 0, lastLine, _document.GetLine(lastLine).Length, sb.ToString(), EditKind.Other);
        ReselectBlock(sL, lastLine, caretCol);
    }

    private static int LeadingWhitespace(string line)
    {
        int ws = 0;
        while (ws < line.Length && (line[ws] == ' ' || line[ws] == '\t'))
            ws++;
        return ws;
    }

    private static bool IsCommented(string line, string prefix) => line.TrimStart().StartsWith(prefix, StringComparison.Ordinal);

    private static string AddComment(string line, string prefix)
    {
        int ws = LeadingWhitespace(line);
        return line[..ws] + prefix + " " + line[ws..];
    }

    private static string Uncomment(string line, string prefix)
    {
        int ws = 0;
        while (ws < line.Length && (line[ws] == ' ' || line[ws] == '\t'))
            ws++;
        if (!line.AsSpan(ws).StartsWith(prefix))
            return line;
        int after = ws + prefix.Length;
        if (after < line.Length && line[after] == ' ')
            after++;
        return line[..ws] + line[after..];
    }

    private static string? LineCommentPrefix(CodeLanguage language) =>
        language switch
        {
            CodeLanguage.CSharp or CodeLanguage.JavaScript or CodeLanguage.TypeScript => "//",
            CodeLanguage.Python or CodeLanguage.Yaml or CodeLanguage.Bash => "#",
            CodeLanguage.Sql => "--",
            _ => null,
        };

    private static (string Open, string Close)? BlockCommentDelimiters(CodeLanguage language) =>
        language switch
        {
            CodeLanguage.CSharp or CodeLanguage.JavaScript or CodeLanguage.TypeScript or CodeLanguage.Css or CodeLanguage.Sql => (
                "/*",
                "*/"
            ),
            CodeLanguage.Xml => ("<!--", "-->"),
            _ => null,
        };

    /// <summary>
    /// Wrap the selection (or the caret's line content) in a block comment — or unwrap it when it already
    /// is one — for languages with block-comment syntax (C#/JS/TS/CSS/SQL use <c>/* */</c>; XML/HTML use
    /// <c>&lt;!-- --&gt;</c>). One undoable edit; the affected text stays selected. No-op when read-only or
    /// when the language has no block-comment form. Unlike line comments, this can wrap a partial range
    /// spanning multiple lines.
    /// </summary>
    public void ToggleBlockComment()
    {
        if (ReadOnly)
            return;
        var delim = BlockCommentDelimiters(_language);
        if (delim is null)
            return;
        var (open, close) = delim.Value;
        EnsureInputLayout();

        int sL,
            sC,
            eL,
            eC;
        if (_hasSelection)
        {
            (sL, sC, eL, eC) = OrderedSelection();
        }
        else
        {
            // No selection: act on the caret line's content (leading whitespace excluded).
            string line = _document.GetLine(_caretLine);
            sL = eL = _caretLine;
            sC = LeadingWhitespace(line);
            eC = line.Length;
        }

        // Split into leading whitespace / trimmed core / trailing whitespace by index so the three pieces
        // always reconcatenate to the original text (a plain double-Trim doubles all-whitespace text).
        string text = _document.GetTextRange(sL, sC, eL, eC);
        int firstNonWs = 0;
        while (firstNonWs < text.Length && char.IsWhiteSpace(text[firstNonWs]))
            firstNonWs++;
        int lastNonWs = text.Length;
        while (lastNonWs > firstNonWs && char.IsWhiteSpace(text[lastNonWs - 1]))
            lastNonWs--;
        string lead = text[..firstNonWs];
        string core = text[firstNonWs..lastNonWs];
        string trail = text[lastNonWs..];

        string replacement;
        if (
            core.Length >= open.Length + close.Length
            && core.StartsWith(open, StringComparison.Ordinal)
            && core.EndsWith(close, StringComparison.Ordinal)
        )
        {
            // Already block-commented → unwrap, dropping one optional padding space on each inner edge.
            string inner = core[open.Length..^close.Length];
            if (inner.StartsWith(' '))
                inner = inner[1..];
            if (inner.EndsWith(' '))
                inner = inner[..^1];
            replacement = lead + inner + trail;
        }
        else
        {
            replacement = lead + open + " " + core + " " + close + trail;
        }

        _coalesceBroken = true;
        _deferStateChanged = true;
        (int Line, int Col) after;
        try
        {
            after = ApplyEdit(sL, sC, eL, eC, replacement, EditKind.Other);
        }
        finally
        {
            _deferStateChanged = false;
        }
        // Re-select the affected text so a repeat keystroke toggles it back.
        _anchorLine = sL;
        _anchorCol = sC;
        _caretLine = after.Line;
        _caretCol = after.Col;
        _hasSelection = _anchorLine != _caretLine || _anchorCol != _caretCol;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private void DragVTo(int y)
    {
        int contentH = _document.LineCount * _lineHeight;
        int thumbH = Math.Max(ScrollbarMinThumb, (int)((double)_viewTextH * _viewTextH / Math.Max(1, contentH)));
        int space = _viewTextH - thumbH;
        if (space > 0 && _maxScrollY > 0)
        {
            double ratio = (double)_maxScrollY / space;
            _scrollY = Math.Clamp(_dragStartScroll + (int)((y - _dragStart) * ratio), 0, _maxScrollY);
            Invalidate();
        }
    }

    private void DragHTo(int x)
    {
        int contentW = (int)Math.Ceiling(_maxLineCols * _charWidth);
        int thumbW = Math.Max(ScrollbarMinThumb, (int)((double)_viewTextW * _viewTextW / Math.Max(1, contentW)));
        int space = _viewTextW - thumbW;
        if (space > 0 && _maxScrollX > 0)
        {
            double ratio = (double)_maxScrollX / space;
            _scrollX = Math.Clamp(_dragStartScroll + (int)((x - _dragStart) * ratio), 0, _maxScrollX);
            Invalidate();
        }
    }

    // ── Selection helpers ──

    private (int Line, int Col) PositionFromPoint(int x, int y)
    {
        int row = Math.Clamp((y - _textTop + _scrollY) / Math.Max(1, _lineHeight), 0, Math.Max(0, VisibleRowCount() - 1));
        if (IsLensRow(row))
            row = Math.Min(row + 1, Math.Max(0, VisibleRowCount() - 1)); // a lens row maps to the line it annotates
        int line = RowToLine(row);
        int segBase = RowSegBase(row);
        float relX = x - _textX + _scrollX;
        int offset = relX <= 0 ? 0 : (int)Math.Round(relX / _charWidth);
        int col = RawIndexFromVisualColumn(_document.GetLine(line), segBase + offset);
        if (_inlayProviders.Count > 0 && InlayShift(line, col) > 0f)
        {
            // relX includes the inlay-hint pixels; subtract the shift at this estimate and refine once.
            float adj = relX - InlayShift(line, col);
            offset = adj <= 0 ? 0 : (int)Math.Round(adj / _charWidth);
            col = RawIndexFromVisualColumn(_document.GetLine(line), segBase + offset);
        }
        col = Math.Clamp(col, RowStart(row), RowEnd(row));
        return (line, col);
    }

    private void ExtendSelectionTo(int x, int y)
    {
        var (line, col) = PositionFromPoint(x, y);
        if (_wordAnchorStart >= 0)
        {
            // Word/line drag: keep the original word/line fully selected as the pivot.
            int pivotLine = _anchorLine; // anchor line is set when the word/line was selected
            if (line < pivotLine || (line == pivotLine && col < _wordAnchorStart))
            {
                _anchorLine = pivotLine;
                _anchorCol = _wordAnchorEnd;
                _caretLine = line;
                _caretCol = col;
            }
            else
            {
                _anchorLine = pivotLine;
                _anchorCol = _wordAnchorStart;
                _caretLine = line;
                _caretCol = col;
            }
        }
        else
        {
            _caretLine = line;
            _caretCol = col;
        }
        _hasSelection = _caretLine != _anchorLine || _caretCol != _anchorCol;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>The character span of the word containing (or ending at) <paramref name="col"/>, or an
    /// empty span when the position is not on a word. Pure — no selection/caret side effects.</summary>
    private (int Start, int End) WordRangeAt(int line, int col)
    {
        string s = _document.GetLine(line);
        int start = col;
        int end = col;
        if (s.Length > 0)
        {
            int probe = Math.Min(col, s.Length - 1);
            if (col < s.Length && IsWordChar(s[probe]))
            {
                start = col;
                while (start > 0 && IsWordChar(s[start - 1]))
                    start--;
                end = col;
                while (end < s.Length && IsWordChar(s[end]))
                    end++;
            }
            else if (col > 0 && IsWordChar(s[col - 1]))
            {
                end = col;
                start = col;
                while (start > 0 && IsWordChar(s[start - 1]))
                    start--;
            }
        }
        return (start, end);
    }

    private void SelectWordAt(int line, int col)
    {
        var (start, end) = WordRangeAt(line, col);
        _anchorLine = line;
        _anchorCol = start;
        _caretLine = line;
        _caretCol = end;
        _hasSelection = start != end;
        _wordAnchorStart = start;
        _wordAnchorEnd = end;
        _desiredCol = VisualColumn(_document.GetLine(line), end);
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private void SelectLineAt(int line)
    {
        int len = _document.GetLine(line).Length;
        _anchorLine = line;
        _anchorCol = 0;
        _caretLine = line;
        _caretCol = len;
        _hasSelection = true;
        _wordAnchorStart = 0;
        _wordAnchorEnd = len;
        _desiredCol = VisualColumn(_document.GetLine(line), len);
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private (int sL, int sC, int eL, int eC) OrderedSelection()
    {
        if (_anchorLine < _caretLine || (_anchorLine == _caretLine && _anchorCol <= _caretCol))
            return (_anchorLine, _anchorCol, _caretLine, _caretCol);
        return (_caretLine, _caretCol, _anchorLine, _anchorCol);
    }

    /// <summary>Select the entire document.</summary>
    public void SelectAll()
    {
        int last = _document.LineCount - 1;
        _anchorLine = 0;
        _anchorCol = 0;
        _caretLine = last;
        _caretCol = _document.GetLine(last).Length;
        _hasSelection = _caretLine > 0 || _caretCol > 0;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private string ExtractSelection()
    {
        var (sL, sC, eL, eC) = OrderedSelection();
        return _document.GetTextRange(sL, sC, eL, eC);
    }

    // ── Copy ──

    private void CopyAll()
    {
        ClipboardSet(_document.Text);
        _copied = true;
        Invalidate();
    }

    private void CopySelectionOrAll() => ClipboardSet(_hasSelection ? ExtractSelection() : _document.Text);

    // ── Capture ──

    private void CaptureMouse()
    {
        if (IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
        else
            NativeMethods.SetCapture(Handle);
    }

    private void ReleaseMouseCapture()
    {
        if (IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
        else
            NativeMethods.ReleaseCapture();
    }

    // ── Lifecycle ──

    // ════════════════════════════════════════════════════════════════════════════════════════════════
    // Code intelligence: quick fixes (lightbulb / Ctrl+.), snippets (tab stops), rename (F2), inlay hints,
    // code lens. Each follows the existing provider model (a registered list queried with a context object)
    // and reuses the grouped-edit pipeline (BeginEditGroup / ApplyGroupedEdit / EndEditGroup) so a multi-
    // location change is one undo unit. All of it is inert until a provider is registered or a session starts,
    // so the single-caret viewer path — and the existing test suite — is unaffected.
    // ════════════════════════════════════════════════════════════════════════════════════════════════

    // ── Shared multi-edit primitive ──

    /// <summary>
    /// Apply several text edits as a single undoable unit. Edits are committed bottom-to-top so an earlier
    /// edit never shifts the recorded position of a later one; the caret is left at the end of the top-most
    /// edit. Collapses any multi-cursor state. No-op when read-only or the set is empty.
    /// </summary>
    public void ApplyEdits(System.Collections.Generic.IReadOnlyList<CodeTextEdit> edits)
    {
        if (ReadOnly || edits is null || edits.Count == 0)
            return;
        EnsureInputLayout();
        _secondaryCarets.Clear();
        var ordered = new List<CodeTextEdit>(edits);
        ordered.Sort((a, b) => -ComparePos(a.StartLine, a.StartColumn, b.StartLine, b.StartColumn));
        BeginEditGroup();
        int caretL = _caretLine,
            caretC = _caretCol;
        foreach (var e in ordered)
        {
            var (l, c) = ApplyGroupedEdit(e.StartLine, e.StartColumn, e.ResolvedEndLine, e.ResolvedEndColumn, e.NewText ?? "");
            caretL = l; // the last applied edit is the top-most one, so the caret ends there
            caretC = c;
        }
        EndEditGroup();
        _hasSelection = false;
        _coalesceBroken = true;
        MoveCaret(caretL, caretC, false);
    }

    // ── Quick fixes / code actions (lightbulb, Ctrl+.) ──

    private readonly List<ICodeActionProvider> _codeActionProviders = [];
    private bool _codeActionMenuActive;
    private List<CodeAction> _codeActionItems = [];
    private int _codeActionIndex;
    private int _codeActionLine,
        _codeActionCol; // anchor (caret) the menu was opened for
    private List<CodeAction> _lightbulbActions = [];
    private (int Line, int Col, int Gen, int Providers, int Diags) _codeActionsCacheKey = (-1, -1, -1, -1, -1);
    private bool _lightbulbHover;
    private const int LightbulbSize = 16;

    /// <summary>Register a quick-fix / refactor provider, queried for the caret position (lightbulb / Ctrl+.).</summary>
    public void AddCodeActionProvider(ICodeActionProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _codeActionProviders.Add(provider);
        _codeActionsCacheKey = (-1, -1, -1, -1, -1);
        Invalidate();
    }

    /// <summary>Remove all code-action providers.</summary>
    public void ClearCodeActionProviders()
    {
        _codeActionProviders.Clear();
        DismissCodeActions();
        _lightbulbActions = [];
        _codeActionsCacheKey = (-1, -1, -1, -1, -1);
        Invalidate();
    }

    // Gather (and cache) the actions offered at the caret. Cheap to call repeatedly — only re-queries when the
    // caret, document, provider set, or diagnostics change.
    private void EnsureCodeActions()
    {
        var key = (_caretLine, _caretCol, _docGeneration, _codeActionProviders.Count, _diagnostics.Count);
        if (_codeActionsCacheKey == key)
            return;
        _codeActionsCacheKey = key;
        _lightbulbActions = GatherCodeActions();
    }

    private List<CodeAction> GatherCodeActions()
    {
        var result = new List<CodeAction>();
        if (_codeActionProviders.Count == 0 || ReadOnly)
            return result;
        var diagnostics = new List<Diagnostic>();
        for (int i = FirstDiagnosticIndex(_caretLine); i < _diagnostics.Count && _diagnostics[i].Line == _caretLine; i++)
            if (Covers(_diagnostics[i], _caretCol))
                diagnostics.Add(_diagnostics[i]);
        var (sL, sC, eL, eC) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        var ctx = new CodeActionContext
        {
            Line = _caretLine,
            Column = _caretCol,
            LineText = _document.GetLine(_caretLine),
            Language = _language,
            LineCount = _document.LineCount,
            GetLine = _document.GetLine,
            Diagnostics = diagnostics,
            HasSelection = _hasSelection,
            SelectionStartLine = sL,
            SelectionStartColumn = sC,
            SelectionEndLine = eL,
            SelectionEndColumn = eC,
        };
        foreach (var provider in _codeActionProviders)
        foreach (var action in provider.GetCodeActions(ctx))
            if (action is not null)
                result.Add(action);
        return result;
    }

    /// <summary>Whether a lightbulb is currently offered at the caret (test hook).</summary>
    internal bool DebugLightbulbVisible
    {
        get
        {
            EnsureCodeActions();
            return _lightbulbActions.Count > 0;
        }
    }

    /// <summary>The titles of the actions currently offered at the caret (test hook).</summary>
    internal IReadOnlyList<string> DebugCodeActions()
    {
        var menu = _codeActionMenuActive ? _codeActionItems : (EnsureCodeActionsAndReturn());
        var titles = new List<string>(menu.Count);
        foreach (var a in menu)
            titles.Add(a.Title);
        return titles;
    }

    private List<CodeAction> EnsureCodeActionsAndReturn()
    {
        EnsureCodeActions();
        return _lightbulbActions;
    }

    /// <summary>Whether the code-action menu is open (test hook).</summary>
    internal bool DebugCodeActionMenuActive => _codeActionMenuActive;

    /// <summary>The highlighted code-action index (test hook).</summary>
    internal int DebugCodeActionIndex => _codeActionIndex;

    /// <summary>Open the quick-fix / code-action menu for the caret (VS Code Ctrl+.). No-op with no actions.</summary>
    public void ShowCodeActions()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        EnsureCodeActions();
        if (_lightbulbActions.Count == 0)
        {
            DismissCodeActions();
            return;
        }
        DismissCompletion();
        _codeActionMenuActive = true;
        _codeActionItems = new List<CodeAction>(_lightbulbActions);
        _codeActionIndex = 0;
        _codeActionLine = _caretLine;
        _codeActionCol = _caretCol;
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>Dismiss the code-action menu.</summary>
    public void DismissCodeActions()
    {
        if (!_codeActionMenuActive)
            return;
        _codeActionMenuActive = false;
        _codeActionItems = [];
        Invalidate();
        RaiseStateChanged();
    }

    private void MoveCodeActionSelection(int delta)
    {
        if (!_codeActionMenuActive || _codeActionItems.Count == 0)
            return;
        _codeActionIndex = (_codeActionIndex + delta + _codeActionItems.Count) % _codeActionItems.Count;
        Invalidate();
    }

    /// <summary>Apply the highlighted code action (its edits, then its command). No-op when the menu is closed.</summary>
    public void AcceptCodeAction()
    {
        if (!_codeActionMenuActive || _codeActionIndex < 0 || _codeActionIndex >= _codeActionItems.Count)
            return;
        var action = _codeActionItems[_codeActionIndex];
        DismissCodeActions();
        if (action.Edits.Count > 0)
            ApplyEdits(action.Edits);
        action.Invoke?.Invoke();
    }

    // The lightbulb glyph's rectangle: in the gutter at the caret line, or at the text left edge when the
    // gutter is hidden. Returns an empty rect when no lightbulb is shown.
    private Rectangle LightbulbRect()
    {
        if (!_lightbulbVisibleNow || !IsLineVisible(_caretLine))
            return new Rectangle(0, 0, 0, 0);
        int ly = LineYCol(_caretLine, 0) + (_lineHeight - LightbulbSize) / 2;
        int lx = _showLineNumbers && _gutterW > 0 ? _contentRect.X + 2 : _textX + 1;
        return new Rectangle(lx, ly, LightbulbSize, LightbulbSize);
    }

    private bool _lightbulbVisibleNow;

    private void PaintLightbulb(IDrawingContext ctx)
    {
        EnsureCodeActions();
        _lightbulbVisibleNow = !ReadOnly && IsFocused && _lightbulbActions.Count > 0 && !_codeActionMenuActive;
        if (!_lightbulbVisibleNow || !IsLineVisible(_caretLine))
            return;
        var r = LightbulbRect();
        if (r.Width <= 0)
            return;
        var color = _lightbulbHover ? Tokens.Warning.Base : Tokens.ForegroundMuted;
        IconPainter.Stroke(ctx, IconKind.Lightbulb, r.X, r.Y, LightbulbSize, color, 1.6f);
    }

    private void PaintCodeActionMenu(IDrawingContext ctx)
    {
        int count = _codeActionItems.Count;
        if (count == 0)
            return;
        const int maxVisible = 9;
        int itemH = _lineHeight + 2;
        int start = Math.Clamp(_codeActionIndex - maxVisible / 2, 0, Math.Max(0, count - maxVisible));
        int shown = Math.Min(maxVisible, count - start);

        int glyphW = (int)(_charWidth * 1.8f);
        int maxLabel = 1;
        for (int i = start; i < start + shown; i++)
            maxLabel = Math.Max(maxLabel, _codeActionItems[i].Title.Length);
        int boxW = Math.Clamp(glyphW + (int)(maxLabel * _charWidth) + 20, (int)(_charWidth * 16), 520);
        int boxH = shown * itemH + 4;

        int px = (int)ColX(_codeActionLine, _codeActionCol);
        int py = LineYCol(_codeActionLine, _codeActionCol) + _lineHeight;
        if (py + boxH > _contentRect.Y + _contentRect.Height)
            py = LineYCol(_codeActionLine, _codeActionCol) - boxH;
        ClampPopup(ref px, ref py, ref boxW, boxH);

        ctx.FillRoundedRectWithBorder(px, py, boxW, boxH, Tokens.RadiusSm, Tokens.Surface3, Tokens.Border, 1f);
        int labelX = px + 6 + glyphW;
        int labelW = Math.Max(0, boxW - glyphW - 14);
        for (int i = 0; i < shown; i++)
        {
            int idx = start + i;
            var item = _codeActionItems[idx];
            int iy = py + 2 + i * itemH;
            if (idx == _codeActionIndex)
                ctx.FillRectangle(px + 2, iy, boxW - 4, itemH, Palette.Selection);
            ctx.DrawText("○", _fontFamily, _fontSize, 0, CodeActionGlyphColor(item.Kind), px + 6, iy, glyphW, itemH, 0, 1);
            ctx.DrawText(item.Title, _fontFamily, _fontSize, 0, Tokens.Foreground, labelX, iy, labelW, itemH, 0, 1);
        }
    }

    private Color CodeActionGlyphColor(CodeActionKind kind) =>
        kind switch
        {
            CodeActionKind.QuickFix => Tokens.Warning.Base,
            CodeActionKind.Refactor => Tokens.Primary.Base,
            _ => Tokens.ForegroundMuted,
        };

    // ── Snippets with tab stops ──

    private sealed class SnippetMirror
    {
        public int Line;
        public int Col;
        public int Length;
    }

    // A live tab stop: its navigation index and every mirror occurrence. All mirrors are kept the same text
    // and length (linked editing), so a relative offset is valid for them all.
    private sealed class SnippetStopRuntime
    {
        public int Index;
        public readonly List<SnippetMirror> Mirrors = [];
    }

    private bool _snippetActive;
    private readonly List<SnippetStopRuntime> _snippetStops = [];
    private int _snippetCurrent;

    /// <summary>Whether a snippet session (tab stops) is in progress (test hook).</summary>
    internal bool DebugSnippetActive => _snippetActive;

    /// <summary>The number of tab stops in the active snippet session, 0 when none (test hook).</summary>
    internal int DebugSnippetStopCount => _snippetActive ? _snippetStops.Count : 0;

    /// <summary>The navigation index of the current tab stop, -1 when no session (test hook).</summary>
    internal int DebugSnippetCurrentStop =>
        _snippetActive && _snippetCurrent < _snippetStops.Count ? _snippetStops[_snippetCurrent].Index : -1;

    /// <summary>
    /// Insert a snippet body at the caret (replacing any selection) and, if it has tab stops, start a session:
    /// the first stop is selected, Tab/Shift+Tab move between stops, and typing at a stop is mirrored to its
    /// linked placeholders. <c>$1</c>/<c>${2:default}</c>/<c>$0</c> are the supported placeholders. No-op when
    /// read-only.
    /// </summary>
    public void InsertSnippet(string body)
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        _secondaryCarets.Clear();
        var (sL, sC, eL, eC) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        InsertSnippetOver(sL, sC, eL, eC, SnippetParser.Parse(body));
    }

    private void InsertSnippetOver(int sL, int sC, int eL, int eC, ParsedSnippet parsed)
    {
        EndSnippetSession();
        // Order the start so offset→position maths is unambiguous; the insertion is one undo unit.
        if (sL > eL || (sL == eL && sC > eC))
            (sL, sC, eL, eC) = (eL, eC, sL, sC);
        ApplyEdit(sL, sC, eL, eC, parsed.Text, EditKind.Other);

        if (!parsed.HasStops)
            return;

        _snippetStops.Clear();
        foreach (var stop in parsed.Stops)
        {
            var runtime = new SnippetStopRuntime { Index = stop.Index };
            foreach (var span in stop.Spans)
            {
                var (l, c) = OffsetToPosition(sL, sC, parsed.Text, span.Start);
                runtime.Mirrors.Add(
                    new SnippetMirror
                    {
                        Line = l,
                        Col = c,
                        Length = span.Length,
                    }
                );
            }
            _snippetStops.Add(runtime);
        }
        _snippetActive = true;
        SelectSnippetStop(0);
    }

    // Convert a character offset in inserted text to a document position, given the insertion's start.
    private static (int Line, int Col) OffsetToPosition(int baseLine, int baseCol, string text, int offset)
    {
        int line = baseLine,
            col = baseCol;
        int limit = Math.Min(offset, text.Length);
        for (int i = 0; i < limit; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                col = 0;
            }
            else
            {
                col++;
            }
        }
        return (line, col);
    }

    private void SelectSnippetStop(int i)
    {
        _snippetCurrent = i;
        var primary = _snippetStops[i].Mirrors[0];
        _anchorLine = primary.Line;
        _anchorCol = primary.Col;
        _caretLine = primary.Line;
        _caretCol = primary.Col + primary.Length;
        _hasSelection = primary.Length > 0;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        RestartBlink();
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>Move to the next tab stop (Tab). Ends the session when the final ($0) stop is reached.</summary>
    public void SnippetNextStop()
    {
        if (!_snippetActive)
            return;
        if (_snippetCurrent + 1 >= _snippetStops.Count)
        {
            EndSnippetSession();
            return;
        }
        int next = _snippetCurrent + 1;
        if (_snippetStops[next].Index == 0)
        {
            // The final ($0) stop is an exit, not a navigable stop: place the caret there and end the session
            // (without ever materializing $0 as the active stop, so subscribers never see an active-$0 state).
            var exit = _snippetStops[next].Mirrors[0];
            int line = exit.Line,
                col = exit.Col;
            EndSnippetSession();
            MoveCaret(line, col, false);
            return;
        }
        SelectSnippetStop(next);
    }

    /// <summary>Move to the previous tab stop (Shift+Tab).</summary>
    public void SnippetPreviousStop()
    {
        if (!_snippetActive || _snippetCurrent <= 0)
            return;
        SelectSnippetStop(_snippetCurrent - 1);
    }

    /// <summary>End the snippet session, leaving the caret where it is.</summary>
    public void EndSnippetSession()
    {
        if (!_snippetActive)
            return;
        _snippetActive = false;
        _snippetStops.Clear();
        _snippetCurrent = 0;
        Invalidate();
        RaiseStateChanged();
    }

    // Whether the caret (or the current selection) lies within the active stop's primary mirror — the
    // precondition for mirroring an edit. Returns the relative [start,end) offsets to replace within each mirror.
    private bool SnippetEditRange(out int relStart, out int relEnd)
    {
        relStart = relEnd = 0;
        if (!_snippetActive || _snippetCurrent >= _snippetStops.Count)
            return false;
        var primary = _snippetStops[_snippetCurrent].Mirrors[0];
        int lo = primary.Col,
            hi = primary.Col + primary.Length;
        if (_hasSelection)
        {
            var (sL, sC, eL, eC) = OrderedSelection();
            if (sL != primary.Line || eL != primary.Line || sC < lo || eC > hi)
                return false;
            relStart = sC - lo;
            relEnd = eC - lo;
            return true;
        }
        if (_caretLine != primary.Line || _caretCol < lo || _caretCol > hi)
            return false;
        relStart = relEnd = _caretCol - lo;
        return true;
    }

    // Apply one linked edit (replace [relStart,relEnd) of every mirror with `insert`) as a single undo unit,
    // then update all mirror/stop positions. Returns false (caller should fall back to normal editing and end
    // the session) when the caret isn't inside the active stop.
    private bool ApplySnippetLinkedEdit(int relStart, int relEnd, string insert)
    {
        var stop = _snippetStops[_snippetCurrent];
        var mirrors = new List<SnippetMirror>(stop.Mirrors);
        // Bottom-to-top so an edit never shifts a not-yet-edited mirror's recorded position.
        mirrors.Sort((a, b) => a.Line != b.Line ? b.Line.CompareTo(a.Line) : b.Col.CompareTo(a.Col));

        BeginEditGroup();
        foreach (var m in mirrors)
        {
            int removed = relEnd - relStart;
            ApplyGroupedEdit(m.Line, m.Col + relStart, m.Line, m.Col + relEnd, insert);
            ShiftSnippetPositions(m.Line, m.Col + relStart, removed, insert.Length, m);
            m.Length = relStart + insert.Length + (m.Length - relEnd);
        }
        EndEditGroup();

        var primary = stop.Mirrors[0];
        _secondaryCarets.Clear();
        _anchorLine = _caretLine = primary.Line;
        _anchorCol = _caretCol = primary.Col + relStart + insert.Length;
        _hasSelection = false;
        _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        _coalesceBroken = true;
        RestartBlink();
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
        return true;
    }

    // Shift every tracked mirror start that sits at/after an intra-line edit's removed region by the edit's
    // delta. The edited mirror itself (`edited`) starts before the edit point, so it is never shifted here.
    private void ShiftSnippetPositions(int line, int col, int removedLen, int insertedLen, SnippetMirror edited)
    {
        int delta = insertedLen - removedLen;
        if (delta == 0)
            return;
        foreach (var s in _snippetStops)
        foreach (var m in s.Mirrors)
            if (!ReferenceEquals(m, edited) && m.Line == line && m.Col >= col + removedLen)
                m.Col += delta;
    }

    // Handle a typed char while a snippet session is active: replace the active stop (and its mirrors) on the
    // first keystroke, then insert at the caret. Returns false when the caret left the stop (caller ends the
    // session and types normally).
    private bool SnippetTypeChar(char c)
    {
        if (!SnippetEditRange(out int relStart, out int relEnd))
            return false;
        return ApplySnippetLinkedEdit(relStart, relEnd, c.ToString());
    }

    // Handle backspace/delete while a snippet session is active (mirrored). Returns false when nothing in-stop
    // can be deleted (caller ends the session and deletes normally).
    private bool SnippetDelete(bool forward)
    {
        if (!SnippetEditRange(out int relStart, out int relEnd))
            return false;
        if (relStart == relEnd)
        {
            var primary = _snippetStops[_snippetCurrent].Mirrors[0];
            if (forward)
            {
                if (relStart >= primary.Length)
                    return false; // at the stop's end — let normal delete run and end the session
                relEnd = relStart + 1;
            }
            else
            {
                if (relStart == 0)
                    return false; // at the stop's start
                relStart -= 1;
            }
        }
        return ApplySnippetLinkedEdit(relStart, relEnd, "");
    }

    // ── Rename symbol (F2) ──

    private readonly List<IRenameProvider> _renameProviders = [];
    private bool _renameActive;
    private string _renameText = "";
    private int _renameCaret; // caret offset within _renameText
    private int _renameLine,
        _renameStart,
        _renameEnd; // identifier span being renamed
    private string _renameOriginal = "";

    /// <summary>Whether the inline rename box is open (test hook).</summary>
    internal bool DebugRenameActive => _renameActive;

    /// <summary>The text currently in the rename box (test hook).</summary>
    internal string DebugRenameText => _renameText;

    /// <summary>Register a rename provider; the first to return edits wins over the whole-word fallback.</summary>
    public void AddRenameProvider(IRenameProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _renameProviders.Add(provider);
    }

    /// <summary>Remove all rename providers (the built-in whole-word fallback still applies).</summary>
    public void ClearRenameProviders() => _renameProviders.Clear();

    /// <summary>
    /// Begin an in-place rename of the identifier under the caret (VS Code F2): an inline box opens pre-filled
    /// with the name; typing edits it; Enter commits the rename across all occurrences as one undo; Esc cancels.
    /// No-op when read-only or the caret is not on an identifier.
    /// </summary>
    public void BeginRename()
    {
        if (ReadOnly)
            return;
        EnsureInputLayout();
        var (s, e) = WordRangeAt(_caretLine, _caretCol);
        if (e <= s)
            return;
        string line = _document.GetLine(_caretLine);
        if (!IsWordChar(line[s]) || char.IsDigit(line[s]))
            return; // an identifier starts with a letter or underscore, not a digit
        DismissCompletion();
        DismissCodeActions();
        EndSnippetSession();
        _renameActive = true;
        _renameLine = _caretLine;
        _renameStart = s;
        _renameEnd = e;
        _renameOriginal = line[s..e];
        _renameText = _renameOriginal;
        _renameCaret = _renameText.Length;
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>Commit the rename in the inline box across all occurrences. No-op when the box is closed.</summary>
    public void CommitRename()
    {
        if (!_renameActive)
            return;
        string newName = _renameText;
        string old = _renameOriginal;
        int line = _renameLine,
            start = _renameStart,
            end = _renameEnd;
        _renameActive = false;
        if (newName.Length == 0 || newName == old)
        {
            Invalidate();
            RaiseStateChanged();
            return;
        }
        ApplyEdits(ResolveRenameEdits(line, start, end, old, newName));
    }

    /// <summary>Close the rename box without applying it (Esc).</summary>
    public void CancelRename()
    {
        if (!_renameActive)
            return;
        _renameActive = false;
        Invalidate();
        RaiseStateChanged();
    }

    /// <summary>
    /// Rename the identifier under the caret to <paramref name="newName"/> directly (no inline box) — the
    /// programmatic form of <see cref="BeginRename"/>. No-op when read-only or not on an identifier.
    /// </summary>
    public void RenameSymbol(string newName)
    {
        if (ReadOnly || string.IsNullOrEmpty(newName))
            return;
        EnsureInputLayout();
        var (s, e) = WordRangeAt(_caretLine, _caretCol);
        if (e <= s)
            return;
        string old = _document.GetLine(_caretLine)[s..e];
        if (newName == old)
            return;
        ApplyEdits(ResolveRenameEdits(_caretLine, s, e, old, newName));
    }

    // The edits that rename `old` → `newName`: a provider's locations if one answers, else every whole-word
    // occurrence of `old` in the document.
    private List<CodeTextEdit> ResolveRenameEdits(int line, int start, int end, string old, string newName)
    {
        var ctx = new RenameContext
        {
            Line = line,
            Column = start,
            Identifier = old,
            LineText = _document.GetLine(line),
            Language = _language,
            LineCount = _document.LineCount,
            GetLine = _document.GetLine,
        };
        foreach (var provider in _renameProviders)
        {
            var edits = provider.GetRenameEdits(ctx, newName);
            if (edits is not null)
                return new List<CodeTextEdit>(edits);
        }
        var result = new List<CodeTextEdit>();
        foreach (var (occLine, occCol) in FindLiteral(old))
            if (IsWholeWord(_document.GetLine(occLine), occCol, old.Length))
                result.Add(
                    new CodeTextEdit
                    {
                        StartLine = occLine,
                        StartColumn = occCol,
                        EndLine = occLine,
                        EndColumn = occCol + old.Length,
                        NewText = newName,
                    }
                );
        return result;
    }

    // Editing keys routed to the inline rename box (printable chars arrive via OnChar). Returns true when handled.
    private bool HandleRenameKey(int keyCode)
    {
        switch (keyCode)
        {
            case 0x0D: // Enter — commit
                CommitRename();
                return true;
            case 0x1B: // Esc — cancel
                CancelRename();
                return true;
            case 0x08: // Backspace
                if (_renameCaret > 0)
                {
                    _renameText = _renameText.Remove(_renameCaret - 1, 1);
                    _renameCaret--;
                    Invalidate();
                }
                return true;
            case 0x2E: // Delete
                if (_renameCaret < _renameText.Length)
                {
                    _renameText = _renameText.Remove(_renameCaret, 1);
                    Invalidate();
                }
                return true;
            case 0x25: // Left
                if (_renameCaret > 0)
                {
                    _renameCaret--;
                    Invalidate();
                }
                return true;
            case 0x27: // Right
                if (_renameCaret < _renameText.Length)
                {
                    _renameCaret++;
                    Invalidate();
                }
                return true;
            case 0x24: // Home
                _renameCaret = 0;
                Invalidate();
                return true;
            case 0x23: // End
                _renameCaret = _renameText.Length;
                Invalidate();
                return true;
        }
        return true; // swallow every other key while the box is open
    }

    private void RenameTypeChar(char c)
    {
        if (!IsWordChar(c))
            return; // identifiers are word characters only
        _renameText = _renameText.Insert(_renameCaret, c.ToString());
        _renameCaret++;
        Invalidate();
    }

    private void PaintRenameBox(IDrawingContext ctx)
    {
        if (!_renameActive || !IsLineVisible(_renameLine))
            return;
        int textW = (int)((Math.Max(_renameText.Length, _renameOriginal.Length) + 2) * _charWidth);
        int boxW = Math.Clamp(textW + 12, (int)(_charWidth * 6), 360);
        int boxH = _lineHeight + 6;
        int px = (int)ColX(_renameLine, _renameStart) - 4;
        int py = LineYCol(_renameLine, _renameStart) - 3;
        ClampPopup(ref px, ref py, ref boxW, boxH);

        ctx.FillRoundedRectWithBorder(px, py, boxW, boxH, Tokens.RadiusSm, Tokens.Surface2, Tokens.Primary.Base, 1.5f);
        int tx = px + 6;
        int ty = py + 3;
        ctx.DrawText(_renameText, _fontFamily, _fontSize, 0, Tokens.Foreground, tx, ty, boxW - 12, _lineHeight, 0, 1);
        if (IsFocused && _caretBlinkOn)
        {
            float cx = tx + _renameCaret * _charWidth;
            ctx.FillRectangle(cx, ty, CaretWidth, _lineHeight, Tokens.Foreground);
        }
    }

    // ── Inlay hints (inline annotations between tokens) ──

    private readonly List<IInlayHintProvider> _inlayProviders = [];
    private readonly Dictionary<int, List<InlayHint>> _inlayByLine = [];
    private bool _inlayDirty = true;

    /// <summary>Register an inlay-hint provider (inferred types, parameter names). Recomputed on edit.</summary>
    public void AddInlayHintProvider(IInlayHintProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _inlayProviders.Add(provider);
        _inlayDirty = true;
        Invalidate();
    }

    /// <summary>Remove all inlay-hint providers.</summary>
    public void ClearInlayHintProviders()
    {
        _inlayProviders.Clear();
        _inlayByLine.Clear();
        _inlayDirty = true;
        Invalidate();
    }

    private void EnsureInlayHints()
    {
        if (!_inlayDirty)
            return;
        _inlayDirty = false;
        _inlayByLine.Clear();
        if (_inlayProviders.Count == 0)
            return;
        int n = _document.LineCount;
        var ctx = new InlayHintContext
        {
            FirstLine = 0,
            LastLine = n - 1,
            Language = _language,
            LineCount = n,
            GetLine = _document.GetLine,
        };
        foreach (var provider in _inlayProviders)
        foreach (var hint in provider.GetInlayHints(ctx))
        {
            if (hint is null || (uint)hint.Line >= (uint)n)
                continue;
            if (!_inlayByLine.TryGetValue(hint.Line, out var list))
                _inlayByLine[hint.Line] = list = [];
            list.Add(hint);
        }
        foreach (var list in _inlayByLine.Values)
            list.Sort((a, b) => a.Column.CompareTo(b.Column));
    }

    // The reserved pixel width of an inlay-hint chip (text plus optional half-cell of padding on each side).
    private float InlayWidth(InlayHint h) =>
        (h.Text.Length + (h.PaddingLeft ? 0.5f : 0f) + (h.PaddingRight ? 0.5f : 0f)) * _charWidth;

    // Extra horizontal pixels inlay hints insert before raw column `col` on `line` — added to every column→x
    // mapping so the text reflows around the chips. Returns 0 (the original behaviour) when the line has none.
    private float InlayShift(int line, int col)
    {
        if (_inlayProviders.Count == 0)
            return 0f;
        EnsureInlayHints();
        if (_inlayByLine.Count == 0 || !_inlayByLine.TryGetValue(line, out var hints))
            return 0f;
        float shift = 0f;
        foreach (var h in hints)
        {
            if (h.Column <= col)
                shift += InlayWidth(h);
            else
                break;
        }
        return shift;
    }

    private void PaintInlayHints(IDrawingContext ctx, int line, int y, int segStart, int segEnd, int segBase)
    {
        EnsureInlayHints();
        if (_inlayByLine.Count == 0 || !_inlayByLine.TryGetValue(line, out var hints))
            return;
        string s = _document.GetLine(line);
        float right = _textX + _viewTextW;
        float cum = 0f;
        foreach (var h in hints)
        {
            float w = InlayWidth(h);
            if (h.Column >= segStart && h.Column <= segEnd)
            {
                int visCol = VisualColumn(s, Math.Clamp(h.Column, 0, s.Length));
                float x = _textX - _scrollX + (visCol - segBase) * _charWidth + cum;
                float padL = h.PaddingLeft ? _charWidth * 0.5f : 0f;
                if (x + w >= _textX && x <= right)
                {
                    ctx.FillRoundedRect(x + padL * 0.4f, y + 2.5f, w - padL * 0.6f, _lineHeight - 5, 3f, Tokens.Surface3);
                    ctx.DrawText(h.Text, _fontFamily, _fontSize, 0, Tokens.ForegroundMuted, x + padL, y, w, _lineHeight, 0, 1);
                }
            }
            cum += w;
        }
    }

    /// <summary>The inlay hints on a line, in column order (test hook).</summary>
    internal IReadOnlyList<InlayHint> DebugInlayHints(int line)
    {
        EnsureInlayHints();
        return _inlayByLine.TryGetValue(line, out var list) ? list : [];
    }

    // ── Code lens (clickable annotation row above a line) ──

    private readonly List<ICodeLensProvider> _codeLensProviders = [];
    private readonly Dictionary<int, List<CodeLens>> _codeLensByLine = [];
    private bool _codeLensDirty = true;

    /// <summary>Register a code-lens provider; each lensed line gains a clickable annotation row above it.</summary>
    public void AddCodeLensProvider(ICodeLensProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _codeLensProviders.Add(provider);
        _codeLensDirty = true;
        _visibleDirty = true;
        Invalidate();
    }

    /// <summary>Remove all code-lens providers.</summary>
    public void ClearCodeLensProviders()
    {
        _codeLensProviders.Clear();
        _codeLensByLine.Clear();
        _codeLensDirty = true;
        _visibleDirty = true;
        Invalidate();
    }

    // Rebuild the per-line lens map. Called from EnsureVisibleLines (before the row map is built) so an added /
    // removed lens row forces a row-map rebuild. Inert — and leaves the row map untouched — with no providers.
    private void EnsureCodeLenses()
    {
        if (!_codeLensDirty)
            return;
        _codeLensDirty = false;
        bool had = _codeLensByLine.Count > 0;
        _codeLensByLine.Clear();
        if (_codeLensProviders.Count > 0)
        {
            int n = _document.LineCount;
            var ctx = new CodeLensContext
            {
                Language = _language,
                LineCount = n,
                GetLine = _document.GetLine,
            };
            foreach (var provider in _codeLensProviders)
            foreach (var lens in provider.GetCodeLenses(ctx))
            {
                if (lens is null || (uint)lens.Line >= (uint)n)
                    continue;
                if (!_codeLensByLine.TryGetValue(lens.Line, out var list))
                    _codeLensByLine[lens.Line] = list = [];
                list.Add(lens);
            }
        }
        if (had || _codeLensByLine.Count > 0)
            _visibleDirty = true; // the set of reserved annotation rows changed → rebuild the visual-row map
    }

    // A reserved code-lens annotation row is encoded in the visible-row arrays with a -1 segment start (a normal
    // text row's start is always >= 0). Such a row maps to its annotated line but holds no caret-addressable text.
    private bool IsLensRow(int row) => (uint)row < (uint)_rowStart.Count && _rowStart[row] < 0;

    private void PaintCodeLensRow(IDrawingContext ctx, int line, int y, SyntaxTheme palette)
    {
        if (!_codeLensByLine.TryGetValue(line, out var lenses) || lenses.Count == 0)
            return;
        string s = _document.GetLine(line);
        int indentCol = VisualColumn(s, LeadingWhitespace(s));
        float x = _textX - _scrollX + indentCol * _charWidth;
        float right = _textX + _viewTextW;
        for (int i = 0; i < lenses.Count; i++)
        {
            if (i > 0)
            {
                ctx.DrawText("·", _fontFamily, _fontSize, 0, Tokens.ForegroundMuted, x, y, _charWidth * 2, _lineHeight, 1, 1);
                x += _charWidth * 2;
            }
            string text = lenses[i].Text;
            var color = lenses[i].Command is not null ? Tokens.Primary.Base : Tokens.ForegroundMuted;
            if (x <= right)
                ctx.DrawText(text, _fontFamily, _fontSize, 2, color, x, y, right - x, _lineHeight, 0, 1);
            x += (text.Length + 1) * _charWidth;
        }
    }

    // Run the command of the lens under screen-x `x` on the annotation row for `line`.
    private void InvokeCodeLensAt(int line, int x)
    {
        if (!_codeLensByLine.TryGetValue(line, out var lenses) || lenses.Count == 0)
            return;
        string s = _document.GetLine(line);
        int indentCol = VisualColumn(s, LeadingWhitespace(s));
        float cx = _textX - _scrollX + indentCol * _charWidth;
        for (int i = 0; i < lenses.Count; i++)
        {
            if (i > 0)
                cx += _charWidth * 2;
            float w = lenses[i].Text.Length * _charWidth;
            if (x >= cx && x <= cx + w)
            {
                lenses[i].Command?.Invoke();
                return;
            }
            cx += (lenses[i].Text.Length + 1) * _charWidth;
        }
    }

    /// <summary>The code-lens labels on a line (test hook).</summary>
    internal IReadOnlyList<string> DebugCodeLenses(int line)
    {
        EnsureCodeLenses();
        if (!_codeLensByLine.TryGetValue(line, out var lenses))
            return [];
        var labels = new List<string>(lenses.Count);
        foreach (var l in lenses)
            labels.Add(l.Text);
        return labels;
    }

    /// <summary>Run the first code lens on a line, if any (test hook for the click path).</summary>
    internal void DebugInvokeCodeLens(int line)
    {
        EnsureCodeLenses();
        if (_codeLensByLine.TryGetValue(line, out var lenses) && lenses.Count > 0)
            lenses[0].Command?.Invoke();
    }

    private void OnDocumentChanged(TextChange change)
    {
        DismissHover(); // any edit can move/remove the hovered word — drop a stale or pending hover
        DismissPeek();
        DismissSymbolPicker();
        _docGeneration++; // invalidates the bracket-match cache
        _bracketDepthsDirty = true;
        _visibleDirty = true;
        _diffDirty = true;
        _symbolsDirty = true;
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
            _tokensDirty = true;
            _scrollX = 0;
            _scrollY = 0;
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
            RecomputeMatches();

        if (!HasExplicitWidth || !HasExplicitHeight)
            RequestHostLayout();
        Invalidate();
        // During an edit the caret hasn't moved yet; the terminal MoveCaret / ReselectBlock / Undo
        // raises StateChanged once, after all state is consistent. Only the external-replacement
        // path (Code/SetText, _editing == false) notifies from here.
        if (!_editing)
            RaiseStateChanged();
    }

    protected internal override void OnResize()
    {
        base.OnResize();
        Invalidate();
    }

    private void RequestHostLayout()
    {
        Control? current = Parent;
        while (current is not null)
        {
            if (!current.IsVisualNode)
            {
                if (current is ContainerControl host)
                    host.PerformLayout();
                return;
            }
            current = current.Parent;
        }
        OwnerWindow?.PerformLayout();
    }

    protected override void OnDisposing()
    {
        _document.Changed -= OnDocumentChanged;
        // Make BlinkTick a no-op for any callback already queued (via BeginInvoke) before disposal: its
        // gate checks _caretBlink first, so clearing it here is reliable even though IsFocused may not be
        // cleared at teardown. Then stop and release the timer.
        _caretBlink = false;
        _blinkTimer?.Dispose();
        _blinkTimer = null;
        _hoverActive = false; // gate any queued HoverTick before teardown
        _hoverTimer?.Dispose();
        _hoverTimer = null;
        base.OnDisposing();
    }
}

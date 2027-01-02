using Darkraise.Css;
using Darkraise.Graphics.Svg;
using Darkraise.Imaging.Svg;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Web;
using Darkraise.Web.Networking;
using Darkraise.Win32UI.Automation.Triggers;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Imaging;
using Darkraise.Win32UI.Theming;
using Rectangle = Darkraise.Win32UI.Layout.Rectangle;
using Size = Darkraise.Win32UI.Layout.Size;

namespace Darkraise.Win32UI.Controls.Web;

/// <summary>
/// Shows an HTML page, a local one or, with a <see cref="Network"/>, one of the web: painted through Direct2D, text measured through DirectWrite, with scrolling, hover, links,
/// focus and keys, text selection and copy, the drawn form controls, zoom, and the page's scripts (plan D5, D14, UX-1 to
/// UX-10). It reads no network unless it is given a <see cref="Network"/>: remote files are reported in <see cref="Report"/>,
/// not fetched.
/// </summary>
[ThemeExempt(
    "The page draws its own CSS; the control's timings are the platform's double-click rule and the reload delay of the UI contract (UX-11)."
)]
public sealed partial class WebView : ContainerControl, IQuietFrameTickable
{
    // The page's default loader (local files and data: URIs), which core does not make public.
    private static readonly IResourceLoader DefaultLoader = new WebPageOptions { TextMeasurer = null! }.ResourceLoader;

    private const int DefaultWidth = 640;
    private const int DefaultHeight = 480;

    // What is due sooner than this comes with the window's frame ticks, 15 ms apart; anything later waits on one timer.
    private static readonly TimeSpan TickHorizon = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan ReportInterval = TimeSpan.FromMilliseconds(250);

    private readonly WebScrollbars _bars = new();
    private IWebHost? _host;
    private WebPage? _page;
    private IWebTextMeasurer? _measurer;
    private DisplayListPainter? _painter;

    // Frames in a row that had no time for all the text; past the most of them the view waits for its next reason to paint.
    private const int MostLateFrames = 10;
    private int _lateFrames;
    private RecordingResourceLoader? _recorder;
    private SvgRasterizerLease? _svg;
    private ITextMeasurer? _textMeasurer;
    private IResourceLoader? _resourceLoader;
    private ITextMeasurer? _pageMeasurer;
    private IResourceLoader? _pageLoader;
    private bool _runsScripts = true;
    private bool _pageRunsScripts;
    private bool _runsAnimations = true;
    private bool _pageRunsAnimations;
    private bool _usesLiveEditor = true;
    private bool _pageUsesLiveEditor;
    private DisplayList? _frame;
    private string? _source;
    private (string Html, string BaseDirectory)? _html;
    private double _zoom = 1;
    private bool _ticking;
    private TimeSpan? _wakeAt;
    private System.Threading.Timer? _wakeTimer;
    private int _reportedIssues;
    private string _shownTitle = "";
    private TimeSpan? _reportedAt;
    private TimeSpan? _reportDue;
    private bool _elementFocused;

    /// <summary>Creates a view with no page: it shows the theme's surface until <see cref="Source"/> is set.</summary>
    public WebView()
    {
        UsesBoxModel = true;
        Focusable = true;
        _editorRelay = new EditorRelay(this);
        FieldEditor = new WebFieldEditor(this);
        ClipboardSetter = text => CodeClipboard.SetText(text, (OwnerWindow ?? FindOwnerWindow())?.Handle ?? Handle);
        OpenSelectPopup = ShowSelectPopup;
        WakeAfter = SetWakeTimer;
        MoveFocusOut = reverse => (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.MoveFocusInTabOrder(reverse);
        SendKeyToEditor = (box, key, flags) =>
        {
            if (box.NativeEditHandle != IntPtr.Zero)
                (OwnerWindow ?? FindOwnerWindow())?.SendKeyDownToEdit(box, key, flags);
        };
    }

    /// <summary>
    /// Raised when a link, a form or a script leads away from the page: the host decides what to open, and gives
    /// <see cref="WebNavigationEventArgs.Navigation"/> to <see cref="Navigate"/> to go there in this view.
    /// </summary>
    public event EventHandler<WebNavigationEventArgs>? NavigationRequested;

    /// <summary>
    /// Raised when the page's script asks to print it (<c>window.print</c>), at most once for each click or key press. The
    /// host decides what to do; without a listener nothing happens, and the report says so.
    /// </summary>
    public event EventHandler? PrintRequested
    {
        add
        {
            _printRequested += value;
            ListenForPrint();
        }
        remove
        {
            _printRequested -= value;
            ListenForPrint();
        }
    }

    private EventHandler? _printRequested;

    // The page reports a print that nobody hears.
    private void ListenForPrint()
    {
        if (_page is not { } page)
            return;
        page.PrintRequested -= AskToPrint;
        if (_printRequested is not null)
            page.PrintRequested += AskToPrint;
    }

    private void AskToPrint(object? sender, EventArgs e) => _printRequested?.Invoke(this, e);

    /// <summary>
    /// Raised when a page from <see cref="Source"/>, <see cref="LoadHtml"/>, <see cref="Navigate"/> or a reload is shown. A page
    /// of the web may still read its files then, until <see cref="Completed"/>.
    /// </summary>
    public event EventHandler? Loaded;

    /// <summary>
    /// Raised after <see cref="Loaded"/>, once for each page, when <see cref="IsComplete"/> became true for the page shown.
    /// </summary>
    public event EventHandler? Completed;

    /// <summary>
    /// Raised when the page cannot be read: the view then shows no page, as before the first load. Only a file that a link
    /// gives to save (<see cref="WebLoadFailedEventArgs.KeepsPage"/>) leaves the page shown.
    /// </summary>
    public event EventHandler<WebLoadFailedEventArgs>? LoadFailed;

    /// <summary>
    /// Raised when the shown page met more issues after <see cref="Loaded"/>, such as a script's error, so that a host showing
    /// <see cref="Report"/> reads it again; four times a second at most.
    /// </summary>
    public event EventHandler? ReportChanged;

    /// <summary>
    /// Raised when the secondary button was released on the page and its script leaves the menu to the host. Over a text field
    /// that is being edited the field's own menu opens instead.
    /// </summary>
    public event EventHandler<WebContextMenuEventArgs>? ContextMenuRequested;

    /// <summary>Raised when <see cref="HoveredLink"/> changed.</summary>
    public event EventHandler? HoveredLinkChanged;

    /// <summary>Raised when a script changed <see cref="Title"/> after <see cref="Loaded"/>.</summary>
    public event EventHandler? TitleChanged;

    /// <summary>Raised when <see cref="Zoom"/> changed, by code, Ctrl+wheel or Ctrl+=, Ctrl+- and Ctrl+0.</summary>
    public event EventHandler? ZoomChanged;

    /// <summary>
    /// Gets or sets the path of the HTML file shown. Setting a path loads it, with the scroll position at the top; the
    /// page shown before stays until the new one is ready or cannot be read. Null shows no page.
    /// </summary>
    public string? Source
    {
        get => _source;
        set
        {
            bool isElsewhere = _isNavigating || _isNavigated && _source is null;
            if (value == _source && !isElsewhere && (value is not null || _html is null))
                return;
            _source = value;
            _html = null;
            if (value is null)
                Unload();
            else
                StartLoad(keepScroll: false);
        }
    }

    /// <summary>
    /// Gets or sets how text is measured, used from the next load: null measures through DirectWrite. A measurer that
    /// reads a font file gives the same layout on every system, as tests and reference captures need.
    /// </summary>
    public ITextMeasurer? TextMeasurer
    {
        get => _textMeasurer;
        set => _textMeasurer = value;
    }

    /// <summary>
    /// Gets or sets how the page's files are read, used from the next load: null reads local files and <c>data:</c>
    /// URIs only .
    /// </summary>
    public IResourceLoader? ResourceLoader
    {
        get => _resourceLoader;
        set => _resourceLoader = value;
    }

    /// <summary>
    /// Gets or sets whether the page's scripts and handler attributes run, used from the next load. Defaults to true; when
    /// false each script is reported as not run.
    /// </summary>
    public bool RunsScripts
    {
        get => _runsScripts;
        set => _runsScripts = value;
    }

    /// <summary>
    /// Gets or sets whether the page's CSS animations and transitions run, used from the next load. Defaults to true; when
    /// false, or while the system shows no animations, the end of each shows at once, so a capture does not depend on when
    /// it is taken.
    /// </summary>
    public bool RunsAnimations
    {
        get => _runsAnimations;
        set => _runsAnimations = value;
    }

    /// <summary>
    /// Gets or sets whether the focused text field gets a live editor over it and a select a popup list, used from the next
    /// load. Defaults to true; when false the page draws its fields alone and takes what is typed itself, with no caret and
    /// no input method, as a capture of the page needs.
    /// </summary>
    public bool UsesLiveEditor
    {
        get => _usesLiveEditor;
        set => _usesLiveEditor = value;
    }

    /// <summary>
    /// Gets or sets the zoom, from 0.25 to 5 (25 to 500 %). The page is laid out for the view's size divided by it.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Set outside 0.25 to 5.</exception>
    public double Zoom
    {
        get => _zoom;
        set => SetZoom(value, 0, 0);
    }

    /// <summary>Gets or sets whether the scrollbars show all the time instead of while scrolling and under the pointer.</summary>
    public bool AlwaysShowScrollbars
    {
        get => _bars.ForceVisible;
        set
        {
            if (_bars.ForceVisible == value)
                return;
            _bars.ForceVisible = value;
            Invalidate();
        }
    }

    /// <summary>Gets what the loaded page could not show: unsupported CSS and elements, blocked and missing files.</summary>
    public PageReport Report => _page?.Report ?? PageReport.Empty;

    /// <summary>
    /// Gets whether nothing of the page shown is on its way any more: its files are read or have failed, and its scripts have had
    /// their <c>load</c> event. True without a page. Another load under way does not change it.
    /// </summary>
    public bool IsComplete => _page?.IsComplete ?? true;

    /// <summary>
    /// Gets whether the page is still loading, reading its files or decoding images: what is shown is not final yet. A host that
    /// captures the view waits for it to turn false.
    /// </summary>
    public bool IsBusy => _loading is not null || !IsComplete || (_page?.IsDecoding ?? false);

    /// <summary>Gets the loaded page's title, white space collapsed; empty without a page or a <c>title</c> element.</summary>
    public string Title => _page?.Title ?? "";

    /// <summary>
    /// Gets whether the page stopped updating because its layout took too long, which <see cref="Report"/> says too; known when
    /// <see cref="Loaded"/> or <see cref="ReportChanged"/> is raised. A reload tries again.
    /// </summary>
    public bool HasStopped => _page?.HasStopped ?? false;

    /// <summary>
    /// Gets where the link under the pointer leads: a web address, a local path or an address of another program; null without
    /// one. It is the page's text: a host that shows it makes it safe to show.
    /// </summary>
    public string? HoveredLink { get; private set; }

    /// <summary>
    /// Gets or sets what gives the caption over a message, a question or a prompt of the page's script, asked for each of them. A
    /// host that shows more than one site names the page's there, and gives null while the user does not see the page: nothing is
    /// shown then, and the script goes on as after a cancel. Without it the caption is "Message from the page", and a view that is
    /// hidden, itself or with what holds it, shows none.
    /// </summary>
    public Func<string?>? MessageCaption { get; set; }

    /// <summary>Gets the selected text, with a line break between blocks; empty when nothing is selected.</summary>
    public string SelectedText => _page?.SelectedText ?? "";

    /// <summary>Gets the cursor the page asks for at the pointer's last position (UX-7).</summary>
    public CursorType CurrentCursor { get; private set; } = CursorType.Arrow;

    // Test seams: the host's posts, background work and clock; the modifier keys held and the character a key gives; where
    // copied text goes; how a select's popup opens; how the focus leaves the control; what watches the files (null: a
    // LocalFileWatch); how a text field is edited, and given the key that opened its editor again; how the control is woken once
    // after a delay (null: not at all).
    internal IWebHost Host
    {
        get =>
            _host ??= new WebViewHost(
                Pump,
                text => ClipboardSetter(ForClipboard(text)),
                () => (OwnerWindow ?? FindOwnerWindow())?.Handle ?? Handle
            )
            {
                Caption = () => MessageCaption?.Invoke() ?? WebViewHost.DefaultCaption,
            };
        set => _host = value;
    }

    internal Func<WebModifiers> Modifiers { get; set; } = ReadModifiers;

    internal WebKeys.CharacterOf CharacterOf { get; set; } = TypedCharResolver.CharacterOf;

    internal Action<TimeSpan?> WakeAfter { get; set; }

    internal Func<string, bool> ClipboardSetter { get; set; }

    // Windows' programs look for both characters at the end of a line, and Chrome puts both on its clipboard.
    internal static string ForClipboard(string text) => LineFeeds(text).Replace("\n", "\r\n");

    // A text whose line breaks are all line feeds.
    internal static string LineFeeds(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    internal Action<FormFieldState, Rectangle> OpenSelectPopup { get; set; }

    internal Action<bool> MoveFocusOut { get; set; }

    internal Func<IReadOnlyCollection<string>, Action, IDisposable>? WatchFiles { get; set; }

    internal IFieldEditorHost FieldEditor { get; set; }

    internal Action<TextBox, int, IntPtr> SendKeyToEditor { get; set; }

    internal WebPage? Page => _page;

    internal DisplayList? Frame => _frame;

    internal bool ScrollbarShown => _bars.IsVisible(null, Host.Now);

    internal bool IsTicking => _ticking;

    /// <summary>Shows markup, reading its linked sheets and images relative to a directory; <see cref="Source"/> becomes null.</summary>
    /// <param name="html">The markup.</param>
    /// <param name="baseDirectory">The directory relative references start from.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public void LoadHtml(string html, string baseDirectory)
    {
        ArgumentNullException.ThrowIfNull(html);
        ArgumentNullException.ThrowIfNull(baseDirectory);
        _source = null;
        _html = (html, baseDirectory);
        StartLoad(keepScroll: false);
    }

    /// <summary>
    /// Loads the page again, keeping the scroll position (clamped to the new height); of a web page the server is asked
    /// whether what was kept still holds. After a failed load it is tried again.
    /// </summary>
    public void Reload()
    {
        if (_isNavigated && _page is { HistoryIndex: >= 0 })
            Go(0);
        else if (_source is not null || _html is not null)
            StartLoad(keepScroll: true);
    }

    /// <summary>
    /// Loads the page again as <see cref="Reload"/> does, and takes nothing that the network has kept: neither of the page nor of
    /// its files.
    /// </summary>
    public void ReloadWithoutCache()
    {
        if (!_isNavigated || _page is not { HistoryIndex: >= 0 } page)
            Reload();
        else if (page.NavigationTo(0) is { } navigation)
            Navigate(navigation with { CacheMode = NetworkCacheMode.Reload, ReplacesEntry = true });
    }

    /// <summary>
    /// Reads the page's icon, as <see cref="WebPage.ReadIconAsync"/> does: the bytes as they came, which are not trusted.
    /// </summary>
    /// <returns>The bytes, on the UI thread; null when there is no icon, or no page.</returns>
    public async Task<ReadOnlyMemory<byte>?> ReadIconAsync() => _page is { } page ? await page.ReadIconAsync() : null;

    /// <summary>
    /// Copies the selected text to the clipboard as plain text: what is selected in the focused text field (nothing from a
    /// password), else <see cref="SelectedText"/>. Does nothing when nothing is selected.
    /// </summary>
    public void Copy()
    {
        string text = SelectedInField() ?? SelectedText;
        if (text.Length > 0)
            ClipboardSetter(ForClipboard(text));
    }

    /// <summary>Selects the page's text, or the text of the field that is being edited (Ctrl+A).</summary>
    public void SelectAll()
    {
        if (!PressKey("a", WebModifiers.Control))
            (_editor as TextBox)?.SelectAll();
    }

    /// <summary>Scrolls the page by an offset in CSS pixels, clamped to its scrollable area.</summary>
    /// <param name="deltaX">CSS pixels to the right.</param>
    /// <param name="deltaY">CSS pixels down.</param>
    /// <returns>Whether the page moved.</returns>
    public bool ScrollBy(float deltaX, float deltaY)
    {
        if (_page is null || !_page.ScrollBy(deltaX, deltaY))
            return false;
        Pump();
        return true;
    }

    /// <summary>Scrolls the page, or the first scroll container matching a selector, to an offset in CSS pixels.</summary>
    /// <param name="selectors">A CSS selector list naming a scroll container, or null for the page.</param>
    /// <param name="x">CSS pixels from the left of the scrollable area, clamped to it.</param>
    /// <param name="y">CSS pixels from the top of the scrollable area, clamped to it.</param>
    /// <returns>Whether it scrolled there: false with no page, no match, or a match that does not scroll.</returns>
    /// <exception cref="FormatException"><paramref name="selectors"/> is not a valid selector list.</exception>
    public bool ScrollTo(string? selectors, float x, float y)
    {
        if (_page is null || !_page.ScrollTo(selectors, x, y))
            return false;
        Pump();
        return true;
    }

    /// <summary>
    /// Scrolls to a fragment's target as following a <c>#fragment</c> link in the page does, and makes it the
    /// <c>:target</c>: the element with that id, else the link with that name; an empty fragment is the top.
    /// </summary>
    /// <param name="fragment">The fragment, without the <c>#</c>; percent-escapes are decoded.</param>
    /// <returns>Whether the page scrolls: false with no page, or when nothing has that name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="fragment"/> is null.</exception>
    public bool ScrollToFragment(string fragment)
    {
        ArgumentNullException.ThrowIfNull(fragment);
        if (_page is null || !_page.ScrollToFragment(fragment))
            return false;
        Pump();
        return true;
    }

    /// <summary>
    /// Sets the value of the first form field matching a selector as the user's edit does: <c>input</c> fires when it
    /// changed, with <c>change</c> for a range or a select.
    /// </summary>
    /// <param name="selectors">A CSS selector list.</param>
    /// <param name="value">The value: text, a range's number, or the value of the option to choose.</param>
    /// <returns>Whether a form field matched.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    /// <exception cref="FormatException"><paramref name="selectors"/> is not a valid selector list.</exception>
    public bool SetFieldValue(string selectors, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (_page?.FieldOf(selectors) is not { } field)
            return false;
        _page.SetFieldValue(field, value);
        Pump();
        return true;
    }

    /// <summary>Gets where the first element matching a selector is shown, in this control's coordinates.</summary>
    /// <param name="selectors">A CSS selector list.</param>
    /// <returns>Its border box, or null when no element of the loaded page matches or has a box.</returns>
    /// <exception cref="FormatException"><paramref name="selectors"/> is not a valid selector list.</exception>
    public Rectangle? BoxOf(string selectors) => _page?.BoxOf(selectors) is { } box ? ToControl(box) : null;

    /// <summary>Gets a rectangle of the page, in CSS pixels from the viewport, in this control's coordinates.</summary>
    internal Rectangle ToControl(DisplayRect rect)
    {
        Rectangle content = LocalContentBox();
        float zoom = (float)_zoom;
        int left = (int)DisplayListPainter.Nearest(content.X + rect.X * zoom);
        int top = (int)DisplayListPainter.Nearest(content.Y + rect.Y * zoom);
        int right = (int)DisplayListPainter.Nearest(content.X + rect.Right * zoom);
        int bottom = (int)DisplayListPainter.Nearest(content.Y + rect.Bottom * zoom);
        return new Rectangle(left, top, right - left, bottom - top);
    }

    /// <summary>Makes the select show a chosen option, as a choice in its popup does, firing <c>input</c> and <c>change</c>.</summary>
    internal void ChooseOption(FormFieldState field, int index)
    {
        if (_page is null || index < 0 || index >= field.Options.Count)
            return;
        _page.SetSelectedIndex(field, index);
        Pump();
    }

    /// <inheritdoc/>
    public override Size MeasureOverride(Size available) =>
        new(
            HasExplicitWidth ? AuthoredWidth : Math.Min(DefaultWidth, available.Width),
            HasExplicitHeight ? AuthoredHeight : Math.Min(DefaultHeight, available.Height)
        );

    /// <inheritdoc/>
    protected override bool ArrangesChildrenItself => true;

    /// <inheritdoc/>
    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        if (_page is not null)
        {
            (float width, float height) = ViewSize();
            _page.SetViewport(width, height, DeviceScale);
            Pump();
        }
        ArrangeEditor();
        ArrangeFindBar();
    }

    // The control's own ring, inside its edge so that a host's clip keeps it, until an element of the page has the focus.
    /// <inheritdoc/>
    protected override BoxStyle ComputeBoxStyle() =>
        new() { FocusRing = IsFocusVisible && !_elementFocused ? FocusRing.Default(Tokens) with { Inset = 2 } : null };

    /// <inheritdoc/>
    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (_frame is null || _painter is null || _page is null)
        {
            ctx.FillRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, Tokens.SurfaceBase);
            return;
        }
        uint state = ctx.SaveState();
        try
        {
            ctx.SetClip(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height);
            ctx.Translate(contentArea.X, contentArea.Y);
            BeginOnDevicePixel(ctx);
            _painter.Paint(
                ctx,
                _frame,
                _page.Images,
                new WebPaintOptions
                {
                    Zoom = (float)_zoom,
                    DeviceScale = DeviceScale,
                    Scrollbars = _bars,
                    Now = Host.Now,
                    Edited = _edited,
                }
            );
            _lateFrames = _painter.LacksTime ? _lateFrames + 1 : 0;
            if (_lateFrames is > 0 and <= MostLateFrames)
                Host.Post(Invalidate);
        }
        finally
        {
            ctx.RestoreState(state);
        }
    }

    // The painter keeps lines and letters on whole device pixels from the page's corner, and on a scaled display most places in
    // a window are between two of them. A view that is drawn turned or in another size, as in an animation, stays as it is.
    private void BeginOnDevicePixel(IDrawingContext ctx)
    {
        float scale = DeviceScale;
        (float x, float y) = ctx.TransformPoint(0, 0);
        (float right, float bottom) = ctx.TransformPoint(1, 1);
        if (MathF.Abs(right - x - 1) < 0.001f && MathF.Abs(bottom - y - 1) < 0.001f)
            ctx.Translate(DisplayListPainter.Nearest(x * scale) / scale - x, DisplayListPainter.Nearest(y * scale) / scale - y);
    }

    /// <inheritdoc/>
    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        if (_page is not null)
        {
            _page.ColorScheme = Scheme();
            _page.SelectionColor = SelectionFill();
            Pump();
        }
        ArrangeFindBar();
        Invalidate();
    }

    void IFrameTickable.OnFrameTick(float deltaMs) => Tick();

    // A tick that changes the picture has invalidated the control itself.
    bool IQuietFrameTickable.LastTickChangedVisuals => false;

    // Runs what came due on the host's clock (a reload, a scrollbar hiding, a script's timer, an animation frame) and takes
    // the result.
    internal void Tick()
    {
        if (IsDisposed)
            return;
        TimeSpan now = Host.Now;
        if (now >= _reload?.Due && _loading is null)
        {
            _reload = null;
            Reload();
        }
        if (_barsChangeAt is { } hide && now >= hide)
        {
            _barsChangeAt = null;
            Invalidate();
        }
        Pump();
    }

    // Takes what changed in the page since the last call: a finished load, a new display list, the cursor, the files
    // to watch, its issues, and when it is to be updated next.
    internal void Pump()
    {
        if (_page is null || IsDisposed)
            return;
        CheckLoad();
        if (_page is null)
            return;
        if (_page.Update() is { } list)
            Accept(list);
        SyncCursor();
        SyncTooltip(_page.HoveredTitle);
        SyncHoveredLink(_page.HoveredLink);
        SyncWatch();
        SyncFocusRing();
        SyncReport();
        SyncTitle();
        SyncFindBar();
        SyncCompleted();
        ScheduleTicks();
    }

    // The page's word waits until the host knows of the page.
    private void SyncCompleted()
    {
        if (!_hasCompleted || _loading is { IsCompleted: true })
            return;
        _hasCompleted = false;
        // The word of the page before, when the next one took its place meanwhile.
        if (IsComplete)
            Completed?.Invoke(this, EventArgs.Empty);
    }

    private void SyncTitle()
    {
        if (_loading is not null || Title == _shownTitle)
            return;
        _shownTitle = Title;
        TitleChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SyncHoveredLink(string? link)
    {
        if (link == HoveredLink)
            return;
        HoveredLink = link;
        HoveredLinkChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SyncReport()
    {
        _reportDue = null;
        if (_page is null || _page.IssueCount == _reportedIssues)
            return;
        TimeSpan now = Host.Now;
        if (_reportedAt + ReportInterval is { } next && now < next)
        {
            _reportDue = next;
            return;
        }
        (_reportedIssues, _reportedAt) = (_page.IssueCount, now);
        ReportChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SyncFocusRing()
    {
        bool focused = _page?.FocusedElement is not null;
        if (focused == _elementFocused)
            return;
        _elementFocused = focused;
        InvalidateBoxStyle(animate: false);
    }

    private void Accept(DisplayList list)
    {
        NoteScrolls(_frame, list);
        _frame = list;
        Invalidate();
    }

    // Shows each scrollbar whose box moved since the last list, for a second (UX-1).
    private void NoteScrolls(DisplayList? before, DisplayList after)
    {
        if (before is null)
            return;
        TimeSpan now = Host.Now;
        if (before.ScrollX != after.ScrollX || before.ScrollY != after.ScrollY)
            _bars.Scrolled(null, now);
        Dictionary<object, (float X, float Y)>? old = null;
        foreach (PushScrollItem scroll in before.Items.OfType<PushScrollItem>())
            if (scroll.Element is not null)
                (old ??= new(ReferenceEqualityComparer.Instance))[scroll.Element] = (scroll.ScrollX, scroll.ScrollY);
        if (old is null)
            return;
        foreach (PushScrollItem scroll in after.Items.OfType<PushScrollItem>())
            if (
                scroll.Element is not null
                && old.TryGetValue(scroll.Element, out var at)
                && at != (scroll.ScrollX, scroll.ScrollY)
            )
                _bars.Scrolled(scroll.Element, now);
    }

    private TimeSpan? _barsChangeAt;
    private bool _hasCompleted;

    private void ScheduleTicks()
    {
        TimeSpan now = Host.Now;
        _barsChangeAt = _page is null ? null : _bars.NextChangeAt(now);
        TimeSpan? next = null;
        ReadOnlySpan<TimeSpan?> dues = [_reload?.Due, _barsChangeAt, _reportDue, _page?.Images?.NextFrameAt, _page?.NextWake];
        foreach (TimeSpan? due in dues)
            if (due is not null && !(due >= next))
                next = due;
        bool ticks = next - now <= TickHorizon;
        if (ticks != _ticking)
        {
            _ticking = ticks;
            if (ticks)
                StartFrameTicks();
            else
                StopFrameTicks();
        }
        TimeSpan? wakeAt = ticks ? null : next;
        if (wakeAt == _wakeAt)
            return;
        _wakeAt = wakeAt;
        WakeAfter(wakeAt - now);
    }

    private void SetWakeTimer(TimeSpan? delay)
    {
        IWebHost host = Host;
        _wakeTimer ??= new System.Threading.Timer(
            _ => host.Post(Tick),
            null,
            System.Threading.Timeout.Infinite,
            System.Threading.Timeout.Infinite
        );
        _wakeTimer.Change(delay ?? System.Threading.Timeout.InfiniteTimeSpan, System.Threading.Timeout.InfiniteTimeSpan);
    }

    // Whether the page was made with what the next load is to use.
    private bool IsPageCurrent =>
        _page is not null
        && ReferenceEquals(_pageMeasurer, _textMeasurer)
        && ReferenceEquals(_pageLoader, _resourceLoader)
        && ReferenceEquals(_pageNetwork, _network)
        && ReferenceEquals(_pageStorage, _storage)
        && _pageTemporaryFolder == _temporaryFolder
        && _pageRunsScripts == _runsScripts
        && _pageRunsAnimations == _runsAnimations
        && _pageUsesLiveEditor == _usesLiveEditor;

    private WebPage EnsurePage()
    {
        if (IsPageCurrent)
            return _page!;
        ClosePage();
        _pageMeasurer = _textMeasurer;
        _pageLoader = _resourceLoader;
        _pageNetwork = _network;
        _pageStorage = _storage;
        _pageTemporaryFolder = _temporaryFolder;
        _pageRunsScripts = _runsScripts;
        _pageRunsAnimations = _runsAnimations;
        _pageUsesLiveEditor = _usesLiveEditor;
        _measurer = WebTextMeasurers.Wrap(_textMeasurer ?? new DirectWriteRunMeasurer());
        _painter = new DisplayListPainter(_measurer);
        _recorder = new RecordingResourceLoader(_resourceLoader ?? DefaultLoader);
        if (
            _svg is null
            && OperatingSystem.IsWindows()
            && _textMeasurer is null
            && Direct2DSvgRasterizer.TryCreate() is { } rasterizer
        )
            _svg = new SvgRasterizerLease(rasterizer);
        (float width, float height) = ViewSize();
        _page = WebPage.Create(
            new WebPageOptions
            {
                TextMeasurer = _measurer,
                ResourceLoader = _recorder,
                Network = _network,
                Storage = _storage,
                TemporaryFolder = _temporaryFolder,
                Media = new CssMedia
                {
                    ViewportWidth = width,
                    ViewportHeight = height,
                    ColorScheme = Scheme(),
                    PrefersReducedMotion = !MotionSettings.AnimationsEnabled,
                },
                SvgRasterizer = (ISvgRasterizer?)_svg ?? SvgRasterizer.Default,
                FieldEditor = _usesLiveEditor ? _editorRelay : null,
                SelectionColor = SelectionFill(),
                RunsScripts = _runsScripts,
                RunsAnimations = _runsAnimations,
            },
            new ShownPageHost(this, Host)
        );
        _page.SetViewport(width, height, DeviceScale);
        if (_zoom != 1)
            _page.Zoom = _zoom;
        if (_findBar is { Visible: true } bar)
            _page.Find(bar.Input.Text, bar.CaseToggle.Checked);
        _page.NavigationRequested += (_, e) => NavigationRequested?.Invoke(this, e);
        _page.ProgressChanged += (_, e) => ProgressChanged?.Invoke(this, e);
        _page.Completed += (_, _) => _hasCompleted = true;
        _page.FileGiven += result => Offer(result, result.Download!);
        _page.HistoryChanged += (_, e) => HistoryChanged?.Invoke(this, e);
        _page.ContextMenuRequested += (_, e) => ContextMenuRequested?.Invoke(this, e);
        ListenForPrint();
        return _page;
    }

    private void Unload()
    {
        ClosePage();
        Invalidate();
    }

    private void ClosePage()
    {
        _loading = null;
        StopWatching();
        _page?.Dispose();
        _page = null;
        _painter?.Dispose();
        _painter = null;
        (_measurer as IDisposable)?.Dispose();
        _measurer = null;
        _frame = null;
        _pageMeasurer = null;
        _pageLoader = null;
        _pageNetwork = null;
        _pageStorage = null;
        _pageTemporaryFolder = null;
        _isNavigated = _isNavigating = _isDownloading = false;
        _readBefore = null;
        _reportedIssues = 0;
        _reportDue = null;
        _hasCompleted = false;
        SyncTooltip(null);
        SyncHoveredLink(null);
        CurrentCursor = CursorType.Arrow;
        Cursor = CursorType.Arrow;
        // A view that never loaded has no host, which needs a message loop to be made.
        if (_host is not null)
            ScheduleTicks();
    }

    private void SetZoom(double zoom, float anchorX, float anchorY)
    {
        if (!(zoom >= WebZoom.Minimum && zoom <= WebZoom.Maximum))
            throw new ArgumentOutOfRangeException(nameof(zoom), zoom, "The zoom goes from 0.25 to 5.");
        if (zoom == _zoom)
            return;
        _zoom = zoom;
        if (_page is not null)
        {
            _page.SetZoom(zoom, anchorX, anchorY);
            Pump();
        }
        ArrangeEditor();
        Invalidate();
        ZoomChanged?.Invoke(this, EventArgs.Empty);
    }

    private (float Width, float Height) ViewSize()
    {
        Rectangle content = LocalContentBox();
        return (Math.Max(1, content.Width), Math.Max(1, content.Height));
    }

    private float DeviceScale => (OwnerWindow ?? FindOwnerWindow()) is { DpiScale: > 0f } window ? window.DpiScale : 1f;

    private static DisplayColor SelectionFill()
    {
        Color fill = Tokens.TextSelectionFill;
        return new DisplayColor(fill.R / 255f, fill.G / 255f, fill.B / 255f, fill.A / 255f);
    }

    private static CssColorScheme Scheme() => ThemeManager.Theme == AppTheme.Dark ? CssColorScheme.Dark : CssColorScheme.Light;

    /// <inheritdoc/>
    protected override void OnDisposing()
    {
        ClosePage();
        _tooltip?.Dispose();
        _tooltip = null;
        _svg?.Dispose();
        _svg = null;
        _wakeTimer?.Dispose();
        _wakeTimer = null;
        StopFrameTicks();
        base.OnDisposing();
    }
}

/// <summary>Why a <see cref="WebView"/> could not load its page.</summary>
public sealed class WebLoadFailedEventArgs : EventArgs
{
    /// <summary>Creates the event's arguments.</summary>
    /// <param name="path">The page file's path, the base directory of markup, or the address asked for.</param>
    /// <param name="reason">Why it failed, for the user.</param>
    public WebLoadFailedEventArgs(string path, string reason)
    {
        Path = path;
        Reason = reason;
    }

    /// <summary>
    /// Gets the page file's path, the base directory of markup loaded with <see cref="WebView.LoadHtml"/>, or the address asked
    /// for with <see cref="WebView.Navigate"/>.
    /// </summary>
    public string Path { get; }

    /// <summary>Gets why the page could not be loaded, for the user.</summary>
    public string Reason { get; }

    /// <summary>
    /// Gets why a web server gave no page, by which a host chooses what it shows instead; <see cref="NetworkFailure.None"/>
    /// for a local page, and for an answer that says with its <see cref="Status"/> alone that there is none.
    /// </summary>
    public NetworkFailure NetworkFailure { get; init; }

    /// <summary>Gets the server's status code, or 0 without an answer.</summary>
    public int Status { get; init; }

    /// <summary>Gets the web address that answered or failed, after the redirects; null for a local page.</summary>
    public string? Address { get; init; }

    /// <summary>Gets whether it was a file to save that could not be had, so that the view shows its page still.</summary>
    public bool KeepsPage { get; init; }
}

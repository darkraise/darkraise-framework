using System.Text;
using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Values;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;
using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>
/// A page: it loads a local HTML file or markup with its local style sheets, styles and lays it out, and gives the
/// display list to paint. It belongs to the thread that created it (the owner thread): every member must be called
/// there, and parsing, style and layout run there whatever context a caller awaits on; file reads run as the host's
/// background work and come back through <see cref="IWebHost.Post"/>. Classic scripts run when the load completes, their
/// event listeners when input is dispatched, and the timers and animation frames they leave in <see cref="Update"/>.
/// While a script waits in the host's message box, input and a finished load wait too, and an update gives null.
/// </summary>
/// <example>
/// <code>
/// var page = WebPage.Create(new WebPageOptions { TextMeasurer = measurer }, host);
/// WebLoadResult result = await page.LoadAsync("review.html");
/// DisplayList? frame = page.Update();
/// </code>
/// </example>
public sealed partial class WebPage : IDisposable
{
    private readonly WebPageOptions _options;
    private readonly IWebHost _host;
    private readonly int _ownerThread;
    private readonly CancellationTokenSource _lifetime = new();
    private Load? _loading;
    private Load? _current;
    private Load? _closing;
    private DocumentLayout? _layout;
    private DisplayList? _frame;
    private bool _layoutDirty;

    private readonly HtmlParserOptions _parserOptions;

    // The version of the styles the layout was made with.
    private StyleVersions _laidOutStyles;
    private bool _paintDirty;
    private TimeSpan? _layoutStopped;

    // The layout that took too long, forced by a script, is still to be painted.
    private bool _stoppedUnpainted;

    // Only a part of the page was laid out or painted before it stopped updating.
    private bool _isPart;
    private DisplayColor _selectionColor;
    private float _scrollX;
    private float _scrollY;
    private bool _disposed;

    private WebPage(WebPageOptions options, IWebHost host)
    {
        _options = options;
        _host = host;
        _parserOptions = new HtmlParserOptions { BrowserLineBreaks = true, RunsScripts = options.RunsScripts };
        _meter = new PassMeter(host);
        _ownerThread = Environment.CurrentManagedThreadId;
        _viewWidth = options.Media.ViewportWidth;
        _viewHeight = options.Media.ViewportHeight;
        _deviceScale = options.Media.DevicePixelRatio;
        _colorScheme = options.Media.ColorScheme;
        _prefersReducedMotion = options.Media.PrefersReducedMotion;
        _selectionColor = options.SelectionColor;
    }

    // The loaded document and its style engine, for tests and the runtime's later parts.
    internal HtmlDocument? Document => _current?.Document;

    internal StyleEngine? Styles => _current?.Styles;

    internal DocumentLayout? Layout => _layout;

    internal DisplayList? Frame => _frame;

    internal bool HasStopped => _layoutStopped is not null;

    internal int RuntimeIssueCount => _current?.Runtime.Items.Count ?? 0;

    /// <summary>Creates a page owned by the calling thread.</summary>
    /// <param name="options">How the page measures text, reads files and what it is shown in.</param>
    /// <param name="host">The host's clock, posting and background work.</param>
    /// <returns>The page, with nothing loaded.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static WebPage Create(WebPageOptions options, IWebHost host)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(host);
        return new WebPage(options, host);
    }

    /// <summary>
    /// Loads an HTML file and the local style sheets it links and imports. The page shown so far stays until the new
    /// one is loaded; a later load replaces this one, whose task is then cancelled.
    /// </summary>
    /// <param name="path">The file's path.</param>
    /// <param name="cancellationToken">Cancels the load.</param>
    /// <returns>
    /// A task that completes on the owner thread's post queue when the document and its sheets are loaded, or with why
    /// the file could not be opened; cancelled by the token, a later load or <see cref="Dispose"/>.
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is null or empty.</exception>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public Task<WebLoadResult> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        CheckAccess();
        ArgumentException.ThrowIfNullOrEmpty(path);
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Task.FromResult(WebLoadResult.Failed(ResourceFailure.Refused, "The path is not valid."));
        }
        Load load = Begin(Path.GetDirectoryName(fullPath) ?? fullPath, Path.GetFileName(fullPath), cancellationToken);
        IResourceLoader loader = _options.ResourceLoader;
        int maxBytes = _options.Limits.MaxResourceBytes;
        CancellationToken token = load.Token;
        _host.RunBackground(() =>
        {
            ResourceLoadResult? result = Read(loader, fullPath, maxBytes, token);
            _host.Post(() =>
            {
                if (!Continue(load))
                    return;
                if (result is null || !result.IsLoaded)
                {
                    load.Finish(WebLoadResult.Failed(result?.Failure ?? ResourceFailure.Unreadable, result?.Reason ?? ""));
                    if (ReferenceEquals(_loading, load))
                        _loading = null;
                    return;
                }
                Start(
                    load,
                    HtmlDocument.Parse(new MemoryStream(result.Content.ToArray(), writable: false), options: _parserOptions)
                );
            });
        });
        return load.Task;
    }

    /// <summary>Loads markup, with the local style sheets it links and imports relative to a directory.</summary>
    /// <param name="html">The markup.</param>
    /// <param name="baseDirectory">The directory relative references start from.</param>
    /// <returns>A task that completes on the owner thread's post queue when the sheets are loaded.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public Task<WebLoadResult> LoadHtml(string html, string baseDirectory)
    {
        CheckAccess();
        ArgumentNullException.ThrowIfNull(html);
        ArgumentNullException.ThrowIfNull(baseDirectory);
        Load load = Begin(Path.GetFullPath(baseDirectory), null, CancellationToken.None);
        Start(load, HtmlDocument.Parse(html, _parserOptions));
        return load.Task;
    }

    /// <summary>
    /// Restyles, lays out and paints what changed since the last call.
    /// </summary>
    /// <returns>
    /// The new display list, or null when nothing changed, nothing is loaded, a script is running, or the page stopped
    /// updating.
    /// </returns>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public DisplayList? Update()
    {
        CheckAccess();
        if (IsBusy)
            return null;
        RunHeld();
        _sought = null;
        if (_current is not { } page)
            return null;
        if (_layoutStopped is null)
        {
            AdvanceGlides();
            MoveAnimations(page);
            page.Scripting?.Dom.RunDue();
            if (!ReferenceEquals(_current, page))
                return null;
            if (!SettleFocus(page))
                return null;
        }
        else if (!_stoppedUnpainted)
            return null;
        _stoppedUnpainted = false;
        ApplyPendingScroll();
        if (page.Images.Advance())
            _paintDirty = true;
        if (!_paintDirty || _layout is null)
        {
            SyncEditor();
            return null;
        }
        SettleAreas(_layout);
        if (!PaintFrame(page, _layout))
            return null;
        // What the pointer hovers can move what is under it, and so on; a page that never settles waits for the next frame.
        for (int pass = 0; pass < MaxHoverPasses && FollowPointer(page, _frame!) && LayOut(page); pass++)
            if (!PaintFrame(page, _layout))
                return null;
        if (!IsLive(page))
            return null;
        SyncEditor();
        if (page.Styles.Motion is { } motion)
            motion.StartsTransitions = true;
        return _frame;
    }

    private const int MaxHoverPasses = 4;

    private bool PaintFrame(Load page, DocumentLayout layout)
    {
        TimeSpan start = _host.Now;
        bool inTime = true;
        return Bounded(
                page,
                start,
                () =>
                {
                    _paintDirty = false;
                    DisplayList frame = layout.Paint();
                    inTime = frame.Cut != DisplayListCut.Time;
                    if (!inTime)
                    {
                        Stop(page, _host.Now - start);
                        // A whole frame is better than a part of the one after it.
                        if (_frame is not null)
                            return;
                        _isPart = true;
                    }
                    page.Images.Paint(frame.Items, _zoom * _deviceScale);
                    if (_find is { } find)
                    {
                        SearchAgain(find, layout);
                        frame = find.Paint(frame);
                    }
                    _frame = _selection is { } selection ? selection.Paint(frame, _selectionColor) : frame;
                    // As a layout that ended late: this frame is shown, and it is the last one.
                    if (
                        inTime
                        && _layoutStopped is null
                        && _host.Now - start is var spent
                        && spent > _options.Limits.LayoutTimeout
                    )
                        Stop(page, spent);
                }
            ) && (inTime || _isPart);
    }

    /// <summary>
    /// Gets the loaded page's images: where each image of the latest display list stands, and its pixels.
    /// </summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public WebImageStore? Images
    {
        get
        {
            CheckAccess();
            return _current?.Images;
        }
    }

    /// <summary>Scrolls the page by an offset, clamped to its scrollable area; the next <see cref="Update"/> paints it.</summary>
    /// <param name="deltaX">CSS pixels to the right.</param>
    /// <param name="deltaY">CSS pixels down.</param>
    /// <returns>Whether the scroll position changed.</returns>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public bool ScrollBy(float deltaX, float deltaY)
    {
        CheckAccess();
        if (_layout is null || !float.IsFinite(deltaX) || !float.IsFinite(deltaY))
            return false;
        _layout.ScrollTo(null, _scrollX + deltaX, _scrollY + deltaY);
        if (_layout.ScrollX == _scrollX && _layout.ScrollY == _scrollY)
            return false;
        (_scrollX, _scrollY) = (_layout.ScrollX, _layout.ScrollY);
        _paintDirty = true;
        return true;
    }

    /// <summary>The element painted topmost at a point of the last display list, as <c>elementFromPoint</c> finds it.</summary>
    /// <param name="x">The point's x in CSS pixels from the viewport's left.</param>
    /// <param name="y">The point's y in CSS pixels from the viewport's top.</param>
    /// <returns>The element, or null when no box of the page is there.</returns>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public HtmlElement? HitTest(float x, float y)
    {
        CheckAccess();
        return _frame?.HitTest(x, y);
    }

    /// <summary>
    /// Gets what the loaded page could not show as a browser would: unsupported CSS and elements, blocked and missing
    /// files, scripts that did not run and limits reached.
    /// </summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public PageReport Report
    {
        get
        {
            CheckAccess();
            return _current is { } page ? BuildReport(page) : PageReport.Empty;
        }
    }

    /// <summary>
    /// Gets how many issues the loaded page has met, repeated ones included. It is cheap to read: a host that shows
    /// <see cref="Report"/> builds it again when this changed, because scripts, images and later layouts add to it.
    /// </summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public int IssueCount
    {
        get
        {
            CheckAccess();
            return _current is { } page
                ? page.Items.Count
                    + page.Runtime.Total
                    + page.Images.IssueCount
                    + page.Styles.IssueCount
                    + (_layout?.Issues.Count ?? 0)
                    + (_layoutStopped is null ? 0 : 1)
                : 0;
        }
    }

    /// <summary>
    /// Takes the loaded page away, with its scroll position, focus and selection, and cancels a load in progress: the
    /// page then shows nothing until the next load.
    /// </summary>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public void Unload()
    {
        CheckAccess();
        Release();
    }

    /// <summary>
    /// Cancels the page's reads, drops every post that arrives later and releases the document. Called on the owner
    /// thread; a second call does nothing.
    /// </summary>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    public void Dispose()
    {
        if (Environment.CurrentManagedThreadId != _ownerThread)
            throw new InvalidOperationException(OffThread);
        if (_disposed)
            return;
        // The host may tell what its editor holds as it closes it.
        CloseEditor();
        _disposed = true;
        _lifetime.Cancel();
        Release();
    }

    private void Release()
    {
        CloseEditor();
        _loading?.Cancel();
        _loading = null;
        if (_current is { } page)
        {
            _current = null;
            // A script that is running finds the page gone; what it still holds of it is closed once it ends.
            if (IsBusy)
                _closing = page;
            else
                page.Close();
        }
        _layout = null;
        _frame = null;
        _layoutStopped = null;
        _stoppedUnpainted = _isPart = false;
        _scrollX = _scrollY = 0;
        ClearInteraction();
    }

    private const string OffThread = "A web page is used only on the thread that created it.";

    private void CheckAccess()
    {
        if (Environment.CurrentManagedThreadId != _ownerThread)
            throw new InvalidOperationException(OffThread);
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private Load Begin(string baseDirectory, string? fileName, CancellationToken cancellationToken)
    {
        _loading?.Cancel();
        var load = new Load(
            baseDirectory,
            fileName,
            CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, cancellationToken)
        );
        _loading = load;
        return load;
    }

    // A post of a load goes on only while the page lives, the load is the latest and nobody cancelled it.
    private bool Continue(Load load)
    {
        if (
            _disposed
            || !(ReferenceEquals(_loading, load) || ReferenceEquals(_current, load))
            || load.Token.IsCancellationRequested
        )
        {
            load.Cancel();
            return false;
        }
        if (Environment.CurrentManagedThreadId != _ownerThread)
        {
            load.Fail(new InvalidOperationException("The host ran a post off the owner thread."));
            _loading = null;
            return false;
        }
        return true;
    }

    private static ResourceLoadResult? Read(IResourceLoader loader, string location, int maxBytes, CancellationToken token)
    {
        if (token.IsCancellationRequested)
            return null;
        try
        {
            return loader.Load(location, maxBytes, token);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return ResourceLoadResult.Failed(ResourceFailure.Unreadable, e.Message);
        }
    }

    private void Start(Load load, HtmlDocument document)
    {
        load.Document = document;
        load.Styles = new StyleEngine(document, Media, load.LoadSheet, observe: true)
        {
            Meter = _meter,
            IsReadable = load.IsReadable,
        };
        SetMotion(load);
        load.Images = new WebImageStore(
            _options,
            _host,
            load.BaseDirectory,
            load.Styles,
            () => Owns(load),
            layout =>
            {
                if (!ReferenceEquals(_current, load))
                    return;
                if (layout)
                    _layoutDirty = true;
                else
                    _paintDirty = true;
            },
            load.Token
        );
        Scan(load, _options.RunsScripts);
        LoadScripts(load);
        load.Images.ReadHeaders(
            document,
            () =>
            {
                load.HeadersRead = true;
                TryComplete(load);
            }
        );
        LoadSheets(load);
    }

    // Whether a post of the load's images may go on: the page lives, the load is shown or loading, on the owner thread.
    private bool Owns(Load load) =>
        !_disposed
        && (ReferenceEquals(_current, load) || ReferenceEquals(_loading, load))
        && !load.Token.IsCancellationRequested
        && Environment.CurrentManagedThreadId == _ownerThread;

    // A load completes once its sheets are read and its images' headers, and no script of the page before is running.
    private void TryComplete(Load load)
    {
        void Now()
        {
            if (ReferenceEquals(_loading, load))
                Complete(load);
        }
        if (load.SheetsRead && load.HeadersRead && load.ScriptsRead && !HoldLoad(Now))
            Now();
    }

    // Builds the rules; the sheets they missed are read in the background, then the rules are built again, until a
    // build misses nothing (imports nest at most CascadeRuleSet.MaxImportDepth deep).
    private void LoadSheets(Load load)
    {
        _meter.Begin(_host.Now + _options.Limits.LayoutTimeout);
        load.Styles.ReloadSheets();
        _meter.End();
        ReadSheets(load);
        if (load.IsReadingSheets)
            return;
        load.SheetsRead = true;
        TryComplete(load);
    }

    // Reads the sheets the rules were built without. The page shown keeps its rules until all of them are read.
    private void ReadSheets(Load load)
    {
        IResourceLoader loader = _options.ResourceLoader;
        int maxBytes = _options.Limits.MaxResourceBytes;
        foreach (SheetKey key in load.TakeMissing())
        {
            WebReference resolved = load.Resolve(key);
            _host.RunBackground(() =>
            {
                ResourceLoadResult? result = Read(loader, resolved.Location, maxBytes, load.Token);
                _host.Post(() =>
                {
                    if (!Continue(load))
                        return;
                    load.Add(
                        key,
                        result is { IsLoaded: true }
                            ? new SheetResult(
                                new CssLoadedSheet(key.IsSheet ? DecodeText(result.Content.Span) : "", resolved.Location),
                                resolved,
                                null
                            )
                            : new SheetResult(null, resolved, result?.Reason ?? "The file could not be read.")
                    );
                    if (load.IsReadingSheets)
                        return;
                    if (IsLive(load))
                        load.Styles.SheetsRead();
                    else
                        LoadSheets(load);
                });
            });
        }
    }

    private void Complete(Load load)
    {
        _loading = null;
        CloseEditor();
        _current?.Close();
        _current = load;
        _layout = null;
        _frame = null;
        _layoutStopped = null;
        _stoppedUnpainted = _isPart = false;
        _scrollX = _scrollY = 0;
        ResetInteraction(load);
        _layoutDirty = true;
        RunScripts(load);
        load.Finish(WebLoadResult.Loaded);
    }

    // The document's scripts, handler attributes and unsupported elements, found once after parsing.
    private static void Scan(Load load, bool runsScripts)
    {
        if (load.Document.DocumentElement is not { } root)
            return;
        foreach (HtmlElement element in root.DescendantElements().Prepend(root))
        {
            HtmlSourcePosition location = element.SourcePosition;
            foreach (HtmlAttribute attribute in element.Attributes)
                if (attribute.Name.StartsWith("on", StringComparison.OrdinalIgnoreCase) && attribute.Name.Length > 2)
                {
                    if (DomBindings.IsHandler(attribute.Name.ToLowerInvariant()))
                        load.HasHandlers = true;
                    else
                        load.Add(
                            location,
                            PageIssueSeverity.NotShown,
                            PageIssueKind.Script,
                            ReportClassification.HandlerNotRun(attribute.Name)
                        );
                }
            string name = element.LocalName;
            if (name is "a" or "area" && element.GetAttributeValue("href") is { } href && WebReference.ScriptOf(href) is not null)
            {
                if (runsScripts)
                    load.HasHandlers = true;
                else
                    load.Add(location, PageIssueSeverity.NotShown, PageIssueKind.Script, ReportClassification.ScriptNotRun);
            }
            if (element == load.Document.UnclosedScript)
            {
                load.Add(location, PageIssueSeverity.NotShown, PageIssueKind.Script, ReportClassification.UnclosedNotRun);
            }
            else if (name == "script")
            {
                ScanScript(load, element, location, runsScripts);
            }
            else if (
                ReportClassification.UnsupportedElements.Contains(name) && (name != "audio" || element.HasAttribute("controls"))
            )
            {
                load.Add(location, PageIssueSeverity.NotShown, PageIssueKind.Html, ReportClassification.UnsupportedElement(name));
            }
        }
    }

    private PageReport BuildReport(Load page)
    {
        // The latest changes' issues too, unless a script is running, whose time this is not.
        if (page.Styles.IsDirty && !IsBusy && !Bounded(page, _host.Now, page.Styles.Update) && _layout is null)
            LayOutPart(page);
        var log = new ReportLog();
        foreach (string message in ReportClassification.Of(page.Document.LimitsHit))
            log.Add(PageIssueSeverity.NotShown, PageIssueKind.Limit, message, page.FileName);
        // What the document's elements refer to comes first, in document order: links, scripts, elements.
        var located = new List<Located>(page.Items);
        foreach ((HtmlSourcePosition at, PageIssueKind kind, string message) in page.Images.Issues())
            located.Add(new Located(at, PageIssueSeverity.NotShown, kind, message, 1));
        var styles = new List<(CssIssue Issue, PageIssueKind Kind, string Message)>();
        foreach (CssIssue issue in page.Styles.KnownIssues)
        {
            if (issue.Kind == CssIssueKind.SheetNotLoaded && page.FailedSheet(issue.Subject) is { } failed)
            {
                (PageIssueKind kind, string message) = ReportClassification.Unloaded(
                    "stylesheet",
                    issue.Subject,
                    failed.Reference,
                    failed.Reason
                );
                CssIssueLocation at = issue.FirstLocation;
                if (at.Source is null && at.Line > 0)
                {
                    located.Add(
                        new Located(
                            new HtmlSourcePosition(at.Line, at.Column),
                            PageIssueSeverity.NotShown,
                            kind,
                            message,
                            issue.Count
                        )
                    );
                    continue;
                }
                styles.Add((issue, kind, message));
                continue;
            }
            (PageIssueKind cssKind, string cssMessage) = ReportClassification.Of(issue.Kind, issue.Subject);
            styles.Add((issue, cssKind, cssMessage));
        }
        foreach (Located item in located.OrderBy(item => item.At.Line).ThenBy(item => item.At.Column))
            log.Add(item.Severity, item.Kind, item.Message, page.LocationOf(item.At), item.Count);
        // What the scripts ran into, in the order it happened.
        foreach ((PageIssueKind kind, string message, string? location, int count) in page.Runtime.Items)
            log.Add(PageIssueSeverity.NotShown, kind, message, location, count);
        foreach ((CssIssue issue, PageIssueKind kind, string message) in styles)
        {
            PageIssueSeverity severity =
                issue.Kind == CssIssueKind.SheetNotLoaded
                    ? PageIssueSeverity.NotShown
                    : ReportClassification.SeverityOf(issue.Severity);
            log.Add(severity, kind, message, page.LocationOf(issue.FirstLocation), issue.Count);
        }
        foreach (CssFontFace face in page.Styles.KnownRules?.FontFaces ?? [])
            AddFontFace(page, face, log);
        if (_layout is not null)
        {
            foreach (LayoutIssue issue in _layout.Issues)
            {
                (PageIssueKind kind, string message) = ReportClassification.Of(issue.Kind, issue.Subject);
                log.Add(PageIssueSeverity.NotShown, kind, message, page.FileName, issue.Count);
            }
        }
        if (_layoutStopped is { } spent)
            log.Add(
                PageIssueSeverity.NotShown,
                PageIssueKind.Limit,
                $"Layout took {(int)spent.TotalMilliseconds} ms, past the {(int)_options.Limits.LayoutTimeout.TotalMilliseconds} ms limit: "
                    + (_isPart ? "only a part of the page is shown, and it stopped updating." : "the page stopped updating."),
                page.FileName
            );
        return new PageReport(log.Items);
    }

    // A font face's files are not loaded: a network one is blocked, a local one is not supported yet; either way the
    // text falls back to the measurer's fonts.
    private static void AddFontFace(Load page, CssFontFace face, ReportLog log)
    {
        foreach ((string name, CssValue value) in face.Descriptors)
        {
            if (name != "src")
                continue;
            string baseDirectory = page.BaseOf(face.Source);
            string? location = face.Source is null ? page.FileName : page.Shown(face.Source);
            foreach (CssUrl url in Urls(value))
            {
                WebReference resolved = WebReference.Resolve(url.Address, baseDirectory);
                if (resolved.Kind == WebReferenceKind.Data)
                    continue;
                (PageIssueKind kind, string message) = resolved.IsLoadable
                    ? (
                        PageIssueKind.Css,
                        $"Font file {WebReference.Shown(url.Address)} not loaded: font files are not supported yet."
                    )
                    : ReportClassification.Unloaded("font", url.Address, resolved, null);
                log.Add(PageIssueSeverity.NotShown, kind, message, location);
            }
        }
    }

    private static IEnumerable<CssUrl> Urls(CssValue value)
    {
        if (value is CssUrl url)
            yield return url;
        else if (value is CssValueList list)
            foreach (CssValue item in list.Items)
            foreach (CssUrl inner in Urls(item))
                yield return inner;
    }

    // A style sheet's text: UTF-8 unless a byte order mark says UTF-16 (@charset is not read).
    private static string DecodeText(ReadOnlySpan<byte> bytes)
    {
        if (bytes is [0xFE, 0xFF, ..])
            return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        if (bytes is [0xFF, 0xFE, ..])
            return Encoding.Unicode.GetString(bytes[2..]);
        if (bytes is [0xEF, 0xBB, 0xBF, ..])
            bytes = bytes[3..];
        return Encoding.UTF8.GetString(bytes);
    }

    private readonly record struct Located(
        HtmlSourcePosition At,
        PageIssueSeverity Severity,
        PageIssueKind Kind,
        string Message,
        int Count
    );

    // A style sheet, or a file of another kind that a link preloads, of which only whether it can be read is kept.
    private readonly record struct SheetKey(string Href, string? Source, bool IsSheet = true);

    private sealed record SheetResult(CssLoadedSheet? Sheet, WebReference Reference, string? Reason)
    {
        // The last build of the rules that asked for it.
        public int LastBuild { get; set; }
    }

    // One load: its document and styles while its sheets arrive, then the page's current one.
    private sealed class Load(string baseDirectory, string? fileName, CancellationTokenSource cancellation)
    {
        private readonly TaskCompletionSource<WebLoadResult> _completion = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        // More style sheets than a page has, and more text of them.
        private const int MaxSheets = 1024;
        private const long MaxSheetText = 32L * 1024 * 1024;

        // The sheets not read yet: the ones to ask for, in order, and those with the ones being read.
        private readonly List<SheetKey> _missing = [];
        private readonly HashSet<SheetKey> _unread = [];
        private long _sheetText;
        private bool _leavesSheetsOut;
        private int _releasedAt;

        internal string BaseDirectory { get; } = baseDirectory;

        internal string? FileName { get; } = fileName;

        internal string? FilePath { get; } = fileName is null ? null : Path.Combine(baseDirectory, fileName);

        internal CancellationToken Token { get; } = cancellation.Token;

        internal Task<WebLoadResult> Task => _completion.Task;

        internal HtmlDocument Document { get; set; } = null!;

        internal StyleEngine Styles { get; set; } = null!;

        internal WebImageStore Images { get; set; } = null!;

        internal bool SheetsRead { get; set; }

        internal bool HeadersRead { get; set; }

        internal bool ScriptsRead { get; set; }

        // The document's classic scripts, in document order, and once they run, their engine and DOM.
        internal List<PageScript> Scripts { get; } = [];

        internal PageScripting? Scripting { get; set; }

        // The storage of markup loaded without a file.
        internal StorageArea? Storage { get; set; }

        // The elements of the markup that ask for the focus were looked for.
        internal bool IsAutofocused { get; set; }

        // An element has a handler attribute or a javascript: link, so the page needs its engine even without a script element.
        internal bool HasHandlers { get; set; }

        // What the scripts ran into: errors, limits, code that does not run.
        internal RuntimeIssues Runtime { get; } = new();

        internal Dictionary<SheetKey, SheetResult> Sheets { get; } = [];

        internal bool IsReadingSheets => _unread.Count > 0;

        // What the scan found, with each element's position in the document.
        internal List<Located> Items { get; } = [];

        // The style engine asks for a linked (source null) or imported sheet while it builds its rules.
        internal CssLoadedSheet? LoadSheet(string href, string? source) => Ask(new SheetKey(href, source));

        // Whether the file a link preloads can be read, or null while that is not known.
        internal bool? IsReadable(string href)
        {
            CssLoadedSheet? answer = Ask(new SheetKey(href, null, IsSheet: false));
            return ReferenceEquals(answer, CssLoadedSheet.Pending) ? null : answer is { HasText: true };
        }

        private CssLoadedSheet? Ask(SheetKey key)
        {
            string href = key.Href;
            if (Sheets.TryGetValue(key, out SheetResult? known))
            {
                known.LastBuild = Styles.Builds;
                return known.Sheet;
            }
            if (_unread.Contains(key))
                return CssLoadedSheet.Pending;
            if (IsFull(href))
                Release();
            if (IsFull(href))
            {
                if (!_leavesSheetsOut)
                    Runtime.Add(
                        PageIssueKind.Limit,
                        "The page names more style sheets than it can read: the rest are left out.",
                        FileName
                    );
                _leavesSheetsOut = true;
                return CssLoadedSheet.LeftOut;
            }
            _sheetText += href.Length;
            WebReference resolved = Resolve(key);
            if (!resolved.IsLoadable)
            {
                Sheets[key] = new SheetResult(null, resolved, null) { LastBuild = Styles.Builds };
                return null;
            }
            _unread.Add(key);
            _missing.Add(key);
            return CssLoadedSheet.Pending;
        }

        internal void Add(SheetKey key, SheetResult result)
        {
            _unread.Remove(key);
            result.LastBuild = Styles.Builds;
            Sheets[key] = result;
            _sheetText += result.Sheet?.Text.Length ?? 0;
        }

        private bool IsFull(string href) => Sheets.Count + _unread.Count >= MaxSheets || _sheetText + href.Length > MaxSheetText;

        // Gives back the sheets that nothing names any more: neither this build of the rules, which may still come to
        // them, nor the one before asked for them. Once a build, since every sheet past the cap comes here.
        private void Release()
        {
            int build = Styles.Builds;
            if (_releasedAt == build)
                return;
            _releasedAt = build;
            foreach ((SheetKey key, SheetResult result) in Sheets)
                if (result.LastBuild < build - 1)
                {
                    Sheets.Remove(key);
                    _sheetText -= key.Href.Length + (result.Sheet?.Text.Length ?? 0);
                }
        }

        internal WebReference Resolve(SheetKey key) => WebReference.Resolve(key.Href, BaseOf(key.Source));

        internal List<SheetKey> TakeMissing()
        {
            List<SheetKey> missing = [.. _missing];
            _missing.Clear();
            return missing;
        }

        internal SheetResult? FailedSheet(string href) =>
            Sheets.Where(pair => pair.Key.Href == href && pair.Value.Sheet is null).Select(pair => pair.Value).FirstOrDefault();

        // Relative references in a sheet read from a file start from its folder; any other from the page's.
        internal string BaseOf(string? source) =>
            source is not null && Path.IsPathFullyQualified(source)
                ? Path.GetDirectoryName(source) ?? BaseDirectory
                : BaseDirectory;

        internal string? LocationOf(HtmlSourcePosition at) => at.IsKnown ? At(FileName, at.Line, at.Column) : FileName;

        internal void Add(HtmlSourcePosition at, PageIssueSeverity severity, PageIssueKind kind, string message) =>
            Items.Add(new Located(at, severity, kind, message, 1));

        internal string? LocationOf(CssIssueLocation at)
        {
            string? file = at.Source is null ? FileName : Shown(at.Source);
            return at.Line > 0 ? At(file, at.Line, at.Column) : file;
        }

        private static string At(string? file, int line, int column) =>
            file is null ? $"{line}:{column}" : $"{file}:{line}:{column}";

        // A sheet's location as the report shows it: relative to the page's folder when inside it.
        internal string Shown(string source)
        {
            if (!Path.IsPathFullyQualified(source))
                return WebReference.Shown(source);
            string relative = Path.GetRelativePath(BaseDirectory, source);
            return relative.StartsWith("..", StringComparison.Ordinal) ? source : relative;
        }

        // A failed load has nothing left to cancel; a loaded one keeps its token for its image decodes until Close.
        internal void Finish(WebLoadResult result)
        {
            if (_completion.TrySetResult(result) && !result.IsLoaded)
                cancellation.Dispose();
        }

        internal void Fail(Exception exception) => _completion.TrySetException(exception);

        internal void Cancel()
        {
            if (_completion.Task.IsCompleted)
                return;
            if (!cancellation.IsCancellationRequested)
                cancellation.Cancel();
            _completion.TrySetCanceled();
            Images?.Close();
            Styles?.Dispose();
        }

        // The load's image decodes outlive its completion: they stop when it is replaced or the page disposed.
        internal void Close()
        {
            if (!cancellation.IsCancellationRequested)
                cancellation.Cancel();
            cancellation.Dispose();
            Images.Close();
            Styles.Dispose();
        }
    }

    // Items deduplicated by kind and message, in the order first seen, with the first location.
    private sealed class ReportLog
    {
        private readonly Dictionary<(PageIssueKind, string), int> _index = [];
        private readonly List<PageReportItem> _items = [];

        internal IReadOnlyList<PageReportItem> Items => _items;

        internal void Add(PageIssueSeverity severity, PageIssueKind kind, string message, string? location, int count = 1)
        {
            if (_index.TryGetValue((kind, message), out int at))
            {
                _items[at] = _items[at] with { Count = _items[at].Count + count };
                return;
            }
            _index[(kind, message)] = _items.Count;
            _items.Add(new PageReportItem(severity, kind, message, location, count));
        }
    }
}

/// <summary>How a load ended: loaded, or why the page file could not be opened.</summary>
/// <param name="Failure">Why the file was not loaded, or <see cref="ResourceFailure.None"/>.</param>
/// <param name="Reason">A sentence for the viewer, such as "The file does not exist."; null when loaded.</param>
public sealed record WebLoadResult(ResourceFailure Failure, string? Reason)
{
    /// <summary>The result of a load that succeeded.</summary>
    public static WebLoadResult Loaded { get; } = new(ResourceFailure.None, null);

    /// <summary>Gets whether the page was loaded.</summary>
    public bool IsLoaded => Failure == ResourceFailure.None;

    /// <summary>
    /// Gets why a web address was not loaded, which tells a host the error page to show; <see cref="NetworkFailure.None"/>
    /// for a local file. <see cref="Failure"/> is then <see cref="ResourceFailure.Network"/>.
    /// </summary>
    public NetworkFailure NetworkFailure { get; init; }

    /// <summary>Gets the web address that answered or failed, after the redirects; null for a local file and markup.</summary>
    public string? Address { get; init; }

    /// <summary>Gets the server's status code, also of a page that was loaded; 0 without one.</summary>
    public int Status { get; init; }

    /// <summary>
    /// Gets the answer when it is a file to save and no page to show: the page shown before stays, and the host reads the
    /// body and disposes the answer. Then <see cref="Failure"/> is <see cref="ResourceFailure.Download"/>.
    /// </summary>
    public NetworkResponse? Download { get; init; }

    internal static WebLoadResult Failed(ResourceFailure failure, string reason) => new(failure, reason);
}

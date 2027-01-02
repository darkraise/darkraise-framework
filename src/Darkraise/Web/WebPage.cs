using System.Text;
using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Values;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;
using Darkraise.Web.Bindings;
using Darkraise.Web.Fonts;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>
/// A page: it loads a local HTML file or markup with its local style sheets, styles and lays it out, and gives the
/// display list to paint. It belongs to the thread that created it (the owner thread): every member must be called
/// there, and parsing, style and layout run there whatever context a caller awaits on; file reads run as the host's
/// background work and come back through <see cref="IWebHost.Post"/>. Classic scripts run when the load completes, and those
/// of a page of the web, which is shown before its files are there (<see cref="IsComplete"/>), as they come; their event
/// listeners when input is dispatched, and the timers and animation frames they leave in <see cref="Update"/>.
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
    private readonly List<Load> _closing = [];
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

    private WebPage(WebPageOptions options, IWebHost host, PageFrame? place)
    {
        _place = place;
        _options = options;
        _host = host;
        options.Storage?.Add(this);
        Root._ownStorage.Add(this);
        _history = new PageHistory(options.Limits.MaxResourceBytes);
        _parserOptions = new HtmlParserOptions
        {
            BrowserLineBreaks = true,
            RunsScripts = options.RunsScripts,
            AllowsShadowTrees = true,
        };
        _meter = new PassMeter(host);
        _ownerThread = Environment.CurrentManagedThreadId;
        _viewWidth = options.Media.ViewportWidth;
        _viewHeight = options.Media.ViewportHeight;
        _deviceScale = options.Media.DevicePixelRatio;
        _colorScheme = options.Media.ColorScheme;
        _prefersReducedMotion = options.Media.PrefersReducedMotion;
        _selectionColor = options.SelectionColor;
    }

    private bool HasNetwork => _options.Network is not null;

    // The loaded document and its style engine, for tests and the runtime's later parts.
    internal HtmlDocument? Document => _current?.Document;

    internal StyleEngine? Styles => _current?.Styles;

    internal DocumentLayout? Layout => _layout;

    internal DisplayList? Frame => _frame;

    /// <summary>
    /// Gets whether the page stopped updating because its layout took too long or the system has no more memory for it: it shows
    /// what it has, and its scripts run no more. <see cref="Report"/> says so too; a reload tries again.
    /// </summary>
    public bool HasStopped => _layoutStopped is not null;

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
        return new WebPage(options, host, place: null);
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
        return FullPathOf(path) is { } full
            ? LoadFile(full, "", new WebNavigation { Address = path }, cancellationToken)
            : Task.FromResult(InvalidPath);
    }

    private static WebLoadResult InvalidPath => WebLoadResult.Failed(ResourceFailure.Refused, "The path is not valid.");

    private static string? FullPathOf(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private Task<WebLoadResult> LoadFile(
        string path,
        string fragment,
        WebNavigation navigation,
        CancellationToken cancellationToken
    )
    {
        PageIdentity identity = PageIdentity.OfFile(path, fragment, HasNetwork, PlaceOf(AllowsOf(navigation)));
        var document = new HistoryDocument
        {
            FilePath = path,
            Initiator = navigation.Initiator,
            Referrer = navigation.Referrer,
        };
        bool isShown =
            _history.Current is { } shown
            && shown.Document.IsSameSource(document)
            && (fragment.Length == 0 || shown.Hash == identity.Hash);
        if (!MayLeave(navigation))
            return Task.FromCanceled<WebLoadResult>(new CancellationToken(canceled: true));
        Load load = Begin(navigation, document, isShown, path, cancellationToken);
        Identify(load, identity);
        load.Files.Read(
            new WebReference(WebReferenceKind.Local, path, null),
            NetworkDestination.Document,
            static file => file,
            file =>
            {
                if (!Continue(load))
                    return;
                if (file.Reason is { } reason)
                    Fail(load, WebLoadResult.Failed(file.LocalFailure, reason));
                else
                    Start(
                        load,
                        HtmlDocument.Parse(
                            new MemoryStream(file.Content.ToArray(), writable: false),
                            options: ParserOptionsOf(load)
                        )
                    );
            }
        );
        return load.Task;
    }

    private void Fail(Load load, WebLoadResult result)
    {
        if (ReferenceEquals(_loading, load))
            _loading = null;
        ProgressMoved();
        if (!load.IsDownload && IsPlace(result))
        {
            if (!load.GoesTo)
            {
                // From its start: that the user asked for the address where the way was stopped would not be true.
                bool isStopped = result.NetworkFailure == NetworkFailure.RefusedLocalNetwork;
                Locate(load.Entry, load.Identity, isStopped ? load.Asked : result.Address);
            }
            Enter(load, _current);
        }
        load.Finish(result);
        _place?.Owner.FrameLoaded(_place, result);
        TellHistory();
    }

    // Whether the history has an entry for a load that gave no page: not for an answer without content or a file to save.
    private static bool IsPlace(WebLoadResult result) =>
        result.Failure != ResourceFailure.Download
        && (result.NetworkFailure != NetworkFailure.None || result.Status is 0 or < 200 or >= 300);

    private static void Locate(HistoryEntry entry, PageIdentity? identity, string? address)
    {
        if (identity is null && WebAddress.Parse(address ?? "", null) is { } failed)
            identity = PageIdentity.OfAnswer(failed, isLocalNetwork: false, null);
        if (identity is not null)
            (entry.Location, entry.Search, entry.Hash) = (identity.Location, identity.Search, identity.Hash);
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
        return LoadMarkup(html, Path.GetFullPath(baseDirectory), new WebNavigation { Address = "about:blank" }, default);
    }

    private Task<WebLoadResult> LoadMarkup(string html, string folder, WebNavigation navigation, CancellationToken token)
    {
        var document = new HistoryDocument { Markup = (html, folder) };
        bool isShown = _history.Current is { } shown && shown.Document.IsSameSource(document);
        if (!MayLeave(navigation))
            return Task.FromCanceled<WebLoadResult>(new CancellationToken(canceled: true));
        Load load = Begin(navigation, document, isShown, navigation.Address, token);
        Identify(load, PageIdentity.OfMarkup(folder, HasNetwork, PlaceOf(load.Allows)));
        ParseAndStart(load, options => HtmlDocument.Parse(html, options));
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
        if (IsTreeBusy)
            return null;
        CloseGone();
        RunHeld();
        ShowLate();
        DisplayList? frame = WithFrames(MakeFrame());
        if (!_disposed && _current is { HasEnded: false } page)
            TryEnd(page);
        return frame;
    }

    private DisplayList? MakeFrame()
    {
        if (_progressDue <= _host.Now)
            TellProgress();
        TellHistory();
        RunRefresh();
        _sought = null;
        HoldLists();
        if (_current is not { } page)
            return null;
        if (_layoutStopped is null)
        {
            TakeBack(page);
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
        ContinueRestoring(page);
        page.Fonts.LoadAsked();
        if (page.Images.Advance() || page.Fonts.Tick())
            _paintDirty = true;
        if (_paintDirty && _layout is { } shown)
            page.Images.WakeLazy(shown, (float)Media.ViewportWidth, (float)Media.ViewportHeight);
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

    // For a picture of more of the page than the window shows.
    internal bool PaintsWhole { get; set; }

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
                    DisplayList frame = PaintList(page, layout, PaintsWhole);
                    _whole = null;
                    HoldLists();
                    page.HoldDisplay(frame.HeldBytes);
                    if (frame.Cut == DisplayListCut.Size)
                        NoteCut(page, isCut: true);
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
                    if (
                        _selection is { } texts
                        && page.Scripting is { Dom: { HasHighlights: true } dom }
                        && page.Styles.HasHighlightRules
                    )
                        frame = new HighlightPainter(page.Document, page.Styles, texts, layout.Context).Paint(
                            frame,
                            dom.Highlights(page.Styles.Meter)
                        );
                    if (_find is { } find)
                    {
                        SearchAgain(find, layout, _host.Now + _options.Limits.LayoutTimeout);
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
        return _current is { } page && _frame is { } frame ? FrameAt(page, frame, x, y)?.HitTest(x, y) : null;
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
                    + page.Frames.Sum(frame => frame.Page.IssueCount)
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
        if (_current is { } page)
            TellLeaving(page);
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
        if (_current is { } page)
            TellLeaving(page);
        // The host may tell what its editor holds as it closes it.
        CloseEditor();
        _disposed = true;
        _options.Storage?.Remove(this);
        Root._ownStorage.Remove(this);
        _lifetime.Cancel();
        Release();
    }

    private void Release()
    {
        _refresh = null;
        _restoring = null;
        CloseEditor();
        CancelLoading();
        if (_current is { } page)
        {
            EndFrames(page);
            if (!_disposed)
            {
                LeaveEntry(page);
                KeepFields(page);
            }
            _current = null;
            if (!_disposed)
                ProgressMoved();
            // A script that is running finds the page gone; what it still holds of it is closed once it ends.
            if (IsBusy)
                _closing.Add(page);
            else
                page.Close();
        }
        _layout = null;
        _frame = null;
        _layoutStopped = null;
        _stoppedUnpainted = _isPart = false;
        _fragmentAt = null;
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

    // The document is that of a new entry of the history, which takes the place of the one shown when it is that one again.
    private Load Begin(
        WebNavigation navigation,
        HistoryDocument document,
        bool isShown,
        string address,
        CancellationToken cancellationToken,
        bool isBlank = false
    )
    {
        _loading?.Cancel();
        if (navigation.Act is null && _place is null)
            Act = new UserAct();
        HistoryEntry? known = EntryOf(navigation);
        var load = new Load(CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token), cancellationToken)
        {
            Entry = known ?? new HistoryEntry(document),
            GoesTo = known is not null,
            ReplacesEntry = isShown || navigation.ReplacesEntry,
            IsDownload = navigation.DownloadName is not null,
            IsAskedByPage = navigation.Initiator is not null,
            IsUsers = navigation.IsUsers || navigation.Initiator is null,
            Act = navigation.Act,
            BegunAt = _host.Now,
            Asked = address,
            IsBlank = isBlank,
            Memory = _place?.Memory ?? new PageMemory(_options.Limits.MemoryBudget, () => _host.Now),
            Disk = _place?.Disk ?? new PageDisk(_options.TemporaryFolder, _options.Limits.DiskBudget),
            IsFrame = _place is not null,
            TakeLess = TakeLess,
        };
        load.Allows = load.Entry.Document.Allows = AllowsOf(navigation);
        _loading = load;
        SetProgress(load, new WebLoadProgress(WebLoadStage.Waiting, address, 0, null, 0, 0));
        return load;
    }

    private void Identify(Load load, PageIdentity identity)
    {
        load.Identity = identity;
        load.Files = new PageFiles(
            _options,
            _host,
            identity,
            load.Memory,
            load.Disk,
            load.IsFrame,
            (asked, read) => FilesCounted(load, asked, read),
            load.Token
        );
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
            if (ReferenceEquals(_loading, load))
                CancelLoading();
            load.Cancel();
            return false;
        }
        if (Environment.CurrentManagedThreadId != _ownerThread)
        {
            load.Fail(new InvalidOperationException("The host ran a post off the owner thread."));
            _loading = null;
            ProgressMoved();
            return false;
        }
        return true;
    }

    private void Start(Load load, HtmlDocument document)
    {
        load.Document = load.Identity.Document = document;
        GuardLoad(load);
        load.IsEarly = AppearsEarly(load);
        if (load.IsEarly)
            load.ShowBy = _host.Now + _options.Limits.SheetTimeout;
        SetProgress(
            load,
            load.Progress with
            {
                Stage = WebLoadStage.LoadingFiles,
                Address = load.Identity.IsWeb ? load.Identity.Address + load.Identity.Hash : load.Progress.Address,
            }
        );
        SetReferrerPolicy(load);
        load.Styles = new StyleEngine(document, Media, load.LoadSheet, observe: true)
        {
            Meter = _meter,
            LoadLink = load.LoadLink,
            StyleRules = load.Identity.Guard,
            IsReadable = load.IsReadable,
            ModuleNamed = (link, href) => PreloadModule(load, link, href),
            DocumentBase = () => load.Identity.BaseSource,
            SourceShown = _options.Network is null ? null : image => ImageCandidates.SidesOf(image, Media),
        };
        SetMotion(load);
        load.Fonts = new PageFonts(
            _options,
            _host,
            load.Identity,
            load.Files,
            load.Memory,
            load.IsFrame,
            _meter,
            () => load.Styles.KnownRules?.FontFaces ?? [],
            () => FontsMoved(load)
        );
        load.Images = new WebImageStore(
            _options,
            load.Fonts.Measurer,
            _host,
            load.Identity,
            load.Files,
            load.Memory,
            load.Styles,
            () => Owns(load),
            layout =>
            {
                if (!ReferenceEquals(_current, load))
                    return;
                if (layout)
                    ImagesMoved();
                else
                    _paintDirty = true;
            },
            load.Token
        );
        load.Memory.Join(load);
        Scan(load, RunsScriptsOf(load));
        LoadScripts(load);
        load.Images.ReadHeaders(document, () => ImagesRead(load));
        LoadSheets(load);
    }

    private static void GuardLoad(Load load)
    {
        if (load.Identity.Guard is not { } guard)
            return;
        guard.PlaceOf = load.PlaceIn;
        guard.ReachHere = () =>
        {
            load.Scripting?.ReachHere();
            return load.Scripting is not null;
        };
        guard.NonceSetOf = element => load.Scripting?.Dom.NonceSetOf(element);
        guard.Report = (kind, message, element) =>
            load.Runtime.Add(
                kind,
                RuntimeIssues.Cut(message),
                element is null ? load.FileName : load.LocationOf(element.SourcePosition)
            );
    }

    // Whether a post of the load's images may go on: the page lives, the load is shown or loading, on the owner thread.
    private bool Owns(Load load) =>
        !_disposed
        && (ReferenceEquals(_current, load) || ReferenceEquals(_loading, load))
        && !load.Token.IsCancellationRequested
        && Environment.CurrentManagedThreadId == _ownerThread;

    // The page of a load is shown once its sheets are read and, unless it appears early, its scripts and its images' headers,
    // and no script of the page before is running.
    private void TryComplete(Load load)
    {
        void Now()
        {
            if (ReferenceEquals(_loading, load))
                Complete(load);
        }
        if (
            ReferenceEquals(_loading, load)
            && load.SheetsRead
            && (load.IsEarly || load is { HeadersRead: true, ScriptsRead: true })
            && !HoldLoad(Now)
        )
            Now();
    }

    // Builds the rules; the sheets they missed are read in the background, then the rules are built again, until a
    // build misses nothing (imports nest at most CascadeRuleSet.MaxImportDepth deep).
    private void LoadSheets(Load load)
    {
        load.HasNewSheets = false;
        _meter.Begin(_host.Now + _options.Limits.LayoutTimeout);
        load.Styles.ReloadSheets();
        _meter.End();
        ReadSheets(load);
        if (load.IsEarly ? load.IsReadingHeadSheets : load.IsReadingSheets)
            return;
        load.SheetsRead = true;
        TryComplete(load);
    }

    // Reads the sheets the rules were built without. A page that waited for its files keeps its rules, once shown, until all
    // of them are read; one that appears early takes each as it comes.
    private void ReadSheets(Load load)
    {
        foreach ((SheetKey key, LoadGate? gate) in load.TakeMissing())
        {
            WebReference resolved = load.Resolve(key);
            PageIdentity identity = load.Identity;
            bool isQuirky = load.Document.IsQuirksMode;
            Encoding encoding = load.Document.Encoding;
            CorsFetch? cors = key.Credentials is { } credentials
                ? new CorsFetch(credentials, identity.ReferrerTo(resolved.Location, key.Policy))
                : null;
            load.Files.Read(
                resolved,
                key.Destination,
                file =>
                {
                    bool isSheet = key.Destination == NetworkDestination.Style;
                    string? reason = isSheet ? file.RefusalAsSheet(identity, isQuirky) : file.Reason ?? file.StatusRefusal;
                    reason ??= file.RefusalByIntegrity(key.Integrity);
                    CssLoadedSheet? sheet = reason is null
                        ? new CssLoadedSheet(isSheet ? file.Text(encoding) : "", file.Location) { IsReadable = !file.IsOpaque }
                        : null;
                    return new SheetResult(sheet, resolved, reason, file.Failure) { Policy = file.ReferrerPolicy };
                },
                result =>
                {
                    if (!Continue(load))
                        return;
                    if (result is { Sheet: { } read, Policy: not ReferrerPolicy.Default })
                        identity.SheetPolicies[read.Location] = result.Policy;
                    load.Add(key, result);
                    if (load.IsEarly)
                        SheetArrived(load);
                    if (load.IsEarly || load.IsReadingSheets)
                        return;
                    if (IsLive(load))
                        load.Styles.SheetsRead();
                    else
                        LoadSheets(load);
                },
                key.Policy,
                key.IsImported ? key.Source : null,
                cors: cors,
                gate: gate
            );
        }
    }

    private void Complete(Load load)
    {
        if (!load.Detach())
        {
            CancelLoading();
            return;
        }
        if (_current is { } leaving)
            TellLeaving(leaving);
        _loading = null;
        if (!load.IsEarly)
            load.Files.Loaded();
        load.HasEnded = !load.IsEarly;
        CloseEditor();
        Load? before = _current;
        if (before is not null)
        {
            EndFrames(before);
            LeaveEntry(before);
            KeepFields(before);
            before.Close();
        }
        bool isBack = load.GoesTo && load.Entry.Document.IsOf(load.Identity);
        if (load.GoesTo && !isBack)
            GiveOwnEntry(load);
        HistoryEntry entry = load.Entry;
        entry.Document.Origin = load.Identity.Origin;
        // The place in it that a script or a fragment made.
        if (isBack && !load.Identity.IsWeb)
        {
            load.Identity.MoveTo(entry.Location, entry.Search);
            load.Identity.Hash = entry.Hash;
        }
        else
            Locate(entry, load.Identity, null);
        _current = load;
        ProgressMoved();
        Enter(load, before);
        _restoring = null;
        _refresh = null;
        _layout = null;
        _frame = null;
        _layoutStopped = null;
        _stoppedUnpainted = _isPart = false;
        _imagesDue = null;
        _lastLayout = default;
        _owesFrame = false;
        _movesContent = false;
        _fragmentAt = null;
        _scrollX = _scrollY = 0;
        _place?.Owner.PlaceOnce(_place);
        ResetInteraction(load);
        if (isBack)
            RestoreFields(load);
        _layoutDirty = true;
        if (load.IsImage)
            NameImage(load);
        if (load.IsEarly)
            TakeSheets(load);
        else
            SetRefresh(load);
        bool isRestored = isBack && entry.RestoresScroll;
        if (isRestored)
        {
            SetTarget(load);
            RestoreScroll(entry);
        }
        bool isThere = isRestored || ShowFirstFragment(load);
        AttachFrames(load);
        RunScripts(load);
        if (!isThere && IsLive(load))
            ShowFirstFragment(load);
        load.Finish(load.Result);
        _place?.Owner.FrameLoaded(_place, load.Result);
        if (load.HasEnded)
            TellCompleted(load);
        TryEnd(load);
        TellHistory();
    }

    // The document's scripts, handler attributes and unsupported elements, found once after parsing.
    private void Scan(Load load, bool runsScripts)
    {
        if (load.Document.DocumentElement is not { } root)
            return;
        foreach (HtmlElement element in FlatTree.ComposedDescendants(root).OfType<HtmlElement>())
        {
            HtmlSourcePosition location = element.SourcePosition;
            if (load.IsEarly)
                load.Place(element);
            if (element.LocalName == "meta" && load.Identity.Guard is { } guard && CodePolicy.IsPolicy(element))
            {
                guard.Meet(element, load.Places);
                load.Identity.BaseChanged();
            }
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
                ReportClassification.UnsupportedElements.Contains(name)
                && (name != "audio" || element.HasAttribute("controls"))
                && !(HasNetwork && IsFrame(element))
                && (name != "object" || ReplacedLayout.KindOf(element, scripting: true) == ReplacedKind.Embedded)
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
                    failed.Reason,
                    failed.Failure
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
        foreach ((PageIssueKind kind, string message, string? source) in page.Fonts.Issues)
            log.Add(PageIssueSeverity.NotShown, kind, message, source is null ? page.FileName : page.Shown(source));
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
                (
                    _isShortOfMemory
                        ? "The system has no more memory for the layout: "
                        : $"Layout took {(int)spent.TotalMilliseconds} ms, past the {(int)_options.Limits.LayoutTimeout.TotalMilliseconds} ms limit: "
                ) + (_isPart ? "only a part of the page is shown, and it stopped updating." : "the page stopped updating."),
                page.FileName
            );
        foreach (PageFrame frame in page.Frames)
            if (frame.Page.Address is { } address)
                foreach (PageReportItem item in frame.Page.Report.Items)
                    log.Add(
                        item.Severity,
                        item.Kind,
                        $"In the frame {WebReference.Shown(address)}: {item.Message}",
                        item.Location,
                        item.Count
                    );
        return new PageReport(log.Items);
    }

    private readonly record struct Located(
        HtmlSourcePosition At,
        PageIssueSeverity Severity,
        PageIssueKind Kind,
        string Message,
        int Count
    );

    // A style sheet, or a file of another kind that a link preloads, of which only whether it can be read is kept. The source
    // is what its address starts from: the sheet that imports it, or for a link where the document was.
    private readonly record struct SheetKey(
        string Href,
        string? Source,
        bool IsImported,
        NetworkDestination Destination = NetworkDestination.Style,
        ReferrerPolicy? Policy = null
    )
    {
        // Whose cookies go along when its server has to let the page read it.
        public NetworkCredentials? Credentials { get; private init; }

        public string? Integrity { get; private init; }

        // What the page's policies hold a link's file to; that of an import is known once it is asked for.
        public LoadGate? Gate { get; private init; }

        public static SheetKey Of(HtmlElement link, string href, string? from, NetworkDestination destination, LoadGate? gate) =>
            new(href, from, IsImported: false, destination, ReferrerPolicies.OfElement(link))
            {
                Credentials = link.HasAttribute("crossorigin") ? CredentialsOf(link) : null,
                Integrity = link.GetAttributeValue("integrity"),
                Gate = gate,
            };
    }

    private sealed record SheetResult(
        CssLoadedSheet? Sheet,
        WebReference Reference,
        string? Reason,
        NetworkFailure Failure = NetworkFailure.None
    )
    {
        // The last build of the rules that asked for it.
        public int LastBuild { get; set; }

        public ReferrerPolicy Policy { get; init; }
    }

    // One load: its document and styles while its sheets arrive, then the page's current one.
    private sealed partial class Load(CancellationTokenSource cancellation, CancellationToken callers) : IPageMemoryHolder
    {
        private readonly CancellationTokenRegistration _callers = callers.UnsafeRegister(
            static source => ((CancellationTokenSource)source!).Cancel(),
            cancellation
        );

        private readonly TaskCompletionSource<WebLoadResult> _completion = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        // More style sheets than a page has, and more text of them.
        private const int MaxSheets = 1024;
        private const long MaxSheetText = 32L * 1024 * 1024;

        // The sheets not read yet: the ones to ask for, in order, and those with the ones being read.
        private readonly List<(SheetKey Key, LoadGate? Gate)> _missing = [];
        private readonly Dictionary<SheetKey, SheetPlace> _unread = [];
        private long _sheetText;
        private bool _leavesSheetsOut;
        private int _releasedAt;

        // The address that the load began with.
        internal string Asked { get; init; } = "";

        // Where the document is from, known once it is there, and what its files are read through.
        internal PageIdentity Identity { get; set; } = null!;

        internal PageFiles Files { get; set; } = null!;

        // The entry of the history that the page shows; until it has loaded the one it will have.
        internal required HistoryEntry Entry { get; set; }

        // Whether that is one the history had already, and whether a new one takes the place of the one shown.
        internal bool GoesTo { get; init; }

        internal bool ReplacesEntry { get; init; }

        // A link asked for a file to save.
        internal bool IsDownload { get; init; }

        // A page led here, and not the user in the host's own window alone; and whether the user began the load, when.
        internal bool IsAskedByPage { get; init; }

        internal bool IsUsers { get; init; }

        // The user's act that the page led there after; null when the host asked for the load.
        internal UserAct? Act { get; init; }

        internal TimeSpan BegunAt { get; init; }

        // The user has clicked or pressed a key on the page.
        internal bool WasActivated { get; set; }

        internal string? FileName => Identity.Name;

        // What the server answered with; the defaults for a local page.
        internal WebLoadResult Result { get; set; } = WebLoadResult.Loaded;

        // The document's type, and whether it shows an image that is the whole page.
        internal string ContentType { get; set; } = "text/html";

        internal bool IsImage { get; set; }

        // The empty document of a frame that the page around it reaches into.
        internal bool IsBlank { get; init; }

        // The server forbids to keep anything of the page.
        internal bool IsUnkept { get; set; }

        // The Refresh header of the server's answer.
        internal string? Refresh { get; set; }

        internal CancellationToken Token { get; } = cancellation.Token;

        internal Task<WebLoadResult> Task => _completion.Task;

        internal HtmlDocument Document { get; set; } = null!;

        internal StyleEngine Styles { get; set; } = null!;

        internal WebImageStore Images { get; set; } = null!;

        internal PageFonts Fonts { get; set; } = null!;

        internal bool SheetsRead { get; set; }

        internal bool HeadersRead { get; set; }

        internal bool ScriptsRead { get; set; }

        // The document's scripts, in document order, until they are given to their engine and DOM.
        internal List<PageScript> Scripts { get; } = [];

        internal PageScripting? Scripting { get; set; }

        // The storage of markup loaded without a file.
        internal WebStorage? Storage { get; set; }

        // Which part of the host's storage is this page's, once it was asked for.
        internal WebStorageKey? StorageKey { get; set; }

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

        // The style engine asks for a linked or an imported sheet while it builds its rules.
        internal CssLoadedSheet? LoadSheet(string href, string? source) =>
            Ask(new SheetKey(href, source, IsImported: true), () => PlaceOfImport(href, source));

        internal CssLoadedSheet? LoadLink(HtmlElement link, string href, string? from) =>
            Ask(
                SheetKey.Of(
                    link,
                    href,
                    from,
                    NetworkDestination.Style,
                    Identity.Guard?.LinkGateOf(link, href, PolicyDirective.StyleElement)
                ),
                () => PlaceOf(link)
            );

        // Whether the file a link preloads can be read, or null while that is not known.
        internal bool? IsReadable(HtmlElement link, string href, string? from, string kind)
        {
            // A font is asked for when shown text needs it.
            if (kind == "font" && Identity.Resolve(href, from).Kind == WebReferenceKind.Web)
                return true;
            (NetworkDestination destination, PolicyDirective directive) = kind switch
            {
                "script" => (NetworkDestination.Script, PolicyDirective.ScriptElement),
                "image" => (NetworkDestination.Image, PolicyDirective.Image),
                "track" => (NetworkDestination.Other, PolicyDirective.Media),
                _ => (NetworkDestination.Other, PolicyDirective.Connect),
            };
            string what = kind is "script" or "image" ? kind : "file";
            LoadGate? gate = TellRefused(link, what, href, Identity.Resolve(href, from), directive);
            CssLoadedSheet? answer = Ask(SheetKey.Of(link, href, from, destination, gate), static () => SheetPlace.None);
            return ReferenceEquals(answer, CssLoadedSheet.Pending) ? null : answer is { HasText: true };
        }

        // Nobody else tells of a file that a link asks for ahead. In the words of the element that uses it, it is told once.
        internal LoadGate? TellRefused(HtmlElement link, string what, string href, WebReference file, PolicyDirective directive)
        {
            if (Identity.Guard is not { } guard)
                return null;
            LoadGate gate = guard.LinkGateOf(link, href, directive);
            if (file.IsLoadable && gate.RefusalOf(file) is { } refusal)
            {
                (PageIssueKind kind, string message) = ReportClassification.Unloaded(what, href, file, refusal);
                guard.Tell(kind, message, link);
            }
            return gate;
        }

        // The place is looked for only where the page still waits for sheets.
        private CssLoadedSheet? Ask(SheetKey key, Func<SheetPlace> place)
        {
            string href = key.Href;
            if (Sheets.TryGetValue(key, out SheetResult? known))
            {
                known.LastBuild = Styles.Builds;
                if (IsEarly && known.Sheet is { } sheet)
                    CanImport(sheet.Location, place());
                return known.Sheet;
            }
            if (_unread.TryGetValue(key, out SheetPlace asked))
            {
                _unread[key] = IsEarly ? asked.Before(place()) : asked;
                return CssLoadedSheet.Pending;
            }
            if (IsFull(href))
                Release();
            if (IsFull(href) || !Memory.HasRoom(href.Length * (long)sizeof(char), IsFrame))
                return LeaveSheetOut();
            HoldSheets(href.Length);
            WebReference resolved = Resolve(key);
            if (!resolved.IsLoadable)
            {
                Sheets[key] = new SheetResult(null, resolved, null) { LastBuild = Styles.Builds };
                return null;
            }
            SheetPlace stands = IsEarly ? place() : SheetPlace.None;
            _unread.Add(key, stands);
            _missing.Add((key, key.Gate ?? Identity.Guard?.GateAt(PolicyDirective.StyleElement, stands.Order)));
            return CssLoadedSheet.Pending;
        }

        private CssLoadedSheet LeaveSheetOut()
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

        internal void Add(SheetKey key, SheetResult result)
        {
            long length = result.Sheet?.Text.Length ?? 0;
            if (_sheetText + length > MaxSheetText || !Memory.HasRoom(length * sizeof(char), IsFrame))
                result = result with { Sheet = LeaveSheetOut() };
            if (_unread.Remove(key, out SheetPlace place) && IsEarly && result.Sheet is { } sheet)
                CanImport(sheet.Location, place);
            result.LastBuild = Styles.Builds;
            Sheets[key] = result;
            HoldSheets(result.Sheet?.Text.Length ?? 0);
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
                    HoldSheets(-key.Href.Length - (result.Sheet?.Text.Length ?? 0));
                }
        }

        internal WebReference Resolve(SheetKey key) => Identity.Resolve(key.Href, key.Source);

        internal List<(SheetKey Key, LoadGate? Gate)> TakeMissing()
        {
            List<(SheetKey Key, LoadGate? Gate)> missing = [.. _missing];
            _missing.Clear();
            return missing;
        }

        internal SheetResult? FailedSheet(string href) =>
            Sheets.Where(pair => pair.Key.Href == href && pair.Value.Sheet is null).Select(pair => pair.Value).FirstOrDefault();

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

        internal string Shown(string source) => Identity.Shown(source);

        // The page is there: its caller's token ends it no more, only Close does. False when it did so before.
        internal bool Detach()
        {
            _callers.Dispose();
            return !cancellation.IsCancellationRequested;
        }

        // A failed load has nothing left to cancel; a loaded one keeps its token for its image decodes until Close.
        internal void Finish(WebLoadResult result)
        {
            _callers.Dispose();
            if (!_completion.TrySetResult(result) || result.IsLoaded)
                return;
            cancellation.Dispose();
            Files?.Close();
            LeaveMemory();
        }

        internal void Fail(Exception exception) => _completion.TrySetException(exception);

        internal void Cancel()
        {
            if (_completion.Task.IsCompleted)
                return;
            _callers.Dispose();
            if (!cancellation.IsCancellationRequested)
                cancellation.Cancel();
            _completion.TrySetCanceled();
            GivePart();
            Files?.Close();
            Images?.Close();
            Fonts?.Close();
            LeaveMemory();
            Styles?.Dispose();
        }

        // The load's image decodes outlive its completion: they stop when it is replaced or the page disposed.
        internal void Close()
        {
            if (!cancellation.IsCancellationRequested)
                cancellation.Cancel();
            cancellation.Dispose();
            GivePart();
            Files.Close();
            Images.Close();
            Fonts.Close();
            Scripting?.End();
            LeaveMemory();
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
    /// body and disposes the answer. Then <see cref="Failure"/> is <see cref="ResourceFailure.Download"/>. It is that without
    /// an answer when the page led there itself and had a file to save already since the user last clicked, pressed a key or
    /// gave an address: the page shown stays then too, and its report says so.
    /// </summary>
    public NetworkResponse? Download { get; init; }

    /// <summary>
    /// Gets whether the user led to <see cref="Download"/>, by a click, a key press or an address, and not a script or a
    /// refresh alone.
    /// </summary>
    public bool IsDownloadOfUser { get; init; }

    /// <summary>
    /// Gets the name to put into the save dialog for <see cref="Download"/>, from the server, the link or the address and made
    /// safe as <see cref="WebFileDownload.SuggestedName"/> is; null without a file to save.
    /// </summary>
    public string? DownloadName { get; init; }

    internal static WebLoadResult Failed(ResourceFailure failure, string reason) => new(failure, reason);
}

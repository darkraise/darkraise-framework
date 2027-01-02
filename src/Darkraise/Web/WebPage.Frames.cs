using System.Diagnostics.CodeAnalysis;
using System.Net;
using Darkraise.Layout;
using Darkraise.Scripting;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

// Frames: an iframe shows a page of its own, a WebPage that lives as long as its element is in the document. What it may do
// to the page around it, to the window and to the user is decided in WebPage.FrameRights.cs; how it is painted and given
// input stands in WebPage.FrameView.cs. A page without a network shows none.
public sealed partial class WebPage
{
    private const int MaxFrameDepth = 3;
    private const int MaxFrames = 30;

    // How much of what a page may have each frame has; the scripts of all of them hold no more together than one page's.
    private const int FrameShare = 16;

    // Where this page stands; null for the page of the window.
    private readonly PageFrame? _place;

    private readonly List<WebPage> _goneFrames = [];

    // Of the page of the window, for all its frames.
    private readonly FrameDocuments _frameDocuments = new();
    private readonly OutlivingRequests _outliving = new();

    /// <summary>
    /// Raised for a file that an address in a frame gave after the user's click there: <see cref="WebLoadResult.Download"/> holds it,
    /// and the listener saves or disposes it. Without a listener it is not read.
    /// </summary>
    public event Action<WebLoadResult>? FileGiven;

    /// <summary>Gets the page around this one's frame; null for the page of the window.</summary>
    internal WebPage? Parent => _place?.Owner;

    /// <summary>Gets the page of the window.</summary>
    internal WebPage Root => _place is { } place ? place.Owner.Root : this;

    private bool IsSecure => _current is not { } page || page.Identity.IsSecure && Parent?.IsSecure != false;

    /// <summary>Gets whether the frame was taken out of its page.</summary>
    internal bool IsGone => _disposed || _place is { IsGone: true };

    /// <summary>Gets the pages of the frames, in the order they came.</summary>
    internal IReadOnlyList<WebPage> FramePages => _current is { } page ? [.. page.Frames.Select(frame => frame.Page)] : [];

    /// <summary>Gets the name that links lead to it by.</summary>
    internal string WindowName => _place?.Name ?? "";

    private int Depth => _place is { } place ? place.Owner.Depth + 1 : 0;

    private int CountFrames() => _current?.Frames.Sum(frame => 1 + frame.Page.CountFrames()) ?? 0;

    // One iframe element with its page. A page that could not be shown leaves a sentence in its place.
    private sealed class PageFrame(WebPage owner, HtmlElement element, PageMemory memory, PageDisk disk)
    {
        public WebPage Owner { get; } = owner;

        public HtmlElement Element { get; } = element;

        // Of the document that it stands in, and of the window's.
        public PageMemory Memory { get; } = memory;

        public PageDisk Disk { get; } = disk;

        public WebPage Page { get; set; } = null!;

        public WebPage? Notice { get; set; }

        public WebPage Shown => Notice ?? Page;

        public string Name { get; set; } = element.GetAttributeValue("name") ?? "";

        public bool IsGone { get; set; }

        // It waits until it is near the view.
        public bool IsWaiting { get; set; }

        // The result of its load is not there, and then its files are not.
        public bool IsAwaited { get; set; }

        public bool IsLoading { get; set; }

        public DisplayListPart View { get; } = new();

        // It had its size before.
        public bool IsPlaced { get; set; }

        // What it shows is opened with the next update: its markup's scripts do not run inside of those of this page.
        public bool IsDue { get; set; }

        // The element has not heard of the end of the load yet.
        public bool OwesLoad { get; set; }

        // The page around it led it where it is, or nobody yet: a blank document there is that page's own.
        public bool IsOwn { get; set; } = true;

        // What the element's sandbox left it when it was led there last.
        public SandboxAllows Allows { get; set; } = SandboxAllows.All;

        // It was led somewhere, and no longer shows what it began with.
        public bool HasShown { get; set; }

        // What it has taken of the time.
        public TimeSpan Used { get; set; }
    }

    private WebPageOptions OptionsOf(PageFrame frame)
    {
        WebLimits limits = _options.Limits;
        ScriptLimits scripts = limits.Scripts;
        WebPage root = Root;
        root._frameHeap ??= new ScriptMemoryShare(root._options.Limits.Scripts.MaxLiveBytes);
        return new WebPageOptions
        {
            TextMeasurer = _options.TextMeasurer,
            LineBreaker = _options.LineBreaker,
            ResourceLoader = _options.ResourceLoader,
            Network = _options.Network,
            Storage = _options.Storage,
            TemporaryFolder = _options.TemporaryFolder,
            Media = Media,
            SvgRasterizer = _options.SvgRasterizer,
            FieldEditor = _options.FieldEditor is null ? null : new FrameEditor(frame),
            SelectionColor = _selectionColor,
            RunsScripts = _options.RunsScripts,
            RunsAnimations = _options.RunsAnimations,
            LoadsFonts = _options.LoadsFonts,
            ContainsScriptFaults = _options.ContainsScriptFaults,
            ScriptConsole = _options.ScriptConsole,
            WallClock = _options.WallClock,
            RandomNumbers = _options.RandomNumbers,
            Limits = _place is not null
                ? limits
                : new WebLimits
                {
                    Scripts = new ScriptLimits
                    {
                        MaxSourceLength = scripts.MaxSourceLength,
                        MaxNesting = scripts.MaxNesting,
                        TaskTimeout = scripts.TaskTimeout,
                        MaxCallDepth = scripts.MaxCallDepth,
                        MaxTaskAllocation = Math.Max(1, scripts.MaxTaskAllocation / 2),
                        MaxLiveBytes = Math.Max(1, scripts.MaxLiveBytes / 2),
                        Share = root._frameHeap,
                    },
                    LoadingTaskTimeout = limits.LoadingTaskTimeout,
                    MaxBoxLayouts = Math.Max(1, limits.MaxBoxLayouts / 4),
                    LayoutTimeout = limits.LayoutTimeout / 2,
                    SheetTimeout = limits.SheetTimeout,
                    MemoryBudget = limits.MemoryBudget,
                    DiskBudget = limits.DiskBudget,
                    MaxResourceBytes = limits.MaxResourceBytes,
                    MaxFontBytes = limits.MaxFontBytes,
                    FontMemoryBudget = Math.Max(1, limits.FontMemoryBudget / FrameShare),
                    MaxImagePixels = limits.MaxImagePixels,
                    ImageMemoryBudget = Math.Max(1, limits.ImageMemoryBudget / FrameShare),
                    MaxAnimationBytes = Math.Max(1, limits.MaxAnimationBytes / FrameShare),
                    MaxScriptRequests = Math.Max(1, limits.MaxScriptRequests / 4),
                    ScriptRequestTimeout = limits.ScriptRequestTimeout,
                    LastRequestTimeout = limits.LastRequestTimeout,
                },
        };
    }

    // The live bytes of all frames' scripts together; of the page of the window.
    private ScriptMemoryShare? _frameHeap;

    // The frames that the markup came with, before its scripts run: they may ask for them at once.
    private void AttachFrames(Load page)
    {
        if (!HasNetwork || page.Document.DocumentElement is not { } root)
            return;
        foreach (HtmlElement element in FlatTree.ComposedDescendants(root).OfType<HtmlElement>())
            if (IsFrame(element))
                FrameCame(page, element);
    }

    private static bool IsFrame(HtmlElement element) => element is { LocalName: "iframe", IsSvg: false };

    private void FrameCame(Load page, HtmlElement element)
    {
        if (!HasNetwork || page.FrameOf(element) is not null)
            return;
        string? reason =
            _goneFrames.Count >= MaxFrames ? $"scripts took {MaxFrames} frames out again at once"
            : Depth >= MaxFrameDepth ? $"frames are shown {MaxFrameDepth} deep"
            : Root.CountFrames() >= MaxFrames ? $"a page shows {MaxFrames} frames"
            : null;
        if (reason is not null)
        {
            page.Runtime.Add(PageIssueKind.Limit, $"A frame was left empty: {reason}.", page.FileName);
            return;
        }
        var frame = new PageFrame(this, element, page.Memory, page.Disk);
        frame.Page = new WebPage(OptionsOf(frame), _host, frame);
        frame.Page.ContextMenuRequested += (_, e) => ContextMenuRequested?.Invoke(this, e);
        page.Frames.Add(frame);
        Ask(page, frame);
    }

    // A page of the web is asked for at once.
    private void Ask(Load page, PageFrame frame)
    {
        frame.Allows = Sandbox.Of(frame.Element.GetAttributeValue("sandbox"));
        if (
            !frame.Element.HasAttribute("srcdoc")
            && !IsLazy(page, frame.Element)
            && frame.Element.GetAttributeValue("src") is { } source
            && WebReference.ObjectOf(source) is null
            && page.Identity.DestinationOf(WebAddress.Unbroken(source)).Kind == PageDestinationKind.Web
        )
            Open(page, frame);
        else
            frame.IsDue = frame.IsLoading = true;
    }

    // Loads what the element names (HTML §4.8.5, process the iframe attributes).
    private void Open(Load page, PageFrame frame)
    {
        HtmlElement element = frame.Element;
        string? markup = element.GetAttributeValue("srcdoc");
        string source = markup is null ? WebAddress.Unbroken(element.GetAttributeValue("src") ?? "") : "";
        bool isBlank = markup is null && (source.Length == 0 || source.Equals("about:blank", StringComparison.OrdinalIgnoreCase));
        if (!isBlank && !frame.IsWaiting && IsLazy(page, element))
        {
            (frame.IsWaiting, frame.IsDue) = (true, false);
            return;
        }
        frame.IsWaiting = frame.IsDue = false;
        if (isBlank)
        {
            ShowBlank(frame, isOwn: true);
            return;
        }
        WebNavigation asked = Asks(page, frame, "about:srcdoc");
        if (markup is not null)
            Await(frame, asked, () => frame.Page.LoadGiven(page.Identity, markup, asked));
        else if (WebReference.ObjectOf(source) is { } blob)
        {
            if (RefusalOfFrame(page, new WebReference(WebReferenceKind.Object, blob, null)) is { } refusal)
                Refuse(frame, refusal);
            else if (page.Scripting?.Dom.ObjectAt(blob) is { IsLoaded: true } file)
                Await(frame, asked, () => frame.Page.LoadGiven(page.Identity, source, file, isOwn: true, asked));
            else
                Refuse(frame, "Its address was never made by this page, or it was given up.");
        }
        else if (source.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            if (RefusalOfFrame(page, new WebReference(WebReferenceKind.Data, source, null)) is { } refusal)
            {
                Refuse(frame, refusal);
                return;
            }
            ResourceLoadResult file = DataUri.Decode(source.Split('#')[0], _options.Limits.MaxResourceBytes);
            if (file.IsLoaded)
                Await(frame, asked, () => frame.Page.LoadGiven(page.Identity, source, file, isOwn: false, asked));
            else
                Refuse(frame, file.Reason ?? "Its address holds no page.");
        }
        else
        {
            PageDestination to = page.Identity.DestinationOf(source);
            if (to.Kind is PageDestinationKind.Web or PageDestinationKind.File)
                Go(
                    frame,
                    asked with
                    {
                        Address = to.Address,
                        Referrer = page.Identity.ReferrerTo(to.Address, ReferrerPolicies.OfElement(element)),
                    }
                );
            else if (to.Kind == PageDestinationKind.Blank)
                ShowBlank(frame, isOwn: true);
            else
                Refuse(frame, to.Reason ?? "Its address leads to another program.");
        }
    }

    // The frames of the markup behind a script that gave the page a policy, which a browser would not have met yet.
    private void HoldFrames(Load page, IReadOnlyList<HtmlElement> behind, int since)
    {
        if (page.Identity.Guard?.GateOf(PolicyDirective.Frame) is not { } gate || !gate.HasNewer(since))
            return;
        foreach (HtmlElement element in behind)
        {
            if (
                !IsFrame(element)
                || page.FrameOf(element) is not { IsDue: false, IsWaiting: false } frame
                || element.HasAttribute("srcdoc")
                || page.Identity.DestinationOf(WebAddress.Unbroken(element.GetAttributeValue("src") ?? ""))
                    is not { Kind: PageDestinationKind.Web } to
            )
                continue;
            var file = new WebReference(WebReferenceKind.Web, to.Address, null);
            if (RefusalOfFrame(page, file, since) is { } refusal)
                Refuse(frame, refusal);
            // Its redirects, those that it has behind it too, were not held to the new policy.
            else if (gate.RefusalOf(file) is null)
                Open(page, frame);
        }
    }

    private static string? RefusalOfFrame(Load page, WebReference file, int since = 0) =>
        page.Identity.Guard is { } guard ? guard.TellRefusal(guard.GateOf(PolicyDirective.Frame), file, since: since) : null;

    private bool IsLazy(Load page, HtmlElement element) =>
        RunsScriptsOf(page)
        && element.GetAttributeValue("loading")?.Trim().Equals("lazy", StringComparison.OrdinalIgnoreCase) == true;

    private WebNavigation Asks(Load page, PageFrame frame, string address) =>
        new()
        {
            Address = address,
            Initiator = page.Identity.Initiator,
            IsUsers = HasActivation,
            Act = Act,
            ReplacesEntry = true,
            Allows = page.Allows & Sandbox.Of(frame.Element.GetAttributeValue("sandbox")),
        };

    // A frame goes to an address, whoever leads it there. Its own steps take the place of the one entry it has: the Back of
    // the window leaves the page.
    private void Go(PageFrame frame, WebNavigation navigation)
    {
        if (frame.IsGone || _current is not { } page)
            return;
        // What its element named before is not opened any more.
        (frame.IsDue, frame.HasShown) = (false, true);
        navigation = navigation with
        {
            ReplacesEntry = true,
            Allows = page.Allows & Sandbox.Of(frame.Element.GetAttributeValue("sandbox")),
        };
        Await(frame, navigation, () => frame.Page.LoadAsync(navigation));
    }

    private void Await(PageFrame frame, WebNavigation navigation, Func<Task<WebLoadResult>> load)
    {
        if (frame.IsGone)
            return;
        frame.IsWaiting = false;
        frame.IsAwaited = frame.IsLoading = true;
        Task<WebLoadResult> begun = load();
        if (begun.IsCompletedSuccessfully)
            FrameLoaded(frame, begun.Result);
        else if (begun.IsCompleted)
            FrameLoaded(frame, WebLoadResult.Failed(ResourceFailure.Refused, $"{navigation.Address} was not loaded."));
    }

    // A frame's load has ended; that its page's files are there comes later.
    private void FrameLoaded(PageFrame frame, WebLoadResult result)
    {
        if (frame.IsGone || !frame.IsAwaited)
            return;
        // What its element asked for meanwhile takes the place of this one.
        frame.IsAwaited = false;
        if (result.IsLoaded)
        {
            frame.IsOwn = false;
            CloseNotice(frame);
            if (frame.Page.IsComplete)
                FrameCompleted(frame);
        }
        else if (result.Failure == ResourceFailure.Download)
        {
            frame.IsLoading = false;
            if (result.Download is { } file)
                Root.GiveFile(result, file);
        }
        // An answer without content leaves the frame as it is.
        else if (result.Status is 204 or 205)
            frame.IsLoading = false;
        else
            Refuse(frame, result.Reason ?? "It could not be loaded.");
    }

    private void GiveFile(WebLoadResult result, NetworkResponse file)
    {
        if (FileGiven is { } given)
            given(result);
        else
            file.Dispose();
    }

    // As in a browser, the element hears a load also when its page could not be shown.
    private static void FrameCompleted(PageFrame frame)
    {
        if (!frame.IsGone && !frame.IsAwaited && !frame.IsDue)
            frame.OwesLoad = true;
    }

    private static void TellLoaded(Load page, PageFrame frame)
    {
        frame.IsLoading = frame.OwesLoad = false;
        page.Scripting?.Settled(frame.Element, loaded: true, () => !frame.IsGone);
    }

    private static void ShowBlank(PageFrame frame, bool isOwn)
    {
        frame.IsAwaited = false;
        frame.Page.CancelLoading();
        // The document that a script was given of a new frame is the one that the frame shows first.
        if (!(isOwn && frame is { IsOwn: true, HasShown: false }))
            frame.Page.LeaveBlank();
        (frame.IsOwn, frame.HasShown) = (isOwn, true);
        CloseNotice(frame);
        // One that is written anew is complete once that has ended.
        if (frame.Page._current is { IsBlank: true, Scripting.Dom.IsOpened: true })
            frame.IsLoading = false;
        else
            FrameCompleted(frame);
    }

    private void LeaveBlank()
    {
        if (_current is { } page)
            TellLeaving(page);
        Release();
    }

    // Says in the box why there is no page.
    private void Refuse(PageFrame frame, string reason)
    {
        if (_current is not { } page)
            return;
        page.Runtime.Add(
            PageIssueKind.Html,
            $"The frame {WebReference.Shown(frame.Element.GetAttributeValue("src") ?? frame.Name)} is not shown: {reason}",
            page.LocationOf(frame.Element.SourcePosition)
        );
        frame.IsAwaited = frame.IsOwn = false;
        frame.Page.CancelLoading();
        frame.Page.Release();
        CloseNotice(frame);
        var options = new WebPageOptions
        {
            TextMeasurer = _options.TextMeasurer,
            LineBreaker = _options.LineBreaker,
            Media = Media,
            RunsScripts = false,
        };
        frame.Notice = new WebPage(options, _host, place: null);
        frame.Notice.LoadHtml(
            "<style>:root { color-scheme: light dark } body { font: 13px sans-serif; margin: 12px; color: GrayText }</style><p>"
                + WebUtility.HtmlEncode("This frame is not shown. " + reason),
            Path.DirectorySeparatorChar.ToString()
        );
        FrameCompleted(frame);
    }

    private static void CloseNotice(PageFrame frame)
    {
        frame.View.Clear();
        frame.Notice?.Dispose();
        frame.Notice = null;
    }

    // An attribute of an iframe changed.
    private void FrameChanged(Load page, HtmlElement element, string? attribute)
    {
        if (page.FrameOf(element) is not { } frame)
            return;
        if (attribute == "name")
            frame.Name = element.GetAttributeValue("name") ?? "";
        else if (attribute == "srcdoc" || attribute == "src" && !element.HasAttribute("srcdoc"))
        {
            frame.IsWaiting = false;
            Ask(page, frame);
        }
        else if (attribute == "loading" && frame.IsWaiting && !IsLazy(page, element))
            Ask(page, frame);
    }

    // Frames that left the document end; one that is put there again begins anew.
    private void DropFrames()
    {
        if (_current is not { Frames: { Count: > 0 } frames })
            return;
        for (int i = frames.Count - 1; i >= 0; i--)
        {
            // Another document's page shows a frame that went there.
            if (DomBindings.IsInPage(frames[i].Element) && ReferenceEquals(frames[i].Element.OwnerDocument, _current.Document))
                continue;
            PageFrame frame = frames[i];
            frames.RemoveAt(i);
            End(frame);
        }
    }

    private void End(PageFrame frame)
    {
        frame.IsGone = true;
        if (ReferenceEquals(_pointerFrame, frame))
            _pointerFrame = null;
        if (ReferenceEquals(_pressFrame, frame))
            _pressFrame = null;
        _goneFrames.Add(frame.Page);
        CloseNotice(frame);
        if (!IsTreeBusy)
            CloseGone();
    }

    // Their scripts are told, in the time that the end of one page has.
    private void CloseGone()
    {
        if (_goneFrames.Count == 0)
            return;
        List<WebPage> gone = [.. _goneFrames];
        _goneFrames.Clear();
        TimeSpan start = _host.Now;
        foreach (WebPage page in gone)
        {
            page._isLeaving |= _host.Now - start > TimeSpan.FromMilliseconds(250);
            page.Dispose();
        }
    }

    // The page goes: its frames with it.
    private void EndFrames(Load page)
    {
        foreach (PageFrame frame in page.Frames.ToList())
        {
            frame.IsGone = true;
            _goneFrames.Add(frame.Page);
            CloseNotice(frame);
        }
        page.Frames.Clear();
        (_pointerFrame, _pressFrame) = (null, null);
        CloseGone();
    }

    private static bool HoldsLoad(PageFrame frame) => frame is { IsLoading: true, IsWaiting: false };

    // Markup that the page around the frame gives it.
    private Task<WebLoadResult> LoadGiven(PageIdentity around, string markup, WebNavigation navigation) =>
        LoadGiven(
            navigation,
            PageIdentity.OfInherited(around, "about:srcdoc", PlaceOf(AllowsOf(navigation))),
            options => HtmlDocument.Parse(markup, options)
        );

    // A file that the page around the frame made or holds in an address.
    private Task<WebLoadResult> LoadGiven(
        PageIdentity around,
        string address,
        ResourceLoadResult file,
        bool isOwn,
        WebNavigation navigation
    )
    {
        PageFile read = PageFile.Of(address, file);
        string type = read.MediaType ?? "text/plain";
        if (!MediaTypes.IsMarkup(type) && !MediaTypes.IsText(type))
            return Task.FromResult(WebLoadResult.Failed(ResourceFailure.Refused, $"A frame does not show {type} from there."));
        IdentityPlace place = PlaceOf(AllowsOf(navigation));
        PageIdentity identity = isOwn
            ? PageIdentity.OfInherited(around, address, place)
            : PageIdentity.OfData(address, around, place);
        return LoadGiven(navigation, identity, Parse);

        HtmlDocument Parse(Text.Html.Parsing.HtmlParserOptions options)
        {
            if (MediaTypes.IsMarkup(type))
                return WebDocumentReader.Parse(read, DocumentKind.Markup, options);
            HtmlDocument document = WebDocumentReader.Parse(read, DocumentKind.Text, options);
            identity.Guard?.TakeOwnStyles(document);
            return document;
        }
    }

    private Task<WebLoadResult> LoadGiven(
        WebNavigation navigation,
        PageIdentity identity,
        Func<Text.Html.Parsing.HtmlParserOptions, HtmlDocument> parse
    )
    {
        Load load = Begin(navigation, new HistoryDocument(), isShown: false, navigation.Address, default);
        Identify(load, identity);
        ParseAndStart(load, parse);
        return load.Task;
    }

    private IdentityPlace PlaceOf(SandboxAllows allows) =>
        new(_place?.Owner._current?.Identity.Initiator, !allows.HasFlag(SandboxAllows.SameOrigin));

    private bool RunsScriptsOf(Load page) => _options.RunsScripts && page.Allows.HasFlag(SandboxAllows.Scripts);

    private Text.Html.Parsing.HtmlParserOptions ParserOptionsOf(Load load) =>
        RunsScriptsOf(load) == _parserOptions.RunsScripts
            ? _parserOptions
            : new Text.Html.Parsing.HtmlParserOptions
            {
                BrowserLineBreaks = true,
                RunsScripts = RunsScriptsOf(load),
                AllowsShadowTrees = true,
            };

    // The documents of a window's frames hold no more together than one page may.
    private void ParseAndStart(Load load, Func<Text.Html.Parsing.HtmlParserOptions, HtmlDocument> parse)
    {
        Text.Html.Parsing.HtmlParserOptions options = ParserOptionsOf(load);
        if (_place is null)
        {
            Start(load, parse(options));
            return;
        }
        FrameDocuments all = Root._frameDocuments;
        if (all.OptionsFor(options) is not { } left)
        {
            Fail(load, WebLoadResult.Failed(ResourceFailure.Refused, "The frames of the page hold as much as one page may."));
            return;
        }
        HtmlDocument document = parse(left);
        load.TakePart(all, document);
        Start(load, document);
    }

    // The frame of this name, in the whole window.
    private bool TryFindFrame(string name, [NotNullWhen(true)] out WebPage? found)
    {
        foreach (PageFrame frame in _current?.Frames ?? [])
        {
            if (frame.Name == name)
            {
                found = frame.Page;
                return true;
            }
            if (frame.Page.TryFindFrame(name, out found))
                return true;
        }
        found = null;
        return false;
    }

    private sealed partial class Load
    {
        internal List<PageFrame> Frames { get; } = [];

        private FrameDocuments? _documents;
        private FrameDocuments.Part _part;

        internal void TakePart(FrameDocuments documents, HtmlDocument document) =>
            (_documents, _part) = (documents, documents.Take(document));

        private void GivePart()
        {
            _documents?.Give(_part);
            _documents = null;
        }

        // The first of them to be brought up to date next.
        internal int NextFrame { get; set; }

        internal SandboxAllows Allows { get; set; } = SandboxAllows.All;

        internal PageFrame? FrameOf(HtmlElement? element)
        {
            if (element is not null)
                foreach (PageFrame frame in Frames)
                    if (ReferenceEquals(frame.Element, element))
                        return frame;
            return null;
        }
    }
}

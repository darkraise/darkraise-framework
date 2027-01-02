using Darkraise.Css;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

// Where the page goes: loads from web servers, and links, scripts and refreshes that ask the host for another page.
public sealed partial class WebPage
{
    // A refresh the page asks for: when it is due, and where it leads; null for the page itself.
    private (TimeSpan At, string? Href, bool IsQuick)? _refresh;

    /// <summary>
    /// Gets the address of the page shown, with its fragment and what its scripts made of it (<c>pushState</c>), as
    /// <c>document.URL</c> gives it: a web address, a <c>file:</c> address, or <c>about:blank</c> for markup; null while
    /// nothing is loaded.
    /// </summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public string? Address
    {
        get
        {
            CheckAccess();
            return _current is { Identity: var page } ? page.Address + page.Hash : null;
        }
    }

    /// <summary>
    /// Gets the origin of the page shown, which is what a host allows the local network to; null while nothing is loaded.
    /// </summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public WebOrigin? Origin
    {
        get
        {
            CheckAccess();
            return _current?.Identity.Origin;
        }
    }

    /// <summary>
    /// Goes to an address: of a web server, with <see cref="WebPageOptions.Network"/>, or of a local file. The page shown so
    /// far stays until the new one is loaded, and after an answer that is no page: one without content, or a file to save. A
    /// later load replaces this one, whose task is then cancelled. An address that differs from that of the web page shown in
    /// nothing but its fragment scrolls there and loads nothing. A page of the web is loaded once it is shown, while the rest of
    /// its files arrive (<see cref="IsComplete"/>).
    /// </summary>
    /// <param name="navigation">Where, and with what: typed by the user, or <see cref="WebNavigationEventArgs.Navigation"/>.</param>
    /// <param name="cancellationToken">Cancels the load.</param>
    /// <returns>
    /// A task that completes on the owner thread's post queue when the page is loaded, or with why there is none; cancelled by
    /// the token, a later load or <see cref="Dispose"/>. HTML, text and images are pages, also with a status that says that
    /// the page asked for is not there. With another type the result has a <see cref="WebLoadResult.Download"/>. An answer
    /// with neither (204, 205, or an error without a body) is <see cref="ResourceFailure.Network"/> with
    /// <see cref="NetworkFailure.None"/> and its status.
    /// </returns>
    /// <exception cref="ArgumentException">The address is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="navigation"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public Task<WebLoadResult> LoadAsync(WebNavigation navigation, CancellationToken cancellationToken = default)
    {
        CheckAccess();
        ArgumentNullException.ThrowIfNull(navigation);
        string address = navigation.Address;
        ArgumentException.ThrowIfNullOrWhiteSpace(address, nameof(navigation));
        if (EntryOf(navigation) is { } entry)
        {
            if (entry.IsSpent)
                return Task.FromResult(
                    WebLoadResult.Failed(ResourceFailure.Refused, $"The page cannot be shown again: {NotKept}")
                );
            if (entry.Document.Markup is var (html, folder))
                return LoadMarkup(html, folder, navigation, cancellationToken);
            if (entry.Document.FilePath is { } file)
                return navigation.Initiator is { Origin.IsOpaque: false }
                    ? Task.FromResult(WebLoadResult.Failed(ResourceFailure.Refused, ReportClassification.FileNotOpened))
                    : LoadFile(file, entry.Hash.TrimStart('#'), navigation, cancellationToken);
        }
        WebAddress? parsed = WebAddress.Parse(address, null);
        if (parsed is { Scheme: "http" or "https" })
            return LoadWeb(navigation, parsed, cancellationToken);
        if (WebReference.IsWebAddress(address.Trim()))
            return Task.FromResult(WebLoadResult.Failed(ResourceFailure.Refused, "The address is not valid."));
        if (parsed is { Scheme: not "file" })
            return Task.FromResult(
                WebLoadResult.Failed(ResourceFailure.Refused, $"The {parsed.Scheme}: scheme is not supported.")
            );
        if (navigation.Initiator is { Origin.IsOpaque: false })
            return Task.FromResult(WebLoadResult.Failed(ResourceFailure.Refused, ReportClassification.FileNotOpened));
        int hash = address.IndexOf('#');
        string fragment = hash < 0 ? "" : address[(hash + 1)..];
        string? path = hash < 0 ? address : address[..hash];
        if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            WebReference local = WebReference.Resolve(path, "/");
            if (local.Kind != WebReferenceKind.Local)
                return Task.FromResult(WebLoadResult.Failed(ResourceFailure.Refused, local.Reason ?? "The path is not valid."));
            path = local.Location;
        }
        path = path.Length == 0 ? null : FullPathOf(path);
        return path is null ? Task.FromResult(InvalidPath) : LoadFile(path, fragment, navigation, cancellationToken);
    }

    private const string NotKept = "what it was made with is not kept any more.";

    private Task<WebLoadResult> LoadWeb(WebNavigation navigation, WebAddress address, CancellationToken cancellationToken)
    {
        if (_options.Network is not { } network)
            return Task.FromResult(
                WebLoadResult.Failed(ResourceFailure.Network, "Network access is off.") with
                {
                    NetworkFailure = NetworkFailure.RefusedAddress,
                    Address = address.ToString(),
                }
            );
        if (
            address.Fragment is { } fragment
            && _loading is null
            && navigation is { Method: "GET", CacheMode: NetworkCacheMode.Default, DownloadName: null }
            && _current is { Identity: { IsWeb: true } shown } current
            && shown.IsOwn(address)
        )
        {
            ScrollToFragment(fragment);
            return Task.FromResult(current.Result);
        }
        ContentGuard? around = _place?.Owner._current?.Identity.Guard;
        // Where a page in a frame goes by itself is its own: the page around it is told no more than the kind of the address.
        bool isOfPageAround =
            navigation.Initiator is null || navigation.Initiator.Origin.Equals(_place?.Owner._current?.Identity.Origin);
        HeldLoad? held = around?.Hold(around.GateOf(PolicyDirective.Frame), address, isOfPageAround ? null : address.Scheme);
        address = held?.Address ?? address;
        string text = address.ToString();
        if ((held?.Refusal ?? navigation.FormGate?.RefusalOf(address)) is { } refusal)
            return Task.FromResult(WebLoadResult.Failed(ResourceFailure.Refused, refusal) with { Address = text });
        HistoryEntry? last = _history.Current;
        bool isShown = navigation.Method == "GET" && last?.Address == text;
        // A reload that a host asks for by its address.
        if (
            isShown
            && last!.Posted is null
            && navigation
                is { Entry: null, EntryElsewhere: null, CacheMode: NetworkCacheMode.Revalidate or NetworkCacheMode.Reload }
        )
            navigation = navigation with { Entry = last };
        if (!MayLeave(navigation))
            return Task.FromCanceled<WebLoadResult>(new CancellationToken(canceled: true));
        if (navigation.Entry?.Posted is not null && !MayResend(text, navigation.Act))
            return Task.FromCanceled<WebLoadResult>(new CancellationToken(canceled: true));
        var document = new HistoryDocument
        {
            Initiator = navigation.Initiator,
            Referrer = navigation.Referrer,
            FormGate = navigation.FormGate,
        };
        Func<string, bool>? mayLead = navigation.MayRedirectTo ?? navigation.FormGate?.MayRedirectTo;
        Load load = Begin(navigation, document, isShown, text, cancellationToken);
        if (!load.GoesTo && navigation.Method != "GET")
            load.Entry.Posted = (navigation.Body ?? default, navigation.ContentType);
        var request = new NetworkRequest
        {
            Address = text,
            Destination = _place is null ? NetworkDestination.Document : NetworkDestination.Frame,
            Initiator = navigation.Initiator,
            Method = navigation.Method,
            Headers = navigation.ContentType is { } type ? [new NetworkHeader("Content-Type", type)] : [],
            Body = navigation.Body,
            Referrer = navigation.Referrer,
            CacheMode = navigation.CacheMode,
            MayRedirectTo =
                mayLead is not null && held?.MayRedirectTo is { } isHeld
                    ? to => mayLead(to) && isHeld(to)
                    : mayLead ?? held?.MayRedirectTo,
            Upgraded =
                held?.Upgraded ?? navigation.Upgraded ?? (navigation.FormGate is { Upgrades: true } form ? form.Upgraded : null),
        };
        var count = new ArrivalCount(this, load);
        _host.RunBackground(() => _ = AskAsync(network, request, navigation.DownloadName, load, count));
        return load.Task;
    }

    // The host's question stands over its window: a page has it asked once for each act of the user, or it could hold the
    // user there. What the host itself loads, without an act on the page, is asked about each time.
    private bool MayResend(string address, UserAct? act)
    {
        // The question would be in the name of the window's page.
        if (_place is not null)
        {
            _current?.Runtime.Add(PageIssueKind.Script, "A form of a frame was not sent again.", _current.FileName);
            return false;
        }
        if (act is not null)
        {
            if (act.HasAskedToResend)
            {
                _current?.Runtime.Add(
                    PageIssueKind.Script,
                    "A form was not sent again: the page had the user asked already since the last click or key press.",
                    _current.FileName
                );
                return false;
            }
            act.HasAskedToResend = true;
        }
        return Ask(() => _host.ConfirmResend(address), refused: false) && !_disposed;
    }

    private async Task AskAsync(IPageNetwork network, NetworkRequest request, string? downloadName, Load load, ArrivalCount count)
    {
        WebDocument document;
        try
        {
            NetworkResponse response = await network.SendHeldAsync(request, load.Token).ConfigureAwait(false);
            count.Answered(response.Address, response.Length);
            // The name counts for files of the link's own site, not for what a redirect to another one gives or chooses.
            if (response.HasLeftOrigin || !WebOrigin.Of(response.Address).Equals(WebOrigin.Of(request.Address)))
                downloadName = null;
            document = await WebDocumentReader
                .ReceiveAsync(response, _options.Limits.MaxResourceBytes, count.Received, downloadName, load.Token)
                .ConfigureAwait(false);
        }
        // Whatever a network throws beside its cancellation, which the post finds: nobody waits for this task.
        catch (Exception e)
        {
            document = new WebDocument(
                WebLoadResult.Failed(ResourceFailure.Network, e.Message) with
                {
                    NetworkFailure = NetworkFailure.ConnectionFailed,
                    Address = request.Address,
                }
            );
        }
        _host.Post(() => Arrived(load, document, request));
    }

    private void Arrived(Load load, WebDocument document, NetworkRequest request)
    {
        if (!Continue(load))
        {
            document.Result.Download?.Dispose();
            return;
        }
        if (document.Result.Download is { } download)
        {
            Fail(load, Gives(load, document.Result, download));
            return;
        }
        if (document.File is not { } file || WebAddress.Parse(document.Result.Address ?? "", null) is not { } address)
        {
            Fail(load, document.Result);
            return;
        }
        if (!MayFrame(load, document, address))
        {
            Fail(
                load,
                WebLoadResult.Failed(ResourceFailure.Refused, "Its server does not let this page show it in a frame.") with
                {
                    Address = document.Result.Address,
                }
            );
            return;
        }
        // A redirect that made a GET of it: the page is asked for again without what the form sent.
        bool isElsewhere =
            WebAddress.Parse(request.Address, null) is { } asked
            && asked with { Fragment = null } != address with { Fragment = null };
        if (load.Entry.Posted is not null && (document.Method ?? (isElsewhere ? "GET" : request.Method)) == "GET")
            load.Entry.Posted = null;
        // Of this answer alone: the history keeps what the frame allows.
        load.Allows &= Sandbox.Of(document.Headers);
        Identify(
            load,
            PageIdentity.OfAnswer(
                address,
                document.IsLocalNetwork,
                request.Referrer,
                PlaceOf(load.Allows),
                document.Result.Status
            )
        );
        load.Identity.ReferrerPolicy = document.ReferrerPolicy;
        load.Identity.CodePolicy?.InheritUpgrades(_place?.Owner._current?.Identity.CodePolicy);
        load.Identity.CodePolicy?.Add(document.Headers, limitsLoads: document.Kind == DocumentKind.Markup);
        load.Result = document.Result;
        load.Refresh = document.Refresh;
        load.IsUnkept = document.IsUnkept;
        load.ContentType = file.MediaType ?? "text/html";
        load.IsImage = document.Kind == DocumentKind.Image;
        if (load.IsImage)
            load.Files.Give(file.Location, file);
        ParseAndStart(load, options => WebDocumentReader.Parse(file, document.Kind, options));
    }

    // A page saves one file for each act of the user, whether its links have a download attribute, which asked for that when
    // they were followed, or the server alone says that it is a file.
    private WebLoadResult Gives(Load load, WebLoadResult result, NetworkResponse download)
    {
        if (RefusalOfFile(load) is { } refusal)
        {
            download.Dispose();
            (_place is { } place ? place.Owner._current : _current)?.Runtime.Add(
                PageIssueKind.Script,
                $"A file was not saved: {refusal}.",
                null
            );
            return WebLoadResult.Failed(ResourceFailure.Download, $"A file was not saved: {refusal}.") with
            {
                Address = result.Address,
                Status = result.Status,
            };
        }
        if (!load.IsDownload && load.Act is { } act)
        {
            if (act.HasSavedFile)
            {
                download.Dispose();
                const string Reason = "the page saved one already since the last click or key press";
                if (_current is { } page)
                    RefuseDownload(page, Reason);
                return WebLoadResult.Failed(ResourceFailure.Download, $"A file was not saved: {Reason}.") with
                {
                    Address = result.Address,
                    Status = result.Status,
                };
            }
            act.HasSavedFile = true;
        }
        return result with { IsDownloadOfUser = load.IsUsers };
    }

    // The page's own: that of its server until its markup says another, the last that does.
    private static void SetReferrerPolicy(Load load)
    {
        if (!load.Identity.IsWeb)
            return;
        foreach (HtmlElement element in load.Document.DescendantElements())
            if (ReferrerPolicies.OfMeta(element) is { } policy)
                load.Identity.ReferrerPolicy = policy;
    }

    // As Chrome names an image that is the whole page.
    private static void NameImage(Load load)
    {
        if (load.Document.QuerySelector("img") is not { } image || load.Document.QuerySelector("title") is not { } title)
            return;
        string size = load.Images.SizeOf(image) is { } natural ? $" ({natural.Width:0}×{natural.Height:0})" : "";
        title.AppendChild(load.Document.CreateTextNode(load.FileName + size));
    }

    // False when nothing has the name yet: a script may still make it.
    private bool ShowFirstFragment(Load load) => load.Identity.Hash is not { Length: > 1 } hash || ShowFragment(load, hash[1..]);

    // The refresh that the server or the first meta element of the markup that gives one asks for.
    private void SetRefresh(Load load)
    {
        _refresh = null;
        if (!HasNetwork)
            return;
        string? text = load.Refresh;
        text ??= load.Document.DescendantElements().Select(RefreshIn).FirstOrDefault(content => content is not null);
        if (text is not null)
            StartRefresh(text);
    }

    private static string? RefreshIn(HtmlElement element) =>
        element is { LocalName: "meta", IsSvg: false }
        && "refresh".Equals(element.GetAttributeValue("http-equiv")?.Trim(), StringComparison.OrdinalIgnoreCase)
            ? element.GetAttributeValue("content")
            : null;

    private void StartRefresh(string text)
    {
        if (RefreshOf(text) is { } refresh && (refresh.Href is not { } href || WebReference.ScriptOf(href) is null))
            _refresh = (_host.Now + refresh.After, refresh.Href, refresh.After <= QuickRefresh);
    }

    // A script put a meta element into the page. A refresh that waits is not replaced.
    private void MetaCame(Load page, HtmlElement meta)
    {
        if (page.Identity.IsWeb && ReferrerPolicies.OfMeta(meta) is { } policy)
            page.Identity.ReferrerPolicy = policy;
        if (page.Identity.Guard?.Take(meta, page.Document) is ({ Count: > 0 } behind, var since))
        {
            page.Images.Hold(behind, since);
            HoldFrames(page, behind, since);
        }
        if (HasNetwork && _refresh is null && RefreshIn(meta) is { } text)
            StartRefresh(text);
    }

    // HTML §4.2.5.3's shared declarative refresh steps: "5", "0; url=next.html", "3;URL='next.html'".
    internal static (TimeSpan After, string? Href)? RefreshOf(string text)
    {
        ReadOnlySpan<char> rest = text.AsSpan().TrimStart(Spaces);
        int digits = rest.IndexOfAnyExceptInRange('0', '9');
        digits = digits < 0 ? rest.Length : digits;
        if (digits == 0 && rest is not ['.', ..])
            return null;
        // A day is as good as never.
        double seconds =
            digits == 0 ? 0
            : digits > 5 ? 86_400
            : int.Parse(rest[..digits], null);
        TimeSpan after = TimeSpan.FromSeconds(Math.Min(seconds, 86_400));
        rest = rest[digits..].TrimStart("0123456789.");
        if (rest.IsEmpty)
            return (after, null);
        if (rest[0] is not (';' or ',') && !Spaces.Contains(rest[0]))
            return null;
        rest = rest.TrimStart(Spaces);
        if (rest is [';' or ',', ..])
            rest = rest[1..].TrimStart(Spaces);
        if (rest.StartsWith("url", StringComparison.OrdinalIgnoreCase) && rest[3..].TrimStart(Spaces) is ['=', .. var value])
            rest = value.TrimStart(Spaces);
        if (rest is ['"' or '\'', ..])
        {
            char quote = rest[0];
            rest = rest[1..];
            int end = rest.IndexOf(quote);
            rest = end < 0 ? rest : rest[..end];
        }
        return (after, rest.IsEmpty ? null : rest.ToString());
    }

    private const string Spaces = " \t\n\f\r";

    // One that comes this soon takes the place of the page in the history, as in Chrome: nobody has read that.
    private static readonly TimeSpan QuickRefresh = TimeSpan.FromSeconds(1);

    // Whether a load that the user began is under way and nothing the user did since led here: as in Chrome, the page's
    // scripts and refreshes then do not lead elsewhere, or a page could keep the user on it.
    private bool IsUserLeaving =>
        HasNetwork && _loading is { IsUsers: true } load && !(HasActivation && _activatedAt > load.BegunAt);

    // Asks the host for the page a refresh leads to, once it is due.
    private void RunRefresh()
    {
        if (_refresh is not { } refresh || _host.Now < refresh.At)
            return;
        _refresh = null;
        if (IsUserLeaving)
            return;
        if (refresh.Href is { } href)
            Navigate(href, mode: refresh.IsQuick ? NavigationMode.Replace : NavigationMode.Push);
        else
            Navigate("", mode: NavigationMode.Reload);
    }

    // A file of another origin is shown, as in Chrome: its server did not agree to the name.
    private static string? DownloadNameOf(Load page, HtmlElement? link) =>
        page.Identity is { IsWeb: true } identity
        && link?.GetAttributeValue("download") is { } name
        && WebAddress.Parse(link.GetAttributeValue("href") ?? "", identity.BaseAddress) is { } to
        && to.Origin == identity.Own.Origin
            ? name
            : null;

    // Where a link leads, as it or else the base element names it.
    private (bool NewWindow, WebPage? Window) RouteOf(Load page, HtmlElement link) =>
        !HasNetwork
            ? default
            : RouteOf(
                link.GetAttributeValue("target") ?? page.Document.QuerySelector("base[target]")?.GetAttributeValue("target") ?? ""
            );

    // Where a script asked to go, as it was when it asked: what it changes after that does not count.
    private sealed record Departure(Load Page, WebNavigationEventArgs To)
    {
        // It took the user's action for itself.
        public bool IsUsers { get; init; }
    }

    // What the element that leads somewhere, or else the call that does, says of it.
    private readonly record struct LinkTerms(HtmlElement? Link, bool NewWindow, string? DownloadName, ReferrerPolicy? Referrer)
    {
        // The user's own wish for another window, whatever the page says.
        public bool InBackground { get; init; }

        // The page of this window that goes there; null for the page itself.
        public WebPage? Window { get; init; }
    }

    private LinkTerms TermsOf(Load page, HtmlElement? link)
    {
        string? download = DownloadNameOf(page, link);
        (bool newWindow, WebPage? window) = link is not null && download is null ? RouteOf(page, link) : default;
        return new LinkTerms(link, newWindow, download, ReferrerPolicies.OfElement(link)) { Window = window };
    }

    // The fragment an address moves the page to, when it leads to the page itself; null when it leaves it.
    private static string? OwnFragment(Load page, string address)
    {
        int hash = address.IndexOf('#');
        if (hash < 0)
            return null;
        PageIdentity identity = page.Identity;
        if (identity.IsInherited)
            return hash == 0 ? address[1..] : null;
        if (identity.IsWeb)
            return WebAddress.Parse(address, identity.BaseAddress) is { } to && identity.IsOwn(to) ? to.Fragment : null;
        string fragment = address[(hash + 1)..];
        if (hash == 0 && identity.HasOwnBase)
            return fragment;
        WebReference resolved = identity.ResolveLink(address);
        return resolved.Kind == WebReferenceKind.Local && resolved.Location == identity.FilePath ? fragment : null;
    }

    // The user or a refresh leads there, at once.
    private void Navigate(string href, LinkTerms terms = default, NavigationMode mode = NavigationMode.Push, bool isUsers = false)
    {
        if (_current is not { } page)
            return;
        if (WebReference.ScriptOf(href) is { } script)
        {
            // Another window would show nothing.
            if (terms is { NewWindow: false, Window: null })
                RunLink(page, script, terms.Link);
            return;
        }
        if (mode != NavigationMode.Reload && FragmentIn(page, href, terms) is { } own)
            MoveToFragment(page, own, mode == NavigationMode.Replace);
        else if (WayTo(page, href, terms, mode, isUsers) is { } to)
            Leave(to, isUsers);
    }

    private static string? FragmentIn(Load page, string href, in LinkTerms terms) =>
        terms is { NewWindow: false, Window: null, DownloadName: null } ? OwnFragment(page, WebAddress.Unbroken(href)) : null;

    // What the host is asked for; null for what does not leave the page, which is reported.
    private WebNavigationEventArgs? WayTo(Load page, string href, in LinkTerms terms, NavigationMode mode, bool isUsers)
    {
        PageIdentity identity = page.Identity;
        if (mode == NavigationMode.Reload)
            href = identity.IsWeb ? identity.Address + identity.Hash : identity.Location;
        if (WebReference.ObjectOf(href) is not null)
        {
            page.Runtime.Add(
                PageIssueKind.Script,
                "An object URL was not opened: only a link with a download attribute saves its file.",
                page.FileName
            );
            return null;
        }
        string trimmed = WebAddress.Unbroken(href);
        PageDestination to = identity.DestinationOf(trimmed);
        if (to.Reason is { } reason)
        {
            page.Runtime.Add(
                to.Kind is PageDestinationKind.ForeignFile or PageDestinationKind.BadFile
                    ? PageIssueKind.File
                    : PageIssueKind.Html,
                $"Navigation to {WebReference.Shown(trimmed)} was refused: {reason}",
                page.FileName
            );
            return null;
        }
        if (!isUsers && NeedsUser(to.Kind))
        {
            RefuseToLeave(page, trimmed);
            return null;
        }
        WebNavigation? navigation = null;
        Func<WebAddress, WebAddress>? upgraded =
            to.Kind == PageDestinationKind.Web && mode != NavigationMode.Reload ? identity.Guard?.UpgradedPlaces : null;
        if (upgraded is not null)
            to = PageDestination.Of(upgraded(WebAddress.Parse(to.Address, null)!), identity.IsWeb, null);
        if (to.Kind is PageDestinationKind.File or PageDestinationKind.Web)
            navigation = new WebNavigation
            {
                Address = to.Address,
                Upgraded = upgraded,
                Initiator = identity.Initiator,
                Referrer =
                    // The page is asked for again as it was before.
                    mode == NavigationMode.Reload
                        ? identity.Referrer is { Length: > 0 } before
                            ? before
                            : null
                        : identity.ReferrerTo(to.Address, terms.Referrer),
                DownloadName = terms.DownloadName,
            };
        if (navigation is not null && mode == NavigationMode.Reload)
            navigation = navigation with
            {
                Method = page.Entry.Posted is null ? "GET" : "POST",
                Body = page.Entry.Posted?.Body,
                ContentType = page.Entry.Posted?.ContentType,
                FormGate = page.Entry.Posted is null ? null : page.Entry.Document.FormGate,
                CacheMode = NetworkCacheMode.Revalidate,
                Entry = page.Entry,
            };
        if (navigation is not null && !terms.NewWindow)
            navigation = navigation with { ReplacesEntry = ReplacesEntry(page, navigation, mode) };
        return new WebNavigationEventArgs(href, to.Location, terms.NewWindow)
        {
            Navigation = navigation,
            InBackground = terms.InBackground,
            Program = NeedsUser(to.Kind) ? trimmed : null,
            Window = terms.NewWindow ? null : terms.Window,
        };
    }

    // As in Chrome, another program is opened for a click or a key press alone, and each opens one (Leave).
    private bool NeedsUser(PageDestinationKind kind) => HasNetwork && kind == PageDestinationKind.Program;

    // To an entry of the history that is of another document. The page asks for it, whoever led there first: else it could
    // have the address of a page that the user once opened asked for as if the user did. A web page leads to no local file
    // this way either, and none to what is not kept any more: null, which is reported.
    private static WebNavigationEventArgs? WayTo(Load page, HistoryEntry entry)
    {
        if (entry.IsSpent)
        {
            page.Runtime.Add(PageIssueKind.Limit, $"A step in the history was refused: {NotKept}", page.FileName);
            return null;
        }
        if (page.Identity.IsWeb && entry.Document.FilePath is not null)
        {
            page.Runtime.Add(
                PageIssueKind.File,
                $"A step in the history was refused: {ReportClassification.FileNotOpened}",
                page.FileName
            );
            return null;
        }
        string location = entry.Document.FilePath is { } path ? path + entry.Hash : entry.Address;
        return new WebNavigationEventArgs(entry.Address, location, newWindow: false)
        {
            Navigation = NavigationTo(entry, NetworkCacheMode.PreferKept, isUsers: false) with
            {
                Initiator = Farther(page.Identity.Initiator, entry),
            },
        };
    }

    // A page does not make the request of another site its own by stepping back to it.
    private static NetworkInitiator Farther(NetworkInitiator page, HistoryEntry entry) =>
        entry.Document.Initiator is { } first
        && WebOrigin.Of(entry.Address) is var there
        && !WebSite.AreSame(first.Origin, there)
        && WebSite.AreSame(page.Origin, there)
            ? first with
            {
                IsLocalNetwork = first.IsLocalNetwork && page.IsLocalNetwork,
            }
            : page;

    // The one way out of the page: the host goes there, opens a window or does nothing.
    private void Leave(WebNavigationEventArgs to, bool isUsers)
    {
        if (_current is { } leaving && RefusalOf(to, isUsers) is { } refusal)
        {
            RefuseToLeave(leaving, to.Href, refusal);
            return;
        }
        if (to.Program is { } program)
        {
            SpendActivation();
            if (Act.HasOpenedProgram)
            {
                RefuseToLeave(_current!, program, "a click or a key press opens one other program");
                return;
            }
            Act.HasOpenedProgram = true;
        }
        if (!to.NewWindow)
            _leaving = null;
        if (to.Navigation is { } navigation)
            to.Navigation = navigation with { IsUsers = isUsers, Act = Act };
        if (_current is { } page)
            Lead(page, to);
        else
            NavigationRequested?.Invoke(this, to);
    }

    // Leaves for where a script asked to go once it and the input it runs for have ended: the last place it named counts. A
    // window, a file to save and another program take the user's action at once, so that one action gives one of them.
    private void LeaveLater(Load page, WebNavigationEventArgs to)
    {
        var departure = new Departure(page, to);
        bool takesAction = to.NewWindow || HasNetwork && to.Navigation is null or { DownloadName: not null };
        if (takesAction && (to.NewWindow || !IsUserLeaving))
        {
            SpendActivation();
            departure = departure with { IsUsers = true };
        }
        if (to.NewWindow)
            _opening = departure;
        else
            _leaving = departure;
        if (!IsBusy)
            Leave();
    }

    // As in Chrome, an address that is the page's own already takes the place of its entry, unless it is posted to.
    private static bool ReplacesEntry(Load page, WebNavigation to, NavigationMode mode) =>
        mode != NavigationMode.Push
        || page.Identity is { IsWeb: true } own && to.Method == "GET" && to.Address == own.Address + own.Hash;

    // Until the page has loaded a script's navigation adds no entry to the history, unless the user did something.
    private NavigationMode ModeOf(Load page, NavigationMode mode) =>
        mode == NavigationMode.Push && !HasActivation && page.Scripting?.Dom.HasLoaded == false ? NavigationMode.Replace : mode;

    private static void RefuseToLeave(Load page, string href, string reason = "no click or key press led to it") =>
        page.Runtime.Add(
            PageIssueKind.Script,
            $"Navigation to {WebReference.Shown(href.Trim())} was refused: {reason}.",
            page.FileName
        );

    // Leaving the page at a script's request uses the user's activation up. A page without a network needs it, as every page
    // does to open a window; moving to a fragment of the page does not.
    private void NavigateFromScript(Load page, string href, NavigationMode mode = NavigationMode.Push, HtmlElement? link = null)
    {
        LinkTerms terms = TermsOf(page, link);
        if (WebReference.ScriptOf(href) is { } script)
        {
            if (terms.Window is null)
                RunLink(page, script, link);
            ScrollNow(page);
            return;
        }
        if (mode == NavigationMode.Reload)
            href = page.Identity.IsWeb ? page.Identity.Address : page.Identity.Location;
        else if (FragmentIn(page, href, terms) is { } own)
        {
            MoveToFragment(page, own, mode == NavigationMode.Replace);
            ScrollNow(page);
            return;
        }
        if (!HasActivation && (terms.NewWindow || !HasNetwork))
            RefuseToLeave(page, href);
        else if (
            (terms.DownloadName is null || MaySave(page, byScript: true))
            && WayTo(page, href, terms, ModeOf(page, mode), HasActivation) is { } to
        )
        {
            Act.HasSavedFile |= terms.DownloadName is not null;
            LeaveLater(page, to);
        }
    }

    // The user's own click on a link.
    private void FollowLink(Load page, HtmlElement link, bool newWindow)
    {
        LinkTerms terms = TermsOf(page, link);
        terms = terms with
        {
            NewWindow = terms.NewWindow || newWindow,
            Window = newWindow ? null : terms.Window,
            InBackground = newWindow,
        };
        if (terms.DownloadName is not null && !TakesSave(page))
            return;
        Navigate(link.GetAttributeValue("href") ?? "", terms, isUsers: true);
    }
}

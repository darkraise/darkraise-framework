using Darkraise.Css;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

// Where the page goes: loads from web servers, and links, scripts and refreshes that ask the host for another page.
public sealed partial class WebPage
{
    // A refresh the page asks for: when it is due, and where it leads; null for the page itself.
    private (TimeSpan At, string? Href)? _refresh;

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
    /// nothing but its fragment scrolls there and loads nothing.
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
            WebReference file = WebReference.Resolve(path, "/");
            if (file.Kind != WebReferenceKind.Local)
                return Task.FromResult(WebLoadResult.Failed(ResourceFailure.Refused, file.Reason ?? "The path is not valid."));
            path = file.Location;
        }
        path = path.Length == 0 ? null : FullPathOf(path);
        return path is null ? Task.FromResult(InvalidPath) : LoadFile(path, fragment, cancellationToken);
    }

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
            && navigation is { Method: "GET", CacheMode: NetworkCacheMode.Default }
            && _current is { Identity: { IsWeb: true } shown } current
            && shown.IsOwn(address)
        )
        {
            ScrollToFragment(fragment);
            return Task.FromResult(current.Result);
        }
        Load load = Begin(null, cancellationToken);
        var request = new NetworkRequest
        {
            Address = address.ToString(),
            Destination = NetworkDestination.Document,
            Initiator = navigation.Initiator,
            Method = navigation.Method,
            Headers = navigation.ContentType is { } type ? [new NetworkHeader("Content-Type", type)] : [],
            Body = navigation.Body,
            Referrer = navigation.Referrer,
            CacheMode = navigation.CacheMode,
        };
        _host.RunBackground(() => _ = AskAsync(network, request, navigation.Referrer, load));
        return load.Task;
    }

    private async Task AskAsync(IPageNetwork network, NetworkRequest request, string? referrer, Load load)
    {
        WebDocument document;
        try
        {
            NetworkResponse response = await network.SendAsync(request, load.Token).ConfigureAwait(false);
            document = await WebDocumentReader
                .ReceiveAsync(response, _options.Limits.MaxResourceBytes, load.Token)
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
        _host.Post(() => Arrived(load, document, referrer));
    }

    private void Arrived(Load load, WebDocument document, string? referrer)
    {
        if (!Continue(load))
        {
            document.Result.Download?.Dispose();
            return;
        }
        if (document.File is not { } file || WebAddress.Parse(document.Result.Address ?? "", null) is not { } address)
        {
            Fail(load, document.Result);
            return;
        }
        Identify(load, PageIdentity.OfAnswer(address, document.IsLocalNetwork, referrer));
        load.Result = document.Result;
        load.Refresh = document.Refresh;
        load.ContentType = file.MediaType ?? "text/html";
        load.IsImage = document.Kind == DocumentKind.Image;
        if (load.IsImage)
            load.Files.Give(file.Location, file);
        Start(load, WebDocumentReader.Parse(file, document.Kind, _parserOptions));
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
        if (text is null)
            foreach (HtmlElement element in load.Document.DescendantElements())
                if (
                    element is { LocalName: "meta", IsSvg: false }
                    && "refresh".Equals(element.GetAttributeValue("http-equiv")?.Trim(), StringComparison.OrdinalIgnoreCase)
                    && element.GetAttributeValue("content") is { } content
                )
                {
                    text = content;
                    break;
                }
        if (text is null || RefreshOf(text) is not { } refresh)
            return;
        if (refresh.Href is { } href && WebReference.ScriptOf(href) is not null)
            return;
        _refresh = (_host.Now + refresh.After, refresh.Href);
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

    // Asks the host for the page a refresh leads to, once it is due. One that comes at once takes the place
    // of the page in the history, as in Chrome.
    private void RunRefresh()
    {
        if (_refresh is not { } refresh || _host.Now < refresh.At)
            return;
        _refresh = null;
        if (refresh.Href is { } href)
            Navigate(href, newWindow: false, mode: NavigationMode.Replace);
        else
            Navigate("", newWindow: false, mode: NavigationMode.Reload);
    }

    // With a network, a link opens a window of its own when it, or else the base element, names another than the page's.
    private bool OpensWindow(Load page, HtmlElement link)
    {
        if (!HasNetwork)
            return false;
        string target =
            link.GetAttributeValue("target") ?? page.Document.QuerySelector("base[target]")?.GetAttributeValue("target") ?? "";
        return target.Length > 0 && target.ToLowerInvariant() is not ("_self" or "_parent" or "_top");
    }

    private static bool HidesReferrer(HtmlElement? link) =>
        link?.GetAttributeValue("rel") is { } rel
        && rel.Split((char[])[' ', '\t', '\n', '\f', '\r'], StringSplitOptions.RemoveEmptyEntries)
            .Contains("noreferrer", StringComparer.OrdinalIgnoreCase);

    // The fragment an address moves the page to, when it leads to the page itself; null when it leaves it.
    private static string? OwnFragment(Load page, string address)
    {
        int hash = address.IndexOf('#');
        if (hash < 0)
            return null;
        PageIdentity identity = page.Identity;
        if (identity.IsWeb)
            return WebAddress.Parse(address, identity.BaseAddress) is { } to && identity.IsOwn(to) ? to.Fragment : null;
        string fragment = address[(hash + 1)..];
        if (hash == 0 && identity.HasOwnBase)
            return fragment;
        WebReference resolved = identity.ResolveLink(address);
        return resolved.Kind == WebReferenceKind.Local && resolved.Location == identity.FilePath ? fragment : null;
    }

    private static bool LeavesPage(Load page, string href) => OwnFragment(page, href.Trim()) is null;

    // The link is the element that names the address, if one does.
    private void Navigate(
        string href,
        bool newWindow,
        HtmlElement? link = null,
        NavigationMode mode = NavigationMode.Push,
        bool hidesReferrer = false
    )
    {
        if (_current is not { } page)
            return;
        PageIdentity identity = page.Identity;
        if (mode == NavigationMode.Reload)
            href = identity.IsWeb ? identity.Address + identity.Hash : identity.Location;
        if (WebReference.ScriptOf(href) is { } script)
        {
            // Another window would show nothing.
            if (!newWindow)
                RunLink(page, script, link);
            return;
        }
        if (WebReference.ObjectOf(href) is not null)
        {
            page.Runtime.Add(
                PageIssueKind.Script,
                "An object URL was not opened: only a link with a download attribute saves its file.",
                page.FileName
            );
            return;
        }
        string trimmed = WebAddress.Unbroken(href.Trim());
        if (!newWindow && mode != NavigationMode.Reload && OwnFragment(page, trimmed) is { } own)
        {
            MoveToFragment(page, own);
            return;
        }
        WebReference resolved = identity.ResolveLink(trimmed);
        WebAddress? address = resolved.Kind is WebReferenceKind.Web or WebReferenceKind.Network or WebReferenceKind.Refused
            ? WebAddress.Parse(trimmed, identity.BaseAddress)
            : null;
        if (identity.IsWeb && address is { Scheme: "file" })
        {
            page.Runtime.Add(
                PageIssueKind.File,
                $"Navigation to {WebReference.Shown(trimmed)} was refused: {ReportClassification.FileNotOpened}",
                page.FileName
            );
            return;
        }
        int hash = trimmed.IndexOf('#');
        string fragment = hash >= 0 ? trimmed[hash..] : "";
        string location = resolved.Kind switch
        {
            WebReferenceKind.Local => resolved.Location + fragment,
            // As a browser writes it: a host gives it to the system's shell, where quotes and spaces have another meaning.
            WebReferenceKind.Network or WebReferenceKind.Web => address?.ToString() ?? "about:blank",
            _ => resolved.Location.Length > 0 ? resolved.Location : trimmed,
        };
        WebNavigation? navigation = null;
        if (resolved.Kind is WebReferenceKind.Local or WebReferenceKind.Web)
            navigation = new WebNavigation
            {
                // A # of the file's name would begin the fragment.
                Address =
                    resolved.Kind == WebReferenceKind.Local && resolved.Location.Contains('#')
                        ? WebAddress.OfFile(resolved.Location) + fragment
                        : location,
                Initiator = identity.Initiator,
                Referrer =
                    hidesReferrer || HidesReferrer(link) ? null
                    // The page is asked for again as it was before.
                    : mode == NavigationMode.Reload
                        ? identity.Referrer is { Length: > 0 } before ? before
                            : null
                    : identity.SentReferrer,
                CacheMode = mode == NavigationMode.Reload ? NetworkCacheMode.Revalidate : NetworkCacheMode.Default,
                ReplacesEntry =
                    !newWindow && (mode != NavigationMode.Push || identity.IsWeb && location == identity.Address + identity.Hash),
            };
        Leave(new WebNavigationEventArgs(href, location, newWindow) { Navigation = navigation });
    }

    // The one way out of the page: the host goes there, opens a window or does nothing.
    private void Leave(WebNavigationEventArgs to)
    {
        if (!to.NewWindow)
            _leaving = null;
        NavigationRequested?.Invoke(this, to);
    }

    // Leaving the page at a script's request uses the user's activation up. A page without a network needs it, as every page
    // does to open a window; moving to a fragment of the page does not.
    private void NavigateFromScript(Load page, string href, NavigationMode mode = NavigationMode.Push, HtmlElement? link = null)
    {
        if (mode == NavigationMode.Reload)
            href = page.Identity.IsWeb ? page.Identity.Address : page.Identity.Location;
        bool newWindow = link is not null && OpensWindow(page, link);
        if (WebReference.ScriptOf(href) is not null || mode != NavigationMode.Reload && !newWindow && !LeavesPage(page, href))
        {
            Navigate(href, newWindow: false, link);
            ScrollNow(page);
            return;
        }
        if (!HasActivation && (newWindow || !HasNetwork))
        {
            page.Runtime.Add(
                PageIssueKind.Script,
                $"Navigation to {WebReference.Shown(href.Trim())} was refused: no click or key press led to it.",
                page.FileName
            );
            return;
        }
        if (newWindow)
        {
            _activatedAt = null;
            _opening = (page, href, HidesReferrer(link));
        }
        else
        {
            // Until the page has loaded that adds no entry to the history, unless the user did something.
            if (mode == NavigationMode.Push && !HasActivation && page.Scripting?.Dom.HasLoaded == false)
                mode = NavigationMode.Replace;
            _leaving = (page, href, mode, HidesReferrer(link));
        }
        if (!IsBusy)
            Leave();
    }
}

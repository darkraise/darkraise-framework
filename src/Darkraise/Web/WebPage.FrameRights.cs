using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

// What a frame may do beyond its own box. It leads the window elsewhere, opens another, saves a file or asks for another
// program only after a click or a key press in it; the user's act is one for the whole window, and what one page of it has
// had for the act no other has again. An act in a frame is one on the pages around it too, as in a browser, never the other
// way round.
public sealed partial class WebPage
{
    private const string NoAct = "no click or key press in the frame led to it";
    private const string Sandboxed = "the page is in a sandbox that does not allow it";

    private UserAct _lastAct = new();

    // What the user did last in the window, and what its pages have had for it.
    private UserAct Act
    {
        get => Root._lastAct;
        set => Root._lastAct = value;
    }

    // The user's act is used up, for every page of the window.
    private void SpendActivation() => Root.ForgetActivation();

    private void ForgetActivation()
    {
        _activatedAt = null;
        foreach (PageFrame frame in _current?.Frames ?? [])
            frame.Page.ForgetActivation();
    }

    private bool IsOfRootOrigin(Load page) =>
        _place is null || Root._current is { } root && root.Identity.Origin.Equals(page.Identity.Origin);

    // Where a target leads: another window, another page of this one, or with neither the page itself.
    private (bool NewWindow, WebPage? Window) RouteOf(string target)
    {
        switch (target.ToLowerInvariant())
        {
            case "" or "_self":
                return default;
            case "_blank":
                return (true, null);
            case "_parent":
                return (false, _place?.Owner);
            case "_top":
                return (false, _place is null ? null : Root);
        }
        if (target == WindowName)
            return default;
        return Root.TryFindFrame(target, out WebPage? found) ? (false, found) : (true, null);
    }

    // Why the page does not get what it asks for by leaving; null when it does.
    private string? RefusalOf(WebNavigationEventArgs to, bool isUsers)
    {
        if (_current is not { } page)
            return null;
        bool isFrame = _place is not null;
        SandboxAllows allows = page.Allows;
        SandboxAllows asked =
            to.NewWindow ? SandboxAllows.Popups
            : to.Program is not null ? SandboxAllows.Programs
            : to.Navigation is { DownloadName: not null } ? SandboxAllows.Downloads
            : SandboxAllows.None;
        if (asked != SandboxAllows.None)
            return !allows.HasFlag(asked) ? Sandboxed
                : isFrame && !isUsers ? NoAct
                : null;
        WebPage window = to.Window ?? this;
        if (ReferenceEquals(window, this))
            return null;
        if (window._place is null)
            return !allows.HasFlag(SandboxAllows.TopByUser) ? Sandboxed
                : !isUsers ? NoAct
                : window.IsUserLeaving ? "the user is leaving the page"
                : null;
        return MayLead(page, window) ? null : "it is a frame of another site";
    }

    // HTML §7.4.2.4, allowed by sandboxing to navigate: a frame in the page or, outside of a sandbox, one that a page of the
    // same origin holds.
    private bool MayLead(Load page, WebPage window)
    {
        for (WebPage? around = window; around is not null; around = around.Parent)
        {
            if (ReferenceEquals(around, this))
                return true;
            if (page.Allows == SandboxAllows.All && around._current?.Identity.Origin.Equals(page.Identity.Origin) == true)
                return true;
        }
        return false;
    }

    // The way out that the page was let through: a frame is loaded by the page around it, all else is the host's.
    private void Lead(Load page, WebNavigationEventArgs to)
    {
        WebPage window = to.Window ?? this;
        if (to is { NewWindow: true, Navigation: { } opened })
            to.Navigation = opened with
            {
                Allows = page.Allows.HasFlag(SandboxAllows.FreePopups) ? SandboxAllows.All : page.Allows,
            };
        // A step in the history has what its entry was left with.
        else if (to.Navigation is { Entry: null } next && window is { _place: null, _current.Entry.Document: { } shown })
            to.Navigation = next with { Allows = shown.Allows };
        if (
            to.NewWindow
            || to.Program is not null
            || to.Navigation is { DownloadName: not null }
            || window._place is not { } place
        )
        {
            WebPage root = Root;
            root.NavigationRequested?.Invoke(root, to);
        }
        else if (to.Navigation is { } navigation)
            place.Owner.Go(place, navigation);
        else if (to.Location.Split('#')[0] == "about:blank")
            ShowBlank(place, ReferenceEquals(this, place.Owner) || ReferenceEquals(this, window) && place.IsOwn);
    }

    // What the sandbox around the page leaves it, now and when its entry in the history was made.
    private static SandboxAllows AllowsOf(WebNavigation navigation) =>
        navigation.Allows & ((navigation.Entry ?? navigation.EntryElsewhere)?.Document.Allows ?? SandboxAllows.All);

    // Why a page that the host does not see as its own shows no message box.
    private string? RefusalOfMessage(Load page) =>
        !page.Allows.HasFlag(SandboxAllows.Modals) ? Sandboxed
        : !IsOfRootOrigin(page) ? "it is a frame of another site"
        : null;

    // A frame of another site writes the clipboard only when the page around it lets it, and may itself (Permissions Policy,
    // §9.7: the inherited policy).
    private bool MayWriteClipboard(Load page)
    {
        if (_place is not { } place)
            return true;
        if (place.Owner._current is not { } around || !place.Owner.MayWriteClipboard(around))
            return false;
        WebOrigin origin = page.Identity.Origin;
        WebOrigin own = around.Identity.Origin;
        return FramePolicy.Allows(
                place.Element.GetAttributeValue("allow"),
                "clipboard-write",
                origin,
                own,
                () =>
                    !place.Element.HasAttribute("srcdoc")
                    && WebAddress.Parse(place.Element.GetAttributeValue("src") ?? "", around.Identity.BaseAddress) is { } source
                        ? WebOrigin.Of(source.ToString())
                        : own
            ) ?? origin.Equals(own);
    }

    // Why a file that a server gives in a frame or a sandbox is not saved.
    private string? RefusalOfFile(Load load) =>
        !load.Allows.HasFlag(SandboxAllows.Downloads) ? Sandboxed
        : _place is not null && !load.IsUsers ? NoAct
        : null;

    // A page of the web says who may show it in a frame.
    private bool MayFrame(Load load, WebDocument document, WebAddress address)
    {
        IReadOnlyList<NetworkHeader> headers = document.Headers;
        var around = new List<WebOrigin>();
        for (WebPage? page = Parent; page is not null; page = page.Parent)
            if (page._current is { } shown)
                around.Add(shown.Identity.Origin);
        if (around.Count == 0)
            return true;
        var own = WebOrigin.Of(address.ToString());
        ReportFraming(load, document, address, own, around);
        return FramingRules.Allow(headers, own, around);
    }

    // A script leads another page of the window somewhere (its window's location).
    private void LeadOther(Load page, WebPage window, string href)
    {
        if (WebReference.ScriptOf(href) is not null)
        {
            RefuseToLeave(page, href, "a script does not run in another frame");
            return;
        }
        var terms = new LinkTerms(null, false, null, null) { Window = window };
        if (window.IsGone || WayTo(page, href, terms, NavigationMode.Replace, HasActivation) is not { } to)
            return;
        // Several frames can be led at once; the page's own way out is one, once the script has ended.
        if (window._place is null)
            LeaveLater(page, to);
        else
            Leave(to, HasActivation);
    }

    private static void PostFrom(Load page, WebPage window, PortMessage message, WebOrigin? required)
    {
        if (window.IsGone || window._current is not { Scripting.Dom: { } dom } there)
            return;
        if (required is not null && !required.Equals(there.Identity.Origin))
            page.Runtime.Add(
                PageIssueKind.Script,
                $"A message was not given: it is for {required}, and the page there is of {there.Identity.Origin}.",
                page.FileName
            );
        else if (!dom.QueueMessage(message))
            page.Runtime.Add(PageIssueKind.Limit, "A message was left out: too many wait there.", page.FileName);
    }

    private sealed partial class PageScripting
    {
        public WebPage Window => _page;

        public string WindowName
        {
            get => IsShown ? _page.WindowName : "";
            set
            {
                if (IsShown && _page._place is { } place)
                    place.Name = value;
            }
        }

        public IReadOnlyList<WebPage> Frames => [.. _load.Frames.Select(frame => frame.Page)];

        public WebPage? FrameOf(HtmlElement element) => _load.FrameOf(element)?.Page;

        public WebPage? FrameNamed(string name) => _load.Frames.Find(frame => frame.Name == name)?.Page;

        // The page of this window that a target names, null for another window.
        public WebPage? WindowFor(string target)
        {
            (bool opens, WebPage? window) = _page.RouteOf(target);
            return opens ? null : window ?? _page;
        }

        public bool IsOfOrigin(WebPage window) => window._current?.Identity.Origin.Equals(Identity.Origin) == true;

        public IReadOnlyList<DomBindings> PagesOfOrigin
        {
            get
            {
                var pages = new List<DomBindings>();
                var waiting = new Queue<WebPage>([_page.Root]);
                while (IsShown && waiting.TryDequeue(out WebPage? page))
                {
                    if (IsOfOrigin(page) && page.Dom is { } dom)
                        pages.Add(dom);
                    foreach (WebPage frame in page.FramePages)
                        waiting.Enqueue(frame);
                }
                return pages;
            }
        }

        public void Post(WebPage window, PortMessage message, WebOrigin? required)
        {
            if (IsShown)
                PostFrom(_load, window, message, required);
        }

        public void TellLimit(string message) => Report(PageIssueKind.Limit, message);

        public void Lead(WebPage window, string href)
        {
            if (IsShown)
                _page.LeadOther(_load, window, href);
            Engine.Realm.Interpreter.RequestCheck();
        }

        public void FocusWindow(WebPage window)
        {
            if (IsShown && _load.Frames.Find(frame => ReferenceEquals(frame.Page, window)) is { } frame)
                Focus(frame.Element, scroll: false);
        }
    }
}

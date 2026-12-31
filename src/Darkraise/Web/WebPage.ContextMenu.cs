using Darkraise.Css;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

// What a host needs for a menu of its own over the page, and to say where the link under the pointer leads.
public sealed partial class WebPage
{
    /// <summary>
    /// Raised when the secondary button was released on the page and no listener of its script cancelled the
    /// <c>contextmenu</c> event: the host may open a menu.
    /// </summary>
    public event EventHandler<WebContextMenuEventArgs>? ContextMenuRequested;

    /// <summary>
    /// Gets where the link under the pointer leads, as <see cref="WebNavigationEventArgs.Location"/> tells it: a web address, a
    /// local path or an address of another program. Null without a link, or for one that leads nowhere.
    /// </summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    public string? HoveredLink
    {
        get
        {
            CheckAccess();
            if (_pointerFrame is { } frame)
                return frame.Shown.HoveredLink;
            return _pointer is null || _overIsGone || _current is not { } page ? null : LocationOf(page, LinkOver(_over));
        }
    }

    private static HtmlElement? LinkOver(HtmlElement? element) => element?.Closest("a[href], area[href]");

    private static string? LocationOf(Load page, HtmlElement? link) =>
        link?.GetAttributeValue("href") is { } href
        && WebReference.ScriptOf(href) is null
        && page.Identity.DestinationOf(href)
            is { Kind: PageDestinationKind.Web or PageDestinationKind.File or PageDestinationKind.Program } to
            ? to.Location
            : null;

    private void AskForMenu(Load page, HtmlElement clicked)
    {
        if (ContextMenuRequested is not { } asked)
            return;
        HtmlElement? link = LinkOver(clicked);
        string? location = LocationOf(page, link);
        // A script may change the link while the menu is open: it leads where it led when the user saw it.
        LinkTerms terms = link is null
            ? default
            : TermsOf(page, link) with
            {
                NewWindow = true,
                Window = null,
                InBackground = true,
            };
        WebNavigationEventArgs? to = location is null
            ? null
            : WayTo(page, link!.GetAttributeValue("href")!, terms, NavigationMode.Push, isUsers: true);
        asked(
            this,
            new WebContextMenuEventArgs(
                location,
                () =>
                {
                    CheckAccess();
                    if (to is null || !IsLive(page))
                        return;
                    // Choosing it is an act of the user, as a middle click is.
                    Act = new UserAct();
                    Activate();
                    Handle(() =>
                    {
                        if (terms.DownloadName is null || TakesSave(page))
                            Leave(to, isUsers: true);
                        return true;
                    });
                }
            )
        );
    }
}

/// <summary>What the user opened a menu on.</summary>
public sealed class WebContextMenuEventArgs : EventArgs
{
    private readonly Action _openLink;

    internal WebContextMenuEventArgs(string? link, Action openLink) => (Link, _openLink) = (link, openLink);

    /// <summary>Gets where the link leads (<see cref="WebPage.HoveredLink"/>); null when there is none.</summary>
    public string? Link { get; }

    /// <summary>
    /// Follows the link in another window, as a middle click does: <see cref="WebPage.NavigationRequested"/> is raised with where
    /// <see cref="Link"/> leads, whatever a script has made of the link since. It does nothing when the page is gone by then.
    /// </summary>
    public void OpenLink() => _openLink();
}

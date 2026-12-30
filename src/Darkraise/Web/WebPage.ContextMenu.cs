using Darkraise.Css;
using Darkraise.Text.Html.Core;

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
        asked(
            this,
            new WebContextMenuEventArgs(
                location,
                () =>
                {
                    CheckAccess();
                    if (location is null || !IsLive(page))
                        return;
                    // Choosing it is an act of the user, as a middle click is.
                    _act = new UserAct();
                    Activate();
                    Handle(() =>
                    {
                        FollowLink(page, link!, newWindow: true);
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
    /// Follows the link in another window, as a middle click does: <see cref="WebPage.NavigationRequested"/> is raised. It does
    /// nothing when the page is gone by then.
    /// </summary>
    public void OpenLink() => _openLink();
}

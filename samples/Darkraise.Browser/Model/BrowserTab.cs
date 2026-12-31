using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Browser.Model;

/// <summary>
/// One tab: what it shows in its state, and what happens to it. The window tells it what its web view did and what the user
/// asked for, and shows it again on <see cref="Changed"/>. It knows no control: who calls <see cref="Go(AddressTarget)"/> also
/// makes the web view go there. It belongs to the window's thread.
/// </summary>
public sealed class BrowserTab
{
    private sealed record Place(TabState State, string Address, string PageTitle = "", TabFailure? Failure = null)
    {
        public ReadOnlyMemory<byte>? Icon { get; init; }

        public bool HasStopped { get; init; }

        // The page is shown and its files are still on their way.
        public bool IsArriving { get; init; }

        // Where to go when the address, asked for again, does not answer either.
        public string? Fallback { get; init; }
    }

    private static readonly Place Start = new(TabState.Empty, "");

    private Place _place = Start;

    // What the user left for the start page, to which Back returns.
    private Place? _left;
    private string? _asked;
    private string? _fallback;
    private bool _isAskedByPage;
    private bool _canGoBack;
    private bool _canGoForward;
    private string? _draft;

    /// <summary>Raised after any property has changed.</summary>
    public event EventHandler? Changed;

    /// <summary>Gets the tab whose page opened this one; null for one that the user opened.</summary>
    public BrowserTab? Opener { get; init; }

    /// <summary>Gets whether the tab is gone from its window; what still happens to it then changes nothing.</summary>
    public bool IsClosed { get; private set; }

    /// <summary>Gets the state.</summary>
    public TabState State => _asked is null ? _place.State : TabState.Loading;

    /// <summary>Gets what stands in the page area; while the tab loads, what stood there before.</summary>
    public TabArea Area =>
        _place.State switch
        {
            TabState.Empty => TabArea.StartPage,
            TabState.Loaded => TabArea.Page,
            _ => TabArea.Error,
        };

    /// <summary>
    /// Gets the address that the address bar stands for, to go to, to copy and to keep as a bookmark; empty for the start page.
    /// While the tab loads it is the one asked for, but where a page leads by itself or by a link it is that of the page still
    /// shown, which could else pass its own content off as another site's.
    /// </summary>
    public string Address =>
        Waiting ?? (_asked is { } asked && (!_isAskedByPage || _place.State == TabState.Empty) ? asked : _place.Address);

    /// <summary>
    /// Gets the address that the tab goes to once it is shown, as one that was brought back has it; null for none. Until then it
    /// loads nothing.
    /// </summary>
    public string? Waiting { get; private set; }

    /// <summary>
    /// Gets the address to open the tab with again, now or at the next start; empty for none. One that a page led to and that is
    /// in the local network is none, for opening it would be the user's own wish; nor is one that a page leads to now, before it
    /// is known where that is.
    /// </summary>
    public string AddressToKeep =>
        _place.Failure?.Failure == NetworkFailure.RefusedLocalNetwork || _isAskedByPage && _place.State == TabState.Empty
            ? ""
            : Address;

    /// <summary>
    /// Gets what the address bar shows: the <see cref="Draft"/>, or else <see cref="Address"/> made safe to show, whole.
    /// </summary>
    public string BarText => _draft ?? DisplayText.Editable(Address);

    /// <summary>
    /// Gets whether the start page covers a page, to which Back leads. That page runs on, but nobody sees it: where it leads and what
    /// it asks for is not followed.
    /// </summary>
    public bool CoversPage => _place.State == TabState.Empty && _left is not null;

    /// <summary>
    /// Gets or sets what the user has typed into the address bar and not sent, which stays with the tab while another one is
    /// shown; null for nothing.
    /// </summary>
    public string? Draft
    {
        get => _draft;
        set
        {
            if (IsClosed || _draft == value)
                return;
            _draft = value;
            RaiseChanged();
        }
    }

    /// <summary>Gets the mark beside the address.</summary>
    public SecurityMark Security
    {
        get
        {
            if (_draft is not null || Address != _place.Address)
                return SecurityMark.None;
            if (_place.State == TabState.CertificateError)
                return SecurityMark.NotTrusted;
            if (_place.State != TabState.Loaded)
                return SecurityMark.None;
            return WebOrigin.Of(_place.Address).Scheme switch
            {
                "https" => SecurityMark.Secure,
                "http" => SecurityMark.NotSecure,
                _ => Uri.TryCreate(_place.Address, UriKind.Absolute, out Uri? address) && address.IsFile
                    ? SecurityMark.File
                    : SecurityMark.None,
            };
        }
    }

    /// <summary>
    /// Gets the title, one line and never empty: the page's or its address; the host's name where there is no page; that of the
    /// page before while another one loads.
    /// </summary>
    public string Title
    {
        get
        {
            if (_place.State == TabState.Loaded)
                return _place.PageTitle is { Length: > 0 } title ? title : DisplayText.Address(_place.Address);
            string address = Waiting ?? (_place.State == TabState.Empty && _asked is not null ? _asked : _place.Address);
            if (address.Length == 0)
                return "New tab";
            return DisplayText.Host(address) is { Length: > 0 } host ? host : DisplayText.Address(address);
        }
    }

    /// <summary>Gets the icon. A tab that loads shows its progress in place of it.</summary>
    public TabIcon Icon =>
        _place switch
        {
            { State: TabState.Empty } when Waiting is null => TabIcon.StartPage,
            { State: not (TabState.Empty or TabState.Loaded) } => TabIcon.Warning,
            { Icon: not null } => TabIcon.Site,
            _ => Uri.TryCreate(Address, UriKind.Absolute, out Uri? address) && address.IsFile ? TabIcon.File : TabIcon.Globe,
        };

    /// <summary>Gets the page's own icon as it came, an image file that is not trusted; null without one.</summary>
    public ReadOnlyMemory<byte>? SiteIcon => _place.Icon;

    /// <summary>
    /// Gets how far the load is, from 0 to 1 and never less than before in one load, which goes on until the files of the page
    /// shown are there; null while nothing loads.
    /// </summary>
    public double? Progress { get; private set; }

    /// <summary>Gets what stands in place of the page; null unless <see cref="Area"/> is <see cref="TabArea.Error"/>.</summary>
    public ErrorPage? Error => _place.Failure is { } failure ? ErrorText.Of(failure) : null;

    /// <summary>
    /// Gets whether the page gave up because its layout took too long: a bar says "This page stopped updating", with Reload.
    /// </summary>
    public bool HasStoppedUpdating => _asked is null && _place.HasStopped;

    /// <summary>Gets whether Back is on.</summary>
    public bool CanGoBack => _place.State == TabState.Empty && _left is not null || _canGoBack;

    /// <summary>Gets whether Forward is on.</summary>
    public bool CanGoForward => (_place.State != TabState.Empty || _left is null) && _canGoForward;

    /// <summary>Gets whether Reload is on. It is one button with Stop, which is on while the tab loads.</summary>
    public bool CanReload => State is not (TabState.Empty or TabState.Loading);

    /// <summary>Gets whether Stop is on: the tab loads, or the page shown still reads its files.</summary>
    public bool CanStop => State == TabState.Loading || _place.IsArriving;

    /// <summary>The user goes somewhere by the address bar or the search box.</summary>
    /// <param name="target">Where to.</param>
    public void Go(AddressTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        Go(target.Address, byPage: false, target.Fallback);
    }

    /// <summary>The tab goes to an address: a bookmark, a reload, a step in the history, or where a page leads.</summary>
    /// <param name="address">The address.</param>
    /// <param name="byPage">Whether a page leads there, by a link, a form or a script.</param>
    public void Go(string address, bool byPage = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(address);
        Go(address, byPage, fallback: null);
    }

    /// <summary>
    /// The tab goes to its address again: by Reload, or by itself when the computer is online. One that was typed without a scheme
    /// still has its http address to go to when nothing answers.
    /// </summary>
    /// <param name="byItself">Whether the user did not ask for it, so that what they are typing stays.</param>
    public void GoAgain(bool byItself = false)
    {
        if (CanReload)
            Go(Address, byPage: false, _place.Fallback, keepsDraft: byItself);
    }

    /// <summary>The load is under way (<c>WebView.ProgressChanged</c>).</summary>
    /// <param name="progress">How far it is.</param>
    public void ShowProgress(WebLoadProgress progress)
    {
        if (IsClosed || !CanStop)
            return;
        double share = progress.Stage switch
        {
            WebLoadStage.Receiving when progress.BytesExpected is > 0 and var expected => 0.1
                + 0.4 * Math.Min(1, (double)progress.BytesReceived / expected),
            // Half of the way at 64 KiB, about what the markup of a page has.
            WebLoadStage.Receiving => 0.1 + 0.4 * progress.BytesReceived / (progress.BytesReceived + 65536.0),
            WebLoadStage.LoadingFiles when progress.FilesAsked > 0 => 0.5 + 0.45 * progress.FilesRead / progress.FilesAsked,
            WebLoadStage.LoadingFiles => 0.5,
            _ => 0,
        };
        if (share <= Progress)
            return;
        Progress = share;
        RaiseChanged();
    }

    /// <summary>A page is there (<c>WebView.Loaded</c>).</summary>
    /// <param name="address">Its final address.</param>
    /// <param name="title">Its title, which may be empty.</param>
    /// <param name="isArriving">Whether its files are still on their way, until <see cref="ShowComplete"/>.</param>
    public void ShowLoaded(string address, string title, bool isArriving = false)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(title);
        if (!IsClosed)
            Arrive(new Place(TabState.Loaded, address, DisplayText.Line(title)) { IsArriving = isArriving });
    }

    /// <summary>The files of the page shown are there, or have failed (<c>WebView.Completed</c>).</summary>
    public void ShowComplete()
    {
        if (_asked is null)
            Progress = null;
        ChangePage(page => page with { IsArriving = false });
    }

    /// <summary>The address gave no page (<c>WebView.LoadFailed</c> without <c>KeepsPage</c>).</summary>
    /// <param name="failure">Why.</param>
    /// <returns>
    /// The http address to go to next, for a text typed without a scheme when nothing answers over https: the tab still loads. Null
    /// when the tab shows the failure. A bad certificate never gives one.
    /// </returns>
    public string? Fail(TabFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        if (IsClosed)
            return null;
        // Not when https answered and led on to a server that does not.
        string? fallback = _asked is { } asked && WebOrigin.Of(failure.Address).Equals(WebOrigin.Of(asked)) ? _fallback : null;
        if (
            fallback is not null
            && failure.Failure is NetworkFailure.ConnectionFailed or NetworkFailure.TimedOut or NetworkFailure.NoEncryption
        )
        {
            Go(fallback, byPage: false, fallback: null, keepsDraft: true);
            return fallback;
        }
        TabState state = failure.Failure switch
        {
            NetworkFailure.Offline => TabState.Offline,
            NetworkFailure.Certificate => TabState.CertificateError,
            _ => TabState.Failed,
        };
        // A bad certificate leads to no address without one.
        Arrive(
            new Place(state, failure.Address, Failure: failure)
            {
                Fallback = state == TabState.CertificateError ? null : fallback,
            }
        );
        return null;
    }

    /// <summary>
    /// The user stopped the load; called after <c>WebView.StopLoading</c>, it does nothing when that gave a page. The tab shows
    /// what it did before; one that had nothing keeps the address in the bar.
    /// </summary>
    public void Stop()
    {
        if (_asked is not { } asked || IsClosed)
            return;
        EndLoad();
        if (_place.State == TabState.Empty)
            _draft = DisplayText.Editable(asked);
        RaiseChanged();
    }

    /// <summary>
    /// The load ended without a page and without a failure to show: the server had no content (204), the step was within the page,
    /// or a file to save could not be had (<c>KeepsPage</c>). The tab is as it was before.
    /// </summary>
    public void KeepPage()
    {
        if (_asked is null || IsClosed)
            return;
        EndLoad();
        RaiseChanged();
    }

    /// <summary>The address gave a file to save (<c>WebView.DownloadRequested</c>): the tab is as it was before.</summary>
    /// <returns>Whether to close the tab, because a page opened it for the file alone.</returns>
    public bool TakeDownload()
    {
        KeepPage();
        return Opener is not null && _place.State == TabState.Empty && _left is null;
    }

    /// <summary>The page shown has another title (<c>WebView.TitleChanged</c>).</summary>
    /// <param name="title">The title.</param>
    public void ShowTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        string line = DisplayText.Line(title);
        ChangePage(page => page with { PageTitle = line });
    }

    /// <summary>The history has changed (<c>WebView.HistoryChanged</c>), and with it perhaps the address of the page shown.</summary>
    /// <param name="address">The address of the page shown; null for none.</param>
    /// <param name="canGoBack">Whether a step back leads anywhere.</param>
    /// <param name="canGoForward">Whether a step forward leads anywhere.</param>
    public void ShowHistory(string? address, bool canGoBack, bool canGoForward)
    {
        if (IsClosed)
            return;
        bool isChanged = (_canGoBack, _canGoForward) != (canGoBack, canGoForward);
        (_canGoBack, _canGoForward) = (canGoBack, canGoForward);
        if (!(address is not null && ChangePage(page => page with { Address = address })) && isChanged)
            RaiseChanged();
    }

    /// <summary>The icon of a page is there. It is left out when the tab shows a page of another origin by now.</summary>
    /// <param name="pageAddress">The address of the page it was asked for.</param>
    /// <param name="image">The image file.</param>
    public void ShowIcon(string pageAddress, ReadOnlyMemory<byte> image)
    {
        ArgumentNullException.ThrowIfNull(pageAddress);
        ChangePage(page =>
            WebOrigin.Of(page.Address).Equals(WebOrigin.Of(pageAddress)) || page.Address == pageAddress
                ? page with
                {
                    Icon = image,
                }
                : page
        );
    }

    /// <summary>The page's report says that it stopped updating.</summary>
    public void ShowStopped() => ChangePage(page => page with { HasStopped = true });

    /// <summary>
    /// The user goes to the start page. A load is given up: the caller stops the web view. What was shown is kept under it, and
    /// Back leads there (<see cref="ReturnToPage"/>).
    /// </summary>
    public void ShowStart()
    {
        if (IsClosed)
            return;
        EndLoad();
        _draft = null;
        if (_place.State != TabState.Empty)
            (_left, _place) = (_place, Start);
        RaiseChanged();
    }

    /// <summary>Leaves the start page for what was shown before it. Back asks this first, and the web view when it is false.</summary>
    /// <returns>Whether there was such a thing.</returns>
    public bool ReturnToPage()
    {
        if (IsClosed || _place.State != TabState.Empty || _left is not { } left)
            return false;
        EndLoad();
        (_place, _left, _draft) = (left, null, null);
        RaiseChanged();
        return true;
    }

    /// <summary>Brings back a tab, still empty, that goes to its address when it is shown.</summary>
    internal static BrowserTab For(string address) => new() { Waiting = address };

    /// <summary>The tab has left its window (<see cref="BrowserWindowModel.Close"/>).</summary>
    internal void Close() => IsClosed = true;

    private void Go(string address, bool byPage, string? fallback, bool keepsDraft = false)
    {
        if (IsClosed)
            return;
        (_asked, _isAskedByPage, _fallback, Waiting) = (address, byPage, fallback, null);
        // What the user is typing is not taken away by a page.
        if (!byPage && !keepsDraft)
            _draft = null;
        Progress = 0;
        RaiseChanged();
    }

    private void Arrive(Place place)
    {
        // A draft belongs to a load that a page began, and outlives it.
        double? progress = place.IsArriving ? Progress : null;
        EndLoad();
        (_place, _left, Progress) = (place, null, progress);
        RaiseChanged();
    }

    private void EndLoad() => (_asked, _isAskedByPage, _fallback, Progress) = (null, false, null, null);

    private bool ChangePage(Func<Place, Place> change)
    {
        Place page = _left ?? _place;
        if (IsClosed || page.State != TabState.Loaded || change(page) is var changed && changed == page)
            return false;
        if (_left is null)
            _place = changed;
        else
            _left = changed;
        RaiseChanged();
        return true;
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
}

using Darkraise.Browser.Model;
using Darkraise.Browser.Platform;
using Darkraise.Web.Networking;
using Darkraise.Win32UI.Controls.Web;

namespace Darkraise.Browser.Views;

/// <summary>
/// The tabs with their pages, joined to the network, the profile and the computer. It has no control but the web views, and the
/// window shows it again on <see cref="Changed"/>. It belongs to the window's thread.
/// </summary>
internal sealed class BrowserSession : IDisposable
{
    private readonly Dictionary<BrowserTab, TabPage> _pages = [];
    private bool _isBringingBack;
    private bool _isKeeping;

    public BrowserSession(BrowserProfile profile, IPageNetwork network, IBrowserHost host)
    {
        (Profile, Network, Host) = (profile, network, host);
        Tabs.TabsChanged += (_, _) => OnTabsChanged();
        Tabs.ActiveTabChanged += (_, _) =>
        {
            Wake();
            RaiseChanged();
        };
        profile.Settings.Changed += OnSettingsChanged;
        host.CameOnline += OnCameOnline;
    }

    /// <summary>Raised when something that the window shows has changed.</summary>
    public event Action? Changed;

    /// <summary>Raised when a page got the control that shows it.</summary>
    public event Action<TabPage>? PageMade;

    /// <summary>Raised when a tab has closed; its page ends after this.</summary>
    public event Action<TabPage>? PageClosed;

    public BrowserProfile Profile { get; }

    /// <summary>The network of all tabs.</summary>
    public IPageNetwork Network { get; }

    public IBrowserHost Host { get; }

    public BrowserWindowModel Tabs { get; } = new();

    /// <summary>
    /// The tabs of the last time, when the browser broke off then: one of them may be why, so the user is asked before they open
    /// again. Null for none, and once the user has answered.
    /// </summary>
    public Session? OfferedTabs { get; private set; }

    /// <summary>Whether the browser ends: its pages are gone, and nothing more is shown.</summary>
    public bool IsDisposed { get; private set; }

    /// <summary>Gets the time by which a click counts (<see cref="ClickGuard"/>).</summary>
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>Gets where pages put their large files while they use them; null for the system's temporary folder.</summary>
    public string? PageFolder { get; init; }

    /// <summary>Makes a web view; a test makes one without Direct2D.</summary>
    public Func<WebView> MakeView { get; init; } = () => new WebView();

    /// <summary>The page of the tab shown; null when the last tab is gone.</summary>
    public TabPage? Active => Tabs.ActiveTab is { } tab ? PageOf(tab) : null;

    public TabPage PageOf(BrowserTab tab)
    {
        if (_pages.TryGetValue(tab, out TabPage? page))
            return page;
        _pages[tab] = page = new TabPage(this, tab);
        page.Changed += RaiseChanged;
        return page;
    }

    /// <summary>Opens the first tabs: those of the last time when the user wants that, or else the start page.</summary>
    public void Start()
    {
        LastSession last = Profile.Session;
        bool opens = Profile.Settings.Values.OpensLastTabs;
        if (last.HasBrokenOff && !Profile.IsShared)
            OfferedTabs = last.Before;
        else
            BringBack(last.Before, opens && !Profile.IsShared);
        if (Tabs.Tabs.Count == 0)
            OpenTab();
        if (Profile.IsShared && opens && last.Before.Tabs.Count > 0)
            Host.Notify(
                "Another Darkraise Browser uses this profile, so the last tabs were not opened. Ctrl+Shift+T brings them back.",
                isError: false
            );
    }

    /// <summary>Answers whether <see cref="OfferedTabs"/> are to be opened. If not, "Reopen closed tab" still brings them back.</summary>
    public void AnswerOffer(bool opens)
    {
        if (OfferedTabs is not { } offered)
            return;
        OfferedTabs = null;
        BrowserTab? unused = Active is { IsUnused: true } active ? active.Tab : null;
        BringBack(offered, opens);
        if (opens && unused is not null)
            Tabs.Close(unused);
        RaiseChanged();
    }

    /// <summary>Opens a tab with the start page.</summary>
    public TabPage OpenTab(bool activate = true, BrowserTab? opener = null) => PageOf(Tabs.Open(activate, opener));

    /// <summary>Opens a tab again that was closed last, or the tabs that are offered.</summary>
    public void Reopen()
    {
        if (OfferedTabs is not null)
            AnswerOffer(opens: true);
        else
            Tabs.TryReopen(out _, out _);
    }

    /// <summary>Whether <see cref="Reopen"/> has something to open.</summary>
    public bool CanReopen => OfferedTabs is not null || Tabs.CanReopen;

    /// <summary>Shows a tab that is open already, in place of what the user typed in this one.</summary>
    public void SwitchTo(BrowserTab tab)
    {
        if (Active is not { } from || from.Tab == tab)
            return;
        from.Tab.Draft = null;
        Tabs.Activate(tab);
        if (from.IsUnused)
            Tabs.Close(from.Tab);
    }

    /// <summary>Goes in the tab shown where a text leads that the user typed: to an address, a file or a search.</summary>
    /// <returns>Whether it leads anywhere.</returns>
    public bool GoTo(string text)
    {
        if (AddressText.Read(text, Profile.Settings.Values) is not { } target)
            return false;
        return Opens(target) && Go(target, inNewTab: false);
    }

    /// <summary>
    /// Opens an address or a file that was dropped, picked or given on the command line, in the tab shown when that is empty, or else
    /// in a new one. Whatever it is, no server of searches hears of it.
    /// </summary>
    public void OpenPlace(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;
        if (AddressText.ReadPlace(text, Profile.Settings.Values) is not { } target)
            Host.Notify($"\"{DisplayText.Line(text)}\" is neither a file nor an address", isError: true);
        else if (Opens(target))
            Go(target, inNewTab: true);
    }

    private bool Opens(AddressTarget target)
    {
        if (target.Kind != AddressKind.OtherComputer)
            return true;
        Host.Notify("Files on other computers cannot be opened", isError: true);
        return false;
    }

    private bool Go(AddressTarget target, bool inNewTab)
    {
        (Active is { } active && (!inNewTab || active.IsUnused) ? active : OpenTab()).Go(target);
        return true;
    }

    /// <summary>Shows a page of the browser itself: the tab that has it, the tab shown when it is empty, or a new one.</summary>
    public void Show(InnerPage inner)
    {
        if (_pages.Values.FirstOrDefault(page => page.Inner == inner) is { } shown)
        {
            Tabs.Activate(shown.Tab);
            return;
        }
        (Active is { IsUnused: true } active ? active : OpenTab()).Inner = inner;
    }

    /// <summary>Saves the answer to a request the user has agreed to.</summary>
    public async Task SaveAsync(NetworkResponse answer, string name)
    {
        SettingsValues settings = Profile.Settings.Values;
        string folder = settings.DownloadFolder ?? Host.DownloadsFolder;
        if (settings.AsksWhereToSave)
        {
            string? place;
            try
            {
                place = await Host.PickPlaceAsync(folder, name);
            }
            catch
            {
                answer.Dispose();
                throw;
            }
            if (IsDisposed || place is null || Path.GetDirectoryName(place) is not { Length: > 0 } chosen)
            {
                answer.Dispose();
                return;
            }
            (folder, name) = (chosen, Path.GetFileName(place));
        }
        DownloadItem item = Profile.Downloads.Start(answer, folder, name);
        if (item.State == DownloadState.Failed)
            Host.Notify($"{DisplayText.Line(item.Name)} could not be saved: {item.Reason}", isError: true);
    }

    /// <summary>Lets the pages of a site ask the servers of this computer and of its local network.</summary>
    public void AllowLocalNetwork(WebOrigin origin) => (Network as HttpPageNetwork)?.AllowLocalNetwork(origin);

    /// <summary>Removes the history, the closed tabs, the cookies, what sites stored, which want https alone, the cache and who may use the local network.</summary>
    /// <returns>Whether all of it is gone from the disk too.</returns>
    public async Task<bool> ClearBrowsingDataAsync()
    {
        OfferedTabs = null;
        Tabs.ForgetClosed();
        (Network as HttpPageNetwork)?.Clear();
        bool isGone = await Profile.ClearAsync(BrowsingData.History | BrowsingData.Cookies);
        // The tabs that are open stay, also for the next start.
        RaiseChanged();
        return isGone;
    }

    /// <summary>Saves what the network has of the sites: the cookies, and which of them want https alone.</summary>
    public void SaveSites()
    {
        if (Network is not HttpPageNetwork network)
            return;
        Profile.Cookies.Save(network.ExportCookies());
        Profile.StrictHosts.Save(network.ExportStrictHosts());
    }

    /// <summary>Gives the profile what the next start needs. The browser ends after this.</summary>
    public void KeepLast()
    {
        if (OfferedTabs is { } offered)
            Profile.Session.KeepOffered(WithTabs(offered));
        else
            KeepTabs();
        SaveSites();
    }

    // The user has not said whether the tabs offered are to be opened, so that they are offered again. Those of now come with them when
    // the tabs of the last time are to open, and wait for "Reopen closed tab" when not.
    private Session WithTabs(Session offered)
    {
        Session now = Tabs.TakeSession();
        return Profile.Settings.Values.OpensLastTabs
            ? offered with
            {
                Tabs = [.. offered.Tabs, .. now.Tabs],
                Closed = [.. offered.Closed, .. now.Closed],
            }
            : offered with
            {
                Closed = [.. offered.Closed, .. now.Closed, .. now.Tabs],
            };
    }

    public void Dispose()
    {
        if (IsDisposed)
            return;
        IsDisposed = true;
        Profile.Settings.Changed -= OnSettingsChanged;
        Host.CameOnline -= OnCameOnline;
        foreach (TabPage page in _pages.Values)
            page.Dispose();
        _pages.Clear();
    }

    internal void RaisePageMade(TabPage page) => PageMade?.Invoke(page);

    private void RaiseChanged()
    {
        Changed?.Invoke();
        if (_isKeeping || IsDisposed)
            return;
        // Once for all that happens until the window's thread is free.
        _isKeeping = true;
        Host.Post(() =>
        {
            _isKeeping = false;
            KeepTabs();
        });
    }

    // While the user has not answered, the file keeps the tabs that are offered.
    private void KeepTabs()
    {
        if (!IsDisposed && OfferedTabs is null)
            Profile.Session.Save(Tabs.TakeSession());
    }

    private void BringBack(Session session, bool opens)
    {
        _isBringingBack = true;
        try
        {
            Tabs.Restore(session, opens);
        }
        finally
        {
            _isBringingBack = false;
        }
        Wake();
    }

    // A tab that was brought back loads when it is shown.
    private void Wake()
    {
        if (!_isBringingBack && Tabs.ActiveTab is { Waiting: { } address } tab)
            PageOf(tab).Go(address);
    }

    private void OnTabsChanged()
    {
        foreach (TabPage page in _pages.Values.Where(page => page.Tab.IsClosed).ToArray())
        {
            _pages.Remove(page.Tab);
            PageClosed?.Invoke(page);
            page.Dispose();
        }
        RaiseChanged();
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        SettingsValues settings = Profile.Settings.Values;
        if (Network is HttpPageNetwork network)
            (network.SendsDoNotTrack, network.ChecksRevocation) = (settings.SendsDoNotTrack, settings.ChecksRevocation);
        foreach (TabPage page in _pages.Values)
            page.TakeSettings(settings);
        Changed?.Invoke();
    }

    private void OnCameOnline()
    {
        foreach (TabPage page in _pages.Values.ToArray())
            if (page.Tab.State == TabState.Offline)
                page.Reload(byItself: true);
    }
}

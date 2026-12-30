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
    private readonly Dictionary<string, double> _zooms = new(StringComparer.Ordinal);
    private bool _isDisposed;

    public BrowserSession(BrowserProfile profile, IPageNetwork network, IBrowserHost host)
    {
        (Profile, Network, Host) = (profile, network, host);
        Tabs.TabsChanged += (_, _) => OnTabsChanged();
        Tabs.ActiveTabChanged += (_, _) => Changed?.Invoke();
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

    /// <summary>Makes a web view; a test makes one without Direct2D.</summary>
    public Func<WebView> MakeView { get; init; } = () => new WebView();

    /// <summary>The page of the tab shown; null when the last tab is gone.</summary>
    public TabPage? Active => Tabs.ActiveTab is { } tab ? PageOf(tab) : null;

    public TabPage PageOf(BrowserTab tab)
    {
        if (_pages.TryGetValue(tab, out TabPage? page))
            return page;
        _pages[tab] = page = new TabPage(this, tab);
        page.Changed += () => Changed?.Invoke();
        return page;
    }

    /// <summary>Opens a tab with the start page.</summary>
    public TabPage OpenTab(bool activate = true, BrowserTab? opener = null) => PageOf(Tabs.Open(activate, opener));

    /// <summary>Opens a tab again that was closed last.</summary>
    public void Reopen()
    {
        if (Tabs.TryReopen(out BrowserTab? tab, out string? address))
            PageOf(tab).Go(address);
    }

    /// <summary>
    /// Goes where a text leads: one that was typed, dropped or given on the command line. An empty tab takes it, or else a new one
    /// when <paramref name="inNewTab"/> is set.
    /// </summary>
    public void GoTo(string text, bool inNewTab)
    {
        if (AddressText.Read(text, Profile.Settings.Values) is not { } target)
            return;
        TabPage page = Active is { } active && (!inNewTab || active.IsUnused) ? active : OpenTab();
        page.Go(target);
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
            if (_isDisposed || place is null || Path.GetDirectoryName(place) is not { Length: > 0 } chosen)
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
    public void AllowLocalNetwork(string address) => (Network as HttpPageNetwork)?.AllowLocalNetwork(WebOrigin.Of(address));

    /// <summary>Removes the history, the closed tabs, the cookies and the cache.</summary>
    public async Task ClearBrowsingDataAsync()
    {
        Tabs.ForgetClosed();
        (Network as HttpPageNetwork)?.Clear();
        await Profile.History.ClearAsync();
        await Profile.Cookies.ClearAsync();
    }

    public void SaveCookies()
    {
        if (Network is HttpPageNetwork network)
            Profile.Cookies.Save(network.ExportCookies());
    }

    /// <summary>The zoom the user gave the pages of a site, for as long as the browser runs.</summary>
    public double ZoomOf(string address) => _zooms.GetValueOrDefault(ZoomKey(address), 1);

    public void KeepZoom(string address, double zoom)
    {
        if (zoom == 1)
            _zooms.Remove(ZoomKey(address));
        else
            _zooms[ZoomKey(address)] = zoom;
    }

    public void Dispose()
    {
        if (_isDisposed)
            return;
        _isDisposed = true;
        Profile.Settings.Changed -= OnSettingsChanged;
        Host.CameOnline -= OnCameOnline;
        foreach (TabPage page in _pages.Values)
            page.Dispose();
        _pages.Clear();
    }

    internal void RaisePageMade(TabPage page) => PageMade?.Invoke(page);

    // All files of this computer share one zoom.
    private static string ZoomKey(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) && !uri.IsFile ? uri.Authority : "";

    private void OnTabsChanged()
    {
        foreach (TabPage page in _pages.Values.Where(page => page.Tab.IsClosed).ToArray())
        {
            _pages.Remove(page.Tab);
            PageClosed?.Invoke(page);
            page.Dispose();
        }
        Changed?.Invoke();
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        SettingsValues settings = Profile.Settings.Values;
        if (Network is HttpPageNetwork network)
            network.SendsDoNotTrack = settings.SendsDoNotTrack;
        foreach (TabPage page in _pages.Values)
            if (page.View is { } view)
                view.RunsScripts = settings.RunsScripts;
        Changed?.Invoke();
    }

    private void OnCameOnline()
    {
        foreach (TabPage page in _pages.Values.ToArray())
            if (page.Tab.State == TabState.Offline)
                page.Reload();
    }
}

using Darkraise.Browser.Model;
using Darkraise.Browser.Platform;
using Darkraise.Browser.Views;
using Darkraise.DependencyInjection;
using Darkraise.Mvvm;
using Darkraise.Web.Networking;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Browser;

internal sealed class BrowserApp : DarkraiseApplication
{
    private static readonly TimeSpan LastWrite = TimeSpan.FromSeconds(3);

    private readonly BrowserScreen _screen = new();
    private BrowserProfile? _profile;
    private HttpPageNetwork? _network;
    private WindowHost? _host;
    private BrowserSession? _session;
    private Window? _window;
    private bool _isEnding;
    private bool _hasEnded;

    protected override void ConfigureServices(IServiceRegistry services) { }

    protected override void Configure(ApplicationConfiguration config)
    {
        config.ApplicationName = "Darkraise Browser";
        // The browser's own settings hold the theme.
        config.PersistTheme = false;
        // Two of them would write the same profile.
        config.SingleInstance = true;
        config.ForwardArguments = true;
        config.WindowWidth = 1280;
        config.WindowHeight = 800;
        config.AppIcon = AppIcon.FromKind(IconKind.Globe);
        config.RootViewModelFactory = _ => _screen;
        DataTemplateBinder.RegisterAot<BrowserScreen, BrowserRootView>();
    }

    protected override void OnStarted(Window rootWindow)
    {
        _window = rootWindow;
        _host = new WindowHost(rootWindow, MessageLoop.BeginInvoke);
        _profile = new BrowserProfile(
            new ProfileFolder(UserFolders.Profile),
            new UserSecretBox(),
            new WebMark(),
            MessageLoop.BeginInvoke,
            TimeProvider.System
        );
        _profile.Writer.Failed = (name, _) =>
            MessageLoop.BeginInvoke(() =>
                _host.Notify($"{name} could not be written. What changed is kept until the browser ends.", isError: true)
            );
        SettingsValues settings = _profile.Settings.Values;
        ShowTheme(settings.Theme);
        _profile.Settings.Changed += (_, _) => ShowTheme(_profile.Settings.Values.Theme);
        _network = new HttpPageNetwork(
            new PageNetworkOptions
            {
                UserAgent = $"Mozilla/5.0 (Windows NT 10.0; Win64; x64; compatible; Darkraise Browser/{SettingsPage.Version})",
                Languages = UserFolders.Languages,
                SendsDoNotTrack = settings.SendsDoNotTrack,
            }
        );
        _network.ImportCookies(_profile.Cookies.Read());
        _session = new BrowserSession(_profile, _network, _host);
        _session.OpenTab();
        var view = new BrowserView(_session, TimeProvider.System);
        _screen.Root.Add(view);
        rootWindow.MinWidth = 480;
        rootWindow.MinHeight = 320;
        rootWindow.Chrome = new WindowChrome { TitleBarHeight = 38 };
        rootWindow.Closing += OnClosing;
        view.Attach(rootWindow);
        _session.Tabs.Emptied += (_, _) => rootWindow.RequestClose();
        SessionEnding += WriteLast;
        foreach (string place in Arguments)
            _session.GoTo(place, inNewTab: true);
    }

    protected override void OnArgumentsForwarded(IReadOnlyList<string> args)
    {
        foreach (string place in args)
            _session?.GoTo(place, inNewTab: true);
    }

    protected override void OnExit()
    {
        _host?.Dispose();
        _network?.Dispose();
    }

    private static void ShowTheme(BrowserTheme theme) =>
        ThemeManager.SetMode(
            theme switch
            {
                BrowserTheme.Light => ThemeMode.Light,
                BrowserTheme.Dark => ThemeMode.Dark,
                _ => ThemeMode.System,
            }
        );

    // The window stays until the downloads have stopped and the profile is written.
    private void OnClosing(WindowClosingEventArgs e)
    {
        if (_hasEnded)
            return;
        e.Cancel = true;
        if (!_isEnding)
            _ = EndAsync();
    }

    private async Task EndAsync()
    {
        _isEnding = true;
        int running = _profile!.Downloads.RunningCount;
        if (running > 0)
        {
            string what = running == 1 ? "A download is" : $"{running} downloads are";
            if (!await _host!.ConfirmAsync("Close the browser?", $"{what} not finished and will be cancelled.", "Close"))
            {
                _isEnding = false;
                // The last tab was closed: the window needs one to show.
                if (_session!.Tabs.Tabs.Count == 0)
                    _session.OpenTab();
                return;
            }
        }
        try
        {
            _session!.SaveCookies();
            _session.Dispose();
            await _profile.CloseAsync();
        }
        finally
        {
            MessageLoop.BeginInvoke(() =>
            {
                _hasEnded = true;
                _window!.RequestClose();
            });
        }
    }

    // Windows is shutting down and waits a few seconds for the program.
    private void WriteLast()
    {
        if (_isEnding || _session is null)
            return;
        _session.SaveCookies();
        Task.Run(_profile!.Writer.FlushAsync).Wait(LastWrite);
    }
}

internal sealed class BrowserScreen : DarkraiseScreen
{
    /// <summary>Holds the view once the window is there.</summary>
    public Panel Root { get; } = new();
}

internal sealed class BrowserRootView : ViewBase<BrowserScreen>
{
    protected override Control BuildView(BrowserScreen vm) => vm.Root;
}

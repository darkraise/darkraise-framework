using Darkraise.Browser.Model;
using Darkraise.Browser.Platform;
using Darkraise.Browser.Views;
using Darkraise.DependencyInjection;
using Darkraise.Samples;
using Darkraise.Web.Networking;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Browser.Capture;

/// <summary>
/// <c>--capture-states FOLDER</c>: shows each state and page of the window in a hidden one, with made-up data and no network,
/// writes a PNG of each and <c>manifest.tsv</c> with a row <c>state, mode, file</c>, and ends: 1 when one failed.
/// </summary>
internal sealed class CaptureApp(string folder) : DarkraiseApplication
{
    private const int FrameRoom = 128;
    private const int Width = 1200;
    private const int Height = 800;
    private const int NarrowWidth = 520;
    private const float LargeScale = 1.5f;
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    private readonly BrowserScreen _screen = new();
    private readonly List<string> _manifest = [];
    private readonly string _saved = Path.Combine(Path.GetTempPath(), $"darkraise-browser-{Environment.ProcessId}");
    private Window _window = null!;
    private MadeUpClock _clock = null!;
    private MadeUpHost _host = null!;
    private BrowserProfile _profile = null!;
    private BrowserSession _session = null!;
    private BrowserView _view = null!;

    protected override void ConfigureServices(IServiceRegistry services) { }

    protected override void Configure(ApplicationConfiguration config)
    {
        config.ApplicationName = "Darkraise Browser captures";
        config.PersistTheme = false;
        config.RootWindowShowMode = WindowShowMode.Hidden;
        // A hidden window may be larger than the desktop up to the size it is made with.
        config.WindowWidth = (int)(Width * LargeScale) + FrameRoom;
        config.WindowHeight = (int)(Height * LargeScale) + FrameRoom;
        config.RootViewModelFactory = _ => _screen;
        DataTemplateBinder.RegisterAot<BrowserScreen, BrowserRootView>();
    }

    protected override void OnStarted(Window rootWindow)
    {
        _window = rootWindow;
        // Nothing turns or fades: each picture is the same in every run.
        MotionSettings.Override = false;
        rootWindow.Chrome = new WindowChrome { TitleBarHeight = 38 };
        MessageLoop.BeginInvoke(() => _ = RunAsync());
    }

    private async Task RunAsync()
    {
        int exitCode = 1;
        try
        {
            Directory.CreateDirectory(folder);
            foreach (ThemeMode mode in new[] { ThemeMode.Dark, ThemeMode.Light })
            {
                ThemeManager.SetMode(mode);
                await CaptureAllAsync(mode == ThemeMode.Dark ? "dark" : "light");
            }
            exitCode = _manifest.Any(row => row.Contains("ERROR:", StringComparison.Ordinal)) ? 1 : 0;
        }
        catch (Exception e)
        {
            await Console.Error.WriteLineAsync($"darkraise-browser: {e}");
        }
        finally
        {
            File.WriteAllLines(Path.Combine(folder, "manifest.tsv"), _manifest);
            if (Directory.Exists(_saved))
                Directory.Delete(_saved, recursive: true);
            MessageLoop.Exit(exitCode);
        }
    }

    private async Task CaptureAllAsync(string mode)
    {
        await CaptureAsync("start", mode, () => Task.CompletedTask);
        await CaptureAsync(
            "start-after-a-break",
            mode,
            () => Task.CompletedTask,
            lastTabs: $$"""{"tabs":["{{MadeUpNetwork.Page}}","https://weather.example/"],"active":0,"hasEnded":false}"""
        );
        await CaptureAsync(
            "loading",
            mode,
            async () =>
            {
                await GoAsync(MadeUpNetwork.Page);
                _session.GoTo(MadeUpNetwork.Slow);
            }
        );
        await CaptureAsync("page", mode, () => GoAsync(MadeUpNetwork.Page));
        await CaptureAsync("page-not-secure", mode, () => GoAsync(MadeUpNetwork.Plain));
        await CaptureAsync("page-tabs", mode, OpenTabsAsync);
        await CaptureAsync(
            "panel",
            mode,
            async () =>
            {
                await GoAsync(MadeUpNetwork.Parts);
                _session.Active!.Issues!.IsOpen = true;
            }
        );
        await CaptureAsync(
            "find",
            mode,
            async () =>
            {
                await GoAsync(MadeUpNetwork.Page);
                _session.Active!.View!.ShowFindBar();
            }
        );
        foreach ((string name, string address, _) in MadeUpNetwork.Failures)
            await CaptureAsync($"error-{name}", mode, () => GoAsync(address));
        await CaptureAsync("suggestions", mode, SuggestAsync, () => PopupOf(_view.Address.Suggestions));
        await CaptureAsync("menu", mode, MenuAsync, PopupOfMenu);
        foreach (InnerPage inner in new[] { InnerPage.Bookmarks, InnerPage.History, InnerPage.Downloads, InnerPage.Settings })
            await CaptureAsync(inner.ToString().ToLowerInvariant(), mode, () => ShowAsync(inner));

        await CaptureAsync("page-narrow", mode, () => GoAsync(MadeUpNetwork.Page), width: NarrowWidth);
        await CaptureAsync("settings-narrow", mode, () => ShowAsync(InnerPage.Settings), width: NarrowWidth);
        UiZoom.SetFactor(LargeScale);
        await CaptureAsync("page-150", mode, () => GoAsync(MadeUpNetwork.Page));
        await CaptureAsync("downloads-150", mode, () => ShowAsync(InnerPage.Downloads));
        UiZoom.SetFactor(1);
    }

    private async Task CaptureAsync(
        string state,
        string mode,
        Func<Task> arrange,
        Func<(byte[] Pixels, int Width, int Height, int X, int Y)?>? popup = null,
        int width = Width,
        string? lastTabs = null
    )
    {
        string file = $"{state}-{mode}.png";
        try
        {
            ClientArea.Resize(_window.Handle, (int)(width * UiZoom.Factor), (int)(Height * UiZoom.Factor));
            await BeginAsync(lastTabs);
            await arrange();
            await SettleAsync();
            // The title bar of the first picture takes its room only after the window was given its size.
            ClientArea.Resize(_window.Handle, (int)(width * UiZoom.Factor), (int)(Height * UiZoom.Factor));
            byte[] pixels =
                _window.CaptureClient(out int across, out int down)
                ?? throw new InvalidOperationException("the window has no client area");
            if (popup is not null)
                Lay(popup() ?? throw new InvalidOperationException("nothing opened"), pixels, across, down);
            File.WriteAllBytes(Path.Combine(folder, file), CapturePng.Encode(pixels, across, down));
            _manifest.Add($"{state}\t{mode}\t{file}");
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or TimeoutException)
        {
            _manifest.Add($"{state}\t{mode}\tERROR: {e.Message.ReplaceLineEndings(" ")}");
        }
        finally
        {
            _host.Menu?.Close();
        }
    }

    // A browser of its own for each picture, so that none depends on the one before.
    private async Task BeginAsync(string? lastTabs)
    {
        if (_view is not null)
        {
            _screen.Root.Remove(_view);
            _session.Dispose();
            await _profile.CloseAsync();
        }
        _clock = new MadeUpClock();
        _host = new MadeUpHost(MessageLoop.BeginInvoke);
        var memory = new MadeUpFolder(lastTabs);
        _profile = new BrowserProfile(memory, memory, memory, MessageLoop.BeginInvoke, _clock);
        Fill();
        _session = new BrowserSession(_profile, new MadeUpNetwork(), _host);
        _session.Start();
        _view = new BrowserView(_session, _clock);
        _screen.Root.Add(_view);
        _view.Attach(_window);
        _window.PerformLayout();
    }

    private void Fill()
    {
        DateTimeOffset now = _clock.Now;
        (string Address, string Title, double HoursAgo)[] visits =
        [
            ("https://library.example/opening-hours", "Opening hours - City library", 51),
            ("https://trains.example/north?day=friday", "Trains to the north on Friday", 27),
            ("https://weather.example/", "Weather for Sunday", 5),
            ("https://garden.example/pond", "The pond", 0.6),
            (MadeUpNetwork.Page, "Roses in winter", 0.4),
        ];
        foreach ((string address, string title, double hours) in visits)
        {
            _clock.Now = now.AddHours(-hours);
            _profile.History.Add(address, title);
        }
        _clock.Now = now;
        _profile.Bookmarks.Add(MadeUpNetwork.Page, "Roses in winter");
        _profile.Bookmarks.Add("https://weather.example/", "Weather for Sunday");
        _profile.Bookmarks.Add("https://library.example/", "City library");
        _profile.Bookmarks.Add("https://recipes.example/bread", "Bread that takes a night and no work at all");
        _profile.Recent.Add(@"C:\Users\Ada\Documents\garden plan.html");
        _profile.Recent.Add(@"C:\Users\Ada\Documents\Letters\invitation.html");
    }

    private async Task GoAsync(string address)
    {
        _session.GoTo(address);
        await SettleAsync();
    }

    private async Task OpenTabsAsync()
    {
        await GoAsync(MadeUpNetwork.Page);
        foreach (string address in new[] { "https://weather.example/", MadeUpNetwork.Plain, "https://expired.example/" })
        {
            _session.OpenTab(activate: false).Go(address);
            await SettleAsync();
        }
    }

    private Task SuggestAsync()
    {
        _view.Address.Box.Text = "ga";
        return Task.CompletedTask;
    }

    private async Task MenuAsync()
    {
        await GoAsync(MadeUpNetwork.Page);
        _view.MenuButton.PerformClick();
    }

    private async Task ShowAsync(InnerPage inner)
    {
        if (inner == InnerPage.Downloads)
        {
            Save("holiday-photos.zip", 48_000_000, 21_000_000, goesOn: true);
            Save("invitation.pdf", 184_320, 184_320);
            Save("setup.exe", 9_400_000, 1_200_000, breaks: true);
            await WaitAsync(() => _profile.Downloads.RunningCount == 1);
            // The numbers of the one that runs arrive after it has begun.
            await Task.Delay(3 * Step);
        }
        _session.Show(inner);
    }

    private void Save(string name, long length, int available, bool goesOn = false, bool breaks = false) =>
        _profile.Downloads.Start(
            new NetworkResponse($"https://files.example/{name}", 200, new MadeUpBody(available, goesOn, breaks))
            {
                Length = length,
            },
            _saved,
            name
        );

    private async Task SettleAsync()
    {
        int quiet = 0;
        await WaitAsync(() =>
        {
            // The slow page never comes, which is what its picture shows.
            bool isBusy = _session.Active is { View: { IsBusy: true } } page && page.Tab.Address != MadeUpNetwork.Slow;
            quiet = isBusy ? 0 : quiet + 1;
            return quiet >= 3;
        });
    }

    private static async Task WaitAsync(Func<bool> isDone)
    {
        long start = Environment.TickCount64;
        while (!isDone())
        {
            if (Environment.TickCount64 - start > Limit.TotalMilliseconds)
                throw new TimeoutException($"not ready within {Limit.TotalSeconds} s");
            await Task.Delay(Step);
        }
    }

    // A popup is a window of its own, which the capture of this one leaves out.
    private static (byte[] Pixels, int Width, int Height, int X, int Y)? PopupOf(Popover popover)
    {
        if (popover is not { Target: { } target } || popover.RenderToBitmap(out int width, out int height) is not { } pixels)
            return null;
        (int x, int y) = PlaceOf(target);
        return (pixels, width, height, x, y + target.Height + popover.Offset);
    }

    private (byte[] Pixels, int Width, int Height, int X, int Y)? PopupOfMenu()
    {
        if (_host.Menu is not { } menu || menu.RenderToBitmap(out int width, out int height) is not { } pixels)
            return null;
        (int x, int y) = PlaceOf(_view.MenuButton);
        return (pixels, width, height, x + _view.MenuButton.Width - width, y + _view.MenuButton.Height + 4);
    }

    private static (int X, int Y) PlaceOf(Control control)
    {
        (int x, int y) = (0, 0);
        for (Control? at = control; at is not null and not Window; at = at.Parent)
            (x, y) = (x + at.X, y + at.Y);
        return (x, y);
    }

    private static void Lay((byte[] Pixels, int Width, int Height, int X, int Y) popup, byte[] onto, int width, int height)
    {
        int left = Math.Clamp(popup.X, 0, Math.Max(0, width - popup.Width));
        int columns = Math.Min(popup.Width, width - left);
        for (int row = 0; row < popup.Height && popup.Y + row < height; row++)
        {
            int from = row * popup.Width * 4;
            int to = ((popup.Y + row) * width + left) * 4;
            for (int column = 0; column < columns; column++, from += 4, to += 4)
            {
                // The corners of a popup are clear, and its colours are premultiplied.
                int below = 255 - popup.Pixels[from + 3];
                for (int part = 0; part < 4; part++)
                    onto[to + part] = (byte)Math.Min(255, popup.Pixels[from + part] + (onto[to + part] * below + 127) / 255);
            }
        }
    }
}

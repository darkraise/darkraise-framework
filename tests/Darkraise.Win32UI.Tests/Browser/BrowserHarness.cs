using System.Text;
using Darkraise.Browser.Model;
using Darkraise.Browser.Platform;
using Darkraise.Browser.Views;
using Darkraise.Imaging.Testing;
using Darkraise.Layout.Text;
using Darkraise.Tests;
using Darkraise.Tests.Browser;
using Darkraise.Text.Fonts;
using Darkraise.Web;
using Darkraise.Web.Networking;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Win32UI.Tests.Browser;

// The browser without a window: a network of given answers, a host that writes down what it was asked, and web views that a test
// runs by hand.
internal sealed class BrowserHarness : IDisposable
{
    private static readonly Lazy<FontFace> BoxFont = new(() =>
        FontFile.Load(File.ReadAllBytes(VerificationAssets.Path("webview/WebBox.ttf"))).Faces[0]
    );

    private readonly List<(WebView View, ManualWebHost Host)> _views = [];

    // With files it starts where the browser that left them has ended; with a network it asks that one and not the given answers.
    internal BrowserHarness(int width = 1000, int height = 700, MemoryProfile? files = null, HttpPageNetwork? network = null)
    {
        Files = files ?? new MemoryProfile();
        Profile = new BrowserProfile(Files, Files, Files, Host.Post, TimeProvider.System);
        network?.ImportCookies(Profile.Cookies.Read());
        network?.ImportStrictHosts(Profile.StrictHosts.Read());
        Session = new BrowserSession(Profile, network ?? (IPageNetwork)Network, Host) { MakeView = MakeView, Clock = Clock };
        Session.Start();
        View = new BrowserView(Session, Clock);
        View.Address.Suggestions.HwndFreeOpenForTest = true;
        View.Editor.Popover.HwndFreeOpenForTest = true;
        View.ArrangeOverride(new Rectangle(0, 0, width, height));
        View.Tabs.ArrangeOverride(new Rectangle(0, 0, width, 38));
        // Never shown: it has the focus and the keys of a window, and no handle.
        Window.AttachInputForHostTest();
        Window.Add(View);
        View.Attach(Window);
        Host.RunPosted();
    }

    internal Window Window { get; } = new();

    // The clock of the window. The profile has the real one.
    internal ManualClock Clock { get; } = new();

    internal MemoryProfile Files { get; }

    internal BrowserProfile Profile { get; }

    internal GivenNetwork Network { get; } = new();

    internal GivenHost Host { get; } = new();

    internal BrowserSession Session { get; }

    internal BrowserView View { get; }

    internal TabPage Active => Session.Active!;

    internal BrowserHarness Go(string text)
    {
        Session.GoTo(text);
        return Settle();
    }

    internal BrowserHarness Settle()
    {
        bool isBusy;
        do
        {
            isBusy = Host.RunPosted();
            foreach ((WebView view, ManualWebHost host) in _views.ToArray())
            {
                if (view.IsDisposed)
                    continue;
                isBusy |= host.PendingCount > 0;
                host.RunUntilIdle();
                view.Pump();
                isBusy |= host.PendingCount > 0;
            }
        } while (isBusy);
        return this;
    }

    // Without await: a page is run by the thread that made it.
    internal BrowserHarness Until(Func<bool> isDone)
    {
        Assert.True(SpinWait.SpinUntil(() => Settle() is not null && isDone(), TimeSpan.FromSeconds(20)), "it does not come");
        return this;
    }

    // As BrowserApp ends it when the user closes the window; what it leaves is in Files.
    internal MemoryProfile Close()
    {
        Session.KeepLast();
        Dispose();
        Task closed = Profile.CloseAsync();
        Until(() => closed.IsCompleted);
        return Files;
    }

    // It ends without a word, and Windows takes its locks away.
    internal MemoryProfile BreakOff()
    {
        Settle();
        Task written = Profile.Writer.FlushAsync();
        Until(() => written.IsCompleted);
        Files.Locks.Clear();
        return Files;
    }

    // What a page brought up has stood there long enough for a click to be meant for it.
    internal BrowserHarness Wait(int milliseconds = 500)
    {
        Clock.Advance(TimeSpan.FromMilliseconds(milliseconds));
        return Settle();
    }

    internal ManualWebHost HostOf(TabPage page) => _views.Single(pair => pair.View == page.View).Host;

    // Lets the pages run on.
    internal BrowserHarness RunPages(int milliseconds)
    {
        foreach ((WebView view, ManualWebHost host) in _views)
            if (!view.IsDisposed)
                host.Advance(TimeSpan.FromMilliseconds(milliseconds));
        return Settle();
    }

    internal bool Press(int key, bool ctrl = false, bool shift = false, bool alt = false) =>
        View.HandleKey(new KeyChord(key, ctrl, shift, alt));

    public void Dispose()
    {
        View.Dispose();
        Session.Dispose();
        Window.Dispose();
    }

    private WebView MakeView()
    {
        var host = new ManualWebHost();
        var view = new WebView
        {
            TextMeasurer = new FontFileTextMeasurer(BoxFont.Value),
            Host = host,
            HwndFreeTooltipForTest = true,
            ClipboardSetter = _ => true,
            WakeAfter = _ => { },
        };
        _views.Add((view, host));
        return view;
    }
}

internal sealed class GivenNetwork : IPageNetwork
{
    internal Dictionary<string, Func<NetworkResponse>> Answers { get; } = [];

    internal List<string> Asked { get; } = [];

    internal NetworkRequest? LastPage { get; private set; }

    // Addresses that answer once the test gives the answer.
    internal Dictionary<string, TaskCompletionSource<NetworkResponse>> Held { get; } = [];

    internal void Page(string address, string html) =>
        Answers[address] = () =>
            new NetworkResponse(address, 200, new MemoryStream(Encoding.UTF8.GetBytes(html))) { MediaType = "text/html" };

    internal void File(string address, string text, string name) =>
        Answers[address] = () =>
            new NetworkResponse(address, 200, new MemoryStream(Encoding.UTF8.GetBytes(text)))
            {
                MediaType = "application/octet-stream",
                Headers = [new NetworkHeader("Content-Disposition", $"attachment; filename=\"{name}\"")],
            };

    internal void Failure(string address, NetworkFailure failure) =>
        Answers[address] = () => NetworkResponse.Failed(address, failure, "a reason");

    public Task<NetworkResponse> SendAsync(NetworkRequest request, CancellationToken cancellationToken = default)
    {
        Asked.Add(request.Address);
        if (request.Destination == NetworkDestination.Document)
            LastPage = request;

        if (Held.TryGetValue(request.Address, out TaskCompletionSource<NetworkResponse>? held))
            return held.Task.WaitAsync(cancellationToken);
        return Task.FromResult(
            Answers.TryGetValue(request.Address, out Func<NetworkResponse>? answer)
                ? answer()
                : NetworkResponse.Failed(request.Address, NetworkFailure.HostNotFound, "a reason")
        );
    }

    public string GetScriptCookies(string address, NetworkInitiator page) => "";

    public void SetScriptCookie(string address, NetworkInitiator page, string cookie) { }
}

internal sealed class GivenHost : IBrowserHost
{
    private readonly Queue<Action> _posted = [];

    public event Action? CameOnline;

    public string DownloadsFolder { get; } = Directory.CreateTempSubdirectory("darkraise-browser-").FullName;

    public bool IsInputDown { get; set; }

    internal List<ProgramAddress> Opened { get; } = [];

    internal List<string> OpenedFiles { get; } = [];

    internal List<string> Notes { get; } = [];

    internal List<string> Copied { get; } = [];

    internal List<string> Questions { get; } = [];

    internal List<string> Told { get; } = [];

    internal bool Agrees { get; set; }

    internal string? Picked { get; set; }

    internal IReadOnlyList<MenuItem> Menu { get; private set; } = [];

    public void Post(Action action)
    {
        lock (_posted)
            _posted.Enqueue(action);
    }

    public string? Open(ProgramAddress address)
    {
        Opened.Add(address);
        return null;
    }

    public string? OpenFile(string path)
    {
        OpenedFiles.Add(path);
        return null;
    }

    public string? ShowInFolder(string path) => null;

    public Task<string?> PickFileAsync() => Task.FromResult(Picked);

    public Task<string?> PickPlaceAsync(string folder, string name) => Task.FromResult(Picked);

    public Task<string?> PickFolderAsync(string folder) => Task.FromResult(Picked);

    public Task<bool> ConfirmAsync(string title, string message, string yes)
    {
        Questions.Add(title);
        return Task.FromResult(Agrees);
    }

    public Task TellAsync(string title, string message)
    {
        Told.Add(title);
        return Task.CompletedTask;
    }

    public void Notify(string message, bool isError) => Notes.Add(message);

    public void Copy(string text) => Copied.Add(text);

    public void ShowMenu(IReadOnlyList<MenuItem> items, Control at, bool atPointer) => Menu = items;

    internal void ComeOnline() => CameOnline?.Invoke();

    internal bool RunPosted()
    {
        bool hasRun = false;
        while (true)
        {
            Action? action;
            lock (_posted)
                if (!_posted.TryDequeue(out action))
                    return hasRun;
            hasRun = true;
            action();
        }
    }
}

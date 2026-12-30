using System.Text;
using Darkraise.Browser.Model;
using Darkraise.Browser.Platform;
using Darkraise.Browser.Views;
using Darkraise.Imaging.Testing;
using Darkraise.Layout.Text;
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

    internal BrowserHarness(int width = 1000, int height = 700)
    {
        Profile = new BrowserProfile(Files, Files, Files, Host.Post, TimeProvider.System);
        Session = new BrowserSession(Profile, Network, Host) { MakeView = MakeView };
        Session.OpenTab();
        View = new BrowserView(Session, TimeProvider.System);
        View.Address.Suggestions.HwndFreeOpenForTest = true;
        View.Editor.Popover.HwndFreeOpenForTest = true;
        View.ArrangeOverride(new Rectangle(0, 0, width, height));
        View.Tabs.ArrangeOverride(new Rectangle(0, 0, width, 38));
    }

    internal MemoryProfile Files { get; } = new();

    internal BrowserProfile Profile { get; }

    internal GivenNetwork Network { get; } = new();

    internal GivenHost Host { get; } = new();

    internal BrowserSession Session { get; }

    internal BrowserView View { get; }

    internal TabPage Active => Session.Active!;

    internal BrowserHarness Go(string text)
    {
        Session.GoTo(text, inNewTab: false);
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
            }
        } while (isBusy);
        return this;
    }

    internal bool Press(int key, bool ctrl = false, bool shift = false, bool alt = false) =>
        View.HandleKey(new KeyChord(key, ctrl, shift, alt));

    public void Dispose()
    {
        View.Dispose();
        Session.Dispose();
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
        return Task.FromResult(
            Answers.TryGetValue(request.Address, out Func<NetworkResponse>? answer)
                ? answer()
                : NetworkResponse.Failed(request.Address, NetworkFailure.HostNotFound, "a reason")
        );
    }

    public string GetScriptCookies(string address) => "";

    public void SetScriptCookie(string address, string cookie) { }
}

internal sealed class GivenHost : IBrowserHost
{
    private readonly Queue<Action> _posted = [];

    public event Action? CameOnline;

    public string DownloadsFolder { get; } = Directory.CreateTempSubdirectory("darkraise-browser-").FullName;

    public bool IsMenuOpen { get; set; }

    internal List<ProgramAddress> Opened { get; } = [];

    internal List<string> OpenedFiles { get; } = [];

    internal List<string> Notes { get; } = [];

    internal List<string> Copied { get; } = [];

    internal List<string> Questions { get; } = [];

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

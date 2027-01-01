namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Browser.Capture;
using Darkraise.Browser.Model;
using Darkraise.Browser.Views;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

// The browser's window as a demo page, with pages from memory: nothing here asks a server or keeps anything.
internal static class BrowserDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Darkraise Browser",
            IconKind.Globe,
            () =>
                Page(
                    "Darkraise Browser",
                    "The small browser on the WebView: tabs, the address bar, bookmarks, history, downloads, settings and error "
                        + "pages. Here its pages are made up and no server is asked; the program is samples/Darkraise.Browser.",
                    new BrowserPage()
                )
        );
    }

    private const string Code = """
        var network = new HttpPageNetwork(options);           // or your own IPageNetwork
        var session = new BrowserSession(profile, network, host);
        session.Start();
        var view = new BrowserView(session, TimeProvider.System);
        view.Attach(window);                                  // the tabs in the title bar, the keys, files dropped on it
        session.GoTo("example.org");
        """;

    private sealed class BrowserPage : LPC.StackPanel, ICaptureStates
    {
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

        private readonly BrowserSession _session;

        public BrowserPage()
        {
            var memory = new MadeUpFolder();
            var clock = new MadeUpClock();
            var profile = new BrowserProfile(memory, memory, memory, MessageLoop.BeginInvoke, clock);
            profile.Bookmarks.Add(MadeUpNetwork.Page, "Roses in winter");
            profile.Bookmarks.Add("https://weather.example/", "Weather for Sunday");
            _session = new BrowserSession(profile, new MadeUpNetwork(), new MadeUpHost(MessageLoop.BeginInvoke));
            _session.Start();
            var view = new BrowserView(_session, clock) { Height = 560 };
            view.Tabs.Height = 38;
            var window = new LPC.StackPanel { Gap = LPC.StackGap.None };
            window.Add(view.Tabs);
            window.Add(view);
            Add(Section("Browser", Code, window));
            _session.GoTo(MadeUpNetwork.Page);
        }

        public IReadOnlyList<string> States { get; } = ["page", "start", "issues", "error", "settings"];

        public async Task EnterAsync(string state)
        {
            switch (state)
            {
                case "page":
                    await GoAsync(MadeUpNetwork.Page);
                    break;
                case "start":
                    _session.OpenTab();
                    break;
                case "issues":
                    await GoAsync(MadeUpNetwork.Parts);
                    _session.Active!.Issues!.IsOpen = true;
                    break;
                case "error":
                    await GoAsync("https://nowhere.example/");
                    break;
                case "settings":
                    _session.Show(InnerPage.Settings);
                    break;
            }
        }

        public Task LeaveAsync() => GoAsync(MadeUpNetwork.Page);

        private async Task GoAsync(string address)
        {
            _session.GoTo(address);
            long start = Environment.TickCount64;
            // The page is asked for after this returns, so one quiet look is not the end.
            for (int quiet = 0; quiet < 3 && Environment.TickCount64 - start < Limit.TotalMilliseconds; )
            {
                await Task.Delay(50);
                quiet = _session.Active is { View.IsBusy: true } ? 0 : quiet + 1;
            }
        }
    }
}

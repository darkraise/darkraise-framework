namespace Darkraise.Win32UIDemo.Demos;

using System.Diagnostics;
using Darkraise.Samples.WebViewer;
using Darkraise.Web;
using Darkraise.Win32UI.Controls;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

// The web viewer's view (darkraise-webview) as a demo page: its states are the viewer's captures (UI contract, "View
// 'Web viewer'").
internal static class WebViewerDemos
{
    private static readonly string Pages = Path.Combine(AppContext.BaseDirectory, "WebPages", "pages");

    // Its cards are made by a script, and it has no issue: the strip is hidden.
    private static string Cards => Path.Combine(Pages, "cards-from-data.html");

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Web viewer",
            IconKind.FileCode,
            () =>
                Page(
                    "Web viewer",
                    "The viewer program around a WebView: the page fills the window, the strip below it counts what the "
                        + "page could not show, \"Show\" lists each issue, and a file that cannot be opened says why.",
                    new ViewerPage()
                )
        );
    }

    private const string Code = """
        var viewer = new WebViewerView { OpenExternal = url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }) };
        viewer.TitleChanged += title => window.Title = title;
        window.PreviewKeyDown += viewer.HandleKey;            // F5 reloads, Alt+Left goes back, Escape closes the panel
        viewer.Open(@"C:\reviews\network-refs.html");
        """;

    private sealed class ViewerPage : LPC.StackPanel, ICaptureStates
    {
        private readonly WebViewerView _viewer = new()
        {
            Height = 560,
            OpenExternal = url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(),
        };

        public ViewerPage()
        {
            Add(Section("Viewer", Code, _viewer));
            _viewer.Open(Cards);
        }

        public IReadOnlyList<string> States { get; } = ["page", "issues-open", "issues-worst", "missing-file", "script-error"];

        public async Task EnterAsync(string state)
        {
            _viewer.PanelOpen = false;
            switch (state)
            {
                case "page":
                    await OpenAsync(Cards);
                    break;
                case "issues-open":
                    await OpenAsync(Path.Combine(Pages, "network-refs.html"));
                    _viewer.PanelOpen = true;
                    break;
                case "issues-worst":
                    await OpenAsync(Path.Combine(Pages, "report-worst.html"));
                    _viewer.PanelOpen = true;
                    _viewer.RevealIssue(item => item.Kind == PageIssueKind.File && item.Message.Length > 200);
                    break;
                case "missing-file":
                    await OpenAsync(@"C:\reviews\missing\page.html");
                    break;
                case "script-error":
                    await OpenAsync(Path.Combine(Pages, "script-error.html"));
                    _viewer.PanelOpen = true;
                    break;
            }
            if (_viewer.PanelOpen)
            {
                // The strip is laid out with the next frame; it is below the fold at 1280x800.
                await Task.Delay(50);
                WebViewDemos.ScrollPageTo(_viewer.Children[0]);
            }
        }

        public Task LeaveAsync() => OpenAsync(Cards);

        // Opens a file and waits for its load and its images (at most five seconds, so a capture never hangs).
        private async Task OpenAsync(string path)
        {
            var done = new TaskCompletionSource();
            void Loaded(object? sender, EventArgs e) => done.TrySetResult();
            void Failed(object? sender, Darkraise.Win32UI.Controls.Web.WebLoadFailedEventArgs e) => done.TrySetResult();
            _viewer.Page.Loaded += Loaded;
            _viewer.Page.LoadFailed += Failed;
            try
            {
                var limit = Task.Delay(TimeSpan.FromSeconds(5));
                _viewer.Open(path);
                await Task.WhenAny(done.Task, limit);
                // Images decode after Loaded: a capture waits for them too, within the same limit.
                while (_viewer.Page.IsBusy && !limit.IsCompleted)
                    await Task.Delay(50);
            }
            finally
            {
                _viewer.Page.Loaded -= Loaded;
                _viewer.Page.LoadFailed -= Failed;
            }
        }
    }
}

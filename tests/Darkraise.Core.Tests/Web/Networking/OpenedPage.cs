using System.Diagnostics;
using Darkraise.Css;
using Darkraise.Tests.Layout;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Networking;

// A page of an HttpPageNetwork. The page's thread is the test's; answers come from others, so it runs the host until what it
// waits for is there.
internal sealed class OpenedPage : IDisposable
{
    internal OpenedPage(PageSites sites, WebStorage? storage = null)
    {
        View = WebPage.Create(
            new WebPageOptions
            {
                TextMeasurer = WebUnitLayout.Measurer(),
                Network = sites.Network,
                Storage = storage,
                ScriptConsole = (_, line) => Log.Add(line),
                Media = new CssMedia { ViewportWidth = 800, ViewportHeight = 600 },
            },
            Host
        );
        View.NavigationRequested += (_, e) => Requested.Add(e);
    }

    // The host's clock goes with the real one while the test waits.
    private long _shownAt = Stopwatch.GetTimestamp();

    internal ManualWebHost Host { get; } = new();

    internal WebPage View { get; }

    internal List<string> Log { get; } = [];

    // What the page asked its host to go to.
    internal List<WebNavigationEventArgs> Requested { get; } = [];

    // Goes where the page asks to.
    internal WebLoadResult Follow()
    {
        RunUntil(() => Requested.Count > 0);
        WebNavigation next = Assert.Single(Requested).Navigation!;
        Requested.Clear();
        return Load(next);
    }

    internal WebLoadResult Load(string address) => Load(new WebNavigation { Address = address });

    internal WebLoadResult Load(WebNavigation navigation) => RunUntilDone(View.LoadAsync(navigation));

    internal WebLoadResult RunUntilDone(Task<WebLoadResult> load)
    {
        RunUntil(() => load.IsCompleted);
        return load.GetAwaiter().GetResult();
    }

    internal void RunUntil(Func<bool> isSo)
    {
        long start = Stopwatch.GetTimestamp();
        while (!isSo())
        {
            Assert.True(Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(20), "It did not happen in 20 seconds.");
            Thread.Sleep(1);
            Host.Advance(Stopwatch.GetElapsedTime(_shownAt));
            _shownAt = Stopwatch.GetTimestamp();
            Host.RunUntilIdle();
            View.Update();
        }
    }

    internal string? Eval(string source) => View.Dom!.Engine.Evaluate(source).Value.ToString();

    public void Dispose() => View.Dispose();
}

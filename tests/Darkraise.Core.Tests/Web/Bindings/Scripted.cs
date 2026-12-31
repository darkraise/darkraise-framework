using Darkraise.Css;
using Darkraise.Layout.Text;
using Darkraise.Scripting;
using Darkraise.Tests.Layout;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// Pages whose scripts run, through a manual host: what they log, and expressions evaluated in their global scope.
internal static class Scripted
{
    // The script inside a built-in, where nothing that a task has allocated is given back before its end.
    internal static string Held(string script) => $"[0].forEach(() => {{ {script} }})";

    internal static WebPageOptions Options(
        List<string> log,
        double width = 800,
        double height = 600,
        WebLimits? limits = null,
        ITextMeasurer? measurer = null,
        bool animates = false
    ) =>
        new()
        {
            TextMeasurer = measurer ?? WebUnitLayout.Measurer(),
            Media = new CssMedia { ViewportWidth = width, ViewportHeight = height },
            Limits = limits ?? WebLimits.Default,
            RunsAnimations = animates,
            ScriptConsole = (_, line) => log.Add(line),
        };

    // A body and a script at its end, loaded and laid out once.
    internal static Page Open(
        string body,
        string script = "",
        double width = 800,
        double height = 600,
        WebLimits? limits = null,
        bool animates = false
    ) =>
        OpenHtml(
            $"<!doctype html><html><head><title>Test</title></head><body>{body}<script>{script}</script></body></html>",
            width,
            height,
            limits,
            animates: animates
        );

    internal static Page OpenHtml(
        string html,
        double width = 800,
        double height = 600,
        WebLimits? limits = null,
        string? folder = null,
        ManualWebHost? host = null,
        ITextMeasurer? measurer = null,
        bool animates = false
    )
    {
        var log = new List<string>();
        host ??= new ManualWebHost();
        WebPage page = WebPage.Create(Options(log, width, height, limits, measurer, animates), host);
        Task<WebLoadResult> load = page.LoadHtml(html, folder ?? AppContext.BaseDirectory);
        host.RunUntilIdle();
        Assert.True(load.IsCompletedSuccessfully);
        page.Update();
        return new Page(page, host, log);
    }

    internal sealed record Page(WebPage View, ManualWebHost Host, List<string> Log) : IDisposable
    {
        // An expression's value as String() gives it; the evaluation must not throw.
        public string Eval(string source)
        {
            ScriptResult result = View.Dom!.Engine.Evaluate($"String({source})");
            Assert.Null(result.Error);
            return result.Value.ToString();
        }

        // The value of a script's last statement, which must not throw.
        public string Do(string source)
        {
            ScriptResult result = View.Dom!.Engine.Evaluate(source);
            Assert.Null(result.Error);
            return result.Value.ToString();
        }

        // The error a script throws, as "Name: message".
        public string Throws(string source)
        {
            ScriptResult result = View.Dom!.Engine.Evaluate(source);
            Assert.NotNull(result.Error);
            return $"{result.Error!.Name}: {result.Error.Message}";
        }

        // Moves the clock and updates the page, as the host does at its next wake.
        public void Advance(double milliseconds)
        {
            Host.Advance(TimeSpan.FromMilliseconds(milliseconds));
            View.Update();
        }

        // Runs what the host and the page still have to do, at the time it is.
        public void Settle()
        {
            do
            {
                Host.RunUntilIdle();
                View.Update();
            } while (Host.PendingCount > 0 || View.NextWake <= Host.Now);
        }

        public IEnumerable<PageReportItem> ScriptIssues =>
            View.Report.Items.Where(item => item.Kind is PageIssueKind.Script or PageIssueKind.Limit);

        public void Dispose() => View.Dispose();
    }
}

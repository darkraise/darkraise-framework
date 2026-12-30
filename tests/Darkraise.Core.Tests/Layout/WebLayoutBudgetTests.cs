using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout;

[Trait("Category", "Webview")]
public sealed class WebLayoutBudgetTests
{
    // D6: the 2,000-element corpus page restyles and lays out in 30 ms (A10, measured in each Verify, not gated in CI).
    [Fact]
    [Trait("Category", "Timing")]
    public void A_two_thousand_element_page_restyles_and_lays_out_in_30_ms()
    {
        Assert.SkipWhen(
            typeof(DocumentLayout).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The layout budget is measured in Release: run tools/test.sh --project core WebLayoutBudget -c Release"
        );
        HtmlDocument document = HtmlDocument.Parse(
            File.ReadAllText(RepositoryFiles.Path("tests/assets/verification/webview/pages/dense-2000.html"))
        );
        // The first pass adds the box font's sheet. The untimed passes take the code past the JIT's tiering (30 calls, then
        // a background recompile), so that the timed ones measure optimized code, as the NativeAOT viewer runs.
        _ = WebUnitLayout.LoadDocument(document);
        ITextMeasurer measurer = WebUnitLayout.Measurer();
        const int WarmUp = 40;
        var runs = new List<double>();
        for (int run = 0; run < WarmUp + 10; run++)
        {
            long start = Stopwatch.GetTimestamp();
            using var styles = new StyleEngine(document, new CssMedia { ViewportWidth = 1280, ViewportHeight = 800 });
            _ = DocumentLayout.Run(document, styles, measurer, SimpleLineBreaker.Instance, 1280, 800);
            runs.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        double median = runs.Skip(WarmUp).Order().ElementAt(5);
        Assert.True(
            median <= 30,
            $"median {median:F1} ms; runs {string.Join(", ", runs.Select(r => r.ToString("F1", CultureInfo.InvariantCulture)))}"
        );
    }
}

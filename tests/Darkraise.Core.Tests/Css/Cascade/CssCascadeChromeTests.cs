using Darkraise.Css;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Css.Cascade;

[Trait("Category", "Webview")]
public sealed class CssCascadeChromeTests
{
    // Headless Chrome has no pointing device, so it answers hover: none.
    private static readonly CssMedia ChromeViewport = new()
    {
        ViewportWidth = 1280,
        ViewportHeight = 713,
        CanHover = false,
    };

    [Fact]
    public void Computed_values_equal_Chromes()
    {
        HtmlDocument document = HtmlDocument.Parse(CssCascadeChromeCases.Fixture);
        using var engine = new StyleEngine(document, ChromeViewport);
        var failures = new List<string>();
        foreach ((string key, Dictionary<string, string> differences) in CssCascadeChromeCases.Differences)
        {
            string[] parts = key.Split("::");
            HtmlElement element = document.GetElementById(parts[0]) ?? throw new InvalidOperationException(parts[0]);
            ComputedStyle style = engine.GetComputedStyle(element, parts.Length > 1 ? "::" + parts[1] : null);
            foreach ((string property, string baseValue) in CssCascadeChromeCases.Base)
            {
                if (parts.Length > 1 && property.StartsWith("--", StringComparison.Ordinal))
                    continue;
                if (CssCascadeChromeCases.Skipped.Contains((key, property)))
                    continue;
                string expected = differences.GetValueOrDefault(property, baseValue);
                string actual = style.GetPropertyValue(property);
                if (actual != expected)
                    failures.Add($"{key} {property}: expected '{expected}', got '{actual}'");
            }
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void Base_div_matches_Chrome_for_every_property()
    {
        HtmlDocument document = HtmlDocument.Parse(CssCascadeChromeCases.Fixture);
        using var engine = new StyleEngine(document, ChromeViewport);
        ComputedStyle style = engine.GetComputedStyle(document.GetElementById("base")!);
        foreach (string property in CssCascadeChromeCases.Properties)
            Assert.Equal(CssCascadeChromeCases.Base[property], style.GetPropertyValue(property));
    }
}

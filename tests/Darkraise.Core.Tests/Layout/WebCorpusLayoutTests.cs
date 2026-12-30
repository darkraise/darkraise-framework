namespace Darkraise.Tests.Layout;

// Every variant of the corpus and blind pages against Chrome 150's boxes: the static ones (A1), and those whose scripts run
// and answer clicks, keys and typing (B1).
[Trait("Category", "Webview")]
public sealed class WebCorpusLayoutTests
{
    [Theory]
    [InlineData("blind/contact-sheet", "light-1280")]
    [InlineData("blind/export-metrics", "light-1280")]
    [InlineData("blind/export-metrics", "dark-1280")]
    [InlineData("blind/export-metrics", "light-800")]
    [InlineData("blind/render-grid", "light-1280")]
    [InlineData("blind/sprite-compare", "light-1280")]
    [InlineData("blind/turntable-strip", "light-1280")]
    [InlineData("blind/variant-picker", "light-1280")]
    [InlineData("pages/ab-toggle", "light-1280")]
    [InlineData("pages/before-after-slider", "light-1280")]
    [InlineData("pages/cards-from-data", "light-1280")]
    [InlineData("pages/colour-managed", "light-1280")]
    [InlineData("pages/dense-2000", "light-1280")]
    [InlineData("pages/gallery-grid", "light-1280")]
    [InlineData("pages/gallery-grid", "light-800")]
    [InlineData("pages/gallery-grid", "hover-1280")]
    [InlineData("pages/lightbox", "light-1280")]
    [InlineData("pages/metrics-table", "light-1280")]
    [InlineData("pages/metrics-table", "scrolled")]
    [InlineData("pages/network-refs", "light-1280")]
    [InlineData("pages/pixel-art", "light-1280")]
    [InlineData("pages/review-notes", "light-1280")]
    [InlineData("pages/review-notes", "dark-1280")]
    [InlineData("pages/side-by-side", "light-1280")]
    [InlineData("pages/side-by-side", "dark-1280")]
    [InlineData("pages/side-by-side", "light-800")]
    [InlineData("pages/side-by-side", "dark-800")]
    [InlineData("pages/sticky-long", "light-1280")]
    [InlineData("pages/sticky-long", "scrolled-2400")]
    [InlineData("pages/sticky-long", "anchor-performance")]
    [InlineData("pages/tabs", "light-1280")]
    [InlineData("pages/transparency", "light-1280")]
    public void Static_variant_matches_Chrome(string page, string variant)
    {
        List<string> differences = WebUnitLayout.Compare(page, variant);
        Assert.True(differences.Count == 0, WebUnitLayout.Report(differences));
    }

    [Theory]
    [InlineData("blind/contact-sheet", "scripted-1280")]
    [InlineData("blind/contact-sheet", "scripted-scrolled")]
    [InlineData("blind/sprite-compare", "scripted-1280")]
    [InlineData("blind/sprite-compare", "range-25")]
    [InlineData("blind/turntable-strip", "scripted-1280")]
    [InlineData("blind/turntable-strip", "open-frame-3")]
    [InlineData("blind/variant-picker", "scripted-1280")]
    [InlineData("blind/variant-picker", "picked")]
    [InlineData("pages/ab-toggle", "show-b")]
    [InlineData("pages/ab-toggle", "key-b")]
    [InlineData("pages/ab-toggle", "key-b-then-a")]
    [InlineData("pages/before-after-slider", "slider-30")]
    [InlineData("pages/cards-from-data", "scripted-1280")]
    [InlineData("pages/lightbox", "open-3")]
    [InlineData("pages/lightbox", "open-3-escape")]
    [InlineData("pages/review-notes", "details-open")]
    [InlineData("pages/review-notes", "typed-note")]
    [InlineData("pages/review-notes", "range-70")]
    [InlineData("pages/tabs", "tab-fbx")]
    [InlineData("pages/tabs", "tab-hover")]
    public void Scripted_variant_matches_Chrome(string page, string variant)
    {
        List<string> differences = WebUnitLayout.CompareScripted(page, variant);
        Assert.True(differences.Count == 0, WebUnitLayout.Report(differences));
    }
}

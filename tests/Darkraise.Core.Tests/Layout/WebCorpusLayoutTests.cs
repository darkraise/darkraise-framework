namespace Darkraise.Tests.Layout;

// Every static variant of the corpus and blind pages against Chrome 150's boxes (A1).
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
}

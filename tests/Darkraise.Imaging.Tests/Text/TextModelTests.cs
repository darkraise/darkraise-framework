using System.Collections.Immutable;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Windows;
using Xunit;

namespace Darkraise.Imaging.Tests.Text;

public sealed class TextModelTests
{
    [Fact]
    public void Resolve_MissingFamily_Substitutes_WithoutThrowing_AndPreservesRequestedName()
    {
        using var catalog = new WindowsFontCatalog();
        var res = catalog.Resolve("No Such Font 12345", new FontWeight(400), FontStyle.Normal);
        Assert.True(res.IsSubstitute);
        Assert.False(string.IsNullOrEmpty(res.ResolvedFamily));

        // TextContent keeps the requested name verbatim (round-trips on a machine that has the font).
        var tc = new TextContent
        {
            Kind = TextKind.Point,
            Text = "hi",
            Style = new TextStyle { FontFamily = "No Such Font 12345", SizePt = 12 },
        };
        Assert.Equal("No Such Font 12345", tc.Style.FontFamily);
    }

    [Fact]
    public void Resolve_ExactFamily_SegoeUi_IsNotSubstitute()
    {
        using var catalog = new WindowsFontCatalog();
        var res = catalog.Resolve("Segoe UI", new FontWeight(400), FontStyle.Normal);
        Assert.False(res.IsSubstitute);
        Assert.False(string.IsNullOrEmpty(res.ResolvedFamily));
    }

    [Fact]
    public void Resolve_MissingWeight_ReturnsRealFont_WithoutThrowing()
    {
        using var catalog = new WindowsFontCatalog();
        // Weight 350 is not a named weight; the resolver must find the nearest real font, not throw.
        var res = catalog.Resolve("Segoe UI", new FontWeight(350), FontStyle.Normal);
        Assert.False(res.IsSubstitute);
        Assert.False(string.IsNullOrEmpty(res.ResolvedFamily));
    }

    [Fact]
    public async Task GetFamiliesAsync_ReturnsNonEmpty_ContainingSegoeUi()
    {
        using var catalog = new WindowsFontCatalog();
        var families = await catalog.GetFamiliesAsync(TestContext.Current.CancellationToken);
        Assert.False(families.IsDefaultOrEmpty);
        Assert.Contains(families, f => f.Name == "Segoe UI");
    }

    [Fact]
    public async Task GetFamiliesAsync_PreCancelledToken_Throws()
    {
        using var catalog = new WindowsFontCatalog();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await catalog.GetFamiliesAsync(cts.Token));
    }

    [Fact]
    public void TextContent_Defaults_RunsInitialized_And_TransformIdentity()
    {
        var tc = new TextContent
        {
            Kind = TextKind.Paragraph,
            Text = "body",
            Style = new TextStyle { FontFamily = "Segoe UI", SizePt = 14 },
        };
        Assert.False(tc.Runs.IsDefault);
        Assert.Empty(tc.Runs);
        Assert.Equal(Matrix3x2D.Identity, tc.Transform);
    }

    [Fact]
    public void StyleRun_Records_HaveValueEquality()
    {
        var overrides = new RunStyleOverrides(
            FontFamily: "Arial",
            Weight: new FontWeight(700),
            Style: FontStyle.Italic,
            SizePt: 18,
            Color: new ColorRgba(1, 2, 3, 255),
            TrackingPerMille: 10,
            BaselineShiftPt: 2
        );
        var a = new StyleRun(0, 4, overrides);
        var b = new StyleRun(0, 4, overrides);
        Assert.Equal(a, b);

        var c = new StyleRun(0, 5, overrides);
        Assert.NotEqual(a, c);
    }
}

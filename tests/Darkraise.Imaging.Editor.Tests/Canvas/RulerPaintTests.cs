using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

[Collection("ThemeManager")]
public sealed class RulerPaintTests
{
    private static RecordingDrawingContext Paint()
    {
        var ruler = new RulerControl(RulerOrientation.Horizontal)
        {
            View = () => new RulerView(OriginDocumentPx: 0, Scale: 1, Ppi: 72, Unit: RulerUnit.Pixels),
        };
        var ctx = new RecordingDrawingContext();
        ruler.PaintForTest(ctx, new Rectangle(0, 0, 800, 16));
        return ctx;
    }

    [Fact]
    public void TheBandAndLabelsReadTheTheme_InDarkAndInLight()
    {
        var bands = new List<Darkraise.Win32UI.Graphics.Color>();
        try
        {
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                ThemeManager.Initialize(theme, density: EditorTestTheme.Density);
                var tokens = ThemeManager.Current;

                var ctx = Paint();

                var band = Assert.Single(ctx.Fills);
                Assert.Equal(tokens.SurfaceHeader, band.Color);
                bands.Add(band.Color);
                Assert.NotEmpty(ctx.Texts);
                Assert.All(ctx.Texts, label => Assert.Equal(tokens.ForegroundMuted, label.Color));
                Assert.NotEmpty(ctx.Lines);
                Assert.All(ctx.Lines, l => Assert.Equal(tokens.ForegroundSubtle, l.Color));
            }
        }
        finally
        {
            EditorTestTheme.Initialize();
        }

        Assert.NotEqual(bands[0], bands[1]);
    }
}

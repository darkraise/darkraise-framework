namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CountdownTimerTests
{
    public CountdownTimerTests() => ThemeManager.Initialize();

    [Fact]
    public void OnPaintContent_DrawsTextInFontFamilyMonoToken()
    {
        var timer = new CountdownTimer { Width = 160, Height = 60 };
        timer.IsVisualNode = true;
        timer.ArrangeOverride(new Rectangle(0, 0, 160, 60));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(timer, ctx, 160, 60);

        var text = Assert.Single(ctx.Texts);
        Assert.Equal(ThemeManager.Current.FontFamilyMono, text.FontFamily);
    }
}

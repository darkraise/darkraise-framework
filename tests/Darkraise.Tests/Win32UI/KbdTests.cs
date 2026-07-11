namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class KbdTests
{
    public KbdTests() => ThemeManager.Initialize();

    [Fact]
    public void OnPaintContent_DrawsTextInFontFamilyMonoToken()
    {
        var kbd = new Kbd { Text = "Ctrl" };
        var size = kbd.MeasureOverride(new Size(500, 500));
        kbd.IsVisualNode = true;
        kbd.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(kbd, ctx, size.Width, size.Height);

        var text = Assert.Single(ctx.Texts);
        Assert.Equal(ThemeManager.Current.FontFamilyMono, text.FontFamily);
    }

    [Fact]
    public void SmSize_FontSize_UsesCaptionToken()
    {
        var kbd = new Kbd { Text = "Ctrl", Size = Kbd.KbdSize.Sm };
        var size = kbd.MeasureOverride(new Size(500, 500));
        kbd.IsVisualNode = true;
        kbd.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(kbd, ctx, size.Width, size.Height);

        var text = Assert.Single(ctx.Texts);
        Assert.Equal(ThemeManager.Current.FontSizeCaption, text.FontSize);
    }
}

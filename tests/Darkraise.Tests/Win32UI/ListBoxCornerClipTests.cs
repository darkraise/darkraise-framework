namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ListBoxCornerClipTests
{
    public ListBoxCornerClipTests() => ThemeManager.Initialize();

    private static ListBox MakeListBox()
    {
        var lb = new ListBox
        {
            Width = 200,
            Height = 160,
            ItemHeight = 24,
        };
        for (int i = 0; i < 12; i++)
            lb.Items.Add($"Item {i}");
        lb.SelectedIndex = 0;
        return lb;
    }

    [Fact]
    public void OnPaintContent_ClipsContentToInnerRoundedRect()
    {
        var lb = MakeListBox();
        var ctx = new RecordingDrawingContext();
        var content = new Rectangle(1, 1, 198, 158); // inside the 1px border

        lb.PaintContentForTest(ctx, content);

        var clip = Assert.Single(ctx.RoundedClips);
        Assert.Equal(content.X, clip.X, 1f);
        Assert.Equal(content.Y, clip.Y, 1f);
        Assert.Equal(content.Width, clip.W, 1f);
        Assert.Equal(content.Height, clip.H, 1f);
        // Inner radius = RadiusLg - 1px border, and must actually round (> 0).
        Assert.True(clip.Radius > 0f);
    }

    // ── S-28: 1px Border at RadiusLg, no own fill, accent border on focus-VISIBLE only ──

    [Fact]
    public void Frame_NoOwnFill_RadiusLg_AccentBorderIsKeyboardOnly()
    {
        var t = ThemeManager.Current;
        var lb = new ListBox();

        var style = lb.CurrentBoxStyle;
        Assert.Null(style.Background); // host surface shows through — no page-background hole
        Assert.Equal(t.RadiusLg, style.Radius.TopLeft);

        lb.IsFocused = true; // mouse focus: border stays neutral, no ring
        style = lb.CurrentBoxStyle;
        Assert.Equal(t.Border, style.BorderColor);
        Assert.Null(style.FocusRing);

        lb.IsFocusVisible = true; // keyboard: accent border + §6 ring
        style = lb.CurrentBoxStyle;
        Assert.Equal(t.BorderFocus, style.BorderColor);
        Assert.NotNull(style.FocusRing);
    }
}

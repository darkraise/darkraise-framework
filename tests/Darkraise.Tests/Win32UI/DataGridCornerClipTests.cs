namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DataGridCornerClipTests
{
    public DataGridCornerClipTests() => ThemeManager.Initialize();

    private static DataGrid MakeGrid()
    {
        var grid = new DataGrid { Width = 300, Height = 120 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => o?.ToString() ?? "",
            }
        );
        grid.ItemsSource = Enumerable.Range(0, 50).Select(i => (object)$"row {i}").ToList();
        return grid;
    }

    [Fact]
    public void OnPaintContent_ClipsContentToInnerRoundedRect()
    {
        var grid = MakeGrid();
        var ctx = new RecordingDrawingContext();
        var content = new Rectangle(1, 1, 298, 118); // inside the 1px border

        grid.PaintContentForTest(ctx, content);

        var clip = Assert.Single(ctx.RoundedClips);
        Assert.Equal(content.X, clip.X, 1f);
        Assert.Equal(content.Y, clip.Y, 1f);
        Assert.Equal(content.Width, clip.W, 1f);
        Assert.Equal(content.Height, clip.H, 1f);
        // Inner radius = RadiusLg - 1px border, and must actually round (> 0).
        Assert.True(clip.Radius > 0f);
    }

    // ── D-27: frame is 1px Border at RadiusLg; mouse focus must NOT recolor it ──

    [Fact]
    public void Frame_RadiusLg_BorderStaysNeutralOnMouseFocus()
    {
        var t = ThemeManager.Current;
        var grid = new DataGrid { IsFocused = true }; // mouse focus: IsFocusVisible stays false

        var style = grid.CurrentBoxStyle;
        Assert.Equal(t.RadiusLg, style.Radius.TopLeft);
        Assert.Equal(t.Border, style.BorderColor);
        Assert.Null(style.FocusRing); // §6: mouse/pointer focus shows no ring
    }

    [Fact]
    public void Frame_KeyboardFocus_ShowsRingOnly_BorderStillNeutral()
    {
        var t = ThemeManager.Current;
        var grid = new DataGrid { IsFocused = true, IsFocusVisible = true };

        var style = grid.CurrentBoxStyle;
        Assert.Equal(t.Border, style.BorderColor); // focus is expressed only by the ring
        Assert.NotNull(style.FocusRing);
    }
}

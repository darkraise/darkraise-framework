namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// §M #19: the selection/focus outline layer is clipped to the DATA area, whose bottom corners are
/// the grid's own rounded bottom corners. A square clip there lets the last row's outline square off
/// the frame. The top edge sits under the header, mid-frame, so it stays square — a non-uniform
/// radius, which only became expressible once SetClipRoundedRect stopped degrading (§M #2).
/// </summary>
[Collection("ThemeManager")]
public class DataGridSelectionOutlineClipTests
{
    public DataGridSelectionOutlineClipTests() => ThemeManager.Initialize();

    private static DataGrid MakeGrid()
    {
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => o?.ToString() ?? "",
            }
        );
        grid.ItemsSource = Enumerable.Range(0, 20).Select(i => (object)$"row {i}").ToList();
        return grid;
    }

    [Fact]
    public void SelectionOutlines_ClipRoundsBottomCornersOnly()
    {
        var grid = MakeGrid();
        grid.SetFocusedCellForTest(1, 0);
        var ctx = new RecordingDrawingContext();

        grid.PaintForegroundForTest(ctx, new Rectangle(1, 1, 298, 198));

        var clip = Assert.Single(ctx.RoundedClips);
        Assert.Equal(0f, clip.Corners.TopLeft);
        Assert.Equal(0f, clip.Corners.TopRight);
        Assert.True(clip.Corners.BottomRight > 0f, "bottom corners coincide with the grid frame, so they must round");
        Assert.True(clip.Corners.BottomLeft > 0f, "bottom corners coincide with the grid frame, so they must round");
    }

    [Fact]
    public void SelectionOutlineClip_CoversTheDataAreaOnly()
    {
        var grid = MakeGrid();
        grid.SetFocusedCellForTest(1, 0);
        var ctx = new RecordingDrawingContext();
        var content = new Rectangle(1, 1, 298, 198);

        grid.PaintForegroundForTest(ctx, content);

        var clip = Assert.Single(ctx.RoundedClips);
        Assert.Equal(content.X, clip.X, 1f);
        Assert.Equal(content.Y + grid.HeaderHeight, clip.Y, 1f);
        Assert.Equal(content.Width, clip.W, 1f);
        Assert.Equal(content.Height - grid.HeaderHeight, clip.H, 1f);
    }
}

namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DataGridCustomCellTests
{
    public DataGridCustomCellTests() => ThemeManager.Initialize();

    [Fact]
    public void PaintContext_CarriesItsValues()
    {
        var ctx = new RecordingDrawingContext();
        var pc = new DataGridCellPaintContext
        {
            Context = ctx,
            Bounds = new Rectangle(1, 2, 3, 4),
            Padding = 8,
            RowItem = "x",
            RowIndex = 5,
            ColumnIndex = 6,
            IsSelected = true,
            IsRowHovered = false,
            Enabled = true,
            Tokens = ThemeManager.Current,
            Renderer = ThemeRenderer.Instance,
            MousePosition = (7, 8),
        };

        Assert.Equal(5, pc.RowIndex);
        Assert.Equal(8, pc.Padding);
        Assert.Equal((7, 8), pc.MousePosition);
        Assert.True(pc.IsSelected);
    }

    [Fact]
    public void MouseContext_HandledIsSettable()
    {
        var mc = new DataGridCellMouseContext
        {
            Grid = new DataGrid(),
            RowItem = "r",
            RowIndex = 2,
            ColumnIndex = 3,
            LocalX = 4,
            LocalY = 5,
            Bounds = new Rectangle(0, 0, 10, 10),
            Button = MouseButton.Left,
        };

        Assert.False(mc.Handled);
        mc.Handled = true;
        Assert.True(mc.Handled);
        Assert.Equal(4, mc.LocalX);
    }
}

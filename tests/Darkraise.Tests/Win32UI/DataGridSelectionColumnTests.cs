namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DataGridSelectionColumnTests
{
    public DataGridSelectionColumnTests() => ThemeManager.Initialize();

    private sealed record Row(string Name, string Role);

    private static List<Row> Rows(int n) => Enumerable.Range(0, n).Select(i => new Row($"Name{i}", $"Role{i}")).ToList();

    private static DataGrid MakeGrid(int rows = 3)
    {
        var g = new DataGrid { Width = 300, Height = 400 };
        g.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => ((Row)o).Name,
            }
        );
        g.Columns.Add(
            new DataGridColumn
            {
                Header = "Role",
                Flex = 1,
                ValueGetter = o => ((Row)o).Role,
            }
        );
        g.ItemsSource = Rows(rows);
        return g;
    }

    private static bool SameRgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;

    [Fact]
    public void Enabling_InsertsMarkerColumnAtIndexZero()
    {
        var g = MakeGrid();
        g.ShowSelectionColumn = true;
        Assert.Equal(3, g.Columns.Count);
        Assert.True(g.Columns[0].IsSelectionColumn);
        Assert.Equal(44, g.Columns[0].Width);
    }

    [Fact]
    public void Disabling_RemovesMarkerColumn()
    {
        var g = MakeGrid();
        g.ShowSelectionColumn = true;
        g.ShowSelectionColumn = false;
        Assert.Equal(2, g.Columns.Count);
        Assert.DoesNotContain(g.Columns, c => c.IsSelectionColumn);
    }

    [Fact]
    public void Enabling_ForcesMultipleSelectionMode()
    {
        var g = MakeGrid();
        Assert.Equal(DataGridSelectionMode.Single, g.SelectionMode);
        g.ShowSelectionColumn = true;
        Assert.Equal(DataGridSelectionMode.Multiple, g.SelectionMode);
    }

    [Fact]
    public void Reconcile_IsIdempotent_AcrossRepaints()
    {
        var g = MakeGrid();
        g.ShowSelectionColumn = true;
        var ctx = new RecordingDrawingContext();
        g.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 398));
        g.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 398));
        Assert.Single(g.Columns.Where(c => c.IsSelectionColumn));
        Assert.True(g.Columns[0].IsSelectionColumn);
    }

    [Fact]
    public void EffectiveHighlight_FalseWhenColumnOn()
    {
        var g = MakeGrid();
        Assert.True(g.EffectiveShowSelectionHighlight); // default: highlight on, no column
        g.ShowSelectionColumn = true;
        Assert.False(g.EffectiveShowSelectionHighlight);
    }

    [Fact]
    public void AllRowsSelected_And_NoRowsSelected_TrackSelection()
    {
        var g = MakeGrid(3);
        g.ShowSelectionColumn = true;
        Assert.False(g.AllRowsSelected);
        Assert.True(g.NoRowsSelected);

        g.SelectRows(0, 1, 2);
        Assert.True(g.AllRowsSelected);
        Assert.False(g.NoRowsSelected);

        g.SelectRows(0);
        Assert.False(g.AllRowsSelected);
        Assert.False(g.NoRowsSelected);
    }

    [Fact]
    public void ToggleRowSelection_AddsThenRemoves()
    {
        var g = MakeGrid(3);
        g.ShowSelectionColumn = true;
        g.ToggleRowSelection(1);
        Assert.Contains(1, g.SelectedRows);
        g.ToggleRowSelection(1);
        Assert.DoesNotContain(1, g.SelectedRows);
    }

    [Fact]
    public void ToggleSelectAll_CyclesAllThenNone()
    {
        var g = MakeGrid(3);
        g.ShowSelectionColumn = true;
        g.ToggleSelectAll();
        Assert.Equal(3, g.SelectedRows.Count);
        g.ToggleSelectAll();
        Assert.Empty(g.SelectedRows);
    }
}

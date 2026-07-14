namespace Darkraise.Tests.Win32UI;

using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DataGridDateEditTests
{
    public DataGridDateEditTests() => ThemeManager.Initialize();

    private sealed class Event
    {
        public string Name { get; set; } = "";
        public DateTime When { get; set; } = new(2026, 6, 14);
    }

    private static DataGrid MakeDateGrid(out List<Event> rows)
    {
        rows = new List<Event>
        {
            new() { Name = "A", When = new DateTime(2026, 6, 14) },
            new() { Name = "B", When = new DateTime(2026, 1, 1) },
        };
        var grid = new DataGrid { Width = 320, Height = 200 };
        grid.Columns.Add(DataGridColumn.Text<Event>("Name", e => e.Name, (e, v) => e.Name = v));
        grid.Columns.Add(DataGridColumn.Date<Event>("When", e => e.When, (e, v) => e.When = v));
        grid.ItemsSource = rows;
        return grid;
    }

    [Fact]
    public void DateFactory_WiresGetSetMinMaxAndDisplay()
    {
        var e = new Event { When = new DateTime(2026, 6, 14) };
        var col = DataGridColumn.Date<Event>(
            "When",
            x => x.When,
            (x, v) => x.When = v,
            min: new DateTime(2026, 1, 1),
            max: new DateTime(2026, 12, 31)
        );

        Assert.Equal(EditorKind.Date, col.Editor);
        Assert.True(col.Editable);
        Assert.Equal(new DateTime(2026, 1, 1), col.MinDate);
        Assert.Equal(new DateTime(2026, 12, 31), col.MaxDate);
        Assert.Equal(new DateTime(2026, 6, 14).ToString("d", CultureInfo.InvariantCulture), col.ValueGetter!(e));
        Assert.Equal(new DateTime(2026, 6, 14), col.GetEditValue!(e));
        col.SetValue!(e, new DateTime(2026, 7, 1));
        Assert.Equal(new DateTime(2026, 7, 1), e.When);
    }

    [Fact]
    public void Date_OpensCalendar_SeededToCurrentValue()
    {
        var grid = MakeDateGrid(out _);
        grid.BeginEditForTest(0, 1);
        Assert.True(grid.IsDateOpenForTest);
        Assert.Equal(new DateTime(2026, 6, 14), grid.DateCalendarForTest!.SelectedDate);
    }

    [Fact]
    public void Date_PickDay_CommitsValue_AndCloses()
    {
        var grid = MakeDateGrid(out var rows);
        object? edited = null;
        grid.CellEdited += (_, e) => edited = e.NewValue;

        grid.BeginEditForTest(0, 1);
        grid.PickDateForTest(new DateTime(2026, 6, 20));

        Assert.Equal(new DateTime(2026, 6, 20), rows[0].When);
        Assert.Equal(new DateTime(2026, 6, 20), edited);
        Assert.False(grid.IsDateOpenForTest);
    }

    [Fact]
    public void Date_SeedDoesNotCommit()
    {
        var grid = MakeDateGrid(out var rows);
        bool edited = false;
        grid.CellEdited += (_, _) => edited = true;

        grid.BeginEditForTest(0, 1);
        Assert.True(grid.IsDateOpenForTest);
        Assert.False(edited);
        Assert.Equal(new DateTime(2026, 6, 14), rows[0].When);
    }

    [Fact]
    public void Date_Veto_KeepsValue_StaysOpen()
    {
        var grid = MakeDateGrid(out var rows);
        grid.CellEditCommitting += (_, e) => e.Cancel = true;

        grid.BeginEditForTest(0, 1);
        grid.PickDateForTest(new DateTime(2026, 6, 20));

        Assert.Equal(new DateTime(2026, 6, 14), rows[0].When);
        Assert.True(grid.IsDateOpenForTest);
    }

    [Fact]
    public void Date_Escape_Cancels()
    {
        var grid = MakeDateGrid(out var rows);
        grid.BeginEditForTest(0, 1);
        grid.PressKeyForTest(0x1B);
        Assert.False(grid.IsDateOpenForTest);
        Assert.Equal(new DateTime(2026, 6, 14), rows[0].When);
    }

    [Fact]
    public void Date_CancelsOnSort_AndOnClickAway()
    {
        var grid = MakeDateGrid(out _);
        grid.BeginEditForTest(0, 1);
        grid.SortColumnForTest(0, SortDirection.Ascending);
        Assert.False(grid.IsDateOpenForTest);

        grid.BeginEditForTest(0, 1);
        Assert.True(grid.IsDateOpenForTest);
        grid.OnMouseDown(MouseButton.Left, 40, 1 + grid.HeaderHeight + grid.RowHeight + 5);
        Assert.False(grid.IsDateOpenForTest);
    }

    [Fact]
    public void Date_ArrowKeys_MoveGridFocus_WithoutCommitting()
    {
        var grid = MakeDateGrid(out var rows);
        grid.BeginEditForTest(0, 1); // 2026-06-14
        grid.PressKeyForTest(0x27); // Right → grid focus on 2026-06-15, but NOT committed

        Assert.True(grid.IsDateOpenForTest); // still open
        Assert.Equal(new DateTime(2026, 6, 15), grid.DateCalendarForTest!.FocusedDate); // highlight moved
        Assert.Equal(new DateTime(2026, 6, 14), grid.DateCalendarForTest!.SelectedDate); // selection untouched
        Assert.Equal(new DateTime(2026, 6, 14), rows[0].When); // not committed yet
    }

    [Fact]
    public void Date_Enter_CommitsHighlightedDay()
    {
        var grid = MakeDateGrid(out var rows);
        grid.BeginEditForTest(0, 1);
        grid.PressKeyForTest(0x28); // Down → +7 days = 2026-06-21
        grid.PressKeyForTest(0x0D); // Enter commits the highlighted day

        Assert.Equal(new DateTime(2026, 6, 21), rows[0].When);
        Assert.False(grid.IsDateOpenForTest);
    }

    [Fact]
    public void Date_ArrowKeys_DoNotNavigateGridBehindCalendar()
    {
        var grid = MakeDateGrid(out _);
        grid.BeginEditForTest(0, 1);
        grid.PressKeyForTest(0x28); // Down — drives the calendar, not grid focus
        Assert.True(grid.IsDateOpenForTest);
        Assert.Equal((0, 1), grid.FocusedCellForTest);
    }
}

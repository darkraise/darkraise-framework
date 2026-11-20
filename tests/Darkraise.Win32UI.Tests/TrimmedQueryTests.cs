using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// Spec UX-1 (Ruling, planning 2026-11-20): the Editor asks the framework whether a row shows its text cut.
[Collection("ThemeManager")]
public sealed class TrimmedQueryTests
{
    public TrimmedQueryTests() => ThemeManager.Initialize();

    static DataGrid Grid(int width, string text)
    {
        var grid = new DataGrid();
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Problem",
                Flex = 1,
                ValueGetter = item => (string)item,
            }
        );
        grid.ItemsSource = new List<object> { text };
        grid.Measure(new Size(width, 300));
        grid.ArrangeOverride(new Rectangle(0, 0, width, 300));
        return grid;
    }

    [Fact]
    public void DataGrid_IsCellTrimmed_AnswersFromTheCurrentWidth()
    {
        Assert.True(Grid(200, "AUT006 " + new string('x', 200)).IsCellTrimmed(0, 0));
        Assert.False(Grid(1600, "AUT017 Retries are ignored.").IsCellTrimmed(0, 0));
        Assert.False(new DataGrid().IsCellTrimmed(0, 0));
    }

    [Fact]
    public void LogView_IsLineTrimmed_AnswersFromTheCurrentWidth()
    {
        var log = new LogView();
        var longLine = new LogViewLine(LogViewLevel.Error, "Run r1 of 'f' failed: " + new string('x', 400));
        var shortLine = new LogViewLine(LogViewLevel.Info, "Run r1 of 'f' finished.");
        log.Append(longLine);
        log.Append(shortLine);

        Assert.False(log.IsLineTrimmed(longLine));

        log.Measure(new Size(600, 300));
        log.ArrangeOverride(new Rectangle(0, 0, 600, 300));

        Assert.True(log.IsLineTrimmed(longLine));
        Assert.False(log.IsLineTrimmed(shortLine));
    }
}

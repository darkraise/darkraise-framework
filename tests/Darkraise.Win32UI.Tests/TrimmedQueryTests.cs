using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// Spec UX-1 (Ruling, planning 2026-11-20): the Editor asks the framework whether a row shows its text cut.
[Collection("ThemeManager")]
public sealed class TrimmedQueryTests
{
    public TrimmedQueryTests() => ThemeManager.Initialize();

    static DataGrid Grid(int width, string text, int rows = 1, DataGridColumn? column = null)
    {
        var grid = new DataGrid();
        grid.Columns.Add(
            column
                ?? new DataGridColumn
                {
                    Header = "Problem",
                    Flex = 1,
                    ValueGetter = item => (string)item,
                }
        );
        grid.ItemsSource = new List<object> { text }
            .Concat(Enumerable.Repeat<object>("filler", rows - 1))
            .ToList();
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

    // The longest run of x that a cell shows whole while the grid does not scroll.
    static int LongestWhole(Func<string, bool> trimmed)
    {
        int n = 1;
        while (!trimmed(new string('x', n + 1)))
            n++;
        return n;
    }

    // The paint keeps a scrollbar's width free once the rows overflow, so text that fit before is cut then.
    [Fact]
    public void DataGrid_IsCellTrimmed_KeepsTheScrollbarsRoom_OnceTheRowsOverflow()
    {
        int n = LongestWhole(text => Grid(400, text).IsCellTrimmed(0, 0));

        Assert.False(Grid(400, new string('x', n)).IsCellTrimmed(0, 0));
        Assert.True(Grid(400, new string('x', n), rows: 200).IsCellTrimmed(0, 0));
    }

    [Fact]
    public void DataGrid_IsCellTrimmed_IsFalse_ForACellItDoesNotPaintAsText()
    {
        var painted = new DataGridColumn
        {
            Header = "Problem",
            Flex = 1,
            ValueGetter = item => (string)item,
            CustomPaint = _ => { },
        };

        Assert.False(Grid(200, "AUT006 " + new string('x', 200), column: painted).IsCellTrimmed(0, 0));
    }

    [Fact]
    public void LogView_IsLineTrimmed_KeepsTheScrollbarsRoom_OnceTheLinesOverflow()
    {
        static (LogView Log, LogViewLine Line) Log(string text, int lines)
        {
            var log = new LogView();
            var line = new LogViewLine(LogViewLevel.Info, text);
            log.Append(line);
            for (int i = 1; i < lines; i++)
                log.Append(new LogViewLine(LogViewLevel.Info, "filler"));
            log.Measure(new Size(400, 300));
            log.ArrangeOverride(new Rectangle(0, 0, 400, 300));
            return (log, line);
        }
        int n = LongestWhole(text => Log(text, 1) is var (log, line) && log.IsLineTrimmed(line));

        var (whole, wholeLine) = Log(new string('x', n), 1);
        var (scrolling, scrollingLine) = Log(new string('x', n), 200);

        Assert.False(whole.IsLineTrimmed(wholeLine));
        Assert.True(scrolling.IsLineTrimmed(scrollingLine));
    }
}

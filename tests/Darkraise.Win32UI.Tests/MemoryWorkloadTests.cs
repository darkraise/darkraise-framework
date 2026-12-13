namespace Darkraise.Win32UI.Tests;

using System.Diagnostics;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Scenes;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class MemoryWorkloadTests
{
    public MemoryWorkloadTests() => ThemeManager.Initialize();

    private static Label[] Labels(int count)
    {
        var labels = new Label[count];
        for (int i = 0; i < count; i++)
        {
            labels[i] = new Label();
            _ = labels[i].CurrentBoxStyle;
            _ = labels[i].Handle;
        }
        return labels;
    }

    private static CodeDisplay Editor(string text, CodeLanguage language)
    {
        var editor = new CodeDisplay
        {
            Width = 960,
            Height = 640,
            ReadOnly = false,
            Language = language,
            Code = text,
        };
        _ = editor.DebugLineStartDepths();
        return editor;
    }

    private static DataGrid Grid()
    {
        var grid = new DataGrid();
        grid.Columns.Add(DataGridColumn.Number<GridRow>("Price", r => r.Price, (_, _) => { }));
        grid.ItemsSource = SceneData.Rows();
        return grid;
    }

    [Fact]
    public void OrderSnapshotsStayStableWithoutCopyingEveryRow()
    {
        using var grid = Grid();
        var initial = grid.DisplayOrder;
        grid.SortBy(0, SortDirection.Ascending);
        long start = GC.GetAllocatedBytesForCurrentThread();
        var sorted = grid.DisplayOrder;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        var expected = sorted.ToArray();
        grid.SortBy(0, SortDirection.Descending);
        grid.ItemsSource = null;
        Assert.Equal(Enumerable.Range(0, 100_000), initial);
        Assert.Equal(expected, sorted);
        Assert.ThrowsAny<ArgumentOutOfRangeException>(() => initial[initial.Count]);
        Assert.True(bytes < 4096, $"Allocated {bytes} bytes for one snapshot");
    }

    [Fact]
    public void VisualLabelsAndPlainLinesHaveBoundedAllocation()
    {
        foreach (var label in Labels(32))
            label.Dispose();
        using var warm = Editor("ready", CodeLanguage.PlainText);
        string text = string.Concat(Enumerable.Repeat("hello\n", 10000));
        long start = GC.GetAllocatedBytesForCurrentThread();
        var labels = Labels(5000);
        long perLabel = (GC.GetAllocatedBytesForCurrentThread() - start) / labels.Length;
        foreach (var label in labels)
            label.Dispose();
        start = GC.GetAllocatedBytesForCurrentThread();
        using var editor = Editor(text, CodeLanguage.PlainText);
        long perLine = (GC.GetAllocatedBytesForCurrentThread() - start) / 10000;
        Console.WriteLine($"perLabel={perLabel} perLine={perLine}");
        Assert.True(perLine < 120, $"Allocated {perLine} bytes per plain line");
        Assert.True(perLabel < 590, $"Allocated {perLabel} bytes per label");
    }

    [Fact]
    public void StyleOverridesAreLocalAndVisualNodesStayHandleFree()
    {
        using var first = new Label();
        using var second = new Label();
        var original = second.CurrentBoxStyle;
        first.CornerRadius = 8;
        Assert.NotEqual(original, first.CurrentBoxStyle);
        Assert.Equal(original, second.CurrentBoxStyle);
        first.CornerRadius = null;
        Assert.Equal(original, first.CurrentBoxStyle);
        second.CornerRadius = 5;
        Assert.Equal(original, first.CurrentBoxStyle);
        first.DestroyHandle();
        Assert.Equal(IntPtr.Zero, first.Handle);
    }

    // Control.StoreBoxStyle shares one instance between controls whose style is plain, and it decides
    // that property by property. A property added to BoxStyle must be added to that check and to this list.
    [Fact]
    public void PlainStyleSharingKnowsEveryBoxStyleProperty()
    {
        string[] known =
        [
            "Background",
            "BackgroundGradient",
            "BorderColor",
            "BorderThickness",
            "BorderWidth",
            "ClipChildren",
            "ClipContent",
            "FocusRing",
            "Opacity",
            "Radius",
            "Shadows",
        ];
        var settable = typeof(Darkraise.Win32UI.Graphics.BoxStyle).GetProperties().Where(p => p.CanWrite).Select(p => p.Name).Order();
        Assert.Equal(known, settable);
    }

    [Fact]
    public void LargeSpliceUndoAndResetMatchFullTokenization()
    {
        using var editor = Editor("/* start\ninside\n*/\nvar tail = 123;\n", CodeLanguage.CSharp);
        string before = editor.DebugTokenSnapshot();
        editor.InsertSnippet(string.Concat(Enumerable.Repeat("var i = 1;\n", 8192)));
        string expanded = editor.DebugTokenSnapshot();
        Assert.True(expanded.Length > before.Length * 100);
        editor.DebugForceFullRetokenize();
        Assert.Equal(expanded, editor.DebugTokenSnapshot());
        editor.Undo();
        Assert.Equal(before, editor.DebugTokenSnapshot());
        editor.Language = CodeLanguage.PlainText;
        editor.Code = "short\n\n" + new string('x', 1000);
        var plain = editor.DebugTokenSnapshot();
        editor.TypeText("z");
        editor.Undo();
        Assert.Equal(plain, editor.DebugTokenSnapshot());
    }

    [Fact(Explicit = true)]
    public void ReportMemoryWorkloads()
    {
        foreach (var label in Labels(64))
            label.Dispose();
        using var warm = Editor("var x = 42;", CodeLanguage.CSharp);
        using var grid = Grid();
        grid.SortBy(0, SortDirection.Ascending);
        string text = string.Concat(Enumerable.Repeat("var x = 42;\n", 100_000));
        var labels = Measure("labels", () => Labels(50_000));
        foreach (var label in labels)
            label.Dispose();
        using var plain = Measure("plain", () => Editor(text, CodeLanguage.PlainText));
        using var code = Measure("csharp", () => Editor(text, CodeLanguage.CSharp));
        Measure(
            "snapshot100",
            () =>
            {
                var snapshots = new IReadOnlyList<int>[100];
                for (int i = 0; i < snapshots.Length; i++)
                    snapshots[i] = grid.DisplayOrder;
                return snapshots;
            }
        );
        Measure(
            "sort4",
            () =>
            {
                for (int i = 0; i < 4; i++)
                    grid.SortBy(0, i % 2 == 0 ? SortDirection.Descending : SortDirection.Ascending);
                return grid;
            }
        );
        GC.KeepAlive(labels);
        GC.KeepAlive(plain);
        GC.KeepAlive(code);
    }

    private static T Measure<T>(string name, Func<T> create)
    {
        long heap = GC.GetTotalMemory(true);
        long start = GC.GetAllocatedBytesForCurrentThread();
        long before = Stopwatch.GetTimestamp();
        T result = create();
        double ms = Stopwatch.GetElapsedTime(before).TotalMilliseconds;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        long retained = GC.GetTotalMemory(true) - heap;
        Console.WriteLine($"{name} allocated={bytes} retained={retained} ms={ms:F2}");
        return result;
    }
}

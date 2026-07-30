using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

[Collection("ThemeManager")]
public class FileBrowserSearchDebounceTests : IDisposable
{
    private readonly List<string> _tempDirs = [];

    public FileBrowserSearchDebounceTests() => ThemeManager.Initialize();

    public void Dispose()
    {
        foreach (var dir in _tempDirs)
            Directory.Delete(dir, recursive: true);
    }

    private FileBrowserView OpenView()
    {
        var dir = Path.Combine(Path.GetTempPath(), "drui_fbv_debounce_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return new FileBrowserView(FileBrowserMode.Open, null, dir, null);
    }

    [Fact]
    public void Typing_UpdatesTheQueryImmediatelyButDoesNotRefreshPerKeystroke()
    {
        var view = OpenView();
        int before = view.RefreshCountForTest;

        view.TypeSearchForTest("r");
        view.TypeSearchForTest("re");
        view.TypeSearchForTest("rep");

        Assert.Equal("rep", view.SearchQueryForTest);
        Assert.Equal(before, view.RefreshCountForTest);
    }

    [Fact]
    public void Flush_RunsThePendingSearchExactlyOnce()
    {
        var view = OpenView();
        view.TypeSearchForTest("rep");
        int before = view.RefreshCountForTest;

        view.FlushSearchForTest();

        Assert.Equal(before + 1, view.RefreshCountForTest);
    }

    [Fact]
    public void ClearingTheQuery_RefreshesWithoutWaiting()
    {
        var view = OpenView();
        view.TypeSearchForTest("rep");
        view.FlushSearchForTest();
        int before = view.RefreshCountForTest;

        view.TypeSearchForTest("");

        Assert.Equal(before + 1, view.RefreshCountForTest);
    }
}

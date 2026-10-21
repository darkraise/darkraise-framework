namespace Darkraise.Win32UI.Tests;

using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Darkraise.Win32UI.Controls;

public class CommandPaletteSessionTests
{
    private sealed class FakeSource(string? prefix, string title) : ICommandPaletteSource
    {
        public string? Prefix { get; } = prefix;
        public string Title { get; } = title;
        public string Placeholder => $"Search {Title}";
        public int Calls;
        public CancellationToken LastToken;
        public TaskCompletionSource<IReadOnlyList<CommandPaletteItem>> Pending = new();

        public Task<IReadOnlyList<CommandPaletteItem>> GetItemsAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            LastToken = cancellationToken;
            Pending = new TaskCompletionSource<IReadOnlyList<CommandPaletteItem>>();
            return Pending.Task;
        }

        public void Complete(params CommandPaletteItem[] items) => Pending.SetResult(items);
    }

    private sealed class ThrowingSource : ICommandPaletteSource
    {
        public int Calls;
        public string? Prefix => null;
        public string Title => "Broken";
        public string Placeholder => "Search Broken";

        public Task<IReadOnlyList<CommandPaletteItem>> GetItemsAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            throw new InvalidOperationException("Source offline");
        }
    }

    private static CommandPaletteItem Item(string label, string? group = null) => new(label) { Group = group };

    private static CommandPaletteSession Session(int max, params ICommandPaletteSource[] sources) =>
        new(sources, max, action => action());

    [Fact]
    public void DefaultSourceAppliesWithoutAPrefix()
    {
        var files = new FakeSource(null, "Files");
        var commands = new FakeSource(">", "Commands");
        var session = Session(200, files, commands);

        session.SetQuery("rep");

        Assert.Same(files, session.ActiveSource);
        Assert.Equal("Loading…", session.Status);
    }

    [Fact]
    public void AnEmptyPrefixIsTheDefaultSource()
    {
        var files = new FakeSource("", "Files");
        var commands = new FakeSource(">", "Commands");
        var session = Session(200, files, commands);

        session.SetQuery("rep");

        Assert.Same(files, session.ActiveSource);
    }

    [Fact]
    public void PrefixSelectsItsSourceAndIsStripped()
    {
        var files = new FakeSource(null, "Files");
        var commands = new FakeSource(">", "Commands");
        var session = Session(200, files, commands);

        session.SetQuery(">sav");
        commands.Complete(Item("Save"), Item("Close"));

        Assert.Same(commands, session.ActiveSource);
        Assert.Equal(["Save"], session.Rows.Select(r => r.Item.Label));
    }

    [Fact]
    public void ItemsLoadOncePerSession()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);

        session.SetQuery("a");
        files.Complete(Item("alpha"));
        session.SetQuery("al");

        Assert.Equal(1, files.Calls);
        Assert.Equal(["alpha"], session.Rows.Select(r => r.Item.Label));
    }

    [Fact]
    public void SwitchingSourceCancelsThePendingLoadAndDropsItsResult()
    {
        var files = new FakeSource(null, "Files");
        var commands = new FakeSource(">", "Commands");
        var session = Session(200, files, commands);

        session.SetQuery("x");
        var filesToken = files.LastToken;
        var stale = files.Pending;
        session.SetQuery(">x");
        stale.SetResult([Item("x-file")]);

        Assert.True(filesToken.IsCancellationRequested);
        Assert.Same(commands, session.ActiveSource);
        Assert.Equal("Loading…", session.Status);
        Assert.Empty(session.Rows);
    }

    [Fact]
    public void AFailingSourceShowsItsMessage()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);

        session.SetQuery("x");
        files.Pending.SetException(new InvalidOperationException("Index unavailable"));

        Assert.Equal("Index unavailable", session.Status);
        Assert.Empty(session.Rows);
    }

    [Fact]
    public void ACancelledLoadShowsAStatus()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);

        session.SetQuery("x");
        files.Pending.SetCanceled();

        Assert.NotEmpty(session.Status);
        Assert.Empty(session.Rows);

        session.SetQuery("xy");

        Assert.Equal(1, files.Calls);
        Assert.NotEmpty(session.Status);
    }

    [Fact]
    public void AnEmptyErrorMessageShowsLoadingFailed()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);

        session.SetQuery("x");
        files.Pending.SetException(new InvalidOperationException(""));

        Assert.Equal("Loading failed", session.Status);
    }

    [Fact]
    public void WithAQueryGroupsOrderByTheirBestScore()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);

        session.SetQuery("s");
        files.Complete(Item("Save", "File"), Item("Open settings", "Preferences"), Item("Settings", "Preferences"));

        Assert.Equal(["Save", "Settings", "Open settings"], session.Rows.Select(r => r.Item.Label));
        Assert.Equal(["File", "Preferences", null], session.Rows.Select(r => r.GroupHeader));
    }

    [Fact]
    public void WithoutAQuerySourceOrderAndFirstSeenGroupsAreKept()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);

        session.SetQuery("");
        files.Complete(Item("A", "g2"), Item("B", "g1"), Item("C", "g2"));

        Assert.Equal(["A", "C", "B"], session.Rows.Select(r => r.Item.Label));
        Assert.Equal(["g2", null, "g1"], session.Rows.Select(r => r.GroupHeader));
    }

    [Fact]
    public void ASingleGroupShowsNoHeader()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);

        session.SetQuery("");
        files.Complete(Item("A"), Item("B"));

        Assert.All(session.Rows, row => Assert.Null(row.GroupHeader));
    }

    [Fact]
    public void RowsCarryTheMatchSpans()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);

        session.SetQuery("qs");
        files.Complete(Item("Quick Save"));

        Assert.Equal(2, session.Rows.Single().Spans.Count);
    }

    [Fact]
    public void CappedResultsReportShownOfTotal()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(3, files);

        session.SetQuery("");
        files.Complete(Item("a"), Item("b"), Item("c"), Item("d"), Item("e"));

        Assert.Equal(3, session.Rows.Count);
        Assert.Equal("3 of 5", session.Status);
    }

    [Fact]
    public void NoMatchesReportsSo()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);

        session.SetQuery("zzz");
        files.Complete(Item("Save"));

        Assert.Empty(session.Rows);
        Assert.Equal("No matching results", session.Status);
    }

    [Fact]
    public void CancelCancelsThePendingLoad()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);

        session.SetQuery("x");
        session.Cancel();

        Assert.True(files.LastToken.IsCancellationRequested);
    }

    [Fact]
    public void ASourceThatThrowsBeforeReturningATask_ShowsItsMessage_AndIsNotAskedAgain()
    {
        var broken = new ThrowingSource();
        var session = Session(200, broken);

        session.SetQuery("x");
        session.SetQuery("xy");

        Assert.Equal("Source offline", session.Status);
        Assert.Empty(session.Rows);
        Assert.Equal(1, broken.Calls);
    }

    [Fact]
    public void DisposeCancelsThePendingLoad_AndDropsItsResult()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);
        session.SetQuery("x");
        var pending = files.Pending;

        session.Dispose();
        pending.SetResult([Item("x-file")]);

        Assert.True(files.LastToken.IsCancellationRequested);
        Assert.Empty(session.Rows);
    }

    [Fact]
    public void DisposeDropsALateFailure_AndKeepsTheStatus()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);
        session.SetQuery("x");
        var pending = files.Pending;

        session.Dispose();
        pending.SetException(new InvalidOperationException("Source offline"));

        Assert.Equal("Loading…", session.Status);
        Assert.Empty(session.Rows);
    }

    [Fact]
    public void ChangedFiresWhenRowsChange()
    {
        int changed = 0;
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);
        session.Changed += () => changed++;

        session.SetQuery("");
        files.Complete(Item("a"));

        Assert.True(changed >= 2);
    }
}

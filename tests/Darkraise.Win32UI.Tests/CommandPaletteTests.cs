namespace Darkraise.Win32UI.Tests;

using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CommandPaletteTests
{
    public CommandPaletteTests() => ThemeManager.Initialize();

    private sealed class StaticSource(params CommandPaletteItem[] items) : ICommandPaletteSource
    {
        public int Calls;
        public string? Prefix => null;
        public string Title => "Commands";
        public string Placeholder => "Type a command";

        public Task<IReadOnlyList<CommandPaletteItem>> GetItemsAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<CommandPaletteItem>>(items);
        }
    }

    private sealed class PendingSource : ICommandPaletteSource
    {
        public CancellationToken Token;
        public string? Prefix => null;
        public string Title => "Slow";
        public string Placeholder => "Loading";

        public Task<IReadOnlyList<CommandPaletteItem>> GetItemsAsync(CancellationToken cancellationToken = default)
        {
            Token = cancellationToken;
            return new TaskCompletionSource<IReadOnlyList<CommandPaletteItem>>().Task;
        }
    }

    private sealed class PrefixedSource : ICommandPaletteSource
    {
        public string? Prefix => ">";
        public string Title => "Files";
        public string Placeholder => "Search files";

        public Task<IReadOnlyList<CommandPaletteItem>> GetItemsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CommandPaletteItem>>([]);
    }

    private sealed record Host(CommandPalette Palette, Window Window, InputRouter Router, StaticSource Source)
    {
        public CommandPaletteOverlay Overlay => Palette.OverlayForTest!;
    }

    private static Host Open(params CommandPaletteItem[] items)
    {
        var window = new Window { IsVisualNode = true };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var source = new StaticSource(items);
        var palette = new CommandPalette { PostToUi = action => action() };
        palette.Sources.Add(source);
        palette.Open(window);
        palette.OverlayForTest!.ArrangeOverride(new Rectangle(0, 0, 1000, 700));
        return new Host(palette, window, router, source);
    }

    private static CommandPaletteItem[] Items(params string[] labels) =>
        labels.Select(label => new CommandPaletteItem(label)).ToArray();

    private static void Type(CommandPaletteOverlay overlay, string text)
    {
        overlay.Search.SimulateTypedTextForTest(text);
    }

    [Fact]
    public void OpenAddsTheOverlayAndFocusesTheSearch()
    {
        var host = Open(Items("Save", "Close"));

        Assert.True(host.Palette.IsOpen);
        Assert.Contains(host.Overlay, host.Window.Children);
        Assert.Same(host.Overlay.Search, host.Router.FocusedControl);
        Assert.True(host.Overlay.IsTopmostOverlay);
    }

    [Fact]
    public void ThePlaceholderFollowsTheActiveSource()
    {
        var window = new Window { IsVisualNode = true };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var palette = new CommandPalette { PostToUi = action => action() };
        palette.Sources.Add(new StaticSource(Items("Save")));
        palette.Sources.Add(new PrefixedSource());
        palette.Open(window);
        var overlay = palette.OverlayForTest!;
        overlay.ArrangeOverride(new Rectangle(0, 0, 1000, 700));

        Assert.Equal("Type a command", overlay.Search.Placeholder);
        Assert.Same(overlay.Search, router.FocusedControl);
        Assert.True(overlay.Search.PlaceholderVisible);

        Type(overlay, ">");
        Assert.Equal("Search files", overlay.Search.Placeholder);

        Type(overlay, "");
        Assert.Equal("Type a command", overlay.Search.Placeholder);
    }

    [Fact]
    public void TypingFiltersTheRows()
    {
        var host = Open(Items("Save", "Close"));

        Type(host.Overlay, "sav");

        Assert.Equal(["Save"], host.Overlay.List.RowsForTest.Select(r => r.Item.Label));
    }

    [Fact]
    public void NoMatchesShowsTheStatus()
    {
        var host = Open(Items("Save"));

        Type(host.Overlay, "zzz");

        Assert.Equal("No matching results", host.Overlay.List.StatusForTest);
    }

    [Fact]
    public void DownAndUpWrap()
    {
        var host = Open(Items("A", "B"));
        var intercept = host.Overlay.Search.KeyInterceptor!;

        Assert.Equal(0, host.Overlay.List.HighlightedIndexForTest);
        Assert.True(intercept(VirtualKeys.Down));
        Assert.Equal(1, host.Overlay.List.HighlightedIndexForTest);
        intercept(VirtualKeys.Down);
        Assert.Equal(0, host.Overlay.List.HighlightedIndexForTest);
        intercept(VirtualKeys.Up);
        Assert.Equal(1, host.Overlay.List.HighlightedIndexForTest);
    }

    [Fact]
    public void PageDownMovesByAVisiblePage()
    {
        var host = Open(Items(Enumerable.Range(0, 40).Select(i => $"Item {i:00}").ToArray()));
        int page = host.Overlay.List.VisibleRowCountForTest;

        host.Overlay.Search.KeyInterceptor!(VirtualKeys.Next);

        Assert.True(page > 1);
        Assert.Equal(page, host.Overlay.List.HighlightedIndexForTest);
    }

    [Fact]
    public void PageDownCountsGroupHeadersInThePage()
    {
        var items = Enumerable
            .Range(0, 40)
            .Select(i => new CommandPaletteItem($"Item {i:00}") { Group = $"Group {i / 2}" })
            .ToArray();
        var host = Open(items);
        int rowsOnly = host.Overlay.List.VisibleRowCountForTest;

        host.Overlay.Search.KeyInterceptor!(VirtualKeys.Next);

        int moved = host.Overlay.List.HighlightedIndexForTest;
        Assert.InRange(moved, 1, rowsOnly - 1);
    }

    [Fact]
    public void APrefilledQueryPutsTheCaretAtItsEnd()
    {
        var window = new Window { IsVisualNode = true };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var palette = new CommandPalette { PostToUi = action => action() };
        palette.Sources.Add(new StaticSource(Items("Save")));

        palette.Open(window, ">");

        Assert.Equal((1, 1), palette.OverlayForTest!.Search.PendingSelectionForTest);
    }

    [Fact]
    public void AnUnchangedTextEchoKeepsTheHighlight()
    {
        var host = Open(Items("Save", "Save all", "Close"));
        host.Overlay.Search.KeyInterceptor!(VirtualKeys.Down);

        host.Overlay.Search.SimulateTypedTextForTest("");

        Assert.Equal(1, host.Overlay.List.HighlightedIndexForTest);
    }

    [Fact]
    public void MaxResultsRejectsZeroAndNegative()
    {
        var palette = new CommandPalette();

        Assert.Throws<ArgumentOutOfRangeException>(() => palette.MaxResults = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => palette.MaxResults = -1);
        Assert.Equal(200, palette.MaxResults);
    }

    [Fact]
    public void EnterInvokesClosesAndRaisesItemInvoked()
    {
        int invoked = 0;
        int closed = 0;
        CommandPaletteItem? raised = null;
        var save = new CommandPaletteItem("Save") { Invoke = () => invoked++ };
        var host = Open(save);
        host.Palette.ItemInvoked += item => raised = item;
        host.Palette.Closed += () => closed++;

        host.Overlay.Search.RaiseSubmittedForTest();

        Assert.Equal(1, invoked);
        Assert.Same(save, raised);
        Assert.False(host.Palette.IsOpen);
        Assert.Equal(1, closed);
    }

    [Fact]
    public void EscapeClosesAndReturnsFocus()
    {
        var window = new Window { IsVisualNode = true };
        var before = new Button { Text = "Before" };
        window.Add(before);
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.SetFocus(before);
        var palette = new CommandPalette { PostToUi = action => action() };
        palette.Sources.Add(new StaticSource(Items("Save")));
        palette.Open(window);
        var overlay = palette.OverlayForTest!;

        Assert.True(overlay.OnKeyDown(VirtualKeys.Escape));

        Assert.False(palette.IsOpen);
        Assert.DoesNotContain(overlay, window.Children);
        Assert.Same(before, router.FocusedControl);
    }

    [Fact]
    public void ReopeningLoadsAgainAndStartsEmpty()
    {
        var host = Open(Items("Save", "Close"));
        Type(host.Overlay, "sav");
        host.Palette.Close();

        host.Palette.Open(host.Window);

        Assert.Equal(2, host.Source.Calls);
        Assert.Equal(2, host.Palette.OverlayForTest!.List.RowsForTest.Count);
    }

    [Fact]
    public void OpeningWithAQueryPrefillsTheSearch()
    {
        var host = Open(Items("Save", "Close"));
        host.Palette.Close();

        host.Palette.Open(host.Window, "clo");

        Assert.Equal("clo", host.Palette.OverlayForTest!.Search.Text);
        Assert.Equal(["Close"], host.Palette.OverlayForTest.List.RowsForTest.Select(r => r.Item.Label));
    }

    [Fact]
    public void ClosingCancelsAPendingLoad()
    {
        var window = new Window { IsVisualNode = true };
        var source = new PendingSource();
        var palette = new CommandPalette { PostToUi = action => action() };
        palette.Sources.Add(source);
        palette.Open(window);

        Assert.False(source.Token.IsCancellationRequested);

        palette.Close();

        Assert.True(source.Token.IsCancellationRequested);
    }

    [Fact]
    public void OpeningOverAWindowWithALayoutThrowsAndLeavesThePaletteClosed()
    {
        var window = new Window { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical) };
        var palette = new CommandPalette { PostToUi = action => action() };
        palette.Sources.Add(new StaticSource(Items("Save")));

        Assert.Throws<InvalidOperationException>(() => palette.Open(window));

        Assert.False(palette.IsOpen);
        Assert.Empty(window.Children);
    }

    [Fact]
    public void ATornDownOwnerLeavesThePaletteClosedAndReopenable()
    {
        var host = Open(Items("Save"));

        host.Window.DisposeContentTree();

        Assert.False(host.Palette.IsOpen);
        host.Palette.Open(host.Window);
        Assert.True(host.Palette.IsOpen);
    }

    private static Host OpenScrolledWithStatus()
    {
        var window = new Window { IsVisualNode = true };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var source = new StaticSource(Items(Enumerable.Range(0, 40).Select(i => $"Item {i:00}").ToArray()));
        var palette = new CommandPalette { PostToUi = action => action(), MaxResults = 30 };
        palette.Sources.Add(source);
        palette.Open(window);
        palette.OverlayForTest!.ArrangeOverride(new Rectangle(0, 0, 1000, 700));
        var host = new Host(palette, window, router, source);
        host.Overlay.Search.KeyInterceptor!(VirtualKeys.Up);
        return host;
    }

    [Fact]
    public void TheStatusBandIsNotARowWhenScrolled()
    {
        var host = OpenScrolledWithStatus();
        var list = host.Overlay.List;

        Assert.Equal("30 of 40", list.StatusForTest);
        Assert.True(list.StatusHeightForTest > 0);
        Assert.Equal(-1, list.RowAtForTest(0));
        Assert.Equal(-1, list.RowAtForTest(list.StatusHeightForTest - 1));
        Assert.True(list.RowAtForTest(list.StatusHeightForTest + 1) >= 0);
    }

    [Fact]
    public void PressingTheStatusBandWhenScrolledInvokesNothing()
    {
        var host = OpenScrolledWithStatus();
        int invoked = 0;
        host.Palette.ItemInvoked += _ => invoked++;

        host.Overlay.List.OnMouseUp(MouseButton.Left, 10, 2);

        Assert.Equal(0, invoked);
        Assert.True(host.Palette.IsOpen);
    }

    [Fact]
    public void RowsArePaintedUnderAClipBelowTheStatusBand()
    {
        var host = OpenScrolledWithStatus();
        var list = host.Overlay.List;
        var ctx = new RecordingDrawingContext();

        list.OnPaintContent(ctx, new Rectangle(0, 0, list.Width, list.Height));

        Assert.Contains(ctx.Clips, c => c.Y == list.StatusHeightForTest);
    }
}

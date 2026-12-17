using System.Collections.Immutable;
using System.Reflection;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §8.1 in the workspace: Ctrl+F, typing, the keys, running, recency, features and host titles.</summary>
[Collection("ThemeManager")]
public sealed class CommandSearchViewTests
{
    public CommandSearchViewTests() => ThemeInitializer.Initialize();

    private static ImageEditorWorkspace Docked(EditorTestHost h)
    {
        var workspace = h.AddWorkspace();
        h.Window.Add(workspace.CreateView());
        return workspace;
    }

    private static void Open(ImageEditorWorkspace workspace) => Assert.True(workspace.TryHandleKey(KeyChord.Parse("Ctrl+F")));

    [EditorFact]
    public async Task CtrlFOpensTheSearch_AtTheTopCentreOfTheCanvas()
    {
        await using var h = new EditorTestHost();
        var workspace = Docked(h);
        h.Window.ArrangeForHostTest(1400, 900);

        Open(workspace);

        var search = workspace.CommandSearch;
        Assert.True(search.IsOpen);
        Assert.Contains(search.Root, workspace.CanvasHost.Overlay.Children);
        var at = workspace.CanvasHost.OverlayLayout.GetPosition(search.Root);
        // An overlay (it covers the canvas) wider than the card and its gaps, so the card is its full width and the
        // centring is not 0 == 0.
        var overlay = workspace.CanvasHost.Overlay.Width;
        Assert.True(overlay > EditorMetrics.SearchWidth + 2 * ThemeManager.Current.SpacingSm);
        Assert.Equal(EditorMetrics.SearchWidth, search.Root.Width);
        Assert.Equal((overlay - EditorMetrics.SearchWidth) / 2, (int)at.Left!.Value);
        Assert.Equal(ThemeManager.Current.SpacingSm, (int)at.Top!.Value);
        Assert.Equal("", search.Query);
    }

    // A workspace whose canvas takes the size the window's layout gives it, as in a real host.
    private static ImageEditorWorkspace DockedUnsized(EditorTestHost h)
    {
        var workspace = h.AddWorkspace(sizeCanvas: false);
        h.Window.Add(workspace.CreateView());
        return workspace;
    }

    // The card at the top centre of the canvas host's overlay, as wide as the overlay allows up to its own width.
    private static void AssertPlacedForTheOverlay(ImageEditorWorkspace workspace)
    {
        var overlay = workspace.CanvasHost.Overlay;
        int gap = ThemeManager.Current.SpacingSm;
        int width = Math.Min(EditorMetrics.SearchWidth, overlay.Width - 2 * gap);
        var card = workspace.CommandSearch.Root;
        Assert.True(workspace.CommandSearch.IsOpen);
        Assert.Equal(width, card.Width);
        Assert.Equal((overlay.Width - width) / 2, card.X);
    }

    [EditorFact]
    public async Task WithNoDocument_TheSearchIsSizedForTheCanvasHost()
    {
        await using var h = new EditorTestHost();
        var workspace = DockedUnsized(h);
        h.Window.ArrangeForHostTest(1400, 900);
        Assert.False(workspace.Canvas.Visible);
        Assert.True(workspace.CanvasHost.Overlay.Width > EditorMetrics.SearchWidth);

        Open(workspace);

        AssertPlacedForTheOverlay(workspace);
    }

    [EditorFact]
    public async Task AfterTheLastDocumentCloses_TheSearchIsSizedForTheHostsNewSize()
    {
        await using var h = new EditorTestHost();
        var workspace = DockedUnsized(h);
        h.Window.ArrangeForHostTest(1600, 900);
        await h.OpenAsync(MinimalHostTests.Fixture());
        h.Window.ArrangeForHostTest(1600, 900);
        var wide = workspace.Canvas.Width;
        Assert.Equal(workspace.CanvasHost.Width, wide);

        h.Documents.SetActive(null);
        h.Window.ArrangeForHostTest(1000, 700);
        Assert.True(workspace.CanvasHost.Width < wide);
        Open(workspace);

        AssertPlacedForTheOverlay(workspace);
    }

    [EditorFact]
    public async Task AnOpenSearch_FollowsAResizeOfTheHostWhileTheCanvasIsHidden()
    {
        await using var h = new EditorTestHost();
        var workspace = DockedUnsized(h);
        h.Window.ArrangeForHostTest(1400, 900);
        Open(workspace);
        var before = workspace.CommandSearch.Root.X;

        h.Window.ArrangeForHostTest(1000, 700);

        Assert.NotEqual(before, workspace.CommandSearch.Root.X);
        AssertPlacedForTheOverlay(workspace);
    }

    [EditorFact]
    public async Task WithTheCanvasHostInNoWindow_TheSearchGreys()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        Assert.True(workspace.Commands.IsRegistered(CommandId.CommandSearch));
        Assert.False(workspace.Commands.CanExecute(CommandId.CommandSearch));
    }

    [EditorFact]
    public async Task TypingRanksTheResults_AndEnterRunsTheFirst()
    {
        await using var h = new EditorTestHost();
        var workspace = Docked(h);
        await h.OpenAsync(MinimalHostTests.Fixture());
        Open(workspace);

        workspace.CommandSearch.Query = "fit on";

        var first = workspace.CommandSearch.Results[0];
        Assert.Equal("Fit on Screen", first.Entry.Title);
        Assert.Equal("View", first.Entry.Path);
        Assert.Equal("Ctrl+0", first.Entry.Chord);

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("Enter")));
        Assert.False(workspace.CommandSearch.IsOpen);
        Assert.Equal(nameof(CommandId.ZoomFit), h.Settings.Current.RecentCommands[0]);
    }

    [EditorFact]
    public async Task ArrowsTypedIntoTheField_MoveTheSelection_AndLeaveCaretKeysToIt()
    {
        await using var h = new EditorTestHost();
        var workspace = Docked(h);
        await h.OpenAsync(MinimalHostTests.Fixture());
        Open(workspace);
        workspace.CommandSearch.Query = "zoom";
        var search = workspace.CommandSearch;
        // The field's native EDIT holds keyboard focus, so its subclass, not the window's preview, sees these keys.
        var field = Reflected.FieldOf(search);
        const int vkLeft = 0x25,
            vkUp = 0x26,
            vkDown = 0x28;

        Assert.True(field.KeyInterceptor!(vkDown));
        Assert.Equal(1, search.SelectedIndex);
        Assert.True(field.KeyInterceptor(vkUp));
        Assert.Equal(0, search.SelectedIndex);
        Assert.False(field.KeyInterceptor(vkLeft));
    }

    [EditorFact]
    public async Task TheField_OpensWithASearchGlyphBeforeIt()
    {
        await using var h = new EditorTestHost();
        var workspace = Docked(h);
        var search = workspace.CommandSearch;
        var field = Reflected.FieldOf(search);

        var header = Assert.IsAssignableFrom<Panel>(search.Root.Children[0]);

        Assert.Same(field, Assert.Single(header.Children.OfType<TextBox>()));
        var glyph = Assert.Single(header.Children.OfType<Icon>());
        Assert.Equal(IconKind.Search, glyph.Kind);
        var order = header.Children.ToList();
        Assert.True(order.IndexOf(glyph) < order.IndexOf(field));
    }

    [EditorFact]
    public async Task TheFooter_NamesTheKeysTheSearchAnswers()
    {
        await using var h = new EditorTestHost();
        var workspace = Docked(h);
        var search = workspace.CommandSearch;

        var footer = Assert.IsAssignableFrom<Panel>(search.Root.Children[^1]);

        Assert.Equal(["↑", "↓", "Enter", "Esc"], footer.Children.OfType<Kbd>().Select(k => k.Text));
        Assert.Equal(["move", "run", "close"], footer.Children.OfType<Label>().Select(l => l.Text));
    }

    private static CommandSearchRow RowFor(string? path, bool selected)
    {
        var entry = new CommandSearchEntry(
            "k",
            CommandSearchGroup.Commands,
            "Fit on Screen",
            path,
            "Ctrl+0",
            () => Task.CompletedTask
        );
        return new CommandSearchRow(new CommandSearchResult(entry, CommandSearchGroup.Commands, 0, [])) { IsSelected = selected };
    }

    [EditorFact]
    public void TheSelectedRow_IsFilledWithTheAccent()
    {
        var ctx = new RecordingDrawingContext();

        RowFor("View", selected: true).PaintForTest(ctx, new Rectangle(0, 0, 500, 40));

        var fill = Assert.Single(ctx.RoundedFills);
        var accent = ThemeManager.Current.Primary.Base;
        Assert.Equal((accent.R, accent.G, accent.B), (fill.Color.R, fill.Color.G, fill.Color.B));
        Assert.InRange(fill.Color.A, 1, 254);
    }

    [EditorFact]
    public void ARowWithAPath_ShowsItBelowItsTitle_AndStandsTaller()
    {
        var ctx = new RecordingDrawingContext();
        var row = RowFor("Image, Transform", selected: false);

        row.PaintForTest(ctx, new Rectangle(0, 0, 500, 40));

        var title = ctx.Texts.Single(t => t.Value == "Fit on Screen");
        var path = ctx.Texts.Single(t => t.Value == "Image, Transform");
        Assert.True(path.Y > title.Y, $"path at {path.Y}, title at {title.Y}");
        Assert.Equal(ThemeManager.Current.ForegroundSubtle, path.Color);
        Assert.True(row.Measure(new Size(500, 200)).Height > RowFor(null, selected: false).Measure(new Size(500, 200)).Height);
    }

    [EditorFact]
    public async Task ArrowsMoveTheSelection_AndEscapeCloses()
    {
        await using var h = new EditorTestHost();
        var workspace = Docked(h);
        await h.OpenAsync(MinimalHostTests.Fixture());
        Open(workspace);
        workspace.CommandSearch.Query = "zoom";
        var search = workspace.CommandSearch;
        Assert.Equal(["Zoom", "Zoom In", "Zoom Out"], search.Results.Select(r => r.Entry.Title));
        Assert.Equal(0, search.SelectedIndex);

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("Down")));
        Assert.Equal(1, search.SelectedIndex);
        Assert.True(workspace.TryHandleKey(KeyChord.Parse("Up")));
        Assert.True(workspace.TryHandleKey(KeyChord.Parse("Up")));
        Assert.Equal(2, search.SelectedIndex);

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("Esc")));
        Assert.False(search.IsOpen);
        Assert.False(workspace.TryHandleKey(KeyChord.Parse("Down")));
        Assert.Empty(h.Settings.Current.RecentCommands);
    }

    [EditorFact]
    public async Task RunningAToolSelectsIt()
    {
        await using var h = new EditorTestHost();
        var workspace = Docked(h);
        Open(workspace);

        workspace.CommandSearch.Query = "elliptical";
        Assert.True(workspace.TryHandleKey(KeyChord.Parse("Enter")));

        Assert.Equal(ToolId.MarqueeEllipse, workspace.Tools.Active.Id);
        Assert.Equal("tool:" + ToolId.MarqueeEllipse, h.Settings.Current.RecentCommands[0]);
    }

    [EditorFact]
    public async Task TheLastRunEntriesComeFirst_AndAnEmptyQueryListsThem()
    {
        await using var h = new EditorTestHost();
        var workspace = Docked(h);
        await h.OpenAsync(MinimalHostTests.Fixture());
        Open(workspace);
        workspace.CommandSearch.Query = "fit on";
        workspace.TryHandleKey(KeyChord.Parse("Enter"));

        Open(workspace);

        var only = Assert.Single(workspace.CommandSearch.Results);
        Assert.Equal(nameof(CommandId.ZoomFit), only.Entry.Key);
        Assert.Equal(CommandSearchGroup.Recent, only.Group);
    }

    [EditorFact]
    public async Task AdjustmentPresetsAreListed_InTheirOwnGroup()
    {
        await using var h = new EditorTestHost();
        var workspace = Docked(h);
        await h.OpenAsync(MinimalHostTests.Fixture());
        Open(workspace);

        workspace.CommandSearch.Query = "curves";

        var presets = workspace.CommandSearch.Results.Where(r => r.Group == CommandSearchGroup.Adjustments).ToArray();
        Assert.Equal(4, presets.Length);
        Assert.All(presets, r => Assert.StartsWith("Curves: ", r.Entry.Title, StringComparison.Ordinal));
        Assert.Equal(CommandSearchGroup.Adjustments, workspace.CommandSearch.Results[0].Group);
    }

    [EditorFact]
    public async Task ADisabledFeature_LeavesItsToolsAndCommandsOut()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.None);
        var workspace = Docked(h);
        Open(workspace);

        workspace.CommandSearch.Query = "brush";
        Assert.DoesNotContain(workspace.CommandSearch.Results, r => r.Entry.Title == "Brush");

        workspace.CommandSearch.Query = "fill";
        Assert.DoesNotContain(workspace.CommandSearch.Results, r => r.Entry.Key == nameof(CommandId.Fill));

        workspace.CommandSearch.Query = "hand";
        Assert.Contains(workspace.CommandSearch.Results, r => r.Entry.Key == "tool:" + ToolId.Hand);
    }

    [EditorFact]
    public async Task AHostsCommandAppears_WhenTheHostTitlesIt()
    {
        await using var h = new EditorTestHost();
        var host = new EditorHost
        {
            Settings = h.Settings,
            ReportError = h.Errors.Add,
            ReportWarning = h.Warnings.Add,
            PickExportPath = (_, _, _) => Task.FromResult<string?>(null),
            DialogHost = () => h.Window,
            PerformLayout = () => { },
            FocusedControl = () => null,
            IsModalOpen = () => false,
            Post = action => action(),
        };
        using var session = ImageEditorSession.Create(
            h.Engine,
            host,
            new EditorSessionOptions
            {
                Clipboard = h.Session.Clipboard,
                CommandTitles = id => id == CommandId.Save ? "Save" : null,
            }
        );
        var documents = new FakeEditorDocuments();
        await h.OpenAsync(MinimalHostTests.Fixture(), documents);
        using var workspace = new ImageEditorWorkspace(session, documents);
        h.Window.Add(workspace.CreateView());
        workspace.Commands.Register(CommandId.Save, () => Task.CompletedTask);
        workspace.Commands.Register(CommandId.Open, () => Task.CompletedTask);

        Open(workspace);
        workspace.CommandSearch.Query = "save";
        var save = Assert.Single(workspace.CommandSearch.Results, r => r.Entry.Key == nameof(CommandId.Save));
        Assert.Equal("Save", save.Entry.Title);
        Assert.Equal("Ctrl+S", save.Entry.Chord);

        workspace.CommandSearch.Query = "open";
        Assert.DoesNotContain(workspace.CommandSearch.Results, r => r.Entry.Key == nameof(CommandId.Open));
    }

    [EditorFact]
    public async Task DisposingTheWorkspace_TakesTheSearchOutOfTheOverlay()
    {
        await using var h = new EditorTestHost();
        var workspace = Docked(h);
        var root = workspace.CommandSearch.Root;

        workspace.Dispose();

        Assert.DoesNotContain(root, workspace.CanvasHost.Overlay.Children);
    }

    [EditorFact]
    public async Task DisposingTheWorkspaceWhileOpen_ClosesTheCard_AndTheKeysNoLongerReachIt()
    {
        await using var h = new EditorTestHost();
        var workspace = Docked(h);
        Open(workspace);
        workspace.CommandSearch.Query = "zoom";

        workspace.Dispose();

        var search = workspace.CommandSearch;
        Assert.False(search.IsOpen);
        Assert.False(workspace.Commands.IsRegistered(CommandId.CommandSearch));
        Assert.False(workspace.TryHandleKey(KeyChord.Parse("Ctrl+F")));
        Assert.False(search.IsOpen);
        Assert.False(workspace.TryHandleKey(KeyChord.Parse("Down")));
        Assert.DoesNotContain(search.Root, workspace.CanvasHost.Overlay.Children);
    }

    [EditorFact]
    public async Task DisposingTheWorkspace_DisposesTheCard_WithItsField()
    {
        await using var h = new EditorTestHost();
        var workspace = Docked(h);
        Open(workspace);
        var search = workspace.CommandSearch;

        workspace.Dispose();

        Assert.True(search.Root.IsDisposed);
        Assert.True(Reflected.FieldOf(search).IsDisposed);
    }

    [EditorFact]
    public async Task DisposingTheWorkspaceWhileOpen_HandsTheCanvasNoFocus()
    {
        await using var h = new EditorTestHost();
        Reflected.InstallFocusRouter(h.Window);
        var workspace = Docked(h);
        Open(workspace);
        var canvas = workspace.Canvas;
        Assert.Same(Reflected.FieldOf(workspace.CommandSearch), h.Window.FocusedControl);
        Assert.False(canvas.IsFocused);

        workspace.Dispose();

        Assert.False(canvas.IsFocused);
    }

    [EditorFact]
    public async Task AnOpenCard_StaysCentred_WhenTheCanvasResizes()
    {
        await using var h = new EditorTestHost();
        var workspace = Docked(h);
        h.Window.ArrangeForHostTest(1400, 900);
        Open(workspace);
        var search = workspace.CommandSearch;
        var host = workspace.CanvasHost;

        // The canvas fills its host, so it resizes when the host does.
        host.ArrangeOverride(new Rectangle(host.X, host.Y, host.Width + 200, host.Height));

        var at = host.OverlayLayout.GetPosition(search.Root);
        Assert.Equal((host.Overlay.Width - search.Root.Width) / 2, (int)at.Left!.Value);
    }

    [EditorFact]
    public async Task TheFieldLosingTheKeyboardToTheCanvas_ClosesTheCard()
    {
        await using var h = new EditorTestHost();
        var workspace = Docked(h);
        Open(workspace);
        var search = workspace.CommandSearch;

        Reflected.LoseFocus(Reflected.FieldOf(search));

        Assert.False(search.IsOpen);
        Assert.Empty(h.Settings.Current.RecentCommands);
    }

    [EditorFact]
    public async Task EscapeInTheField_ClosesTheCard()
    {
        await using var h = new EditorTestHost();
        var workspace = Docked(h);
        Open(workspace);

        Assert.True(Reflected.PressEscape(Reflected.FieldOf(workspace.CommandSearch)));

        Assert.False(workspace.CommandSearch.IsOpen);
    }

    [EditorFact]
    public async Task EnterInTheField_RunsTheSelectionAndClosesTheCard()
    {
        await using var h = new EditorTestHost();
        var workspace = Docked(h);
        await h.OpenAsync(MinimalHostTests.Fixture());
        Open(workspace);
        workspace.CommandSearch.Query = "fit on";

        Reflected.Submit(Reflected.FieldOf(workspace.CommandSearch));

        Assert.False(workspace.CommandSearch.IsOpen);
        Assert.Equal(nameof(CommandId.ZoomFit), h.Settings.Current.RecentCommands[0]);
    }

    [EditorFact]
    public async Task ClickingARow_RunsThatEntry()
    {
        await using var h = new EditorTestHost();
        var workspace = Docked(h);
        await h.OpenAsync(MinimalHostTests.Fixture());
        Open(workspace);
        workspace.CommandSearch.Query = "zoom";

        var rows = Reflected.RowsOf(workspace.CommandSearch);
        Assert.Equal(3, rows.Length);
        Reflected.Click(rows[1]);

        Assert.False(workspace.CommandSearch.IsOpen);
        Assert.Equal(rows[1].Result.Entry.Key, h.Settings.Current.RecentCommands[0]);
    }

    private sealed class Fixture
    {
        public Fixture(params string[] titles)
            : this(null, titles) { }

        public Fixture(Func<string, Task>? run, params string[] titles)
        {
            run ??= Run;
            Entries =
            [
                .. titles.Select(t => new CommandSearchEntry(t, CommandSearchGroup.Commands, t, null, null, () => run(t))),
            ];
            View = new CommandSearchView(() => Entries, () => [], Remembered.Add, () => Returned++, (t, e) => Faults.Add((t, e)));
        }

        public ImmutableArray<CommandSearchEntry> Entries { get; }

        public CommandSearchView View { get; }

        public List<string> Remembered { get; } = [];

        public List<string> Ran { get; } = [];

        public List<(string Title, Exception Error)> Faults { get; } = [];

        public int Returned { get; private set; }

        public void OpenAndType()
        {
            View.Open();
            View.Query = "item";
        }

        private Task Run(string title)
        {
            Ran.Add(title);
            return Task.CompletedTask;
        }
    }

    [EditorFact]
    public void EveryWayOfClosingTheCard_HandsTheKeyboardBackOnce()
    {
        foreach (
            var close in new Action<Fixture>[]
            {
                f => f.View.Close(),
                f => Assert.True(f.View.HandleKey(KeyChord.Parse("Esc"))),
                f => Assert.True(f.View.HandleKey(KeyChord.Parse("Enter"))),
                f => Reflected.PressEscape(Reflected.FieldOf(f.View)),
                f => Reflected.Submit(Reflected.FieldOf(f.View)),
                f => Reflected.LoseFocus(Reflected.FieldOf(f.View)),
                f => Reflected.Click(Reflected.RowsOf(f.View)[0]),
            }
        )
        {
            var f = new Fixture("Item One", "Item Two");
            f.OpenAndType();
            Assert.True(f.View.IsOpen);

            close(f);

            Assert.False(f.View.IsOpen);
            Assert.Equal(1, f.Returned);
        }
    }

    [EditorFact]
    public void DisposingTheOpenCard_HandsTheKeyboardNowhere()
    {
        var fixture = new Fixture("Item");
        fixture.OpenAndType();

        fixture.View.Dispose();

        Assert.False(fixture.View.IsOpen);
        Assert.Equal(0, fixture.Returned);
        Assert.True(fixture.View.Root.IsDisposed);
    }

    [EditorFact]
    public void ARunThatFails_IsReported_WithTheCardClosedAndTheKeyRemembered()
    {
        foreach (
            var runner in new Func<string, Task>[]
            {
                t => throw new InvalidOperationException("boom"),
                t => Task.FromException(new InvalidOperationException("boom")),
            }
        )
        {
            var f = new Fixture(runner, "Item One");
            f.OpenAndType();

            Assert.True(f.View.HandleKey(KeyChord.Parse("Enter")));

            var fault = Assert.Single(f.Faults);
            Assert.Equal("Item One", fault.Title);
            Assert.Equal("boom", fault.Error.Message);
            Assert.False(f.View.IsOpen);
            Assert.Equal(["Item One"], f.Remembered);
        }
    }

    [EditorFact]
    public void SubmittingAClosedCard_RunsNothing()
    {
        var f = new Fixture("Item One");
        f.OpenAndType();
        Assert.True(f.View.HandleKey(KeyChord.Parse("Enter")));

        Reflected.Submit(Reflected.FieldOf(f.View));

        Assert.Equal(["Item One"], f.Ran);
    }

    [EditorFact]
    public void ClosingAClosedCard_DoesNotTakeTheKeyboard()
    {
        var f = new Fixture("Item One");

        f.View.Close();
        f.View.Open();
        f.View.Close();
        f.View.Close();

        Assert.Equal(1, f.Returned);
    }

    [EditorFact]
    public void RunningAnEntry_ClosesFirst_ThenRemembersItsKey_ThenRunsIt()
    {
        var f = new Fixture("Item One", "Item Two");
        f.OpenAndType();
        Assert.True(f.View.HandleKey(KeyChord.Parse("Down")));

        Assert.True(f.View.HandleKey(KeyChord.Parse("Enter")));

        Assert.False(f.View.IsOpen);
        Assert.Equal(["Item Two"], f.Remembered);
        Assert.Equal(["Item Two"], f.Ran);
    }

    [EditorFact]
    public void AClosedCard_AnswersNoKey_AndACtrlOrAltKeyIsLeftToTheShortcuts()
    {
        var f = new Fixture("Item One", "Item Two");

        Assert.False(f.View.HandleKey(KeyChord.Parse("Down")));
        Assert.False(f.View.HandleKey(KeyChord.Parse("Enter")));

        f.View.Open();
        Assert.False(f.View.HandleKey(KeyChord.Parse("Ctrl+Down")));
        Assert.False(f.View.HandleKey(KeyChord.Parse("Alt+Enter")));
        Assert.False(f.View.HandleKey(KeyChord.Parse("A")));
        Assert.True(f.View.IsOpen);
    }

    [EditorFact]
    public void AnEmptyResultList_RunsNothing_AndStaysOpen()
    {
        var f = new Fixture("Item One");
        f.View.Open();
        f.View.Query = "zzzz";

        Assert.True(f.View.HandleKey(KeyChord.Parse("Enter")));

        Assert.True(f.View.IsOpen);
        Assert.Empty(f.Ran);
        Assert.Equal(0, f.Returned);
    }

    private static class Reflected
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        public static void InstallFocusRouter(Window window)
        {
            var routerType = typeof(Window).Assembly.GetType("Darkraise.Win32UI.Core.InputRouter", throwOnError: true)!;
            var router = Activator.CreateInstance(routerType, window)!;
            typeof(Window).GetMethod("SetInputRouterForTest", Any)!.Invoke(window, [router]);
        }

        public static TextBox FieldOf(CommandSearchView view) =>
            (TextBox)typeof(CommandSearchView).GetField("_field", Any)!.GetValue(view)!;

        public static CommandSearchRow[] RowsOf(CommandSearchView view) =>
            ((List<CommandSearchRow>)typeof(CommandSearchView).GetField("_rows", Any)!.GetValue(view)!).ToArray();

        public static void LoseFocus(TextBox field) => Call(field, "OnLostFocus");

        public static void Submit(TextBox field) => Call(field, "RaiseSubmittedForTest");

        public static bool PressEscape(TextBox field) => (bool)Call(field, "HandleEscapeKey")!;

        public static void Click(Control control) => Call(control, "OnClick");

        private static object? Call(Control control, string name) =>
            control.GetType().GetMethod(name, Any, Type.EmptyTypes)!.Invoke(control, null);
    }
}

using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class SliceToolControllerTests
{
    private static readonly SizeI Size = new(200, 100);

    private static Slice S(uint id, string name, int x, int y, int w, int h) => new(new SliceId(id), name, new RectI(x, y, w, h));

    private static CanvasPointerEvent At(double x, double y, KeyModifiers modifiers = KeyModifiers.None) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.Left, modifiers, 1);

    private sealed class Rig : IAsyncDisposable
    {
        private readonly SliceDocumentRig _doc;

        public Rig(SliceDocumentRig doc, Func<string?>? readOnlyReason = null)
        {
            _doc = doc;
            Tool = new SliceToolController(ToolId.Slice, Reported.Add);
            Tool.Activate(
                new ToolContext(
                    () => new CanvasViewState(1.0, new PointD(0, 0)),
                    _ => { },
                    new ToolColorState(),
                    () => null,
                    () => null,
                    GetEdit: () => doc.Surface.Edit,
                    GetCanvasSize: () => doc.Surface.CanvasSize,
                    Invalidate: () => Invalidations++,
                    GetSlices: () => doc.Surface.Slices,
                    GetSliceSelection: () => Selection.Selected,
                    SetSliceSelection: ids => Selection.Set(ids),
                    RequestSliceRename: RenameRequests.Add,
                    GetReadOnlyReason: readOnlyReason
                )
            );
        }

        public SliceToolController Tool { get; }
        public SliceSelectionState Selection { get; } = new();
        public List<string> Reported { get; } = [];
        public List<SliceId> RenameRequests { get; } = [];
        public int Invalidations { get; private set; }
        public ImmutableArray<Slice> Slices => _doc.Slices;
        public int HistoryEntries => _doc.HistoryEntries;

        public Task<CommandResult> UndoAsync() => _doc.Surface.History.UndoAsync();

        public async Task DragAsync(
            double fromX,
            double fromY,
            double toX,
            double toY,
            KeyModifiers modifiers = KeyModifiers.None
        )
        {
            Tool.PointerDown(At(fromX, fromY, modifiers));
            Tool.PointerMove(At(toX, toY, modifiers));
            Tool.PointerUp(At(toX, toY, modifiers));
            await Tool.LastOperation;
        }

        public ValueTask DisposeAsync() => _doc.DisposeAsync();
    }

    private static async Task<Rig> NewRigAsync(params Slice[] seed) => new(await SliceDocumentRig.CreateAsync(Size, seed));

    private const string ReadOnlyReason = "Workshop content is read-only. Copy into mod to edit.";

    private static async Task<Rig> NewReadOnlyRigAsync(params Slice[] seed) =>
        new(await SliceDocumentRig.CreateAsync(Size, seed), () => ReadOnlyReason);

    [Fact]
    public async Task OnAReadOnlyDocument_ClicksSelect_ShiftAdds_CtrlToggles_AndAClickOnNothingClears()
    {
        await using var rig = await NewReadOnlyRigAsync(S(1, "a", 10, 10, 50, 50), S(2, "b", 100, 10, 50, 50));

        await rig.DragAsync(20, 20, 20, 20);
        Assert.Equal([new SliceId(1)], rig.Selection.Selected);
        await rig.DragAsync(110, 20, 110, 20, KeyModifiers.Shift);
        Assert.Equal([new SliceId(1), new SliceId(2)], rig.Selection.Selected.OrderBy(i => i.Value));
        await rig.DragAsync(20, 20, 20, 20, KeyModifiers.Ctrl);
        Assert.Equal([new SliceId(2)], rig.Selection.Selected);
        await rig.DragAsync(20, 20, 20, 20);
        Assert.Equal([new SliceId(1)], rig.Selection.Selected);
        await rig.DragAsync(180, 80, 180, 80);
        Assert.Empty(rig.Selection.Selected);
        Assert.Empty(rig.Reported);
    }

    [Fact]
    public async Task OnAReadOnlyDocument_NoDrawMoveResizeOrNudgeRuns_AndNoGhostOrHandleIsDrawn()
    {
        await using var rig = await NewReadOnlyRigAsync(S(1, "a", 10, 10, 50, 50));
        int before = rig.HistoryEntries;
        var view = new CanvasViewState(1.0, new PointD(0, 0));

        rig.Tool.PointerDown(At(120, 10));
        rig.Tool.PointerMove(At(160, 40));
        Assert.False(rig.Tool.PaintsOverlay);
        var ghost = new RecordingDrawingContext();
        rig.Tool.PaintOverlay(ghost, view, 1.0);
        Assert.Empty(ghost.DashedOutlines);
        rig.Tool.PointerUp(At(160, 40));
        await rig.Tool.LastOperation;

        await rig.DragAsync(30, 30, 40, 30);
        rig.Selection.Set([new SliceId(1)]);
        await rig.DragAsync(60, 60, 70, 65);
        bool nudged = rig.Tool.HandleKey(new KeyChord(0x27, false, false, false));
        await rig.Tool.LastOperation;
        var handles = new RecordingDrawingContext();
        rig.Tool.PaintOverlay(handles, view, 1.0);

        Assert.False(nudged);
        Assert.Equal(new RectI(10, 10, 50, 50), Assert.Single(rig.Slices).Bounds);
        Assert.Equal(before, rig.HistoryEntries);
        Assert.Empty(rig.RenameRequests);
        Assert.Empty(handles.Fills);
        Assert.Empty(rig.Reported);
    }

    [Fact]
    public async Task OnAReadOnlyDocument_TheToolTakesInput_WithASelectOnlyHintAndNoCrossCursor()
    {
        await using var rig = await NewReadOnlyRigAsync(S(1, "a", 10, 10, 50, 50));

        Assert.True(((IToolController)rig.Tool).WorksOnReadOnlyDocument);
        Assert.Equal(
            "Click selects a region; Shift or Ctrl extends. Regions cannot be drawn, moved or resized here.",
            rig.Tool.HintFor(KeyModifiers.None)
        );
        Assert.Null(rig.Tool.CursorFor(KeyModifiers.None, new CanvasViewState(1.0, new PointD(0, 0)), 1.0));
        Assert.Equal(CursorType.Arrow, rig.Tool.SystemCursor);
    }

    [Fact]
    public async Task ADragOnEmptyCanvasAddsOneNamedSliceSelectsItAndAsksForItsName()
    {
        await using var rig = await NewRigAsync();

        await rig.DragAsync(20.3, 10.2, 60.8, 40.9);

        var slice = Assert.Single(rig.Slices);
        Assert.Equal(new SliceId(1), slice.Id);
        Assert.Equal("Slice 1", slice.Name);
        Assert.Equal(new RectI(20, 10, 41, 31), slice.Bounds);
        Assert.Equal(slice.Id, Assert.Single(rig.Selection.Selected));
        Assert.Equal(slice.Id, Assert.Single(rig.RenameRequests));
        Assert.Equal(1, rig.HistoryEntries);
        Assert.Empty(rig.Reported);
    }

    [Fact]
    public async Task ADrawnSliceIsNamedByTheCountAndTakesTheNextId()
    {
        await using var rig = await NewRigAsync(S(2, "a", 150, 10, 20, 20), S(5, "b", 150, 40, 20, 20));

        await rig.DragAsync(20, 10, 60, 40);

        var added = rig.Slices.Single(s => s.Id == new SliceId(6));
        Assert.Equal("Slice 3", added.Name);
    }

    [Fact]
    public async Task ADrawIsClippedToTheCanvas()
    {
        await using var rig = await NewRigAsync();

        await rig.DragAsync(-20, -20, 30, 30);

        Assert.Equal(new RectI(0, 0, 31, 31), Assert.Single(rig.Slices).Bounds);
    }

    [Fact]
    public async Task AClickOnNothingClearsTheSelectionAndAddsNothing()
    {
        await using var rig = await NewRigAsync(S(1, "a", 10, 10, 50, 50));
        rig.Selection.Set([new SliceId(1)]);
        int before = rig.HistoryEntries;

        await rig.DragAsync(150, 80, 150, 80);

        Assert.Empty(rig.Selection.Selected);
        Assert.Single(rig.Slices);
        Assert.Equal(before, rig.HistoryEntries);
        Assert.Empty(rig.RenameRequests);
    }

    [Fact]
    public async Task ClicksSelect_ShiftAdds_CtrlToggles_AndNoneOfItIsHistory()
    {
        await using var rig = await NewRigAsync(S(1, "a", 10, 10, 50, 50), S(2, "b", 100, 10, 50, 50));
        int before = rig.HistoryEntries;

        await rig.DragAsync(20, 20, 20, 20);
        Assert.Equal(new SliceId(1), Assert.Single(rig.Selection.Selected));

        await rig.DragAsync(110, 20, 110, 20, KeyModifiers.Shift);
        Assert.Equal(2, rig.Selection.Selected.Count);

        await rig.DragAsync(20, 20, 20, 20, KeyModifiers.Ctrl);
        Assert.Equal(new SliceId(2), Assert.Single(rig.Selection.Selected));

        await rig.DragAsync(20, 20, 20, 20, KeyModifiers.Ctrl);
        Assert.Equal(2, rig.Selection.Selected.Count);
        Assert.Equal(before, rig.HistoryEntries);
    }

    [Fact]
    public async Task PressingOnAnUnselectedSliceSelectsItAndMovesItByWholePixels()
    {
        await using var rig = await NewRigAsync(S(1, "a", 10, 10, 50, 50), S(2, "b", 100, 10, 50, 50));
        int before = rig.HistoryEntries;

        await rig.DragAsync(30, 30, 45.4, 37.6);

        Assert.Equal(new RectI(25, 18, 50, 50), rig.Slices.Single(s => s.Id == new SliceId(1)).Bounds);
        Assert.Equal(new RectI(100, 10, 50, 50), rig.Slices.Single(s => s.Id == new SliceId(2)).Bounds);
        Assert.Equal(new SliceId(1), Assert.Single(rig.Selection.Selected));
        Assert.Equal(before + 1, rig.HistoryEntries);
    }

    [Fact]
    public async Task MovingSeveralSelectedSlicesIsOneHistoryEntry()
    {
        await using var rig = await NewRigAsync(S(1, "a", 10, 10, 50, 50), S(2, "b", 100, 10, 50, 50));
        rig.Selection.Set([new SliceId(1), new SliceId(2)]);
        int before = rig.HistoryEntries;

        await rig.DragAsync(30, 30, 35, 30);

        Assert.Equal(new RectI(15, 10, 50, 50), rig.Slices.Single(s => s.Id == new SliceId(1)).Bounds);
        Assert.Equal(new RectI(105, 10, 50, 50), rig.Slices.Single(s => s.Id == new SliceId(2)).Bounds);
        Assert.Equal(2, rig.Selection.Selected.Count);
        Assert.Equal(before + 1, rig.HistoryEntries);
    }

    [Fact]
    public async Task UndoPutsAMovedSliceBack()
    {
        await using var rig = await NewRigAsync(S(1, "a", 10, 10, 50, 50));

        await rig.DragAsync(30, 30, 40, 30);
        Assert.Equal(new RectI(20, 10, 50, 50), Assert.Single(rig.Slices).Bounds);
        await rig.UndoAsync();

        Assert.Equal(new RectI(10, 10, 50, 50), Assert.Single(rig.Slices).Bounds);
    }

    [Fact]
    public async Task ADraggedHandleResizesTheSelectedSlice()
    {
        await using var rig = await NewRigAsync(S(1, "a", 10, 10, 50, 50));
        rig.Selection.Set([new SliceId(1)]);
        int before = rig.HistoryEntries;

        await rig.DragAsync(60, 60, 70, 65);

        Assert.Equal(new RectI(10, 10, 60, 55), Assert.Single(rig.Slices).Bounds);
        Assert.Equal(before + 1, rig.HistoryEntries);
    }

    [Theory]
    [InlineData(0x25, false, -1, 0)]
    [InlineData(0x26, false, 0, -1)]
    [InlineData(0x27, false, 1, 0)]
    [InlineData(0x28, false, 0, 1)]
    [InlineData(0x27, true, 10, 0)]
    [InlineData(0x28, true, 0, 10)]
    public async Task ArrowKeysNudgeTheSelectionByOneAndShiftByTen_OneEntryEach(int key, bool shift, int dx, int dy)
    {
        await using var rig = await NewRigAsync(S(1, "a", 50, 50, 20, 20), S(2, "b", 100, 50, 20, 20));
        rig.Selection.Set([new SliceId(1), new SliceId(2)]);
        int before = rig.HistoryEntries;

        Assert.True(rig.Tool.HandleKey(new KeyChord(key, false, shift, false)));
        await rig.Tool.LastOperation;

        Assert.Equal(new RectI(50 + dx, 50 + dy, 20, 20), rig.Slices.Single(s => s.Id == new SliceId(1)).Bounds);
        Assert.Equal(new RectI(100 + dx, 50 + dy, 20, 20), rig.Slices.Single(s => s.Id == new SliceId(2)).Bounds);
        Assert.Equal(before + 1, rig.HistoryEntries);
    }

    [Fact]
    public async Task WithNothingSelectedAnArrowIsNotHandled()
    {
        await using var rig = await NewRigAsync(S(1, "a", 50, 50, 20, 20));
        int before = rig.HistoryEntries;

        Assert.False(rig.Tool.HandleKey(new KeyChord(0x27, false, false, false)));

        Assert.Equal(before, rig.HistoryEntries);
    }

    [Fact]
    public async Task EscapeAbandonsADrawInProgress()
    {
        await using var rig = await NewRigAsync();

        rig.Tool.PointerDown(At(20, 10));
        rig.Tool.PointerMove(At(60, 40));
        Assert.True(rig.Tool.PaintsOverlay);
        Assert.True(rig.Tool.HandleKey(new KeyChord(0x1B, false, false, false)));
        rig.Tool.PointerUp(At(60, 40));
        await rig.Tool.LastOperation;

        Assert.Empty(rig.Slices);
        Assert.False(rig.Tool.PaintsOverlay);
    }

    [Fact]
    public async Task ADrawShowsOneDashedAccentGhost_AndAConfirmedSelectionShowsEightHandles()
    {
        await using var rig = await NewRigAsync(S(1, "a", 10, 10, 50, 50));
        var tokens = ThemeManager.Current;
        var view = new CanvasViewState(1.0, new PointD(0, 0));

        rig.Selection.Set([new SliceId(1)]);
        var rest = new RecordingDrawingContext();
        rig.Tool.PaintOverlay(rest, view, 1.0);
        Assert.Equal(8, rest.Fills.Count);
        Assert.Equal(8, rest.Outlines.Count);
        Assert.All(rest.Fills, f => Assert.Equal((float)EditorMetrics.SliceHandle, f.W));
        Assert.All(rest.Outlines, o => Assert.Equal(tokens.Primary.Base, o.Color));
        var centres = rest.Fills.Select(f => (X: f.X + (f.W / 2), Y: f.Y + (f.H / 2))).ToList();
        foreach (var (x, y) in new[] { (10, 10), (35, 10), (60, 10), (60, 35), (60, 60), (35, 60), (10, 60), (10, 35) })
            Assert.Contains(centres, c => Math.Abs(c.X - x) < 0.01 && Math.Abs(c.Y - y) < 0.01);

        rig.Selection.Clear();
        rig.Tool.PointerDown(At(120, 10));
        rig.Tool.PointerMove(At(160, 40));
        var ghost = new RecordingDrawingContext();
        rig.Tool.PaintOverlay(ghost, view, 1.0);
        var (gx, gy, gw, gh) = SliceOverlay.StrokeRect(new RectI(120, 10, 41, 31), view, 1.0);
        var outline = Assert.Single(ghost.DashedOutlines);
        Assert.Equal((gx, gy, gw, gh), (outline.X, outline.Y, outline.W, outline.H));
        Assert.Equal(tokens.Primary.Base, outline.Color);
        Assert.Empty(ghost.Fills);
    }

    [Fact]
    public void TheToolIsOnTheRailOnChordK_WithTheCrossCursorAndAHint()
    {
        using var manager = new ToolManager(new CommandDispatcher(), ToolContextTests.EmptyContext());
        manager.Attach();

        var group = Assert.Single(manager.Rail, g => g.Key == "K");
        Assert.Equal(CommandId.ToolSlice, group.Command);
        manager.Select(ToolId.Slice);
        Assert.IsType<SliceToolController>(manager.Active);
        Assert.Equal(
            ToolCursors.Cross,
            manager.Active.CursorFor(KeyModifiers.None, new CanvasViewState(1.0, new PointD(0, 0)), 1.0)
        );
        Assert.Contains("Drag to draw a region", manager.Active.HintFor(KeyModifiers.None), StringComparison.Ordinal);
    }
}

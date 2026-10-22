using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

public sealed class CanvasCursorTests
{
    private sealed class DescribedTool : IToolController
    {
        public ToolCursor? Described { get; set; }

        public KeyModifiers? LastModifiers { get; private set; }

        public ToolId Id => ToolId.Eyedropper;

        public CustomCursor? Cursor => null;

        public CursorType SystemCursor => CursorType.Cross;

        public ToolOptionsViewModel? Options => null;

        public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale)
        {
            LastModifiers = modifiers;
            return Described;
        }

        public void Activate(ToolContext context) { }

        public void Deactivate() { }

        public void PointerDown(in CanvasPointerEvent e) { }

        public void PointerMove(in CanvasPointerEvent e) { }

        public void PointerUp(in CanvasPointerEvent e) { }

        public bool HandleKey(in KeyChord chord) => false;

        public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }
    }

    private static (CanvasControl Canvas, List<ToolCursor> Built, List<int> Applied) NewCanvas(
        Func<KeyModifiers>? modifiers = null
    )
    {
        var built = new List<ToolCursor>();
        var applied = new List<int>();
        var cache = new ToolCursorCache(
            (cursor, _) =>
            {
                built.Add(cursor);
                return CustomCursor.FromBgra(new byte[] { 0, 0, 0, 255 }, 1, 1, 0, 0);
            }
        );
        var canvas = new CanvasControl(post: _ => { })
        {
            Width = 400,
            Height = 300,
            SpaceKeyProbe = () => false,
            ModifierProbe = modifiers ?? (() => KeyModifiers.None),
            CursorCache = cache,
            ApplyCursorNowForTest = () => applied.Add(1),
        };
        return (canvas, built, applied);
    }

    [Fact]
    public void ADescribedCursorIsBuiltAndShown()
    {
        var (canvas, built, applied) = NewCanvas();
        using var owned = canvas;
        canvas.ActiveTool = new DescribedTool { Described = ToolCursors.Eyedropper };

        canvas.RefreshCursor();

        Assert.NotNull(canvas.CustomCursor);
        Assert.Equal(CursorType.Cross, canvas.Cursor);
        Assert.Equal([ToolCursors.Eyedropper], built);
        Assert.Single(applied);
    }

    [Fact]
    public void ANullDescription_FallsBackToTheToolsOwnCursor()
    {
        var (canvas, built, _) = NewCanvas();
        using var owned = canvas;
        canvas.ActiveTool = new DescribedTool { Described = null };

        canvas.RefreshCursor();

        Assert.Null(canvas.CustomCursor);
        Assert.Equal(CursorType.Cross, canvas.Cursor);
        Assert.Empty(built);
    }

    [Fact]
    public void AnUnchangedCursor_IsNeitherRebuiltNorReapplied()
    {
        var (canvas, built, applied) = NewCanvas();
        using var owned = canvas;
        canvas.ActiveTool = new DescribedTool { Described = ToolCursors.Wand };

        canvas.RefreshCursor();
        canvas.RefreshCursor();
        canvas.RefreshCursor();

        Assert.Single(built);
        Assert.Single(applied);
    }

    [Fact]
    public void SpacePanning_ShowsTheOpenHandGlyph_NotTheStockFinger()
    {
        var (canvas, built, _) = NewCanvas();
        using var owned = canvas;
        canvas.ActiveTool = new DescribedTool { Described = ToolCursors.Wand };
        canvas.Input.BeginTemporaryPan();

        canvas.RefreshCursor();

        Assert.Equal([ToolCursors.Hand], built);
        Assert.NotNull(canvas.CustomCursor);
        Assert.Equal(CursorType.Hand, canvas.Cursor);
    }

    [Fact]
    public void AMiddleButtonPan_ShowsTheGrabbingHand()
    {
        var (canvas, built, _) = NewCanvas();
        using var owned = canvas;
        canvas.ActiveTool = new DescribedTool { Described = ToolCursors.Wand };

        canvas.HandleMouseDown(MouseButton.Middle, 50, 50);

        Assert.Equal(ToolCursors.HandGrab, built[^1]);
        Assert.Equal(CursorType.Hand, canvas.Cursor);
    }

    [Fact]
    public void WithThePointerOverTheCanvas_TheLiveKeysReachTheTool_EvenWithoutFocus()
    {
        var (canvas, _, _) = NewCanvas(() => KeyModifiers.Shift);
        using var owned = canvas;
        var tool = new DescribedTool { Described = ToolCursors.Wand };
        canvas.ActiveTool = tool;
        canvas.HandleLostFocus();

        canvas.HandleMouseMove(50, 50);

        Assert.Equal(KeyModifiers.None, canvas.HeldModifiers);
        Assert.Equal(KeyModifiers.Shift, tool.LastModifiers);
    }
}

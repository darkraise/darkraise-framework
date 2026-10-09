namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The shared inline-editor host on the painted path: full-cell geometry (the editor rect IS the
/// cell rect), every editor — a plain TextBox included — rendered and hit-tested through the
/// hosted-control slot, and a paint pass that draws no chrome of its own (the hosted editor's box
/// style is the visible chrome). Native text behaviour (caret, clipboard, selection, IME) lives in
/// the hidden EDIT and needs a live window — verified manually in the demo.
/// </summary>
[Collection("ThemeManager")]
public class InlineEditorHostTests
{
    public InlineEditorHostTests() => ThemeManager.Initialize();

    private static ThemeTokens T => ThemeManager.Current;

    private sealed class PaintProbe : Control
    {
        public static readonly Color Ink = new(1, 2, 3);

        protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) =>
            ctx.FillRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, Ink);
    }

    private static InlineEditorHost Host(out Panel owner)
    {
        owner = new Panel { Width = 300, Height = 200 };
        return new InlineEditorHost(owner);
    }

    [Fact]
    public void Open_EditorRect_IsTheCellRectVerbatim()
    {
        var host = Host(out _);
        var cell = new Rectangle(10, 20, 120, T.CellSm + 8); // taller than CellSm → still full height

        host.Open(new TextBox(), cell);

        Assert.True(host.IsOpen);
        Assert.Equal(cell, host.CellRect);
        Assert.Equal(cell, host.EditorRect); // no CellSm clamp, no SpacingXs inset — the editor gets the whole cell
        Assert.Equal(host.EditorRect, host.ChromeRect); // legacy alias of EditorRect
    }

    [Fact]
    public void Open_ShortCell_StillFillsTheCellRect()
    {
        var host = Host(out _);
        var cell = new Rectangle(0, 0, 100, T.CellSm - 8);

        host.Open(new TextBox(), cell);

        Assert.Equal(cell, host.EditorRect);
    }

    [Fact]
    public void Open_TextBox_RidesThePaintedPath_NotTheNativeEdit()
    {
        var host = Host(out _);
        var box = new TextBox();

        host.Open(box, new Rectangle(10, 20, 120, T.CellSm + 8));

        Assert.False(box.InlineHost); // the hidden-EDIT painted path — never the visible native EDIT
        Assert.Same(box, host.Editor);

        var ctx = new RecordingDrawingContext();
        host.Paint(ctx);

        // The slot renders the editor's own box style: the RadiusMd border-colour rounded fill with
        // the field fill inset by the 1px border (the opaque two-fill border paint).
        var editor = host.EditorRect;
        var border = ctx.Rects.Single(r => r.Op == "FillRoundedRect" && r.Color == T.Border);
        Assert.Equal(
            (editor.X, editor.Y, editor.Width, editor.Height),
            ((int)border.X, (int)border.Y, (int)border.W, (int)border.H)
        );
        Assert.Equal(T.RadiusMd, (int)border.Radius);
        var fill = ctx.Rects.Single(r => r.Op == "FillRoundedRect" && r.Color == T.SurfaceSunken);
        Assert.Equal(
            (editor.X + 1, editor.Y + 1, editor.Width - 2, editor.Height - 2),
            ((int)fill.X, (int)fill.Y, (int)fill.W, (int)fill.H)
        );
    }

    [Fact]
    public void Paint_HostPaintsNoChromeOfItsOwn()
    {
        var host = Host(out _);
        host.Open(new TextBox(), new Rectangle(10, 20, 120, T.CellSm + 8));

        var ctx = new RecordingDrawingContext();
        host.Paint(ctx);

        // The retired owner-painted recipe (SurfaceRaised plate + BorderFocus outline) must not
        // resurface — the hosted editor's own box style is the only chrome.
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == T.SurfaceRaised);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRectangle" && r.Color == T.BorderFocus);
        Assert.NotEmpty(ctx.Rects); // but the editor itself did render through the slot
    }

    [Fact]
    public void HitTest_TextBoxEditor_MapsThroughTheSlot()
    {
        var host = Host(out _);
        var box = new TextBox();
        host.Open(box, new Rectangle(10, 20, 120, T.CellSm + 8));

        var editor = host.EditorRect;
        var hit = host.HitTest(editor.X + 5, editor.Y + 3);

        Assert.NotNull(hit);
        Assert.Same(box, hit.Value.Target);
        Assert.Equal((5, 3), (hit.Value.X, hit.Value.Y));
    }

    [Fact]
    public void Paint_CompositeEditor_RendersInsideEditorRect()
    {
        var host = Host(out _);
        host.Open(new PaintProbe(), new Rectangle(10, 20, 120, T.CellSm + 8));

        var ctx = new RecordingDrawingContext();
        host.Paint(ctx);

        var editor = host.EditorRect;
        var ink = ctx.Rects.Single(r => r.Op == "FillRectangle" && r.Color == PaintProbe.Ink);
        Assert.Equal((editor.X, editor.Y, editor.Width, editor.Height), ((int)ink.X, (int)ink.Y, (int)ink.W, (int)ink.H));
    }

    [Fact]
    public void HitTest_CompositeEditor_MapsThroughEditorRect()
    {
        var host = Host(out _);
        var probe = new PaintProbe();
        host.Open(probe, new Rectangle(10, 20, 120, T.CellSm + 8));

        var editor = host.EditorRect;
        var hit = host.HitTest(editor.X + 5, editor.Y + 3);

        Assert.NotNull(hit);
        Assert.Same(probe, hit.Value.Target);
        Assert.Equal((5, 3), (hit.Value.X, hit.Value.Y));
    }

    [Fact]
    public void HitTest_WhileClosed_ReturnsNull()
    {
        var host = Host(out _);
        Assert.Null(host.HitTest(5, 5));
    }

    [Fact]
    public void Close_StopsPainting_AndReleasesTheEditor()
    {
        var host = Host(out _);
        host.Open(new PaintProbe(), new Rectangle(0, 0, 100, T.CellSm));

        host.Close();

        Assert.False(host.IsOpen);
        Assert.Null(host.Editor);
        var ctx = new RecordingDrawingContext();
        host.Paint(ctx);
        Assert.Empty(ctx.Rects);
    }
}

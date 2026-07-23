namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The shared inline-editor host: the data.md chrome recipe (CellSm height, SpacingXs inset, 1px
/// BorderFocus outline, SurfaceRaised fill) computed from a cell rect, painted by the owner, and the
/// composite-hosting seam (render + hit-test through the hosted-control slot) that T-4.3 / T-6.19
/// plug into. Native-EDIT behaviour (caret, clipboard, selection) needs a live window and is
/// verified manually in the demo.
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
    public void Open_ComputesChromeRect_FromDataMdRecipe()
    {
        var host = Host(out _);
        var cell = new Rectangle(10, 20, 120, T.CellSm + 8); // taller than CellSm → centered

        host.Open(new TextBox(), cell);

        Assert.True(host.IsOpen);
        Assert.Equal(cell, host.CellRect);
        Assert.Equal(new Rectangle(10 + T.SpacingXs, 24, 120 - T.SpacingXs * 2, T.CellSm), host.ChromeRect);
    }

    [Fact]
    public void Open_ShortCell_ClampsChromeToCellHeight()
    {
        var host = Host(out _);
        var cell = new Rectangle(0, 0, 100, T.CellSm - 8);

        host.Open(new TextBox(), cell);

        Assert.Equal(cell.Height, host.ChromeRect.Height);
        Assert.Equal(cell.Y, host.ChromeRect.Y);
    }

    [Fact]
    public void EditorRect_SitsInsideTheOutline()
    {
        var host = Host(out _);
        host.Open(new TextBox(), new Rectangle(10, 20, 120, T.CellSm + 8));

        var chrome = host.ChromeRect;
        Assert.Equal(new Rectangle(chrome.X + 1, chrome.Y + 1, chrome.Width - 2, chrome.Height - 2), host.EditorRect);
    }

    [Fact]
    public void Open_TextBox_Headless_StampsInlineHostMode()
    {
        var host = Host(out _);
        var box = new TextBox();

        host.Open(box, new Rectangle(0, 0, 100, T.CellSm));

        Assert.True(box.InlineHost); // native-EDIT path chosen; headless skips only the arrange/focus
        Assert.Same(box, host.Editor);
    }

    [Fact]
    public void Paint_RecordsSurfaceRaisedFill_ThenBorderFocusOutline()
    {
        var host = Host(out _);
        host.Open(new TextBox(), new Rectangle(10, 20, 120, T.CellSm + 8));

        var ctx = new RecordingDrawingContext();
        host.Paint(ctx);

        var chrome = host.ChromeRect;
        var fill = ctx.Rects.Single(r => r.Op == "FillRectangle");
        Assert.Equal(T.SurfaceRaised, fill.Color);
        Assert.Equal((chrome.X, chrome.Y, chrome.Width, chrome.Height), ((int)fill.X, (int)fill.Y, (int)fill.W, (int)fill.H));

        var outline = ctx.Rects.Single(r => r.Op == "DrawRectangle");
        Assert.Equal(T.BorderFocus, outline.Color);
        Assert.Equal(1f, outline.Thickness);
        Assert.Equal((chrome.X, chrome.Y), ((int)outline.X, (int)outline.Y));
        Assert.True(fill.Sequence < outline.Sequence, "the fill paints beneath the outline");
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

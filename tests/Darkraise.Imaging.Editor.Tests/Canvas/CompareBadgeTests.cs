using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>
/// The develop compare badge (spec R3): the one on-screen signal that the canvas is showing the "before"
/// picture rather than the person's edit. Built the way <see cref="CanvasControlTests"/> builds every
/// other canvas-plus-workspace test — <c>NewCanvas</c> and <c>NewWorkspace</c>, disposed in declaration
/// order — because <see cref="OnPaintForeground"/>'s guides/grid gate already reads <c>_workspace</c>, and
/// a canvas with none attached is not the case this exists to cover.
/// </summary>
[Collection("ThemeManager")]
public sealed class CompareBadgeTests
{
    private const int LogicalWidth = 800;
    private const int LogicalHeight = 600;

    [Fact]
    public async Task TheBadgeCaptionIsReadoutText_InsetFromTheCornerByTheThemeSpacing()
    {
        using var canvas = NewCanvas();
        var surface = new FakeDocumentSurface();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.CompareBadge = () => "Before";
        var ctx = new RecordingDrawingContext();

        PaintForeground(canvas, ctx);

        var tokens = ThemeManager.Current;
        var caption = Assert.Single(ctx.Texts, t => t.Value == "Before");
        Assert.Equal(EditorMetrics.ReadoutText, caption.Color);
        Assert.Equal(tokens.SpacingMd + tokens.SpacingSm, caption.X);
        Assert.Equal(tokens.SpacingMd + tokens.SpacingXs, caption.Y);
        Assert.Contains(
            ctx.RoundedFills,
            f =>
                f.X == tokens.SpacingMd
                && f.Y == tokens.SpacingMd
                && f.Radius == tokens.RadiusSm
                && f.Color == EditorMetrics.ReadoutPlate
        );
    }

    [Fact]
    public async Task NoBadge_IsPaintedWhenCompareIsOff()
    {
        using var canvas = NewCanvas();
        var surface = new FakeDocumentSurface();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.CompareBadge = () => null;
        var ctx = new RecordingDrawingContext();

        PaintForeground(canvas, ctx);

        Assert.Empty(ctx.Texts);
    }

    [Fact]
    public async Task TheBadge_IsPaintedWhenCompareIsOn()
    {
        using var canvas = NewCanvas();
        var surface = new FakeDocumentSurface();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.CompareBadge = () => "Before";
        var ctx = new RecordingDrawingContext();

        PaintForeground(canvas, ctx);

        Assert.Contains(ctx.Texts, t => t.Value == "Before");
    }

    [Fact]
    public async Task TheBadge_StopsBeingPaintedWhenCompareGoesBackOff()
    {
        using var canvas = NewCanvas();
        var surface = new FakeDocumentSurface();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        string? caption = "Before";
        canvas.CompareBadge = () => caption;

        var on = new RecordingDrawingContext();
        PaintForeground(canvas, on);
        Assert.Contains(on.Texts, t => t.Value == "Before");

        // The delegate is read per paint, not cached: a badge that latched on would be worse than no
        // badge at all, since it would claim the canvas is lying when it has gone back to telling
        // the truth.
        caption = null;
        var off = new RecordingDrawingContext();
        PaintForeground(canvas, off);
        Assert.Empty(off.Texts);
    }

    private static CanvasControl NewCanvas() => new(post: _ => { }) { Width = LogicalWidth, Height = LogicalHeight };

    private static EditorDocument NewWorkspace(FakeDocumentSurface surface) =>
        new(surface, "photo.jpg", post: action => action());

    private static void PaintForeground(CanvasControl canvas, IDrawingContext ctx) =>
        canvas.PaintForegroundForTest(ctx, new Rectangle(0, 0, canvas.Width, canvas.Height));
}

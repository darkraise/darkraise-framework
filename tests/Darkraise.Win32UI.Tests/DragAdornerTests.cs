namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Input;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DragAdornerTests : IDisposable
{
    private static readonly Rectangle Client = new(0, 0, 800, 600);

    public DragAdornerTests() => ThemeManager.Initialize();

    [Theory]
    [InlineData(100, 100, 800, 600, 116, 116)]
    [InlineData(750, 100, 800, 600, 614, 116)]
    [InlineData(100, 590, 800, 600, 116, 546)]
    [InlineData(10, 10, 100, 50, 0, 0)]
    public void The_adorner_sits_below_right_of_the_pointer_and_flips_at_the_edges(
        int pointerX,
        int pointerY,
        int areaWidth,
        int areaHeight,
        int x,
        int y
    )
    {
        Assert.Equal(
            new Rectangle(x, y, 120, 28),
            DragSession.AdornerBounds(new Point(pointerX, pointerY), 120, 28, areaWidth, areaHeight)
        );
    }

    [Fact]
    public void The_window_paints_the_caption_and_effect_last()
    {
        var scene = DragSessionTests.Arrange();
        DragSessionTests.StartDrag(scene);
        scene.Router.HandleMouseMove(250, 50);
        var tokens = ThemeManager.Current;
        var ctx = new RecordingDrawingContext();

        scene.Window.OnPaintForeground(ctx, Client);

        // RecordingDrawingContext measures a string as length * size * 0.6.
        int captionWidth = (int)MathF.Ceiling("item".Length * tokens.FontSizeSm * 0.6f);
        int width = tokens.SpacingSm + DragSession.AdornerIconSize + tokens.SpacingXs + captionWidth + tokens.SpacingSm;
        var pill = Assert.Single(ctx.Rects, rect => rect.Op == "FillRoundedRectWithBorder");
        Assert.Equal((266f, 66f, (float)width, (float)tokens.ControlHeightSm), (pill.X, pill.Y, pill.W, pill.H));
        Assert.Equal((tokens.SurfaceOverlay, tokens.Border), (pill.Color, pill.BorderColor));
        var caption = Assert.Single(ctx.Texts);
        Assert.Equal(("item", tokens.Foreground), (caption.Text, caption.Color));
        Assert.Equal(266f + tokens.SpacingSm + DragSession.AdornerIconSize + tokens.SpacingXs, caption.X);
        Assert.Contains(ctx.Rects, rect => rect.Op == "StrokePath" && rect.Color == tokens.Foreground);
    }

    [Fact]
    public void A_refused_drop_shows_the_no_drop_glyph_and_a_muted_caption()
    {
        var scene = DragSessionTests.Arrange();
        DragSessionTests.StartDrag(scene);
        scene.Router.HandleMouseMove(600, 500);
        var tokens = ThemeManager.Current;
        var ctx = new RecordingDrawingContext();

        scene.Window.OnPaintForeground(ctx, Client);

        Assert.Equal(tokens.ForegroundMuted, Assert.Single(ctx.Texts).Color);
        Assert.Contains(ctx.Rects, rect => rect.Op == "StrokePath" && rect.Color == tokens.Destructive.Base);
    }

    [Fact]
    public void Nothing_is_painted_before_the_first_move_after_the_session_or_for_another_window()
    {
        var scene = DragSessionTests.Arrange();
        var other = DragSessionTests.Arrange();
        DragSession.Begin(scene.Source, new DragData("test/item", "payload"), DragEffects.Move, "item");
        var beforeMove = new RecordingDrawingContext();
        scene.Window.OnPaintForeground(beforeMove, Client);
        scene.Router.HandleMouseMove(250, 50);
        var otherWindow = new RecordingDrawingContext();
        other.Window.OnPaintForeground(otherWindow, Client);
        DragSession.Cancel();
        var afterSession = new RecordingDrawingContext();
        scene.Window.OnPaintForeground(afterSession, Client);

        Assert.All(new[] { beforeMove, otherWindow, afterSession }, ctx => Assert.Empty(ctx.Rects));
    }

    [Fact]
    public void A_drag_without_a_caption_shows_only_the_effect()
    {
        var scene = DragSessionTests.Arrange();
        DragSession.Begin(scene.Source, new DragData("test/item", "payload"), DragEffects.Move);
        scene.Router.HandleMouseMove(250, 50);
        var tokens = ThemeManager.Current;
        var ctx = new RecordingDrawingContext();

        scene.Window.OnPaintForeground(ctx, Client);

        Assert.Empty(ctx.Texts);
        var pill = Assert.Single(ctx.Rects, rect => rect.Op == "FillRoundedRectWithBorder");
        Assert.Equal(tokens.SpacingSm * 2 + DragSession.AdornerIconSize, pill.W);
    }

    public void Dispose()
    {
        DragSession.Cancel();
        GC.SuppressFinalize(this);
    }
}

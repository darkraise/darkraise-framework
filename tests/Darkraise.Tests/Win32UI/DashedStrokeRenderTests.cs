namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DashedStrokeRenderTests
{
    public DashedStrokeRenderTests() => ThemeManager.Initialize();

    private const int Size = 64;

    /// <summary>Paints a white background with a stroked rectangle outline, using whatever <see cref="Dash"/> the test configures.</summary>
    private sealed class StrokedRect : Control
    {
        public DashStyle Dash = DashStyle.Solid;

        protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area)
        {
            ctx.FillRectangle(area.X, area.Y, area.Width, area.Height, Color.White);
            ctx.DrawRectangle(4, 4, 40, 40, Color.Black, 2f, Dash);
        }
    }

    [Fact]
    public void DashedRectangle_RendersGapsAndSolidAlternately()
    {
        byte[]? px = DesktopWindowHarness.RenderControl<StrokedRect>(Size, c => c.Dash = DashStyle.Dash(6, 6));
        Assert.NotNull(px);
        // Along the top edge (y=4) the dashed stroke alternates black dash / white gap.
        Assert.True(DesktopWindowHarness.HasBothBlackAndWhiteAlongRow(px!, Size, y: 4, x0: 4, x1: 44));
    }

    [Fact]
    public void DashedRectangle_DiffersFromSolidRectangle_OverIdenticalGeometry()
    {
        // Discrimination guard: a dashed stroke must leave visibly different pixels than a solid
        // stroke over identical geometry. This is what proves the dash pattern actually reaches the
        // D2D renderer instead of silently degrading to solid, which would make the gap assertion
        // above vacuous (a solid stroke also has "black" pixels; only the ABSENCE of a solid ring
        // proves the gaps are real).
        byte[]? dashed = DesktopWindowHarness.RenderControl<StrokedRect>(Size, c => c.Dash = DashStyle.Dash(6, 6));
        byte[]? solid = DesktopWindowHarness.RenderControl<StrokedRect>(Size, c => c.Dash = DashStyle.Solid);
        Assert.NotNull(dashed);
        Assert.NotNull(solid);
        Assert.False(DesktopWindowHarness.PixelEqual(dashed!, solid!));
        // The solid stroke must NOT show a gap (white showing through) along the same edge span.
        Assert.False(DesktopWindowHarness.HasBothBlackAndWhiteAlongRow(solid!, Size, y: 4, x0: 4, x1: 44));
    }

    [Fact]
    public void DashOffset_ShiftsDashPhase()
    {
        byte[]? a = DesktopWindowHarness.RenderControl<StrokedRect>(Size, c => c.Dash = DashStyle.Dash(6, 6, offset: 0f));
        byte[]? b = DesktopWindowHarness.RenderControl<StrokedRect>(Size, c => c.Dash = DashStyle.Dash(6, 6, offset: 6f)); // one full period shift
        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.False(DesktopWindowHarness.PixelEqual(a!, b!), "different offsets must produce different dash phase");
    }
}

namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ModalDialogTests
{
    public ModalDialogTests() => ThemeManager.Initialize();

    [Fact]
    public void CloseButton_Hover_PaintsSubtleHoverFillAtRadiusSm()
    {
        // Title="" -> card clamps to MinCardW=280, HeaderH=56 -> card (260, 272, 280, 56).
        // CloseRect = (260+280-20-28, 272+(56-28)/2, 28, 28) = (492, 286, 28, 28) -> center (506, 300).
        var dialog = new ModalDialog { Title = "", BackdropBlur = 0 };
        dialog.IsVisualNode = true;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true; // no FrameScheduler -> snaps to shown
        dialog.OnMouseMove(506, 300);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(dialog, ctx, 800, 600);

        var tokens = ThemeManager.Current;
        var chip = ctx.Rects.Single(r => r.Op == "FillRoundedRect" && r.Color == tokens.SubtleHoverFill);
        Assert.Equal(tokens.RadiusSm, chip.Radius);
    }

    [Fact]
    public void AccentedVariant_CardBorderMatchesAccentBorderForToken()
    {
        var dialog = new ModalDialog { Variant = SemanticVariant.Destructive };
        var t = ThemeManager.Current;
        Assert.Equal(t.AccentBorderFor(t.Destructive), dialog.CardBorderColorForTests);
    }

    [Fact]
    public void DefaultVariant_CardBorderFallsBackToTokensBorder()
    {
        var dialog = new ModalDialog { Variant = SemanticVariant.Default };
        var t = ThemeManager.Current;
        Assert.Equal(t.Border, dialog.CardBorderColorForTests);
    }
}

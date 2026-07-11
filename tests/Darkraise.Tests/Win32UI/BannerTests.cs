namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class BannerTests
{
    public BannerTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext Render(Banner banner, int w = 400, int h = 40)
    {
        banner.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(banner);
        banner.ArrangeOverride(new Rectangle(0, 0, w, h));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(banner, ctx, w, h);
        return ctx;
    }

    [Fact]
    public void NoIcon_StrokesNoIconPath()
    {
        // A plain, non-dismissible banner draws text only — no stroked icon path.
        var ctx = Render(new Banner { Text = "Heads up", Variant = SemanticVariant.Info });
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath");
    }

    [Fact]
    public void Icon_WhenSet_StrokesAnIconPath()
    {
        var ctx = Render(
            new Banner
            {
                Text = "Heads up",
                Variant = SemanticVariant.Info,
                Icon = IconKind.Info,
            }
        );
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath");
    }

    [Fact]
    public void Icon_ShiftsMessageTextToTheRight()
    {
        float withoutIcon = MessageTextX(new Banner { Text = "Heads up", Variant = SemanticVariant.Info });
        float withIcon = MessageTextX(
            new Banner
            {
                Text = "Heads up",
                Variant = SemanticVariant.Info,
                Icon = IconKind.Info,
            }
        );
        Assert.True(withIcon > withoutIcon, $"expected the icon to push the text right ({withIcon} > {withoutIcon})");
    }

    [Fact]
    public void Icon_WithDismissible_ReservesBothIconLeadAndCloseArea()
    {
        // The message must clear the leading icon on the left AND the close
        // button on the right: its X shifts by the icon lead (same as icon-only)
        // while its available width shrinks by the close-button hit area.
        var iconOnly = MessageText(
            new Banner
            {
                Text = "Heads up",
                Variant = SemanticVariant.Info,
                Icon = IconKind.Info,
            }
        );
        var both = MessageText(
            new Banner
            {
                Text = "Heads up",
                Variant = SemanticVariant.Info,
                Icon = IconKind.Info,
                Dismissible = true,
            }
        );

        Assert.Equal(iconOnly.X, both.X); // same left lead
        Assert.True(both.W < iconOnly.W, $"close button must narrow the text width ({both.W} < {iconOnly.W})");
    }

    [Fact]
    public void Icon_DoesNotChangeMeasuredHeight()
    {
        // A leading icon affects only the content paint, not the fixed row height.
        var banner = new Banner { Text = "Heads up" };
        Assert.Equal(40, banner.MeasureOverride(new Size(400, 400)).Height);
        banner.Icon = IconKind.Info;
        Assert.Equal(40, banner.MeasureOverride(new Size(400, 400)).Height);
    }

    // ── Action slot (custom trailing control) ──

    [Fact]
    public void Action_WhenSet_IsHostedAsChild()
    {
        var action = new Panel { Width = 80, Height = 24 };
        var banner = new Banner { Text = "Update ready", Action = action };
        Assert.Contains(action, banner.Children);
    }

    [Fact]
    public void Action_Reassign_ReplacesTheChild()
    {
        var first = new Panel { Width = 80, Height = 24 };
        var second = new Panel { Width = 80, Height = 24 };
        var banner = new Banner { Text = "Update ready", Action = first };
        banner.Action = second;
        Assert.DoesNotContain(first, banner.Children);
        Assert.Contains(second, banner.Children);
        Assert.Single(banner.Children);
    }

    [Fact]
    public void Action_SetNull_RemovesTheChild()
    {
        var banner = new Banner
        {
            Text = "Update ready",
            Action = new Panel { Width = 80, Height = 24 },
        };
        banner.Action = null;
        Assert.Empty(banner.Children);
    }

    [Fact]
    public void Action_ArrangedAtTrailingEdge()
    {
        var action = new Panel { Width = 80, Height = 24 };
        var banner = new Banner { Text = "Update ready", Action = action };
        Render(banner);
        // Sits in the right half and clears the right padding.
        Assert.True(action.X >= 200, $"action should sit in the right half (X={action.X})");
        Assert.True(
            action.X + action.Width <= 400 - 16,
            $"action must clear the right padding (right={action.X + action.Width})"
        );
    }

    [Fact]
    public void Action_WithDismissible_SitsLeftOfCloseButton()
    {
        var withoutClose = new Panel { Width = 80, Height = 24 };
        var withClose = new Panel { Width = 80, Height = 24 };
        Render(new Banner { Text = "Update ready", Action = withoutClose });
        Render(
            new Banner
            {
                Text = "Update ready",
                Action = withClose,
                Dismissible = true,
            }
        );
        // The close button pushes the action further left to make room.
        Assert.True(
            withClose.X + withClose.Width < withoutClose.X + withoutClose.Width,
            $"close button must push the action left ({withClose.X + withClose.Width} < {withoutClose.X + withoutClose.Width})"
        );
    }

    [Fact]
    public void Action_ShrinksMessageTextWidth()
    {
        float noAction = MessageText(new Banner { Text = "Update ready" }).W;
        float withAction = MessageText(
            new Banner
            {
                Text = "Update ready",
                Action = new Panel { Width = 80, Height = 24 },
            }
        ).W;
        Assert.True(withAction < noAction, $"the action must reserve text width ({withAction} < {noAction})");
    }

    [Fact]
    public void WideAction_WithDismissible_StaysClearOfCloseButton()
    {
        // An action wider than the space left of the close button must be clamped, never overrun it —
        // otherwise the action (a real child) would swallow clicks meant for the close (×) glyph.
        const int closeLeft = 400 - 26 - 8; // CloseHit=26, inset 8 → CloseRect.X
        var action = new Panel { Width = 1000, Height = 24 };
        Render(
            new Banner
            {
                Text = "Update ready",
                Action = action,
                Dismissible = true,
            }
        );
        Assert.True(
            action.X + action.Width <= closeLeft,
            $"action right edge {action.X + action.Width} must stay left of the close button at {closeLeft}"
        );
        Assert.True(action.X >= 0, $"action must not overrun the left edge (X={action.X})");
    }

    [Fact]
    public void Dismissible_ToggledAfterAction_RepositionsAction()
    {
        var action = new Panel { Width = 80, Height = 24 };
        var banner = new Banner { Text = "Update ready", Action = action };
        Render(banner);
        int rightBefore = action.X + action.Width;
        banner.Dismissible = true;
        Render(banner);
        Assert.True(
            action.X + action.Width < rightBefore,
            $"enabling Dismissible must move the action left ({action.X + action.Width} < {rightBefore})"
        );
    }

    [Fact]
    public void TallAction_GrowsRowHeight()
    {
        var banner = new Banner
        {
            Text = "Update ready",
            Action = new Panel { Width = 80, Height = 60 },
        };
        Assert.True(
            banner.MeasureOverride(new Size(400, 400)).Height >= 60,
            "a tall action must grow the row so it isn't clipped"
        );
    }

    [Fact]
    public void CloseButton_Hover_PaintsSubtleHoverFillAtRadiusSm()
    {
        // CloseRect = (400-26-8, (40-26)/2, 26, 26) -> center (379, 20).
        var banner = new Banner { Text = "Heads up", Dismissible = true };
        Render(banner);
        banner.OnMouseMove(379, 20);
        var ctx = Render(banner);

        var tokens = ThemeManager.Current;
        var chip = ctx.Rects.Single(r => r.Op == "FillRoundedRect" && r.Color == tokens.SubtleHoverFill);
        Assert.Equal(tokens.RadiusSm, chip.Radius);
    }

    private static float MessageTextX(Banner banner) => MessageText(banner).X;

    private static RecordingDrawingContext.RecordedText MessageText(Banner banner)
    {
        var ctx = Render(banner);
        return ctx.Texts.Single(t => t.Text == banner.Text);
    }
}

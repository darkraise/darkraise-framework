namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class BannerTests
{
    // Mirrors Banner's own private layout constants (SF-5 recipe) — duplicated here with a citing
    // comment rather than exposed, matching this file's pre-existing convention (see
    // WideAction_WithDismissible_StaysClearOfCloseButton, which already did this for CloseHit).
    private const int CloseHit = 26; // Banner.CloseHit
    private const int IconGlyph = 16; // Banner.IconGlyph
    private static int IconTextGap => ThemeManager.Current.SpacingSm; // Banner.IconTextGap
    private static int ActionGap => ThemeManager.Current.SpacingMd; // Banner.ActionGap

    // Rounded (default) ComputeBoxStyle's uniform border; RightBound subtracts it from Padding.Right on
    // the non-Dismissible path only — the Dismissible path anchors to the close button, not Padding, so
    // it never picks up this inset.
    private const float RoundedBorderWidth = 1f; // Banner.ComputeBoxStyle (rounded arm) — BorderWidth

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

    // ── Fill / border / shape (§3.4 subtle recipe, square docked strip) ──

    [Theory]
    [InlineData(SemanticVariant.Accent)]
    [InlineData(SemanticVariant.Info)]
    [InlineData(SemanticVariant.Success)]
    [InlineData(SemanticVariant.Warning)]
    [InlineData(SemanticVariant.Destructive)]
    public void SemanticVariant_PaintsSubtleFill_AndVariantBottomHairline(SemanticVariant variant)
    {
        var tokens = ThemeManager.Current;
        var set = variant.Colors(tokens)!;
        var banner = new Banner { Variant = variant };
        // §3.4 subtle fill: variant Base @14% (α36) — never a pre-blended lerp constant.
        Assert.Equal(set.Base.WithAlpha(36), banner.CurrentBoxStyle.Background);
        Assert.Equal(set.Base, banner.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void Default_UsesNeutralFill_AndBorderHairline()
    {
        var tokens = ThemeManager.Current;
        var banner = new Banner();
        Assert.Equal(tokens.Surface1, banner.CurrentBoxStyle.Background);
        Assert.Equal(tokens.Border, banner.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void Strip_IsSquare_WithASingleBottomHairline_NoTopOrSideBorders()
    {
        var banner = new Banner { Variant = SemanticVariant.Destructive, Rounded = Banner.BannerRounded.None };
        var style = banner.CurrentBoxStyle;
        Assert.False(style.Radius.HasRounding, "the docked strip must be square — no radius");
        var bt = style.EffectiveBorderThickness;
        Assert.Equal(0f, bt.Left);
        Assert.Equal(0f, bt.Top);
        Assert.Equal(0f, bt.Right);
        Assert.Equal(1f, bt.Bottom);
    }

    [Fact]
    public void Default_IsRounded_WithAUniformOnePixelBorder_NoBottomOnlyHairline()
    {
        var tokens = ThemeManager.Current;
        var banner = new Banner { Variant = SemanticVariant.Destructive };
        var style = banner.CurrentBoxStyle;
        Assert.Equal(Banner.BannerRounded.Lg, banner.Rounded);
        Assert.Equal(tokens.RadiusLg, style.Radius.TopLeft);
        Assert.True(style.Radius.HasRounding, "the default banner must be rounded");
        var bt = style.EffectiveBorderThickness;
        Assert.Equal(1f, bt.Left);
        Assert.Equal(1f, bt.Top);
        Assert.Equal(1f, bt.Right);
        Assert.Equal(1f, bt.Bottom);
    }

    [Theory]
    [InlineData(Banner.BannerRounded.None)]
    [InlineData(Banner.BannerRounded.Sm)]
    [InlineData(Banner.BannerRounded.Md)]
    [InlineData(Banner.BannerRounded.Lg)]
    [InlineData(Banner.BannerRounded.Full)]
    public void Rounded_ResolvesEachArm_ToItsMatchingRadiusToken(Banner.BannerRounded rounded)
    {
        var tokens = ThemeManager.Current;
        float expected = rounded switch
        {
            Banner.BannerRounded.None => 0f,
            Banner.BannerRounded.Sm => tokens.RadiusSm,
            Banner.BannerRounded.Md => tokens.RadiusMd,
            Banner.BannerRounded.Lg => tokens.RadiusLg,
            Banner.BannerRounded.Full => ThemeTokens.RadiusPill,
            _ => throw new ArgumentOutOfRangeException(nameof(rounded)),
        };

        var banner = new Banner { Rounded = rounded };
        Assert.Equal(expected, banner.CurrentBoxStyle.Radius.TopLeft);
    }

    [Fact]
    public void MessageText_IsAlwaysForeground_NeverTintedByVariant_RegressionForDestructive()
    {
        var tokens = ThemeManager.Current;
        var banner = new Banner { Variant = SemanticVariant.Destructive, Text = "Data at risk" };
        var text = Render(banner).Texts.Single(t => t.Text == "Data at risk");
        Assert.Equal(tokens.Foreground, text.Color);
        Assert.NotEqual(tokens.Destructive.Base, text.Color);
    }

    [Fact]
    public void Constructor_UsesSpacingTokens_ForPadding()
    {
        var tokens = ThemeManager.Current;
        var banner = new Banner();
        Assert.Equal(tokens.SpacingLg, banner.Padding.Left);
        Assert.Equal(tokens.SpacingLg, banner.Padding.Right);
        Assert.Equal(tokens.SpacingSm, banner.Padding.Top);
        Assert.Equal(tokens.SpacingSm, banner.Padding.Bottom);
    }

    [Fact]
    public void MinHeight_TracksCellLgToken()
    {
        var tokens = ThemeManager.Current;
        Assert.Equal(
            tokens.CellLg,
            new Banner { Text = "x" }
                .MeasureOverride(new Size(400, 400))
                .Height
        );
    }

    // ── Icon (mandatory fixed glyph per semantic variant; optional override otherwise) ──

    [Fact]
    public void NoFixedGlyph_Default_StrokesNoIconPath()
    {
        // Default carries no mandatory glyph (feedback.md's variants table: optional, left to the caller).
        var ctx = Render(new Banner { Text = "Heads up", Variant = SemanticVariant.Default });
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath");
    }

    [Fact]
    public void SemanticVariant_PaintsMandatoryFixedGlyph_EvenWithoutExplicitIcon()
    {
        // SF-5: "semantic variants carry the mandatory fixed glyph" — Info now shows an icon with no
        // caller-set Icon property at all (the old recipe required an explicit Icon to show anything).
        var ctx = Render(new Banner { Text = "Heads up", Variant = SemanticVariant.Info });
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath");
    }

    [Fact]
    public void Icon_WhenExplicitlySet_StrokesAnIconPath()
    {
        var ctx = Render(
            new Banner
            {
                Text = "Heads up",
                Variant = SemanticVariant.Default,
                Icon = IconKind.Info,
            }
        );
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath");
    }

    [Theory]
    [InlineData(SemanticVariant.Info)]
    [InlineData(SemanticVariant.Success)]
    [InlineData(SemanticVariant.Warning)]
    [InlineData(SemanticVariant.Destructive)]
    public void SemanticVariant_IconUsesSubtleForeground(SemanticVariant variant)
    {
        var tokens = ThemeManager.Current;
        var set = variant.Colors(tokens)!;
        var ctx = Render(new Banner { Text = "Heads up", Variant = variant });
        var stroke = Assert.Single(ctx.Rects, r => r.Op == "StrokePath");
        Assert.Equal(ThemeTokens.SubtleForegroundFor(set), stroke.Color);
    }

    [Fact]
    public void Default_ExplicitIcon_UsesForegroundMuted()
    {
        var tokens = ThemeManager.Current;
        var ctx = Render(
            new Banner
            {
                Text = "Heads up",
                Variant = SemanticVariant.Default,
                Icon = IconKind.Bell,
            }
        );
        var stroke = Assert.Single(ctx.Rects, r => r.Op == "StrokePath");
        Assert.Equal(tokens.ForegroundMuted, stroke.Color);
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

    // ── Centering (icon + message + action as one group) ──

    [Fact]
    public void Icon_ShiftsMessageTextRight_ByHalfTheIconLead()
    {
        // Centering absorbs half of any width the group gains, so a leading icon shifts the (still
        // centered) message right by exactly half of IconGlyph + IconTextGap, not the full lead.
        float withoutIcon = MessageTextX(new Banner { Text = "Heads up", Variant = SemanticVariant.Default });
        float withIcon = MessageTextX(
            new Banner
            {
                Text = "Heads up",
                Variant = SemanticVariant.Default,
                Icon = IconKind.Info,
            }
        );
        Assert.Equal(withoutIcon + (IconGlyph + IconTextGap) / 2f, withIcon, 2);
    }

    [Fact]
    public void Group_IsHorizontallyCentered_WithinTheContentWidth()
    {
        var tokens = ThemeManager.Current;
        var text = MessageText(new Banner { Text = "Heads up", Variant = SemanticVariant.Default });
        // contentArea spans [Padding.Left, 400-Padding.Right] — the left margin to the (icon-less,
        // action-less) text must equal the right margin from the text's end to the content's right edge.
        float leftMargin = text.X - tokens.SpacingLg;
        float rightMargin = (400 - tokens.SpacingLg) - (text.X + text.W);
        Assert.Equal(leftMargin, rightMargin, 2);
    }

    [Fact]
    public void Dismissible_ShiftsTheGroupLeft_BySafeZoneReduction()
    {
        // Dismissible narrows the "safe" centering zone on the right by (CloseHit + 8 + ActionGap) minus
        // the ordinary Padding.Right + the rounded border it replaces — an exact, text-width-independent
        // shift (the same message text appears on both sides of the subtraction, so DirectWrite's actual
        // measured width never enters the assertion).
        var tokens = ThemeManager.Current;
        float iconOnlyX = MessageTextX(new Banner { Text = "Heads up", Variant = SemanticVariant.Info });
        float bothX = MessageTextX(
            new Banner
            {
                Text = "Heads up",
                Variant = SemanticVariant.Info,
                Dismissible = true,
            }
        );
        // Padding.Right == SpacingLg; the non-Dismissible RightBound also subtracts the rounded border.
        float reduction = (CloseHit + 8 + ActionGap) - tokens.SpacingLg - RoundedBorderWidth;
        Assert.Equal(iconOnlyX - reduction / 2f, bothX, 2);
    }

    [Fact]
    public void Dismissible_LongMessage_NeverOverlapsTheCloseButton()
    {
        // The real safety property behind the old "reserves the close area" behavior: even when the
        // message is long enough to want the full row, its drawn right edge never runs into the close
        // button's hit area.
        var text = MessageText(
            new Banner
            {
                Text = "This is a fairly long status message that could threaten to overlap the close button",
                Dismissible = true,
            }
        );
        float closeLeft = 400 - CloseHit - 8;
        Assert.True(text.X + text.W <= closeLeft, $"message right edge {text.X + text.W} must stay left of {closeLeft}");
    }

    // ── Action slot (custom trailing control) ──

    [Fact]
    public void Action_WhenSet_IsHostedAsChild()
    {
        var action = new Panel { Width = 80, Height = 24 };
        var banner = new Banner { Text = "Update ready", Action = action };
        Assert.Contains(action, banner.Children);
    }

    private sealed class CountingHost : Panel
    {
        public int Layouts;

        public override void PerformLayout()
        {
            Layouts++;
            base.PerformLayout();
        }
    }

    // PerformLayout places the action from the text width, the leading glyph and the border, so a change to any of
    // them after the first layout has to run it again or the action stays where the old text put it.
    [Fact]
    public void ChangingWhatThePlacementReads_RequestsHostLayout_SameValueDoesNot()
    {
        var host = new CountingHost();
        var banner = new Banner
        {
            Text = "Update ready",
            Action = new Panel { Width = 80, Height = 24 },
        };
        host.Add(banner);
        (string Name, System.Action Change, System.Action Same)[] cases =
        [
            ("Text", () => banner.Text = "Merging branch 'other' into 'main'.", () => banner.Text = "Update ready"),
            ("Icon", () => banner.Icon = IconKind.GitMerge, () => banner.Icon = null),
            ("Variant", () => banner.Variant = SemanticVariant.Warning, () => banner.Variant = SemanticVariant.Default),
            ("Rounded", () => banner.Rounded = Banner.BannerRounded.None, () => banner.Rounded = Banner.BannerRounded.Lg),
        ];

        foreach (var (name, change, same) in cases)
        {
            int baseline = host.Layouts;
            same();
            Assert.True(host.Layouts == baseline, $"{name}: an unchanged value must not relayout");
            change();
            Assert.True(host.Layouts == baseline + 1, $"{name}: a changed value must relayout");
        }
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
    public void Action_ArrangedAsLastMemberOfCenteredGroup_ImmediatelyAfterText()
    {
        var action = new Panel { Width = 80, Height = 24 };
        var banner = new Banner { Text = "Update ready", Action = action };
        var ctx = Render(banner);
        var text = ctx.Texts.Single(t => t.Text == "Update ready");
        Assert.Equal(text.X + text.W + ActionGap, action.X, 1);
        Assert.True(
            action.X + action.Width <= 400 - 16,
            $"action must clear the right padding (right={action.X + action.Width})"
        );
    }

    [Fact]
    public void Action_ShiftsMessageTextLeft_ByHalfItsReservedWidth()
    {
        // Adding a trailing action widens the centered group, pulling its (still centered) start —
        // including the message — left by exactly half of what the action + its gap added.
        float noActionX = MessageTextX(new Banner { Text = "Update ready" });

        var action = new Panel { Width = 80, Height = 24 };
        var banner = new Banner { Text = "Update ready", Action = action };
        var ctx = Render(banner);
        float withActionX = ctx.Texts.Single(t => t.Text == "Update ready").X;

        Assert.Equal(noActionX - (ActionGap + action.Width) / 2f, withActionX, 1);
    }

    [Fact]
    public void Action_WithDismissible_ShiftsLeft_BySafeZoneReduction()
    {
        var tokens = ThemeManager.Current;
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
        // Padding.Right == SpacingLg; the non-Dismissible RightBound also subtracts the rounded border,
        // making the true (unrounded) reduction/2 land exactly on a .5 pixel boundary — action.X is an
        // int (PerformLayout rounds it), so compare at whole-pixel precision rather than one decimal.
        float reduction = (CloseHit + 8 + ActionGap) - tokens.SpacingLg - RoundedBorderWidth;
        Assert.Equal(withoutClose.X - reduction / 2f, withClose.X, 0);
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

    // ── Hug honesty (§13.1, Task 6.6): guard-only fill-type width ──

    [Fact]
    public void Unbounded_FallsBackToFiniteDefaultWidth()
    {
        var banner = new Banner { Text = "Heads up" };
        var size = banner.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        Assert.Equal(320, size.Width); // Banner.DefaultWidth
    }

    [Fact]
    public void Bounded_ReportsAvailableWidth()
    {
        var banner = new Banner { Text = "Heads up" };
        Assert.Equal(400, banner.MeasureOverride(new Size(400, 200)).Width);
    }
}

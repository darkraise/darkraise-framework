namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class NotificationVisualsTests
{
    public NotificationVisualsTests() => ThemeManager.Initialize();

    [Theory]
    [InlineData(SemanticVariant.Success, IconKind.CircleCheck)]
    [InlineData(SemanticVariant.Warning, IconKind.TriangleAlert)]
    [InlineData(SemanticVariant.Destructive, IconKind.CircleX)]
    [InlineData(SemanticVariant.Info, IconKind.Info)]
    [InlineData(SemanticVariant.Accent, IconKind.Sparkles)]
    [InlineData(SemanticVariant.Default, IconKind.Bell)]
    public void Resolve_maps_variant_to_icon(SemanticVariant variant, IconKind expected)
    {
        var (_, icon) = NotificationVisuals.Resolve(variant, ThemeManager.Current);
        Assert.Equal(expected, icon);
    }
}

[Collection("ThemeManager")]
public class NotificationCardTests
{
    public NotificationCardTests() => ThemeManager.Initialize();

    [Fact]
    public void ShowClose_defaults_true() => Assert.True(new NotificationCard().ShowClose);

    [Fact]
    public void VariantBorder_defaults_false() => Assert.False(new NotificationCard().VariantBorder);

    [Fact]
    public void VariantBorder_off_uses_neutral_border()
    {
        var card = new NotificationCard { Variant = SemanticVariant.Destructive };
        Assert.Equal(ThemeManager.Current.Border, card.CurrentBoxStyle.BorderColor!.Value);
    }

    [Fact]
    public void VariantBorder_on_uses_variant_coloured_border()
    {
        // VariantBorder colours the card's real (box-model) border with the variant accent.
        var card = new NotificationCard { Variant = SemanticVariant.Destructive, VariantBorder = true };
        Assert.Equal(ThemeManager.Current.Destructive.Base, card.CurrentBoxStyle.BorderColor!.Value);
    }

    [Fact]
    public void SuppressBorder_drops_the_box_model_border()
    {
        // A host that supplies its own panel edge (the banner's DWM window border) sets SuppressBorder
        // so the card doesn't paint a second, would-be-clipped edge of its own.
        var card = new NotificationCard
        {
            Variant = SemanticVariant.Destructive,
            VariantBorder = true,
            SuppressBorder = true,
        };
        Assert.Null(card.CurrentBoxStyle.BorderColor);
    }

    private static RecordingDrawingContext RenderCard(NotificationCard card)
    {
        card.Width = 360;
        card.Height = card.MeasureOverride(new Size(360, 1000)).Height;
        card.IsVisualNode = true;
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(card, ctx, card.Width, card.Height);
        return ctx;
    }

    // An opaque box-model border renders as the OUTER fill of the concentric CSS border-box pair (the
    // border colour spanning the full bounds), with the surface filled on the inner rounded rect on top.
    private static bool IsBorderInColour(RecordingDrawingContext.RecordedRect r, Color c) =>
        r.Op == "FillRoundedRect" && r.Color.R == c.R && r.Color.G == c.G && r.Color.B == c.B;

    [Fact]
    public void VariantBorder_on_paints_a_real_edge_border_in_the_variant_colour()
    {
        var card = new NotificationCard
        {
            Variant = SemanticVariant.Destructive,
            VariantBorder = true,
            Message = "hi",
        };
        var red = ThemeManager.Current.Destructive.Base;
        var ctx = RenderCard(card);

        // Exactly one variant-coloured border fill — the real box-model edge (the outer concentric
        // fill) spanning the full bounds at x ~ 0, not an inset stroke painted over the content.
        var borders = ctx.Rects.Where(r => IsBorderInColour(r, red)).ToList();
        Assert.Single(borders);
        Assert.True(borders[0].X < 0.6f, $"border should sit on the edge, was at x={borders[0].X}");
        Assert.True(borders[0].W >= card.Width - 1.2f, $"border should span the full width, was w={borders[0].W}");
    }

    [Fact]
    public void VariantBorder_off_paints_no_variant_coloured_border()
    {
        var card = new NotificationCard { Variant = SemanticVariant.Destructive, Message = "hi" };
        var red = ThemeManager.Current.Destructive.Base;
        var ctx = RenderCard(card);

        // The stripe/icon are variant-coloured fills/paths, but the edge border is the neutral theme
        // colour — no red rounded-rect border fill.
        Assert.DoesNotContain(ctx.Rects, r => IsBorderInColour(r, red));
    }

    [Fact]
    public void SuppressBorder_paints_no_edge_border()
    {
        // With the border suppressed (banner host), the card paints no edge stroke at all — the host's
        // DWM window border is the real panel edge.
        var card = new NotificationCard
        {
            Variant = SemanticVariant.Destructive,
            VariantBorder = true,
            SuppressBorder = true,
            Message = "hi",
        };
        var ctx = RenderCard(card);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect");
    }

    [Fact]
    public void Content_replaces_builtin_body()
    {
        var card = new NotificationCard { Message = "hi" };
        Assert.False(card.HasContentForTest);
        card.Content = new Panel { Height = 40, IsVisualNode = true };
        Assert.True(card.HasContentForTest);
        card.Content = null;
        Assert.False(card.HasContentForTest);
    }

    [Fact]
    public void Height_grows_with_content()
    {
        var small = new NotificationCard
        {
            Content = new Panel { Height = 40, IsVisualNode = true },
        };
        var tall = new NotificationCard
        {
            Content = new Panel { Height = 160, IsVisualNode = true },
        };
        int sh = small.MeasureOverride(new Size(NotificationCard.DefaultWidth, 1000)).Height;
        int th = tall.MeasureOverride(new Size(NotificationCard.DefaultWidth, 1000)).Height;
        Assert.True(th > sh);
    }

    [Fact]
    public void Empty_card_uses_min_height()
    {
        var card = new NotificationCard
        {
            Content = new Panel { Height = 10, IsVisualNode = true },
        };
        int h = card.MeasureOverride(new Size(NotificationCard.DefaultWidth, 1000)).Height;
        Assert.True(h >= 56); // clamped to the minimum
    }

    [Fact]
    public void CloseRequested_fires_on_close()
    {
        var card = new NotificationCard();
        bool fired = false;
        card.CloseRequested += () => fired = true;
        card.ClickCloseForTest();
        Assert.True(fired);
    }

    [Fact]
    public void Card_box_radius_tracks_theme_radius()
    {
        // Notifications are transient — each Show builds a fresh card, so a card created under a given
        // radius setting picks it up (the card's corner is the theme RadiusLg, resolved at render time).
        var initial = ThemeManager.RadiusAxis;
        try
        {
            ThemeManager.SetRadius(Radius.Rounded);
            Assert.Equal(ThemeManager.Current.RadiusLg, (int)new NotificationCard().CurrentBoxStyle.Radius.TopLeft);

            ThemeManager.SetRadius(Radius.Sharp);
            Assert.Equal(0, (int)new NotificationCard().CurrentBoxStyle.Radius.TopLeft); // square corners

            ThemeManager.SetRadius(Radius.Pill);
            Assert.Equal(ThemeManager.Current.RadiusLg, (int)new NotificationCard().CurrentBoxStyle.Radius.TopLeft);
        }
        finally
        {
            ThemeManager.SetRadius(initial);
        }
    }
}

[Collection("ThemeManager")]
public class ToastTests
{
    public ToastTests() => ThemeManager.Initialize();

    [Fact]
    public void Show_with_no_owner_window_is_a_noop()
    {
        int before = Toast.ActiveCountForTest;
        var toast = Toast.Show((Darkraise.Win32UI.Controls.Window?)null, "no window");
        Assert.Null(toast);
        Assert.Equal(before, Toast.ActiveCountForTest);
    }

    [Fact]
    public void Show_from_unparented_control_is_a_noop()
    {
        // A control not attached to a window has no OwnerWindow → window-scoped toast can't show.
        var orphan = new Button();
        int before = Toast.ActiveCountForTest;
        Assert.Null(Toast.Show(orphan, "x"));
        Assert.Equal(before, Toast.ActiveCountForTest);
    }
}

[Collection("ThemeManager")]
public class NotificationBannerTests
{
    public NotificationBannerTests() => ThemeManager.Initialize();

    // The banner popup's outer corner is a DWM window corner (DWM offers only 3 discrete corner
    // preferences), so the effective theme radius is mapped onto the closest one — square at Sharp.
    [Theory]
    [InlineData(0, NativeConstants.DWMWCP_DONOTROUND)] // Sharp
    [InlineData(5, NativeConstants.DWMWCP_ROUNDSMALL)] // Subtle (RadiusLg = 5)
    [InlineData(6, NativeConstants.DWMWCP_ROUNDSMALL)]
    [InlineData(10, NativeConstants.DWMWCP_ROUND)] // Rounded (RadiusLg = 10)
    [InlineData(14, NativeConstants.DWMWCP_ROUND)] // Pill (RadiusLg = 14)
    public void CornerPref_TracksThemeRadius(int radiusLg, int expectedPref)
    {
        Assert.Equal(expectedPref, NotificationBanner.CornerPrefForRadius(radiusLg));
    }

    // The banner's real border is the OS-drawn window frame (DWMWA_BORDER_COLOR): neutral by default,
    // the variant accent when VariantBorder is set — matching the in-tree Toast's box-model border.
    [Fact]
    public void BorderColor_is_neutral_when_variant_border_off()
    {
        var tokens = ThemeManager.Current;
        Assert.Equal(tokens.Border, NotificationBanner.ResolveBorderColor(SemanticVariant.Destructive, false, tokens));
    }

    [Fact]
    public void BorderColor_is_variant_accent_when_variant_border_on()
    {
        var tokens = ThemeManager.Current;
        Assert.Equal(tokens.Destructive.Base, NotificationBanner.ResolveBorderColor(SemanticVariant.Destructive, true, tokens));
    }
}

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
    public void VariantBorder_on_suppresses_the_box_model_border()
    {
        // The variant border is drawn in OnPaintContent (banner-safe); the box-model edge border is
        // suppressed so the two cannot stack into a doubled / mis-angled corner.
        var card = new NotificationCard { Variant = SemanticVariant.Destructive, VariantBorder = true };
        Assert.Null(card.CurrentBoxStyle.BorderColor);
    }

    // The box-model border sits on the card's outer edge, which the screen-popup banner clips; the
    // card must ALSO stroke a variant border one pixel inside the edge so it stays visible in the
    // popup. These two tests assert that inset stroke is present when on and absent when off.
    private static RecordingDrawingContext RenderCard(NotificationCard card)
    {
        card.Width = 360;
        card.Height = card.MeasureOverride(new Size(360, 1000)).Height;
        card.IsVisualNode = true;
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(card, ctx, card.Width, card.Height);
        return ctx;
    }

    [Fact]
    public void VariantBorder_on_strokes_one_banner_safe_border()
    {
        var card = new NotificationCard
        {
            Variant = SemanticVariant.Destructive,
            VariantBorder = true,
            Message = "hi",
        };
        var red = ThemeManager.Current.Destructive.Base;
        var ctx = RenderCard(card);

        bool IsRedBorder(RecordingDrawingContext.RecordedRect r) =>
            r.Op == "DrawRoundedRect" && r.Color.R == red.R && r.Color.G == red.G && r.Color.B == red.B;

        // Exactly one variant border stroke, fully inside the bounds so the banner popup never clips it…
        Assert.Contains(ctx.Rects, r => IsRedBorder(r) && r.X >= 0.4f && r.X + r.W <= card.Width - 0.4f);
        // …and NONE on the outer edge (x ~ 0) that would double the corner — the box border is suppressed.
        Assert.DoesNotContain(ctx.Rects, r => IsRedBorder(r) && r.X < 0.4f);
    }

    [Fact]
    public void VariantBorder_off_strokes_no_variant_coloured_border()
    {
        var card = new NotificationCard { Variant = SemanticVariant.Destructive, Message = "hi" };
        var red = ThemeManager.Current.Destructive.Base;
        var ctx = RenderCard(card);

        // The stripe/icon are variant-coloured fills/paths, but no rounded BORDER stroke is.
        Assert.DoesNotContain(
            ctx.Rects,
            r => r.Op == "DrawRoundedRect" && r.Color.R == red.R && r.Color.G == red.G && r.Color.B == red.B
        );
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

public class NotificationBannerTests
{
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
}

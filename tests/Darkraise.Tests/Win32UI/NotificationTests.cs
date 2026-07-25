namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

public class NotificationDefaultPositionTests
{
    [Fact]
    public void Toast_default_position_is_bottom_right() => Assert.Equal(NotificationPosition.BottomRight, Toast.DefaultPosition);

    [Fact]
    public void Banner_default_position_is_bottom_right() =>
        Assert.Equal(NotificationPosition.BottomRight, NotificationBanner.DefaultPosition);

    [Fact]
    public void Toast_default_position_is_settable()
    {
        var initial = Toast.DefaultPosition;
        try
        {
            Toast.DefaultPosition = NotificationPosition.BottomLeft;
            Assert.Equal(NotificationPosition.BottomLeft, Toast.DefaultPosition);
        }
        finally
        {
            Toast.DefaultPosition = initial;
        }
    }

    [Fact]
    public void Banner_default_position_is_settable()
    {
        var initial = NotificationBanner.DefaultPosition;
        try
        {
            NotificationBanner.DefaultPosition = NotificationPosition.BottomRight;
            Assert.Equal(NotificationPosition.BottomRight, NotificationBanner.DefaultPosition);
        }
        finally
        {
            NotificationBanner.DefaultPosition = initial;
        }
    }
}

public class NotificationLayoutTests
{
    // 1000x800 area, 360x64 card, 12px margin, 12px first-stack offset.
    [Theory]
    [InlineData(NotificationPosition.TopLeft, 12, 12)]
    [InlineData(NotificationPosition.TopRight, 1000 - 360 - 12, 12)]
    [InlineData(NotificationPosition.BottomLeft, 12, 800 - 12 - 64)]
    [InlineData(NotificationPosition.BottomRight, 1000 - 360 - 12, 800 - 12 - 64)]
    public void Place_anchors_to_each_corner(NotificationPosition pos, int expectedX, int expectedY)
    {
        var (x, y) = NotificationLayout.Place(pos, 1000, 800, 360, 64, 12, 12);
        Assert.Equal(expectedX, x);
        Assert.Equal(expectedY, y);
    }

    [Fact]
    public void Stack_grows_downward_for_top_corners_and_upward_for_bottom_corners()
    {
        var t1 = NotificationLayout.Place(NotificationPosition.TopRight, 1000, 800, 360, 64, 12, 12);
        var t2 = NotificationLayout.Place(NotificationPosition.TopRight, 1000, 800, 360, 64, 12, 12 + 64 + 8);
        Assert.True(t2.Y > t1.Y); // second toast sits below the first

        var b1 = NotificationLayout.Place(NotificationPosition.BottomRight, 1000, 800, 360, 64, 12, 12);
        var b2 = NotificationLayout.Place(NotificationPosition.BottomRight, 1000, 800, 360, 64, 12, 12 + 64 + 8);
        Assert.True(b2.Y < b1.Y); // second toast sits above the first
    }

    [Theory]
    [InlineData(NotificationPosition.TopLeft, true)]
    [InlineData(NotificationPosition.BottomLeft, true)]
    [InlineData(NotificationPosition.TopRight, false)]
    [InlineData(NotificationPosition.BottomRight, false)]
    public void IsLeft_identifies_left_corners(NotificationPosition pos, bool expected) =>
        Assert.Equal(expected, NotificationLayout.IsLeft(pos));

    [Theory]
    [InlineData(NotificationPosition.BottomLeft, true)]
    [InlineData(NotificationPosition.BottomRight, true)]
    [InlineData(NotificationPosition.TopLeft, false)]
    [InlineData(NotificationPosition.TopRight, false)]
    public void IsBottom_identifies_bottom_corners(NotificationPosition pos, bool expected) =>
        Assert.Equal(expected, NotificationLayout.IsBottom(pos));
}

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
    public void No_accent_stripe_is_painted_or_clipped()
    {
        // SF-1: the left accent stripe (formerly clipped to the card's rounded corners here) is retired —
        // the 18px variant icon plus the opt-in VariantBorder now carry the semantic alone. Regression
        // guard: no FillRoundedRectSides op (the stripe's exact shape) and no rounded clip at all (the
        // card has no child here, so the renderer's own children-clip never runs — any rounded clip left
        // over would have to be the stripe's, which no longer exists).
        var initial = ThemeManager.RadiusAxis;
        try
        {
            ThemeManager.SetRadius(Radius.Rounded); // a non-trivial corner radius
            var card = new NotificationCard
            {
                Variant = SemanticVariant.Destructive,
                VariantBorder = true,
                Message = "hi",
            };
            var ctx = RenderCard(card);
            Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRectSides");
            Assert.Empty(ctx.RoundedClips);
        }
        finally
        {
            ThemeManager.SetRadius(initial);
        }
    }

    [Fact]
    public void ContentLeft_IsIconInset_PlusIconSize_PlusGap_NoStripeOffset()
    {
        // SF-1: ContentLeft used to be "stripe + icon + gap" (44). With the stripe gone it recomputes as
        // icon inset (SpacingLg) + icon (18px, spec'd) + gap (SpacingMd) — both the icon's own x and the
        // title/message text column start move together. The card still reserves 1px of border-box inset
        // (BorderWidth stays 1f even with SuppressBorder — only BorderColor goes null), so the expected X
        // reads that inset from CurrentBoxStyle instead of assuming it away.
        var tokens = ThemeManager.Current;
        var card = new NotificationCard { SuppressBorder = true, Message = "hi" };
        var ctx = RenderCard(card);
        float borderInset = MathF.Ceiling(card.CurrentBoxStyle.EffectiveBorderThickness.Left);
        float expected = borderInset + tokens.SpacingLg + 18 + tokens.SpacingMd; // 18px = the spec'd card icon size
        var message = ctx.Texts.Single(t => t.Text == "hi");
        Assert.Equal(expected, message.X);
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
    public void CloseButton_Hover_PaintsSubtleHoverFillAtRadiusSm()
    {
        // Hover over the close button wherever the shared HeaderGeometry now places it. An empty card is
        // message-only, so the close centres on the card's vertical midline (not the old top-inset y=20).
        var card = new NotificationCard();
        card.Width = 360;
        card.Height = card.MeasureOverride(new Size(360, 1000)).Height;
        var close = card.CloseRectForTest();
        card.OnMouseMove(close.X + close.Width / 2, close.Y + close.Height / 2);
        var ctx = RenderCard(card);

        var tokens = ThemeManager.Current;
        var chip = ctx.Rects.Single(r => r.Op == "FillRoundedRect" && r.Color == tokens.SubtleHoverFill);
        Assert.Equal(tokens.RadiusSm, chip.Radius);
    }

    // The X glyph is two crossed DrawLines; both are recorded with the same bounding box centred on the
    // close button, so either line's centre is the painted glyph centre.
    private static (float X, float Y) CloseGlyphCenter(RecordingDrawingContext ctx)
    {
        var lines = ctx.Rects.Where(r => r.Op == "DrawLine").ToList();
        Assert.Equal(2, lines.Count);
        var l = lines[0];
        return (l.X + l.W / 2f, l.Y + l.H / 2f);
    }

    [Fact]
    public void Header_title_mode_centres_icon_and_close_on_the_title_first_line()
    {
        var card = new NotificationCard
        {
            Variant = SemanticVariant.Info,
            Title = "Upload complete",
            Message = "3 files were uploaded to the shared folder.",
        };
        RenderCard(card);

        var area = card.ContentAreaForTest();
        var tokens = ThemeManager.Current;
        float titleLine = ThemeRenderer
            .Instance.MeasureText("Upload complete", tokens.FontSizeMd, tokens.FontWeightBold, 10000f, wordWrap: false)
            .Height;
        float expected = area.Y + 14 + titleLine / 2f; // PadV = 14, centred on the title's first line

        Assert.Equal(expected, card.IconCenterYForTest(), 3);
        Assert.True(
            Math.Abs(expected - card.CloseCenterYForTest()) <= 0.5f,
            $"close centre {card.CloseCenterYForTest()} vs {expected}"
        );
        Assert.True(
            Math.Abs(card.IconCenterYForTest() - card.CloseCenterYForTest()) <= 0.5f,
            "icon and close must share the row"
        );
    }

    [Fact]
    public void Header_message_only_centres_icon_and_close_on_the_message_line()
    {
        // A short single-line message clamps to the min height, so the header centres on the card midline.
        var card = new NotificationCard { Variant = SemanticVariant.Success, Message = "Saved." };
        RenderCard(card);

        var area = card.ContentAreaForTest();
        float expected = area.Y + area.Height / 2f;

        Assert.Equal(expected, card.IconCenterYForTest(), 3);
        Assert.True(
            Math.Abs(expected - card.CloseCenterYForTest()) <= 0.5f,
            $"close centre {card.CloseCenterYForTest()} vs {expected}"
        );
    }

    [Fact]
    public void Header_rich_content_top_aligns_icon_and_close_at_pad()
    {
        var card = new NotificationCard
        {
            Variant = SemanticVariant.Accent,
            Content = new Panel { Height = 80, IsVisualNode = true },
        };
        RenderCard(card);

        var area = card.ContentAreaForTest();
        float expectedTop = area.Y + 14; // PadV

        Assert.Equal(expectedTop, card.IconTopForTest(), 3);
        Assert.Equal(expectedTop, (float)card.CloseRectForTest().Y, 3);
    }

    [Theory]
    [InlineData("title")]
    [InlineData("message")]
    [InlineData("rich")]
    public void Close_button_paint_equals_hit_in_every_header_mode(string mode)
    {
        var card = new NotificationCard { Variant = SemanticVariant.Info };
        switch (mode)
        {
            case "title":
                card.Title = "Heads up";
                card.Message = "This body is long enough that it may wrap onto a second line in the card.";
                break;
            case "message":
                card.Message = "A short status message.";
                break;
            case "rich":
                card.Content = new Panel { Height = 60, IsVisualNode = true };
                break;
        }
        var ctx = RenderCard(card);

        var hit = card.CloseRectForTest();
        var (gx, gy) = CloseGlyphCenter(ctx);
        Assert.Equal(hit.X + hit.Width / 2f, gx, 3);
        Assert.Equal(hit.Y + hit.Height / 2f, gy, 3);
    }

    [Fact]
    public void Card_honours_universal_border_overrides()
    {
        // The card (the in-tree Toast's surface) is box-model, so the universal border knobs flow through
        // to its real border via the central renderer — colour, uniform thickness, and corner radius.
        var custom = ThemeManager.Current.Success.Base;
        var style = new NotificationCard
        {
            BorderColor = custom,
            BorderThickness = new BorderThickness(2),
            CornerRadius = 4,
        }.CurrentBoxStyle;
        Assert.Equal(custom, style.BorderColor!.Value);
        Assert.Equal(2f, style.EffectiveBorderThickness.Uniform);
        Assert.Equal(4, (int)style.Radius.TopLeft);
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

/// <summary>
/// The Sonner-style collapsed toast deck (opt-in via <see cref="Toast.StackBehavior"/>). Geometry is
/// asserted against the deck's two target sets — collapsed (corner overlap, 14px peek per depth,
/// 0.95^depth scale, faded past depth 3) and expanded (the classic run, newest at the corner) — plus
/// dwell suspension while hovered, per-(window, corner) keying, and front-only close while collapsed.
/// The tween FEEL (easing over real frames) is not headlessly assertable and is covered by the demo's
/// manual pass; these tests pin the settled states and the state machine around them.
/// </summary>
[Collection("ThemeManager")]
public class ToastStackTests
{
    public ToastStackTests() => ThemeManager.Initialize();

    private static Window WireWindow()
    {
        var window = new Window { Width = 800, Height = 600 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        window.SimulateHandleCreatedForTest();
        return window;
    }

    private static void WithStackMode(Action body)
    {
        var previous = Toast.StackBehavior;
        Toast.StackBehavior = ToastStackBehavior.Stack;
        try
        {
            body();
        }
        finally
        {
            Toast.StackBehavior = previous;
        }
    }

    private static void Settle(Window window)
    {
        foreach (var toast in window.Children.OfType<Toast>().ToArray())
            ((IFrameTickable)toast).OnFrameTick(10_000f);
        var stack = window.Children.OfType<Toast>().Select(t => t.Stack).FirstOrDefault(s => s is not null);
        if (stack is not null)
        {
            for (int i = 0; i < 3; i++)
                ((IFrameTickable)stack).OnFrameTick(10_000f);
        }
    }

    private static void Cleanup(Window window)
    {
        foreach (var toast in window.Children.OfType<Toast>().ToArray())
            window.Remove(toast);
    }

    [Fact]
    public void StackBehavior_defaults_to_Expand() => Assert.Equal(ToastStackBehavior.Expand, Toast.StackBehavior);

    [Fact]
    public void Expand_mode_keeps_the_classic_run_and_no_deck()
    {
        var window = WireWindow();
        try
        {
            var t1 = Toast.Show(window, "one", duration: TimeSpan.Zero)!;
            var t2 = Toast.Show(window, "two", duration: TimeSpan.Zero)!;

            Assert.Null(t1.Stack);
            Assert.Null(t2.Stack);
            Assert.False(t1.Card.IsHitTestTransparent);
            // Today's semantics: oldest sits at the corner inset, each later toast one slot further out.
            Assert.Equal(12, t1.StackOffsetForTest);
            Assert.Equal(12 + t1.MeasureCardHeight() + ThemeManager.Current.SpacingSm, t2.StackOffsetForTest);
        }
        finally
        {
            Cleanup(window);
        }
    }

    [Fact]
    public void Collapsed_deck_overlaps_layout_and_targets_peek_scale_fade() =>
        WithStackMode(() =>
        {
            var window = WireWindow();
            try
            {
                var t1 = Toast.Show(window, "one", duration: TimeSpan.Zero)!;
                var t2 = Toast.Show(window, "two", duration: TimeSpan.Zero)!;
                var t3 = Toast.Show(window, "three", duration: TimeSpan.Zero)!;
                Assert.NotNull(t3.Stack);
                Assert.Same(t1.Stack, t3.Stack);
                Settle(window);

                // Layout (hit rectangles): every member overlaps exactly at the corner inset.
                Assert.Equal(12, t1.StackOffsetForTest);
                Assert.Equal(12, t2.StackOffsetForTest);
                Assert.Equal(12, t3.StackOffsetForTest);

                // Visual targets: newest in front at the corner; deeper cards peek 14px per depth at
                // 0.95^depth scale, all fully opaque within the first three depths.
                Assert.Equal(12f, t3.StackVisualForTest.Offset, 3);
                Assert.Equal(1f, t3.StackVisualForTest.Scale, 3);
                Assert.Equal(26f, t2.StackVisualForTest.Offset, 3);
                Assert.Equal(0.95f, t2.StackVisualForTest.Scale, 3);
                Assert.Equal(40f, t1.StackVisualForTest.Offset, 3);
                Assert.Equal(0.9025f, t1.StackVisualForTest.Scale, 3);
                Assert.Equal(1f, t1.StackVisualForTest.Opacity, 3);

                // A fourth toast pushes the oldest past depth 3 — fully faded out.
                Toast.Show(window, "four", duration: TimeSpan.Zero);
                Settle(window);
                Assert.Equal(0f, t1.StackVisualForTest.Opacity, 3);
            }
            finally
            {
                Cleanup(window);
            }
        });

    [Fact]
    public void Hover_expands_to_the_run_and_unhover_collapses_after_grace() =>
        WithStackMode(() =>
        {
            var window = WireWindow();
            try
            {
                var t1 = Toast.Show(window, "one", duration: TimeSpan.Zero)!;
                var t2 = Toast.Show(window, "two", duration: TimeSpan.Zero)!;
                var t3 = Toast.Show(window, "three", duration: TimeSpan.Zero)!;
                Settle(window);
                int gap = ThemeManager.Current.SpacingSm;

                t3.Card.OnMouseEnter();
                Assert.True(t3.Stack!.HoveredForTest);

                // Layout snaps to the expanded run immediately (hit rects lead the tween): newest at
                // the corner, older cards continuing outward.
                int off3 = 12;
                int off2 = off3 + t3.MeasureCardHeight() + gap;
                int off1 = off2 + t2.MeasureCardHeight() + gap;
                Assert.Equal(off3, t3.StackOffsetForTest);
                Assert.Equal(off2, t2.StackOffsetForTest);
                Assert.Equal(off1, t1.StackOffsetForTest);

                Settle(window);
                Assert.Equal(off1, t1.StackVisualForTest.Offset, 3);
                Assert.Equal(1f, t1.StackVisualForTest.Scale, 3);
                Assert.Equal(1f, t1.StackVisualForTest.Opacity, 3);

                // Leaving arms a grace window — the deck stays expanded until it lapses...
                t3.Card.OnMouseLeave();
                Assert.True(t3.Stack!.HoveredForTest);

                // ...then collapses (no live pointer over any member in this headless window).
                ((IFrameTickable)t3.Stack!).OnFrameTick(400f);
                Assert.False(t3.Stack!.HoveredForTest);
                Assert.Equal(12, t1.StackOffsetForTest);
                Settle(window);
                Assert.Equal(40f, t1.StackVisualForTest.Offset, 3);
                Assert.Equal(0.9025f, t1.StackVisualForTest.Scale, 3);
            }
            finally
            {
                Cleanup(window);
            }
        });

    [Fact]
    public void Hovering_the_deck_suspends_auto_dismiss_and_unhover_resumes_it() =>
        WithStackMode(() =>
        {
            var window = WireWindow();
            try
            {
                int before = Toast.ActiveCountForTest;
                var toast = Toast.Show(window, "closing soon", duration: TimeSpan.FromSeconds(5))!;
                ((IFrameTickable)toast).OnFrameTick(300f); // settles the enter tween; 300ms of dwell elapses

                toast.Card.OnMouseEnter();
                Assert.True(toast.Stack!.TimersPaused);

                // A full minute under the pointer must not advance the dwell clock at all.
                ((IFrameTickable)toast).OnFrameTick(60_000f);
                Assert.False(toast.LeavingForTest);
                Assert.Equal(before + 1, Toast.ActiveCountForTest);

                toast.Card.OnMouseLeave();
                ((IFrameTickable)toast.Stack!).OnFrameTick(400f); // grace lapses → timers resume
                Assert.False(toast.Stack!.TimersPaused);

                // The clock resumes from where it froze (300ms in): the remaining dwell now runs out.
                ((IFrameTickable)toast).OnFrameTick(60_000f);
                Assert.True(toast.LeavingForTest);
                ((IFrameTickable)toast).OnFrameTick(10_000f); // leave tween completes → dismissed
                Assert.Equal(before, Toast.ActiveCountForTest);
                Assert.DoesNotContain(toast, window.Children);
                Assert.Equal(0, ToastStack.RegistryCountForTest);
            }
            finally
            {
                Cleanup(window);
            }
        });

    [Fact]
    public void Only_the_front_cards_close_button_is_hittable_while_collapsed() =>
        WithStackMode(() =>
        {
            var window = WireWindow();
            try
            {
                // The older card is deliberately TALLER (title + wrapping body): while collapsed its
                // layout rectangle pokes out above the front card, and that exposed strip must be inert.
                var t1 = Toast.Show(
                    window,
                    "Heads up",
                    "This body is long enough that it wraps onto several lines inside the card, making this older card taller.",
                    duration: TimeSpan.Zero
                )!;
                var t2 = Toast.Show(window, "Saved.", duration: TimeSpan.Zero)!;
                foreach (var toast in window.Children.OfType<Toast>())
                    toast.ArrangeOverride(new Rectangle(0, 0, 800, 600));
                Settle(window);
                Assert.True(t1.MeasureCardHeight() > t2.MeasureCardHeight());

                // The front (newest) card's close X hits the front card.
                var frontClose = t2.Card.CloseRectForTest();
                var hit = HitTestEngine.HitTest(
                    window,
                    t2.Card.X + frontClose.X + frontClose.Width / 2,
                    t2.Card.Y + frontClose.Y + frontClose.Height / 2
                );
                Assert.Same(t2.Card, hit);

                // The behind card is hit-transparent: its own close X resolves to the front card (the
                // rectangles overlap at the corner), never to the behind card.
                Assert.True(t1.Card.IsHitTestTransparent);
                var behindClose = t1.Card.CloseRectForTest();
                var behindHit = HitTestEngine.HitTest(
                    window,
                    t1.Card.X + behindClose.X + behindClose.Width / 2,
                    t1.Card.Y + behindClose.Y + behindClose.Height / 2
                );
                Assert.NotSame(t1.Card, behindHit);

                // The taller card's exposed strip above the front card is inert too.
                var stripHit = HitTestEngine.HitTest(window, t1.Card.X + 30, t1.Card.Y + 2);
                Assert.NotSame(t1.Card, stripHit);

                // Expanded, every card is individually closable again.
                t2.Card.OnMouseEnter();
                Settle(window);
                Assert.False(t1.Card.IsHitTestTransparent);
                var expandedClose = t1.Card.CloseRectForTest();
                var expandedHit = HitTestEngine.HitTest(
                    window,
                    t1.Card.X + expandedClose.X + expandedClose.Width / 2,
                    t1.Card.Y + expandedClose.Y + expandedClose.Height / 2
                );
                Assert.Same(t1.Card, expandedHit);
            }
            finally
            {
                Cleanup(window);
            }
        });

    [Fact]
    public void Decks_are_keyed_per_window_and_per_corner() =>
        WithStackMode(() =>
        {
            var windowA = WireWindow();
            var windowB = WireWindow();
            try
            {
                var a = Toast.Show(windowA, "a", duration: TimeSpan.Zero)!;
                var b = Toast.Show(windowB, "b", duration: TimeSpan.Zero)!;
                var c = Toast.Show(windowA, "c", duration: TimeSpan.Zero, position: NotificationPosition.TopLeft)!;

                Assert.NotNull(a.Stack);
                Assert.NotSame(a.Stack, b.Stack); // different owner windows never cross-stack
                Assert.NotSame(a.Stack, c.Stack); // different corners of one window never cross-stack
                Assert.Equal(3, ToastStack.RegistryCountForTest);

                Cleanup(windowA);
                Cleanup(windowB);
                Assert.Equal(0, ToastStack.RegistryCountForTest); // empty decks unregister themselves
            }
            finally
            {
                Cleanup(windowA);
                Cleanup(windowB);
            }
        });

    [Fact]
    public void Collapsed_deck_paints_behind_card_scaled_about_the_anchored_edge() =>
        WithStackMode(() =>
        {
            var window = WireWindow();
            try
            {
                Toast.Show(window, "behind", duration: TimeSpan.Zero);
                Toast.Show(window, "front", duration: TimeSpan.Zero);
                foreach (var toast in window.Children.OfType<Toast>())
                    toast.ArrangeOverride(new Rectangle(0, 0, 800, 600));
                Settle(window);

                var ctx = new RecordingDrawingContext();
                VisualTreeRenderer.Render(window, ctx, 800, 600);

                var surface = ThemeManager.Current.SurfaceRaised;
                var cards = ctx
                    .Rects.Where(r => r.Op == "FillRoundedRect" && r.Color == surface)
                    .OrderByDescending(r => r.W)
                    .ToList();
                Assert.Equal(2, cards.Count);
                var front = cards[0];
                var behind = cards[1];

                // 0.95 depth scale, applied about the card's anchored-edge centre: the behind card is
                // 5% narrower, stays centre-aligned, and its bottom edge rides 14px above the front's.
                Assert.Equal(0.95f, behind.W / front.W, 2);
                Assert.Equal(front.X + front.W / 2f, behind.X + behind.W / 2f, 1);
                Assert.Equal(front.Y + front.H - 14f, behind.Y + behind.H, 0);
            }
            finally
            {
                Cleanup(window);
            }
        });
}

[Collection("ThemeManager")]
public class PersistentNotificationForcedCloseTests
{
    public PersistentNotificationForcedCloseTests() => ThemeManager.Initialize();

    [Fact]
    public void Toast_persistent_with_no_close_forces_close_button_on()
    {
        var window = new Window { Width = 800, Height = 600 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        window.SimulateHandleCreatedForTest();
        // Toast.ShowCore has a guard: if (toast._duration <= TimeSpan.Zero) toast._card.ShowClose = true;
        // This forces the close button on for persistent notifications (duration <= 0) regardless of the
        // caller's showClose argument, preventing an un-dismissable stuck toast.
        var toast = Toast.Show(window, "Persistent message", showClose: false, duration: TimeSpan.Zero)!;
        try
        {
            Assert.True(toast.Card.ShowClose, "Close button must be forced on for persistent toast");
        }
        finally
        {
            window.Remove(toast);
        }
    }

    [Fact]
    public void NotificationBanner_persistent_with_no_close_forces_close_button_on()
    {
        // NotificationBanner.ShowCore calls banner._card.ApplyPersistenceGuard(duration) to force the
        // close button on for persistent notifications (duration <= 0) regardless of the caller's
        // showClose argument. Test via NewForTest() to avoid the prohibited real HWND creation;
        // then call the real ApplyPersistenceGuard helper.
        var banner = NotificationBanner.NewForTest();
        banner.Duration = TimeSpan.Zero; // persistent (non-positive duration)
        banner.Card.ShowClose = false; // caller passed showClose: false
        // Call the real production guard (not a test replica):
        banner.Card.ApplyPersistenceGuard(banner.Duration);
        Assert.True(banner.Card.ShowClose, "Close button must be forced on for persistent banner");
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
    [InlineData(8, NativeConstants.DWMWCP_ROUND)] // Rounded (RadiusLg = 8)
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

    [Fact]
    public void BorderColor_honours_a_universal_override_over_the_variant()
    {
        var tokens = ThemeManager.Current;
        var custom = tokens.Success.Base;
        // A universal BorderColor override on the card wins over the variant accent for the DWM frame.
        var card = new NotificationCard
        {
            Variant = SemanticVariant.Destructive,
            VariantBorder = true,
            BorderColor = custom,
        };
        Assert.Equal(custom, NotificationBanner.ResolveBorderColor(card, tokens));
    }

    [Fact]
    public void BorderColor_falls_back_to_variant_then_neutral()
    {
        var tokens = ThemeManager.Current;
        Assert.Equal(
            tokens.Destructive.Base,
            NotificationBanner.ResolveBorderColor(
                new NotificationCard { Variant = SemanticVariant.Destructive, VariantBorder = true },
                tokens
            )
        );
        Assert.Equal(
            tokens.Border,
            NotificationBanner.ResolveBorderColor(new NotificationCard { Variant = SemanticVariant.Destructive }, tokens)
        );
    }

    [Fact]
    public void Corner_pref_honours_a_universal_radius_override()
    {
        var tokens = ThemeManager.Current;
        Assert.Equal(
            NativeConstants.DWMWCP_DONOTROUND,
            NotificationBanner.CornerPrefForCard(new NotificationCard { CornerRadius = 0 }, tokens)
        );
        Assert.Equal(
            NativeConstants.DWMWCP_ROUND,
            NotificationBanner.CornerPrefForCard(new NotificationCard { CornerRadius = 12 }, tokens)
        );
        // No override → the theme RadiusLg.
        Assert.Equal(
            NotificationBanner.CornerPrefForRadius(tokens.RadiusLg),
            NotificationBanner.CornerPrefForCard(new NotificationCard(), tokens)
        );
    }
}

namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// <see cref="Banner.BannerArrangement.Spread"/>: the icon and the message at the left edge, the action at the right one.
/// Centered, the default, is covered by <see cref="BannerTests"/>.
/// </summary>
[Collection("ThemeManager")]
public class BannerSpreadTests
{
    private const string LongMessage =
        "Merging branch 'feature/import-pipeline' into 'main': resolve the conflicts, then continue.";
    private const int ActionWidth = 240;
    private const int Height = 40;
    private const int CloseLeftInset = 26 + 8; // Banner.CloseHit and the close button's right inset
    private const int IconGlyph = 16; // Banner.IconGlyph
    private static int LeftEdge => ThemeManager.Current.SpacingLg + 1; // Padding.Left and the rounded border
    private static int Gap => ThemeManager.Current.SpacingMd; // Banner.ActionGap
    private static int IconLead => IconGlyph + ThemeManager.Current.SpacingSm; // Banner.GroupLeadWidth

    public BannerSpreadTests() => ThemeManager.Initialize();

    [Fact]
    public void Arrangement_DefaultsToCentered()
    {
        Assert.Equal(Banner.BannerArrangement.Centered, new Banner().Arrangement);
    }

    [Theory]
    [InlineData(1200, false)]
    [InlineData(860, false)]
    [InlineData(420, true)]
    public void Spread_PutsTheMessageLeft_AndTheActionAtTheRightEdge(int width, bool trims)
    {
        var banner = Spread(LongMessage);
        var text = MessageText(banner, width);

        Assert.Equal(LeftEdge + IconLead, text.X);
        AssertActionEndsAt(width - LeftEdge, banner.Action!);
        Assert.Equal(ActionWidth, banner.Action!.Width);
        Assert.Equal((Height - banner.Action.Height) / 2, banner.Action.Y);
        Assert.Equal(trims, text.Trim);
        if (trims)
            Assert.Equal(banner.Action.X - Gap, text.X + text.W);
        else
            Assert.True(
                text.X + text.W <= banner.Action.X - Gap,
                $"message ends at {text.X + text.W}, action at {banner.Action.X}"
            );
    }

    [Fact]
    public void Spread_PaintsTheIconAtTheLeftEdge()
    {
        var icon = Render(Spread("Update ready"), 600).Rects.Single(r => r.Op == "StrokePath");

        Assert.InRange(icon.X, LeftEdge, LeftEdge + IconGlyph - icon.W);
    }

    [Fact]
    public void Spread_WithoutAnAction_GivesTheMessageTheWholeRow()
    {
        var banner = Spread(LongMessage);
        banner.Action = null;

        Assert.False(MessageText(banner, 860).Trim);
        var narrow = MessageText(banner, 300);
        Assert.True(narrow.Trim);
        Assert.Equal(300 - LeftEdge, narrow.X + narrow.W);
    }

    [Theory]
    [InlineData(1200)]
    [InlineData(420)]
    public void Spread_Dismissible_EndsTheActionLeftOfTheCloseButton(int width)
    {
        var banner = Spread(LongMessage);
        banner.Dismissible = true;
        var text = MessageText(banner, width);

        AssertActionEndsAt(width - CloseLeftInset - Gap, banner.Action!);
        Assert.Equal(ActionWidth, banner.Action!.Width);
        Assert.True(text.X + text.W <= banner.Action.X - Gap);
    }

    [Fact]
    public void Spread_TheActionKeepsMoreThanHalfTheWidth_UnlikeCentered()
    {
        var banner = Spread("Update ready");
        Render(banner, 400);
        Assert.Equal(ActionWidth, banner.Action!.Width);

        banner.Arrangement = Banner.BannerArrangement.Centered;
        Render(banner, 400);
        Assert.Equal(200, banner.Action.Width);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Spread_AnActionWithNoRoomForTheMessage_FillsTheSpaceBetweenTheEdges_AndNothingElsePaints(bool dismissible)
    {
        var banner = Spread(LongMessage, actionWidth: 1000);
        banner.Dismissible = dismissible;
        var ctx = Render(banner, 400);

        Assert.Equal(LeftEdge, banner.Action!.X);
        AssertActionEndsAt(dismissible ? 400 - CloseLeftInset - Gap : 400 - LeftEdge, banner.Action);
        Assert.Empty(ctx.Texts);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath");
    }

    [Fact]
    public void Spread_SeveralActionsInAnInline_KeepTheirWidthsAndGap()
    {
        var continueButton = new Button { Text = "Continue", Variant = ButtonVariant.Primary };
        var abort = new Button { Text = "Abort", Variant = ButtonVariant.Outline };
        var actions = new Inline { Gap = StackGap.Md };
        actions.Add(continueButton);
        actions.Add(abort);
        var banner = new Banner
        {
            Text = LongMessage,
            Arrangement = Banner.BannerArrangement.Spread,
            Action = actions,
        };
        Render(banner, 420);

        AssertActionEndsAt(420 - LeftEdge, actions);
        Assert.Equal(continueButton.Width + Gap + abort.Width, actions.Width);
        Assert.Equal(continueButton.X + continueButton.Width + Gap, abort.X);
        Assert.Equal(continueButton.Measure(new Size(420, Height)).Width, continueButton.Width);
    }

    [Fact]
    public void ChangingTheArrangement_RequestsOneHostLayout_AndTheSameValueNone()
    {
        var host = new CountingHost();
        var banner = new Banner { Text = "Update ready" };
        host.Add(banner);
        int baseline = host.Layouts;

        banner.Arrangement = Banner.BannerArrangement.Centered;
        Assert.Equal(baseline, host.Layouts);

        banner.Arrangement = Banner.BannerArrangement.Spread;
        Assert.Equal(baseline + 1, host.Layouts);
    }

    // ── Tooltip of a trimmed message ──

    [Fact]
    public void ATrimmedMessage_OffersItselfWholeInATooltip_ButNotOverTheActionOrTheCloseButton()
    {
        var banner = Spread(LongMessage);
        banner.Dismissible = true;
        WithTooltips(
            banner,
            420,
            () =>
            {
                banner.OnMouseMove(60, 20);
                Assert.Same(banner, banner.MessageTooltipForTest?.Target);
                Assert.Equal(LongMessage, banner.MessageTooltipForTest!.Text);

                banner.OnMouseMove(banner.Action!.X + 5, 20);
                Assert.Null(banner.MessageTooltipForTest.Target);

                banner.OnMouseMove(60, 20);
                Assert.NotNull(banner.MessageTooltipForTest.Target);
                banner.OnMouseMove(420 - CloseLeftInset + 5, 20);
                Assert.Null(banner.MessageTooltipForTest.Target);
            }
        );
    }

    [Fact]
    public void AMessageShownWhole_OrCentered_OffersNoTooltip()
    {
        var banner = Spread(LongMessage);
        WithTooltips(
            banner,
            1200,
            () =>
            {
                banner.OnMouseMove(60, 20);
                Assert.Null(banner.MessageTooltipForTest);

                banner.Arrangement = Banner.BannerArrangement.Centered;
                Render(banner, 420);
                banner.OnMouseMove(60, 20);
                Assert.Null(banner.MessageTooltipForTest);
            }
        );
    }

    [Fact]
    public void AResizeOrANewText_UnderARestingPointer_UpdatesTheTooltipOnTheNextPaint()
    {
        var banner = Spread(LongMessage);
        WithTooltips(
            banner,
            1200,
            () =>
            {
                banner.OnMouseMove(60, 20);
                Render(banner, 420);
                Assert.Equal(LongMessage, banner.MessageTooltipForTest?.Text);
                Assert.Same(banner, banner.MessageTooltipForTest!.Target);

                banner.Text = "Still " + LongMessage;
                Render(banner, 420);
                Assert.Same(banner, banner.MessageTooltipForTest.Target);
                Assert.Equal("Still " + LongMessage, banner.MessageTooltipForTest.Text);

                Render(banner, 1200);
                Assert.Null(banner.MessageTooltipForTest.Target);
            }
        );
    }

    [Fact]
    public void LeavingOrDisablingTheBanner_DetachesTheTooltip()
    {
        var banner = Spread(LongMessage);
        WithTooltips(
            banner,
            420,
            () =>
            {
                banner.OnMouseMove(60, 20);
                Assert.NotNull(banner.MessageTooltipForTest?.Target);
                banner.OnMouseLeave();
                Assert.Null(banner.MessageTooltipForTest!.Target);

                banner.OnMouseMove(60, 20);
                Assert.NotNull(banner.MessageTooltipForTest.Target);
                banner.Enabled = false;
                Assert.Null(banner.MessageTooltipForTest.Target);

                // A disabled control hears no leave, so the place the pointer had is not kept for when it is enabled.
                banner.OnMouseMove(60, 20);
                banner.Enabled = true;
                Render(banner, 420);
                Assert.Null(banner.MessageTooltipForTest.Target);
            }
        );
    }

    [Fact]
    public void Disposing_ReleasesTheTooltip()
    {
        var banner = Spread(LongMessage);
        WithTooltips(
            banner,
            420,
            () =>
            {
                banner.OnMouseMove(60, 20);
                var tooltip = banner.MessageTooltipForTest!;
                banner.Dispose();
                Assert.Null(tooltip.Target);
                Assert.Null(banner.MessageTooltipForTest);
            }
        );
    }

    [Fact]
    public void WithoutAShownWindow_TheTooltipNeverAttaches()
    {
        var banner = Spread(LongMessage);
        Render(banner, 420);

        banner.OnMouseMove(60, 20);

        Assert.Null(banner.MessageTooltipForTest);
    }

    private static Banner Spread(string text, int actionWidth = ActionWidth) =>
        new()
        {
            Text = text,
            Variant = SemanticVariant.Warning,
            Arrangement = Banner.BannerArrangement.Spread,
            Action = new Panel { Width = actionWidth, Height = 24 },
        };

    private static void WithTooltips(Banner banner, int width, System.Action test)
    {
        Tooltip.ResetWarmChainForTest();
        banner.MessageTooltipWithoutWindowForTest = true;
        try
        {
            Render(banner, width); // the banner learns that it trims by painting
            test();
        }
        finally
        {
            Tooltip.ResetWarmChainForTest();
        }
    }

    private static void AssertActionEndsAt(int right, Control action) => Assert.Equal(right, action.X + action.Width);

    private static RecordingDrawingContext.RecordedText MessageText(Banner banner, int width) =>
        Render(banner, width).Texts.Single(t => t.Text == banner.Text);

    private static RecordingDrawingContext Render(Banner banner, int width)
    {
        banner.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(banner);
        banner.ArrangeOverride(new Rectangle(0, 0, width, Height));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(banner, ctx, width, Height);
        return ctx;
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
}

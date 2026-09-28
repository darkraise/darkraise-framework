namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class StatusBarItemTests
{
    public StatusBarItemTests() => ThemeManager.Initialize();

    private static StatusBarItem InBar(StatusBarTone tone, StatusBarItem item)
    {
        var bar = new StatusBar { Tone = tone };
        bar.AddCell(item);
        return item;
    }

    [Fact]
    public void WithoutAnAction_TheItemIsInert()
    {
        var item = InBar(StatusBarTone.Neutral, new StatusBarItem { Text = "UTF-8" });

        Assert.False(item.IsInteractive);
        Assert.False(item.Focusable);
        Assert.Equal(CursorType.Arrow, item.Cursor);
        item.IsHovered = true;
        Assert.Equal(Color.Transparent, item.CurrentBoxStyle.Background);
        Assert.Equal(ThemeManager.Current.ForegroundMuted, item.ForegroundColor());
    }

    [Fact]
    public void WithAnAction_TheItemIsATabStopWithAHandCursor()
    {
        var item = InBar(StatusBarTone.Neutral, new StatusBarItem { Text = "100%", Activated = () => { } });

        Assert.True(item.IsInteractive);
        Assert.True(item.Focusable);
        Assert.Equal(CursorType.Hand, item.Cursor);
    }

    [Fact]
    public void NeutralHoverAndPress_StepAboveTheBarsSurface()
    {
        var t = ThemeManager.Current;
        var item = InBar(StatusBarTone.Neutral, new StatusBarItem { Text = "100%", Activated = () => { } });

        item.IsHovered = true;
        Assert.Equal(t.HoverStepFor(item.HostSurface), item.CurrentBoxStyle.Background);
        Assert.Equal(t.Foreground, item.ForegroundColor());
        item.IsPressed = true;
        Assert.Equal(t.PressStepFor(item.HostSurface), item.CurrentBoxStyle.Background);
    }

    [Fact]
    public void AccentTone_UsesThePrimaryForegroundAndShades_OnSquareSegments()
    {
        var t = ThemeManager.Current;
        var item = InBar(StatusBarTone.Accent, new StatusBarItem { Text = "100%", Activated = () => { } });

        Assert.Equal(t.Primary.Foreground, item.ForegroundColor());
        Assert.Equal(Color.Transparent, item.CurrentBoxStyle.Background);
        Assert.Equal(CornerRadius.Zero, item.CurrentBoxStyle.Radius);
        item.IsHovered = true;
        Assert.Equal(t.Primary.Foreground.WithAlpha(36), item.CurrentBoxStyle.Background);
        item.IsPressed = true;
        Assert.Equal(t.Primary.Foreground.WithAlpha(61), item.CurrentBoxStyle.Background);
    }

    [Fact]
    public void AccentColours_FollowALiveAccentChange()
    {
        try
        {
            ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
            var bar = new StatusBar { Tone = StatusBarTone.Accent };
            var item = new StatusBarItem { Text = "Game", Prominent = true };
            bar.AddCell(item);
            var blue = item.CurrentBoxStyle.Background;

            ThemeManager.SetAccent(AccentPreset.Orange);
            item.OnThemeChanged();

            Assert.NotEqual(blue, item.CurrentBoxStyle.Background);
            Assert.Equal(ThemeManager.Current.Primary.Pressed, item.CurrentBoxStyle.Background);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void Prominent_RestsOnAStrongerFillInEitherTone()
    {
        var t = ThemeManager.Current;

        Assert.Equal(
            t.Surface2,
            InBar(StatusBarTone.Neutral, new StatusBarItem { Text = "Game", Prominent = true }).CurrentBoxStyle.Background
        );
        Assert.Equal(
            t.Primary.Pressed,
            InBar(StatusBarTone.Accent, new StatusBarItem { Text = "Game", Prominent = true }).CurrentBoxStyle.Background
        );
    }

    [Theory]
    [InlineData(StatusBarItemEmphasis.Warning)]
    [InlineData(StatusBarItemEmphasis.Error)]
    public void Emphasis_FillsWithItsSemanticSet_OnEitherTone(StatusBarItemEmphasis emphasis)
    {
        var t = ThemeManager.Current;
        var set = emphasis == StatusBarItemEmphasis.Warning ? t.Warning : t.Destructive;
        foreach (var tone in new[] { StatusBarTone.Neutral, StatusBarTone.Accent })
        {
            var item = InBar(
                tone,
                new StatusBarItem
                {
                    Text = "Drifted",
                    Emphasis = emphasis,
                    Activated = () => { },
                }
            );

            Assert.Equal(set.Base, item.CurrentBoxStyle.Background);
            Assert.Equal(set.Foreground, item.ForegroundColor());
            item.IsHovered = true;
            Assert.Equal(set.Hover, item.CurrentBoxStyle.Background);
        }
    }

    [Fact]
    public void ClickEnterAndSpace_RunTheAction()
    {
        int runs = 0;
        var item = InBar(StatusBarTone.Neutral, new StatusBarItem { Text = "100%", Activated = () => runs++ });

        item.OnClick();
        Assert.Equal(1, runs);
        item.OnKeyDown(0x0D);
        Assert.Equal(2, runs);
        item.OnKeyDown(0x20);
        item.OnKeyUp(0x20);
        Assert.Equal(3, runs);
    }

    [Fact]
    public void AnInertItem_IgnoresEnter()
    {
        var item = InBar(StatusBarTone.Neutral, new StatusBarItem { Text = "UTF-8" });

        Assert.False(item.OnKeyDown(0x0D));
    }

    [Fact]
    public void Paint_DrawsTheLabelAfterTheGlyph_InTheResolvedForeground()
    {
        var item = InBar(StatusBarTone.Accent, new StatusBarItem { Text = "Space Rangers HD", Icon = IconKind.Gamepad2 });
        var ctx = new RecordingDrawingContext();

        item.OnPaintContent(ctx, new Rectangle(0, 0, 160, 22));

        var text = Assert.Single(ctx.Texts);
        Assert.Equal("Space Rangers HD", text.Text);
        Assert.Equal(ThemeManager.Current.Primary.Foreground, text.Color);
        Assert.True(text.X >= ThemeManager.Current.SpacingSm + 14, $"label at {text.X} overlaps the glyph");
    }

    [Fact]
    public void Measure_IsLabelGlyphAndSidePadding_AtTheOfferedHeight()
    {
        var bare = new StatusBarItem { Text = "UTF-8" }.MeasureOverride(new Size(int.MaxValue, 22));
        var withGlyph = new StatusBarItem { Text = "UTF-8", Icon = IconKind.Check }.MeasureOverride(new Size(int.MaxValue, 22));
        var unbounded = new StatusBarItem { Text = "UTF-8" }.MeasureOverride(new Size(int.MaxValue, int.MaxValue));

        Assert.Equal(22, bare.Height);
        Assert.True(bare.Width > 2 * ThemeManager.Current.SpacingSm);
        Assert.True(withGlyph.Width >= bare.Width + 14);
        Assert.Equal(ThemeManager.Current.CellSm, unbounded.Height);
    }
}

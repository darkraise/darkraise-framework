namespace Darkraise.Tests.Win32UI.Showcase;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.Shared;

/// <summary>
/// First-consumer coverage for the Stage 0 shared scaffold (Stage 0 review INFO finding):
/// what is testable without a window — composition shapes, cell recipes, chord matching.
/// Not covered here (needs a live HWND): ShowcaseWindows.OpenScreen/Open/activation and the
/// capture harness, which are runtime-verified by driving the app.
/// </summary>
[Collection("ThemeManager")]
public class ShowcaseSharedPiecesTests
{
    public ShowcaseSharedPiecesTests() => ThemeManager.Initialize();

    // ── StatusBarPanel ──

    [Fact]
    public void StatusBar_UsesTheDocCanonicalRecipe()
    {
        var bar = StatusBarPanel.Build(StatusBarPanel.TextCell("Ready"));

        Assert.Equal(ThemeManager.Current.CellSm, bar.Height);
        Assert.Equal(SurfaceLevel.Header, bar.Surface);
        Assert.Equal(new BorderThickness(0, 1, 0, 0), bar.BorderThickness);
    }

    [Fact]
    public void StatusBar_Build_ComposesThePromotedControl()
    {
        // One recipe, not two: the helper must compose Controls.StatusBar rather than keep its own
        // private near-copy of the bar.
        var leading = StatusBarPanel.TextCell("12 users");

        var bar = Assert.IsType<StatusBar>(StatusBarPanel.Build(leading, StatusBarPanel.TextCell("Synced")));

        Assert.Same(leading, bar.Leading);
        Assert.Single(bar.Cells);
    }

    [Fact]
    public void StatusBar_BorderColor_ReresolvesOnALiveThemeFlip()
    {
        // Track-gate fix: the top hairline used to bake BorderColor at construction, so it stayed the
        // old theme's color when a View menu flipped the theme live. It must re-resolve.
        try
        {
            ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
            var bar = StatusBarPanel.Build(StatusBarPanel.TextCell("Ready"));
            var darkBorder = bar.CurrentBoxStyle.BorderColor;

            ThemeManager.SetTheme(AppTheme.Light);
            bar.OnThemeChanged();

            Assert.NotEqual(darkBorder, bar.CurrentBoxStyle.BorderColor);
            Assert.Equal(ThemeManager.Current.BorderSubtle, bar.CurrentBoxStyle.BorderColor);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void StatusBar_MonoCell_RendersInTheMonoFace()
    {
        var cell = StatusBarPanel.MonoCell("Stage 1 of 5");

        Assert.True(cell.Mono);
        Assert.Equal(FontSize.Sm, cell.FontSizeKind);
        Assert.Equal(ThemeColor.Muted, cell.TextColor);
    }

    [Fact]
    public void StatusBar_TextCell_IsSmallAndMuted()
    {
        var cell = StatusBarPanel.TextCell("Halcyon 2.4.1 (64-bit)");

        Assert.False(cell.Mono);
        Assert.Equal(FontSize.Sm, cell.FontSizeKind);
        Assert.Equal(ThemeColor.Muted, cell.TextColor);
    }

    [Fact]
    public void StatusBar_Divider_IsInsetFromTheBarEdges()
    {
        var divider = StatusBarPanel.Divider();

        var size = divider.MeasureOverride(new Size(int.MaxValue, int.MaxValue));

        Assert.Equal(1, size.Width);
        Assert.Equal(ThemeManager.Current.CellSm - 2 * ThemeManager.Current.SpacingXs, size.Height);
    }

    // ── KbdChord ──

    [Fact]
    public void KbdChord_RendersOneKbdPerKey()
    {
        var chord = (ContainerControl)KbdChord.Build(plusSeparators: false, "Ctrl", "K");

        Assert.Equal(2, chord.Children.Count);
        Assert.All(chord.Children, c => Assert.IsType<Kbd>(c));
    }

    [Fact]
    public void KbdChord_PlusSeparators_InterleaveSubtleLabels()
    {
        var chord = (ContainerControl)KbdChord.Build(plusSeparators: true, "Ctrl", "Shift", "P");

        Assert.Equal(5, chord.Children.Count);
        Assert.IsType<Kbd>(chord.Children[0]);
        var plus = Assert.IsType<Label>(chord.Children[1]);
        Assert.Equal("+", plus.Text);
        Assert.Equal(ThemeColor.Subtle, plus.TextColor);
    }

    // ── FocusHotkey ──

    [Fact]
    public void FocusHotkey_IgnoresNonMatchingChords()
    {
        var window = new Window();
        var target = new TextBox();
        var handler = FocusHotkey.CreateHandler(window, new KeyChord(0xBF, false, false, false), target);

        Assert.False(handler(new KeyChord(0x4B, true, false, false)));
        Assert.False(handler(new KeyChord(0xBF, true, false, false))); // Ctrl+/ is a different chord
    }

    [Fact]
    public void FocusHotkey_MatchingChord_IsHandled()
    {
        var window = new Window();
        var target = new TextBox();
        var handler = FocusHotkey.CreateHandler(window, new KeyChord(0xBF, false, false, false), target);

        Assert.True(handler(new KeyChord(0xBF, false, false, false)));
    }

    [Fact]
    public void FocusHotkey_LeavesTheKeyAlone_WhenTheTargetAlreadyHasFocus()
    {
        var window = new Window();
        var target = new TextBox { IsFocused = true };
        var handler = FocusHotkey.CreateHandler(window, new KeyChord(0xBF, false, false, false), target);

        // The '/' must still type into the search box once it is focused.
        Assert.False(handler(new KeyChord(0xBF, false, false, false)));
    }

    // ── AppMark ──

    [Fact]
    public void AppMark_MeasuresToItsTileSize()
    {
        var mark = new AppMark { Letter = "H", TileSize = 16 };

        var size = mark.MeasureOverride(new Size(int.MaxValue, int.MaxValue));

        Assert.Equal(new Size(16, 16), size);
        Assert.False(mark.IsHitTestVisible);
    }

    // ── PlaceholderPane ──

    [Fact]
    public void PlaceholderPane_ComposesTheCanonicalEmptyState()
    {
        var bare = (ContainerControl)PlaceholderPane.Build(IconKind.Settings, "Nothing here");
        var full = (ContainerControl)PlaceholderPane.Build(IconKind.Settings, "Nothing here", "Try again later", new Button());

        Assert.Equal(2, CountLeaves(bare));
        Assert.Equal(4, CountLeaves(full));
    }

    private static int CountLeaves(ContainerControl root)
    {
        int count = 0;
        foreach (var child in root.Children)
        {
            if (child is ContainerControl container)
                count += CountLeaves(container);
            else
                count++;
        }
        return count;
    }

    // ── CardHead ──

    [Fact]
    public void CardHead_TitleIsEmphasisWeight600()
    {
        var head = (ContainerControl)CardHead.Build(IconKind.Bell, "Notifications");

        var title = Assert.IsType<Label>(head.Children[1]);
        Assert.Equal("Notifications", title.Text);
        Assert.Equal(FontSize.Emphasis, title.FontSizeKind);
        Assert.Equal(600, title.FontWeight);
    }

    [Fact]
    public void CardHead_TrailingControl_DocksRight()
    {
        var trailing = new Button { Text = "Restore defaults" };

        var head = (ContainerControl)CardHead.Build(IconKind.Keyboard, "Keyboard shortcuts", trailing);

        Assert.Contains(trailing, head.Children);
    }

    // ── ToolbarSeparator ──

    [Fact]
    public void ToolbarSeparator_IsAFixedOneByNHairline()
    {
        var separator = ToolbarSeparator.Build(18);

        var size = separator.MeasureOverride(new Size(int.MaxValue, int.MaxValue));

        Assert.Equal(new Size(1, 18), size);
    }

    [Fact]
    public void ToolbarSeparator_PaintsItsHairlineAsContent()
    {
        // Guards the Stage 1 invisibility fix: a raw Control's box style never reaches the
        // renderer, so the fill must be emitted by OnPaintContent — measuring alone passed
        // even when the separator painted nothing.
        var separator = ToolbarSeparator.Build(18);
        separator.IsVisualNode = true;
        separator.ArrangeOverride(new Rectangle(0, 0, 1, 18));
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(separator, ctx, 1, 18);

        var fill = Assert.Single(ctx.Rects, r => r.Op == "FillRectangle");
        Assert.Equal(ThemeManager.Current.BorderSubtle, fill.Color);
        Assert.Equal(1f, fill.W);
        Assert.Equal(18f, fill.H);
    }

    // ── ShowcaseWindows bookkeeping (HWND-free surface only) ──

    [Fact]
    public void ShowcaseWindows_Get_ReturnsNullForUnknownKeys()
    {
        Assert.Null(ShowcaseWindows.Get("not-a-real-app"));
    }

    [Fact]
    public void ShowcaseWindows_CloseAll_IsSafeWhenNothingIsOpen()
    {
        ShowcaseWindows.CloseAll();
    }
}

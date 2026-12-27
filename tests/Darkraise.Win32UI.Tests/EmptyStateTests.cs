namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class EmptyStateTests
{
    public EmptyStateTests() => ThemeManager.Initialize();

    [Fact]
    public void OptionalPartsAreHiddenUntilSet()
    {
        var empty = new EmptyState { Text = "No files yet" };

        Assert.False(empty.IconForTest.Visible);
        Assert.False(empty.HintForTest.Visible);
        Assert.False(empty.ActionForTest.Visible);
        Assert.Equal("No files yet", empty.TextForTest.Text);
    }

    [Fact]
    public void FunctionalIconIsSmallAndMuted()
    {
        var empty = new EmptyState { Icon = IconKind.Inbox };

        Assert.True(empty.IconForTest.Visible);
        Assert.Equal(IconKind.Inbox, empty.IconForTest.Kind);
        Assert.Equal(20f, empty.IconForTest.IconSize);
        Assert.Equal(ThemeColor.Muted, empty.IconForTest.Color);
    }

    [Fact]
    public void IllustrativeIconIsLargeAndSubtle()
    {
        var empty = new EmptyState { Icon = IconKind.Inbox, Kind = EmptyStateKind.Illustrative };

        Assert.Equal(48f, empty.IconForTest.IconSize);
        Assert.Equal(ThemeColor.Subtle, empty.IconForTest.Color);
    }

    [Fact]
    public void ATextWiderThanTheCapIsAsTallAsItsLinesInAWidePane()
    {
        var text = "No commands yet. Git commands this application runs show here, newest at the end.";
        var empty = new EmptyState { Text = text };
        var narrow = empty.TextForTest.Measure(new Size(EmptyState.MaxContentWidth, int.MaxValue));

        var wide = empty.TextForTest.Measure(new Size(1900, int.MaxValue));

        Assert.True(wide.Width <= EmptyState.MaxContentWidth);
        Assert.Equal(narrow.Height, wide.Height);
        Assert.True(
            wide.Height
                > new Label { Text = "No" }
                    .Measure(new Size(1900, int.MaxValue))
                    .Height
        );
    }

    [Fact]
    public void TextAndHintUseTheirColoursAndCapWidth()
    {
        var empty = new EmptyState { Text = "No matches", Hint = "Try a shorter search" };

        Assert.Equal(ThemeColor.Muted, empty.TextForTest.TextColor);
        Assert.Equal(EmptyState.MaxContentWidth, empty.TextForTest.MaxWidth);
        Assert.True(empty.HintForTest.Visible);
        Assert.Equal(ThemeColor.Subtle, empty.HintForTest.TextColor);
        Assert.Equal(FontSize.Small, empty.HintForTest.FontSizeKind);
        Assert.Equal(EmptyState.MaxContentWidth, empty.HintForTest.MaxWidth);
    }

    [Fact]
    public void ActionTextShowsASecondaryButtonThatRaisesAction()
    {
        int raised = 0;
        var empty = new EmptyState { ActionText = "Add file" };
        empty.Action += () => raised++;

        Assert.True(empty.ActionForTest.Visible);
        Assert.Equal(ButtonVariant.Secondary, empty.ActionForTest.Variant);
        Assert.Equal("Add file", empty.ActionForTest.Text);
        empty.ActionForTest.PerformClick();
        Assert.Equal(1, raised);
    }

    [Fact]
    public void ClearingActionTextHidesTheButton()
    {
        var empty = new EmptyState { ActionText = "Add file" };

        empty.ActionText = null;

        Assert.False(empty.ActionForTest.Visible);
    }

    [Fact]
    public void OnlyTheActionTakesInput()
    {
        var empty = new EmptyState();

        Assert.False(empty.IconForTest.IsHitTestVisible);
        Assert.False(empty.TextForTest.IsHitTestVisible);
        Assert.False(empty.HintForTest.IsHitTestVisible);
        Assert.True(empty.ActionForTest.IsHitTestVisible);
    }

    [Fact]
    public void WithoutAWindowArrangeShowsAtOnce()
    {
        var empty = new EmptyState { Text = "x" };

        empty.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 400, 300));

        Assert.Equal(1f, empty.Opacity);
        Assert.False(empty.IsAnimatingForTest);
    }

    [Fact]
    public void AFirstArrangeWithoutAWindowLeavesTheFadeForTheWindow()
    {
        var empty = new EmptyState { Text = "x" };
        empty.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 400, 300));
        var window = new Window { IsVisualNode = true };
        window.EnsureFrameScheduler();

        window.Add(empty);
        empty.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 400, 300));

        Assert.True(empty.IsAnimatingForTest);
    }

    [Fact]
    public void AnEmptyTextTakesNoStackSlot()
    {
        var empty = new EmptyState { Text = "" };
        Assert.False(empty.TextForTest.Visible);

        empty.Text = "No files";
        Assert.True(empty.TextForTest.Visible);
    }

    [Fact]
    public void FadeRunsFromZeroToOne()
    {
        var empty = new EmptyState { Text = "x" };

        empty.StartEnterForTest();
        Assert.Equal(0f, empty.Opacity);
        empty.TickForTest(90f);
        Assert.InRange(empty.Opacity, 0.01f, 0.99f);
        empty.TickForTest(200f);
        Assert.Equal(1f, empty.Opacity);
        Assert.False(empty.IsAnimatingForTest);
    }
}

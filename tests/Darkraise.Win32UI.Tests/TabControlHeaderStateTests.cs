using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// Spec §2 items 6 and 7.
[Collection("ThemeManager")]
public sealed class TabControlHeaderStateTests
{
    public TabControlHeaderStateTests() => ThemeManager.Initialize();

    static void Lay(TabControl tabs, int width)
    {
        tabs.Measure(new Size(width, 200));
        tabs.ArrangeOverride(new Rectangle(0, 0, width, 200));
    }

    static void Paint(TabControl tabs, int width) =>
        tabs.OnPaintContent(new RecordingDrawingContext(), new Rectangle(0, 0, width, 200));

    // A8: the flag reads the layout as it is now, before any paint, and agrees with the next paint.
    [Fact]
    public void IsHeaderTrimmed_AnswersBeforeTheFirstPaint_AndAgreesWithIt()
    {
        var tabs = new TabControl { OverflowMode = TabOverflowMode.Scroll };
        tabs.AddTab(
            new TabItem
            {
                Header = "short",
                IsClosable = true,
                Content = new Panel(),
            }
        );
        tabs.AddTab(
            new TabItem
            {
                Header = "a-very-long-flow-name-that-cannot-fit-in-its-tab-at-all-xxxxxxxx",
                IsClosable = true,
                Content = new Panel(),
            }
        );
        Lay(tabs, 400);
        tabs.ActiveTabIndex = 1;

        var before = (tabs.IsHeaderTrimmed(0), tabs.IsHeaderTrimmed(1));
        Paint(tabs, 400);

        Assert.Equal((false, true), before);
        Assert.Equal(before, (tabs.IsHeaderTrimmed(0), tabs.IsHeaderTrimmed(1)));
    }

    [Fact]
    public void AStripWithNoSize_ReportsNoTabTrimmed()
    {
        var tabs = new TabControl();
        tabs.AddTab(
            new TabItem { Header = "a-very-long-flow-name-that-cannot-fit-in-its-tab-at-all-xxxxxxxx", Content = new Panel() }
        );

        Assert.False(tabs.IsHeaderTrimmed(0));
    }

    // A7: a header control of a tab scrolled out of the strip is hidden, and shown again when it scrolls back.
    [Fact]
    public void AHeaderControlOfACulledTab_IsHidden_UntilItsTabIsBackInView()
    {
        var tabs = new TabControl { OverflowMode = TabOverflowMode.Scroll };
        for (var i = 0; i < 12; i++)
            tabs.AddTab(
                new TabItem
                {
                    Header = $"flow-number-{i}",
                    Content = new Panel(),
                    HeaderTemplate = tab => new Label { Text = tab.Header },
                }
            );
        Lay(tabs, 300);
        Paint(tabs, 300);
        var last = tabs.HeaderControlForTest(11)!;

        Assert.False(last.Visible);

        tabs.ActiveTabIndex = 11;
        Lay(tabs, 300);
        Paint(tabs, 300);

        Assert.True(last.Visible);
        Assert.False(tabs.HeaderControlForTest(0)!.Visible);
    }
}

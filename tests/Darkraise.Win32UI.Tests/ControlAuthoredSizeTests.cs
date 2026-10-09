namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>
/// <see cref="Control.AuthoredWidth"/>/<see cref="Control.AuthoredHeight"/> must track the value
/// last assigned through the public <see cref="Control.Width"/>/<see cref="Control.Height"/>
/// setter, even when that value happens to already match what <see cref="Control.ArrangeOverride"/>
/// wrote into the backing field — the setters' same-value guard must not suppress the authored-size
/// bookkeeping that sits below it.
/// </summary>
public class ControlAuthoredSizeTests
{
    /// <summary>Exposes the protected AuthoredWidth/AuthoredHeight for assertions, and reports them
    /// back from MeasureOverride so a test can see exactly what a real override would read.</summary>
    private sealed class ReportingControl : Control
    {
        public int AuthoredWidthForTest => AuthoredWidth;
        public int AuthoredHeightForTest => AuthoredHeight;

        public override Size MeasureOverride(Size available) =>
            new(HasExplicitWidth ? AuthoredWidth : 0, HasExplicitHeight ? AuthoredHeight : 0);
    }

    [Fact]
    public void ReassertingWidth_AfterArrangeWroteTheSameValue_StillMarksItExplicit()
    {
        var c = new ReportingControl();
        c.ArrangeOverride(new Rectangle(0, 0, 100, 40)); // writes _width = 100 directly, bypassing the setter

        c.Width = 100; // caller authors the same number arrange already produced

        Assert.True(c.HasExplicitWidth);
        Assert.Equal(100, c.AuthoredWidthForTest);
    }

    [Fact]
    public void ReassertingHeight_AfterArrangeWroteTheSameValue_StillMarksItExplicit()
    {
        var c = new ReportingControl();
        c.ArrangeOverride(new Rectangle(0, 0, 100, 40));

        c.Height = 40;

        Assert.True(c.HasExplicitHeight);
        Assert.Equal(40, c.AuthoredHeightForTest);
    }

    [Fact]
    public void MeasureOverride_SeesTheReassertedExplicitSize_NotZero()
    {
        var c = new ReportingControl();
        c.ArrangeOverride(new Rectangle(0, 0, 100, 40));
        c.Width = 100;
        c.Height = 40;

        var result = c.Measure(new Size(1000, 1000));

        Assert.Equal(new Size(100, 40), result);
    }
}

using Darkraise.Imaging.Editor.Controls;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Controls;

public sealed class CanvasFocusTests
{
    [Fact]
    public void AFieldReturnsFocusThroughItsNearestRegisteredAncestor()
    {
        int outer = 0;
        int inner = 0;
        var outerPanel = new Panel();
        var innerPanel = new Panel();
        var field = new ValueField(ValueFormat.Pixels) { Value = 48 };
        outerPanel.Add(innerPanel);
        innerPanel.Add(field);
        using var outerScope = CanvasFocus.Register(outerPanel, () => outer++);
        using var innerScope = CanvasFocus.Register(innerPanel, () => inner++);

        field.SubmitForHostTest();

        Assert.Equal((0, 1), (outer, inner));
    }

    [Fact]
    public void AFieldOutsideEveryRegisteredScopeReturnsFocusNowhere()
    {
        int returned = 0;
        using var elsewhere = CanvasFocus.Register(new Panel(), () => returned++);
        var body = new Panel();
        var field = new ValueField(ValueFormat.Pixels) { Value = 48 };
        body.Add(field);

        field.SubmitForHostTest();

        Assert.Equal(0, returned);
    }

    [Fact]
    public void ADisposedRegistrationStopsReturningFocus()
    {
        int returned = 0;
        var panel = new Panel();
        var field = new ValueField(ValueFormat.Pixels) { Value = 48 };
        panel.Add(field);
        var scope = CanvasFocus.Register(panel, () => returned++);

        scope.Dispose();
        field.SubmitForHostTest();

        Assert.Equal(0, returned);
    }

    [Fact]
    public void DisposingAReplacedRegistrationLeavesItsReplacementInPlace()
    {
        int first = 0;
        int second = 0;
        var panel = new Panel();
        var field = new ValueField(ValueFormat.Pixels) { Value = 48 };
        panel.Add(field);
        var replaced = CanvasFocus.Register(panel, () => first++);
        using var replacement = CanvasFocus.Register(panel, () => second++);

        replaced.Dispose();
        field.SubmitForHostTest();

        Assert.Equal((0, 1), (first, second));
    }

    [Fact]
    public void AFieldConsumesItsEnter()
    {
        var field = new ValueField(ValueFormat.Pixels) { Value = 48 };

        Assert.True(field.SubmitConsumesEnter);
    }

    [Fact]
    public void AFieldConsumesItsEscape()
    {
        var field = new ValueField(ValueFormat.Pixels) { Value = 48 };

        Assert.True(field.CancelConsumesEscape);
    }
}

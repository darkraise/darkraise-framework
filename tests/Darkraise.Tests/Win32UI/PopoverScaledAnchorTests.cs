namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class PopoverScaledAnchorTests
{
    public PopoverScaledAnchorTests() => ThemeManager.Initialize();

    private sealed class ScalingHost(float scale) : ContainerControl
    {
        internal override ChildRenderTransform? GetChildRenderTransform() => new(scale, scale, 0f, 0f);
    }

    [Fact]
    public void ToHwndClient_ScalesTriggerOffsetAndReportsScale()
    {
        var host = new ScalingHost(2f)
        {
            X = 0,
            Y = 0,
            Width = 400,
            Height = 300,
            IsVisualNode = true,
        };
        var trigger = new Panel
        {
            Width = 50,
            Height = 20,
            IsVisualNode = true,
        };
        host.Add(trigger);
        trigger.X = 30;
        trigger.Y = 40;

        var mapped = CoordinateMapper.ToHwndClient(trigger);

        Assert.Equal(60f, mapped.X, 3);
        Assert.Equal(80f, mapped.Y, 3);
        Assert.Equal(2f, mapped.ScaleX, 3);
        Assert.Equal(2f, mapped.ScaleY, 3);
    }

    [Fact]
    public void ToHwndClient_UnscaledTree_LeavesOffsetsUntouched()
    {
        var host = new Panel
        {
            X = 0,
            Y = 0,
            Width = 400,
            Height = 300,
            IsVisualNode = true,
        };
        var trigger = new Panel
        {
            Width = 50,
            Height = 20,
            IsVisualNode = true,
        };
        host.Add(trigger);
        trigger.X = 30;
        trigger.Y = 40;

        var mapped = CoordinateMapper.ToHwndClient(trigger);

        Assert.Equal(30f, mapped.X, 3);
        Assert.Equal(40f, mapped.Y, 3);
        Assert.Equal(1f, mapped.ScaleX, 3);
    }
}

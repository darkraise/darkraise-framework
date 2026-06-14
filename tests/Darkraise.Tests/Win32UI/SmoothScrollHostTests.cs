namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class SmoothScrollHostTests
{
    public SmoothScrollHostTests() => ThemeManager.Initialize();

    [Fact]
    public void ListBox_Wheel_EasesScrollOverFrames()
    {
        var list = new ListBox { Width = 200, Height = 100 };
        for (int i = 0; i < 100; i++)
            list.Items.Add($"item {i}");

        IScrollable s = list;
        Assert.True(s.HandleScroll(-NativeConstants.WHEEL_DELTA, horizontal: false)); // one detent down
        int afterWheel = list.ScrollOffsetForTest;
        ((IFrameTickable)list).OnFrameTick(16);
        int afterOneFrame = list.ScrollOffsetForTest;

        Assert.Equal(0, afterWheel); // target set, not yet moved
        Assert.True(afterOneFrame > 0); // eased part-way after a frame
        for (int i = 0; i < 200 && list.IsScrollAnimatingForTest; i++)
            ((IFrameTickable)list).OnFrameTick(16);
        Assert.True(list.ScrollOffsetForTest > afterOneFrame); // converged further
    }
}

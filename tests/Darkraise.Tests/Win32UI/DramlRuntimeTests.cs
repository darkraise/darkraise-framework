namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DramlRuntimeTests
{
    public DramlRuntimeTests() => ThemeManager.Initialize();

    [Fact]
    public void Track_TiesSubscriptionLifetime_ToWindowTreeDisposal()
    {
        var window = new Window();
        var label = new Label();
        window.Add(label);
        var disposed = false;

        DramlRuntime.Track(label, new DramlRuntime.Subscription(() => disposed = true));
        Assert.False(disposed);

        window.DisposeContentTree();
        Assert.True(disposed);
    }

    [Fact]
    public void Marshal_RunsInline_WhenPumpIsNotRunning()
    {
        var ran = false;
        DramlRuntime.Marshal(() => ran = true);
        Assert.True(ran);
    }
}

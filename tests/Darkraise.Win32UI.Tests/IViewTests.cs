namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;

public class IViewTests
{
    private sealed class ProbeScreen : Darkraise.Mvvm.DarkraiseScreen { }

    private sealed class ProbeView : ViewBase<ProbeScreen>
    {
        public int Cleanups;

        protected override Control BuildView(ProbeScreen vm) => new Panel();

        protected internal override void OnCleanup() => Cleanups++;
    }

    [Fact]
    public void ViewBase_IsIView_AndOnCleanupIsReachablePolymorphically()
    {
        var view = new ProbeView();
        IView asView = view; // compiles only if ViewBase<T> : IView
        asView.OnCleanup();
        Assert.Equal(1, view.Cleanups);
    }

    [Fact]
    public void Cleanup_RunsOnCleanupOnce_HoweverItIsReached()
    {
        var view = new ProbeView();

        view.Cleanup();
        view.Cleanup();
        ((IView)view).OnCleanup();

        Assert.Equal(1, view.Cleanups);
    }
}

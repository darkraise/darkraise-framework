namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class RouterYieldTests
{
    public RouterYieldTests() => ThemeManager.Initialize();

    private sealed class Recorder : Control
    {
        public bool Listening = true;
        public readonly List<int> Keys = [];

        public Recorder() => Focusable = true;

        internal override bool YieldsPreviewChords => Listening;

        protected internal override bool OnKeyDown(int keyCode)
        {
            Keys.Add(keyCode);
            return true;
        }
    }

    private sealed class FakeOverlay : IDismissibleOverlay
    {
        public int Dismissals;

        public Control? DismissForEscape()
        {
            Dismissals++;
            return null;
        }
    }

    private static (InputRouter Router, Recorder Recorder, Button Other) Host()
    {
        var window = new Window { IsVisualNode = true };
        var recorder = new Recorder();
        var other = new Button { Text = "Other" };
        window.Add(recorder);
        window.Add(other);
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.SetFocus(recorder);
        return (router, recorder, other);
    }

    [Theory]
    [InlineData(VirtualKeys.Tab)]
    [InlineData(VirtualKeys.Escape)]
    [InlineData(VirtualKeys.Return)]
    [InlineData(VirtualKeys.Apps)]
    [InlineData(0x53)]
    public void AYieldingControlReceivesEveryKeyFirst(int key)
    {
        var (router, recorder, _) = Host();

        Assert.True(router.HandleKeyDown(key));

        Assert.Equal([key], recorder.Keys);
        Assert.Same(recorder, router.FocusedControl);
    }

    [Fact]
    public void TabMovesFocusAgainOnceTheControlStopsYielding()
    {
        var (router, recorder, other) = Host();
        recorder.Listening = false;

        router.HandleKeyDown(VirtualKeys.Tab);

        Assert.Same(other, router.FocusedControl);
        Assert.Empty(recorder.Keys);
    }

    [Fact]
    public void TheDefaultsDoNotYield()
    {
        var button = new Button();

        Assert.False(button.YieldsPreviewChords);
    }

    [Fact]
    public void EscapeReachesTheRecorderWhileAnOverlayIsOpen()
    {
        var (router, recorder, _) = Host();
        var overlay = new FakeOverlay();
        router.PushOverlay(overlay);

        Assert.True(router.HandleKeyDown(VirtualKeys.Escape));

        Assert.Equal([VirtualKeys.Escape], recorder.Keys);
        Assert.Equal(0, overlay.Dismissals);
    }

    [Fact]
    public void AppsReachesTheRecorderInsteadOfItsContextMenu()
    {
        var (router, recorder, _) = Host();
        var cm = new ContextMenu();
        cm.Items.Add(new MenuItem { Text = "Copy", IsEnabled = true });
        recorder.ContextMenu = cm;

        Assert.True(router.HandleKeyDown(VirtualKeys.Apps));

        Assert.Equal([VirtualKeys.Apps], recorder.Keys);
        Assert.Null(cm.PopupForTest);
    }
}

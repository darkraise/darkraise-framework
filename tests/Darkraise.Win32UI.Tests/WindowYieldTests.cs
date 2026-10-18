namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("UiZoom")]
public class WindowYieldTests : IDisposable
{
    public WindowYieldTests() => ThemeManager.Initialize();

    public void Dispose()
    {
        Window.AppPreviewKeyDown = null;
        InputState.KeyDownOverrideForTest = _ => false;
        GC.SuppressFinalize(this);
    }

    private sealed class Recorder : Control
    {
        public bool Listening = true;
        public int Interrupted;
        public readonly List<int> Keys = [];

        public Recorder() => Focusable = true;

        internal override bool YieldsPreviewChords => Listening;

        internal override void OnYieldInterrupted() => Interrupted++;

        protected internal override bool OnKeyDown(int keyCode)
        {
            Keys.Add(keyCode);
            return true;
        }
    }

    private static (Window Window, Recorder Recorder) Host()
    {
        var window = new Window();
        var recorder = new Recorder();
        window.Add(recorder);
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.SetFocus(recorder);
        return (window, recorder);
    }

    [Fact]
    public void ARecordingControlKeepsTheAppHookFromClaimingTheKey()
    {
        bool called = false;
        var (window, _) = Host();
        Window.AppPreviewKeyDown = _ =>
        {
            called = true;
            return true;
        };
        InputState.KeyDownOverrideForTest = vk => vk == 0x11;

        Assert.True(window.FocusedControlYieldsKeys);
        Assert.False(window.OfferKeyDownToPreview(0x53));
        Assert.False(called);
    }

    [Fact]
    public void AnIdleControlLetsTheAppHookClaimTheKey()
    {
        bool called = false;
        var (window, recorder) = Host();
        recorder.Listening = false;
        Window.AppPreviewKeyDown = _ =>
        {
            called = true;
            return true;
        };
        InputState.KeyDownOverrideForTest = vk => vk == 0x11;

        Assert.False(window.FocusedControlYieldsKeys);
        Assert.True(window.OfferKeyDownToPreview(0x53));
        Assert.True(called);
    }

    [Fact]
    public void AltKeysGoToTheRecordingControl()
    {
        var (window, recorder) = Host();

        window.DeliverYieldedSystemKey(0x73);

        Assert.Equal([0x73], recorder.Keys);
    }

    [Fact]
    public void LosingActivationInterruptsARecordingControl()
    {
        var (window, recorder) = Host();

        window.OnDeactivatedForInput();

        Assert.Equal(1, recorder.Interrupted);
    }

    [Fact]
    public void LosingActivationLeavesAnIdleControlAlone()
    {
        var (window, recorder) = Host();
        recorder.Listening = false;

        window.OnDeactivatedForInput();

        Assert.Equal(0, recorder.Interrupted);
    }
}

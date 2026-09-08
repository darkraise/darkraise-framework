namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public sealed class TerminalInputRoutingTests
{
    public TerminalInputRoutingTests() => ThemeManager.Initialize();

    [Theory]
    [InlineData(9)]
    [InlineData(27)]
    [InlineData(18)]
    [InlineData(121)]
    public void CapturedNavigationKeysReachTheFocusedControlWithoutLegacyDispatch(int virtualKey)
    {
        using var window = new Window();
        using var terminal = new CapturingControl();
        var router = new InputRouter(window) { FocusedControl = terminal };
        var key = new NativeKeyEvent(1, virtualKey, 15, 0, false, false, false, 0, null, null, "");
        Assert.True(router.HandleNativeKey(in key));
        Assert.Equal(key, Assert.Single(terminal.Keys));
        Assert.Equal(0, terminal.LegacyKeys);
        Assert.Same(terminal, router.FocusedControl);
    }

    [Fact]
    public void ReleaseRepeatAndResolvedUnicodeArePreserved()
    {
        using var window = new Window();
        using var terminal = new CapturingControl();
        var router = new InputRouter(window) { FocusedControl = terminal };
        var key = new NativeKeyEvent(7, 65, 30, (int)NativeKeyModifiers.Shift, true, false, true, 'a', 'A', 'a', "𐐀");
        Assert.True(router.HandleNativeKey(in key));
        var released = key with { EventId = 8, Release = true, Repeat = false, AssociatedText = "" };
        Assert.True(router.HandleNativeKey(in released));
        Assert.Equal(new[] { key, released }, terminal.Keys);
        Assert.Empty(terminal.Text);
    }

    [Fact]
    public void CommittedSupplementaryTextAndCompositionRemainSeparate()
    {
        using var window = new Window();
        using var terminal = new CapturingControl();
        var router = new InputRouter(window) { FocusedControl = terminal };
        var composing = new TextInputEvent("に", true, 1, null);
        var committed = new TextInputEvent("日本😀", false, 4, null);
        Assert.True(router.HandleTextInput(composing));
        Assert.True(router.HandleTextInput(committed));
        Assert.Equal(new[] { composing, committed }, terminal.Text);
        Assert.Equal(0, terminal.LegacyCharacters);
    }

    [Fact]
    public void OrdinaryAndDisabledControlsDoNotCaptureNativeInput()
    {
        using var window = new Window();
        using var ordinary = new OrdinaryControl();
        using var disabled = new CapturingControl { Enabled = false };
        var router = new InputRouter(window) { FocusedControl = ordinary };
        var key = new NativeKeyEvent(1, 65, 30, 0, false, false, false, 'a', 'A', 'a', "a");
        Assert.False(router.HandleNativeKey(in key));
        router.HandleKeyDown(65);
        router.HandleChar('a');
        Assert.Equal(1, ordinary.Keys);
        Assert.Equal("a", ordinary.Text);
        router.FocusedControl = disabled;
        Assert.False(router.HandleNativeKey(in key));
        Assert.Empty(disabled.Keys);
    }

    private sealed class CapturingControl : Control
    {
        protected internal override bool CapturesNativeInput => true;
        public List<NativeKeyEvent> Keys { get; } = [];
        public List<TextInputEvent> Text { get; } = [];
        public int LegacyKeys,
            LegacyCharacters;

        protected internal override void OnNativeKey(in NativeKeyEvent key) => Keys.Add(key);

        protected internal override void OnTextInput(TextInputEvent text) => Text.Add(text);

        protected internal override bool OnKeyDown(int keyCode)
        {
            LegacyKeys++;
            return true;
        }

        protected internal override void OnChar(char value) => LegacyCharacters++;
    }

    private sealed class OrdinaryControl : Control
    {
        public int Keys;
        public string Text = "";

        protected internal override bool OnKeyDown(int keyCode)
        {
            Keys++;
            return true;
        }

        protected internal override void OnChar(char value) => Text += value;
    }
}

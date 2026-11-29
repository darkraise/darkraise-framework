namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("UiZoom")]
public class HotkeyInputTests : IDisposable
{
    private const int Ctrl = 0x11;
    private const int KeyK = 0x4B;
    private const int KeyS = 0x53;
    private readonly HashSet<int> _held = [];
    private TimeSpan _now = TimeSpan.Zero;

    public HotkeyInputTests()
    {
        ThemeManager.Initialize();
        InputState.KeyDownOverrideForTest = vk => _held.Contains(vk);
    }

    public void Dispose()
    {
        InputState.KeyDownOverrideForTest = _ => false;
        GC.SuppressFinalize(this);
    }

    private HotkeyInput Make(HotkeyInputMode mode = HotkeyInputMode.Default)
    {
        var input = new HotkeyInput { Mode = mode };
        input.Clock = () => _now;
        return input;
    }

    private void Press(HotkeyInput input, params int[] keys)
    {
        foreach (int key in keys)
        {
            _held.Add(key);
            input.OnKeyDown(key);
        }
        for (int i = keys.Length - 1; i >= 0; i--)
        {
            _held.Remove(keys[i]);
            input.OnKeyUp(keys[i]);
        }
    }

    private static KeySequence CtrlS => new(new KeyChord(KeyS, true, false, false));

    private sealed class CharGrabbingMenu : IKeyboardNavigableOverlay
    {
        public int Chars;

        public bool IsMenuKeyboardTarget => true;

        public Control? DismissForEscape() => null;

        public bool HandleNavigationKey(int keyCode) => false;

        public bool HandleNavigationChar(char c)
        {
            Chars++;
            return true;
        }
    }

    private (Window Window, InputRouter Router, HotkeyInput Input) Hosted()
    {
        var window = new Window { IsVisualNode = true };
        var input = Make();
        window.Add(input);
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.SetFocus(input);
        return (window, router, input);
    }

    [Fact]
    public void DetachingARecordingInputEndsTheRecording()
    {
        var (window, _, input) = Hosted();
        input.StartRecording();

        window.Detach(input);

        Assert.False(input.IsRecording);
    }

    [Fact]
    public void TypedCharactersReachTheRecordingInputBeforeAnOpenMenu()
    {
        var (_, router, input) = Hosted();
        var menu = new CharGrabbingMenu();
        input.StartRecording();
        router.PushOverlay(menu);

        router.HandleChar('a');

        Assert.Equal(0, menu.Chars);
    }

    [Fact]
    public void ChangingModeWhileRecordingCancelsTheRecording()
    {
        var input = Make(HotkeyInputMode.Sequence);
        input.StartRecording();
        _held.Add(Ctrl);
        input.OnKeyDown(Ctrl);
        input.OnKeyDown(KeyK);

        input.Mode = HotkeyInputMode.Default;

        Assert.False(input.IsRecording);
        Assert.Null(input.Value);
    }

    [Fact]
    public void AWidePlaceholderWidensTheField()
    {
        const string placeholder = "Press the shortcut that opens the command palette";
        var input = new HotkeyInput { Placeholder = placeholder };

        var size = input.Measure(new Win32UI.Layout.Size(4000, 100));

        float text = Graphics.ThemeRenderer.MeasureText(placeholder, ThemeManager.Current.FontSizeMd).Width;
        Assert.True(size.Width >= text + 2 * ThemeManager.Current.SpacingSm, $"{size.Width} < {text}");
    }

    [Fact]
    public void EnterStartsRecordingAndTabPassesWhileIdle()
    {
        var input = Make();

        Assert.False(input.WantsTabKey);
        input.OnKeyDown(VirtualKeys.Return);

        Assert.True(input.IsRecording);
        Assert.True(input.WantsTabKey);
        Assert.True(input.YieldsPreviewChords);
    }

    [Fact]
    public void TheStartingEnterIsNotRecorded()
    {
        var input = Make();

        input.OnKeyDown(VirtualKeys.Return);
        input.OnKeyUp(VirtualKeys.Return);

        Assert.True(input.IsRecording);
        Assert.Null(input.Value);
    }

    [Fact]
    public void SpaceStartsRecording_AndItsReleaseIsNotRecorded()
    {
        var input = Make();

        input.OnKeyDown(VirtualKeys.Space);
        input.OnKeyUp(VirtualKeys.Space);

        Assert.True(input.IsRecording);
        Assert.Null(input.Value);
    }

    [Fact]
    public void AChordCommitsAndRaisesValueChanged()
    {
        int changed = 0;
        var input = Make();
        input.ValueChanged += () => changed++;

        input.StartRecording();
        Press(input, Ctrl, KeyS);

        Assert.Equal(CtrlS, input.Value);
        Assert.False(input.IsRecording);
        Assert.Equal(1, changed);
    }

    [Fact]
    public void EveryCommitRaisesRecorded_EvenWhenTheValueIsUnchanged()
    {
        var recorded = new List<KeySequence>();
        int changed = 0;
        var input = Make();
        input.Recorded += recorded.Add;
        input.ValueChanged += () => changed++;

        input.StartRecording();
        Press(input, Ctrl, KeyS);
        input.StartRecording();
        Press(input, Ctrl, KeyS);
        input.Value = null;

        Assert.Equal([CtrlS, CtrlS], recorded);
        Assert.Equal(2, changed);
    }

    [Fact]
    public void ModifiersAloneCancelAndKeepTheOldValue()
    {
        var input = Make();
        input.Value = CtrlS;

        input.StartRecording();
        Press(input, Ctrl);

        Assert.False(input.IsRecording);
        Assert.Equal(CtrlS, input.Value);
    }

    [Fact]
    public void EscapeCancelsAndKeepsTheOldValue()
    {
        var input = Make();
        input.Value = CtrlS;

        input.StartRecording();
        Press(input, VirtualKeys.Escape);

        Assert.False(input.IsRecording);
        Assert.Equal(CtrlS, input.Value);
    }

    [Fact]
    public void ChordRequiredRejectsABareKeyAndKeepsListening()
    {
        var input = Make(HotkeyInputMode.ChordRequired);

        input.StartRecording();
        Press(input, KeyS);

        Assert.True(input.IsRecording);
        Assert.NotNull(input.ErrorForTest);
        Assert.Null(input.Value);
    }

    [Fact]
    public void SequenceTakesASecondChord()
    {
        var input = Make(HotkeyInputMode.Sequence);

        input.StartRecording();
        Press(input, Ctrl, KeyK);
        Assert.True(input.IsRecording);
        Press(input, Ctrl, KeyS);

        Assert.Equal(
            new KeySequence(new KeyChord(KeyK, true, false, false), new KeyChord(KeyS, true, false, false)),
            input.Value
        );
    }

    [Fact]
    public void SequenceTimeoutCommitsTheFirstChord()
    {
        var input = Make(HotkeyInputMode.Sequence);

        input.StartRecording();
        Press(input, Ctrl, KeyK);
        _now = TimeSpan.FromSeconds(2);
        input.TickForTest();

        Assert.Equal(new KeySequence(new KeyChord(KeyK, true, false, false)), input.Value);
        Assert.False(input.IsRecording);
    }

    [Fact]
    public void ALateSecondStrokeCommitsTheFirstChordOnce_WithoutAFrameTick()
    {
        int changed = 0;
        var input = Make(HotkeyInputMode.Sequence);
        input.ValueChanged += () => changed++;

        input.StartRecording();
        Press(input, Ctrl, KeyK);
        _now = TimeSpan.FromSeconds(2);
        Press(input, Ctrl, KeyS);

        Assert.Equal(new KeySequence(new KeyChord(KeyK, true, false, false)), input.Value);
        Assert.False(input.IsRecording);
        Assert.Equal(1, changed);
    }

    [Theory]
    [InlineData(VirtualKeys.Delete)]
    [InlineData(VirtualKeys.Back)]
    public void DeleteAndBackspaceClearAnIdleValue(int key)
    {
        int changed = 0;
        var input = Make();
        input.Value = CtrlS;
        input.ValueChanged += () => changed++;

        input.OnKeyDown(key);

        Assert.Null(input.Value);
        Assert.Equal(1, changed);
    }

    [Fact]
    public void ClickingTheClearGlyphClearsTheValueWithoutRecording()
    {
        int changed = 0;
        var input = Make();
        input.Value = CtrlS;
        input.ValueChanged += () => changed++;
        input.ArrangeOverride(new Win32UI.Layout.Rectangle(0, 0, 200, 32));
        input.IsHovered = true;
        input.PaintForTest(new RecordingDrawingContext());
        // The 16 px clear slot sits SpacingSm in from the right edge, vertically centred.
        int glyphX = 200 - ThemeManager.Current.SpacingSm - 8;

        input.OnMouseDown(MouseButton.Left, glyphX, 16);

        Assert.Null(input.Value);
        Assert.False(input.IsRecording);
        Assert.Equal(1, changed);
    }

    [Fact]
    public void AConflictSetsTheOwnerAndTheMessage()
    {
        var input = Make();
        input.ConflictCheck = sequence => sequence.First.KeyCode == KeyS ? "Save" : null;

        input.StartRecording();
        Press(input, Ctrl, KeyS);

        Assert.Equal("Save", input.ConflictOwner);
        Assert.Equal("Ctrl+S is already used by Save.", input.ConflictMessage);
    }

    [Fact]
    public void BindingTheCheckAfterTheValueReevaluatesTheConflict()
    {
        var input = Make();
        input.Value = CtrlS;

        input.ConflictCheck = sequence => sequence == CtrlS ? "Save" : null;

        Assert.Equal("Save", input.ConflictOwner);
        Assert.Equal("Ctrl+S is already used by Save.", input.ConflictMessage);

        input.ConflictCheck = null;

        Assert.Null(input.ConflictOwner);
        Assert.Null(input.ConflictMessage);
    }

    [Fact]
    public void LosingFocusCancels()
    {
        var input = Make();

        input.StartRecording();
        input.OnLostFocus();

        Assert.False(input.IsRecording);
    }

    [Fact]
    public void AnInterruptionCancels()
    {
        var input = Make();

        input.StartRecording();
        input.OnYieldInterrupted();

        Assert.False(input.IsRecording);
    }

    [Fact]
    public void StartingFromOutsideMovesFocusToTheInput()
    {
        var window = new Window { IsVisualNode = true };
        var record = new Button { Text = "Record" };
        var input = Make();
        window.Add(record);
        window.Add(input);
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.SetFocus(record);

        input.StartRecording();

        Assert.True(input.IsRecording);
        Assert.Same(input, router.FocusedControl);
        Assert.True(input.YieldsPreviewChords);
    }

    [Fact]
    public void StartingFromOutsideRecordsTheNextKeyInsteadOfTheButton()
    {
        var window = new Window { IsVisualNode = true };
        var record = new Button { Text = "Record" };
        var input = Make();
        window.Add(record);
        window.Add(input);
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.SetFocus(record);
        input.StartRecording();
        _held.Add(Ctrl);
        _held.Add(KeyS);

        router.HandleKeyDown(Ctrl);
        router.HandleKeyDown(KeyS);
        router.HandleKeyUp(KeyS);
        router.HandleKeyUp(Ctrl);

        Assert.Equal(CtrlS, input.Value);
    }

    [Fact]
    public void DisabledDoesNotStart()
    {
        var input = Make();
        input.Enabled = false;

        input.StartRecording();

        Assert.False(input.IsRecording);
    }
}

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Triggers;

namespace Darkraise.Win32UI.Tests.Automation.Triggers;

// The default resolver asks the operating system, unlike the fake the other autotext tests pass.
// Serial with CodeDisplayAltGrTests: each unloads the layouts it loaded, which would pull one from under the other.
[Collection("ThemeManager")]
public sealed class TriggerEnvironmentTypedCharTests : IDisposable
{
    const string Us = "00000409";
    const string German = "00000407";

    // Each layout is loaded into this process, not added to the user's input languages, and unloaded afterwards
    // unless it was loaded already, so the rows below hold whichever layout this machine types with.
    readonly nint[] _alreadyLoaded = KeyboardLayouts();
    readonly List<nint> _loaded = [];

    public void Dispose()
    {
        foreach (var layout in _loaded.Where(layout => !_alreadyLoaded.Contains(layout)))
            UnloadKeyboardLayout(layout);
    }

    nint Layout(string id)
    {
        var layout = LoadKeyboardLayoutW(id, 0);
        Assert.NotEqual(0, layout);
        _loaded.Add(layout);
        return layout;
    }

    [Fact]
    public void TheDefaultResolver_ReadsALetterKeyAsTheLetterTheLayoutGives()
    {
        var typed = TriggerEnvironment.Default.TypedChar(new KeyboardHookData(KeyCode.A, 0x1E, false, false));

        Assert.True(typed is { } c && char.IsLetter(c), $"the A key resolved to {typed?.ToString() ?? "no character"}");
    }

    [Fact]
    public void TheDefaultResolver_ReadsNoCharacterForAKeyThatTypesNone()
    {
        Assert.Null(TriggerEnvironment.Default.TypedChar(new KeyboardHookData(KeyCode.F1, 0x3B, false, false)));
    }

    const uint ScanA = 0x1E;
    const uint ScanD1 = 0x02;
    const uint ScanBack = 0x0E;
    const uint ScanQ = 0x10;

    char? Resolve(KeyCode key, uint scanCode, bool capsLock = false, params KeyCode[] down) =>
        ResolveIn(Us, key, scanCode, capsLock, down);

    char? ResolveIn(string layout, KeyCode key, uint scanCode, bool capsLock = false, params KeyCode[] down) =>
        TriggerEnvironment.ResolveTypedChar(
            new KeyboardHookData(key, scanCode, false, false),
            down.Contains,
            capsLock,
            Layout(layout)
        );

    [Fact]
    public void Shift_AndCapsLock_EachTypeTheCapital_AndTogetherTheSmallLetter()
    {
        Assert.True(Resolve(KeyCode.A, ScanA) is { } plain && char.IsLower(plain), $"A gave {Resolve(KeyCode.A, ScanA)}");
        Assert.True(Resolve(KeyCode.A, ScanA, false, KeyCode.Shift, KeyCode.LShift) is { } shifted && char.IsUpper(shifted));
        Assert.True(Resolve(KeyCode.A, ScanA, capsLock: true) is { } caps && char.IsUpper(caps));
        Assert.True(Resolve(KeyCode.A, ScanA, true, KeyCode.Shift, KeyCode.LShift) is { } both && char.IsLower(both));
    }

    [Fact]
    public void Shift_ChangesWhatADigitKeyTypes() =>
        Assert.NotEqual(Resolve(KeyCode.D1, ScanD1), Resolve(KeyCode.D1, ScanD1, false, KeyCode.Shift, KeyCode.LShift));

    [Theory]
    [InlineData(KeyCode.Control, KeyCode.LControl)]
    [InlineData(KeyCode.Alt, KeyCode.LAlt)]
    [InlineData(KeyCode.LWin, KeyCode.LWin)]
    public void AKeyPressedWithCtrlAltOrWin_TypesNoCharacter(KeyCode modifier, KeyCode side) =>
        Assert.Null(Resolve(KeyCode.A, ScanA, false, modifier, side));

    // AltGr arrives as Ctrl+Alt (right Alt with left Ctrl).
    [Fact]
    public void CtrlAndAltTogether_TypeWhatTheLayoutGivesForAltGr() =>
        Assert.Equal(
            '@',
            ResolveIn(German, KeyCode.Q, ScanQ, false, KeyCode.Control, KeyCode.LControl, KeyCode.Alt, KeyCode.RAlt)
        );

    [Fact]
    public void Backspace_TypesNoCharacter() => Assert.Null(Resolve(KeyCode.Back, ScanBack));

    static readonly nint HookThreadLayout = 0x04090409;
    static readonly nint ForegroundThreadLayout = 0x04070407;
    const nint ForegroundWindow = 0x1234;
    const uint ForegroundThread = 77;

    static nint LayoutOfThread(uint thread) =>
        thread switch
        {
            0 => HookThreadLayout,
            ForegroundThread => ForegroundThreadLayout,
            _ => 0,
        };

    [Fact]
    public void TheForegroundWindowsThreadsLayout_IsTheOneChosen() =>
        Assert.Equal(
            ForegroundThreadLayout,
            TriggerEnvironment.ForegroundLayout(
                ForegroundWindow,
                window => window == ForegroundWindow ? ForegroundThread : 0,
                LayoutOfThread
            )
        );

    [Fact]
    public void WithoutAForegroundWindow_TheHookThreadsLayoutIsChosen() =>
        Assert.Equal(
            HookThreadLayout,
            TriggerEnvironment.ForegroundLayout(
                0,
                _ => throw new InvalidOperationException("there is no window to ask"),
                LayoutOfThread
            )
        );

    [Fact]
    public void WhenTheForegroundThreadHasNoLayout_TheHookThreadsLayoutIsChosen() =>
        Assert.Equal(HookThreadLayout, TriggerEnvironment.ForegroundLayout(ForegroundWindow, _ => 99, LayoutOfThread));

    // The operating system's answer, read by hand before and after the call so a focus change in between cannot fail it.
    [Fact]
    public void TheCurrentLayout_IsTheForegroundThreadsOrTheHookThreads()
    {
        var before = LayoutByHand();
        var chosen = TriggerEnvironment.CurrentLayout();
        var after = LayoutByHand();

        Assert.True(chosen != 0 && (chosen == before || chosen == after), $"chose {chosen:X}, expected {before:X} or {after:X}");
    }

    static nint LayoutByHand()
    {
        var window = GetForegroundWindow();
        var layout = window == 0 ? 0 : GetKeyboardLayout(GetWindowThreadProcessId(window, out _));
        return layout != 0 ? layout : GetKeyboardLayout(0);
    }

    static nint[] KeyboardLayouts()
    {
        var layouts = new nint[GetKeyboardLayoutList(0, null)];
        _ = GetKeyboardLayoutList(layouts.Length, layouts);
        return layouts;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint LoadKeyboardLayoutW(string layout, uint flags);

    [DllImport("user32.dll")]
    static extern bool UnloadKeyboardLayout(nint layout);

    [DllImport("user32.dll")]
    static extern int GetKeyboardLayoutList(int count, nint[]? layouts);

    [DllImport("user32.dll")]
    static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll")]
    static extern nint GetKeyboardLayout(uint thread);
}

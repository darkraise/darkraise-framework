using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Triggers;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// Spec D3: on AltGr layouts a Ctrl+Alt letter the layout types is text, not a legacy Ctrl shortcut.
[Collection("ThemeManager")]
public sealed class CodeDisplayAltGrTests : IDisposable
{
    const string Us = "00000409";
    const string Polish = "00000415";

    readonly nint[] _alreadyLoaded = KeyboardLayouts();
    readonly List<nint> _loaded = [];

    public CodeDisplayAltGrTests() => ThemeManager.Initialize();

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

    CodeDisplay Editor(string layout)
    {
        var handle = Layout(layout);
        return new CodeDisplay
        {
            Code = "abc\ndef",
            KeyboardLayout = () => handle,
            ClipboardSet = _ => true,
        };
    }

    [Theory]
    [InlineData(0x41, false)] // AltGr+A types ą
    [InlineData(0x5A, false)] // AltGr+Z types ż
    [InlineData(0x41, true)] // AltGr+Shift+A types Ą
    public void OnPolish_ACtrlAltLetterTheLayoutTypes_IsNotClaimed_AndRunsNoCommand(int key, bool shift)
    {
        var editor = Editor(Polish);

        Assert.False(editor.HandleKey(key, ctrl: true, shift: shift, alt: true));
        Assert.Equal("abc\ndef", editor.Code);
        Assert.False(editor.HasSelection);
    }

    [Theory]
    [InlineData(Us)]
    [InlineData(Polish)]
    public void ShortcutsThatTypeNothing_StillRun(string layout)
    {
        var editor = Editor(layout);
        var copied = new List<string>();
        editor.ClipboardSet = text =>
        {
            copied.Add(text);
            return true;
        };

        Assert.True(editor.HandleKey(0x41, ctrl: true, shift: false)); // Ctrl+A: select all
        Assert.True(editor.HasSelection);
        Assert.True(editor.HandleKey(0x43, ctrl: true, shift: false)); // Ctrl+C
        Assert.True(editor.HandleKey(0x43, ctrl: true, shift: true)); // Ctrl+Shift+C still copies
        Assert.Equal(2, copied.Count);
        Assert.True(editor.HandleKey(0x26, ctrl: true, shift: false, alt: true)); // Ctrl+Alt+Up: add a caret above
    }

    [Fact]
    public void AltGrTypes_WithoutALayout_AnswersForTheCallingThreads()
    {
        var layout = Darkraise.Win32UI.Core.NativeMethods.GetKeyboardLayout(0);

        for (int key = 0x30; key <= 0x5A; key++)
            Assert.Equal(
                TypedCharResolver.AltGrTypes(key, shift: false, layout),
                TypedCharResolver.AltGrTypes(key, shift: false)
            );
    }

    [Fact]
    public void AltGrTypes_AnswersForTheLayoutItIsGiven()
    {
        var polish = Layout(Polish);
        var us = Layout(Us);

        Assert.True(TypedCharResolver.AltGrTypes(0x41, shift: false, polish));
        Assert.True(TypedCharResolver.AltGrTypes(0x41, shift: true, polish));
        Assert.False(TypedCharResolver.AltGrTypes(0x41, shift: false, us));
        Assert.False(TypedCharResolver.AltGrTypes(0x26, shift: false, polish)); // Up types nothing
    }

    static nint[] KeyboardLayouts()
    {
        var count = GetKeyboardLayoutList(0, null);
        var layouts = new nint[count];
        return layouts[..GetKeyboardLayoutList(count, layouts)];
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint LoadKeyboardLayoutW(string id, uint flags);

    [DllImport("user32.dll")]
    static extern bool UnloadKeyboardLayout(nint layout);

    [DllImport("user32.dll")]
    static extern int GetKeyboardLayoutList(int count, nint[]? layouts);
}

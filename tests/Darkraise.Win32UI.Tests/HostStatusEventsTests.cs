namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class HostStatusEventsTests
{
    const int Down = 0x28;
    const int Left = 0x25;
    const int Backspace = 0x08;

    public HostStatusEventsTests() => ThemeManager.Initialize();

    [Fact]
    public void LogView_RaisesLineSelected_WithTheWholeLine()
    {
        var log = new LogView();
        var longText = "Run r1 of 'f' failed: " + new string('x', 400);
        log.Append(new LogViewLine(LogViewLevel.Info, "first"));
        log.Append(new LogViewLine(LogViewLevel.Error, longText));
        var seen = new List<string>();
        log.LineSelected += (_, e) => seen.Add(e.Line.Text);

        Assert.True(log.OnKeyDown(Down));

        Assert.Equal([longText], seen);
    }

    [Fact]
    public void CodeDisplay_RaisesEditRefused_WhenReadOnlyBlocksTyping_AndReadOnlyCueDims()
    {
        var cd = new CodeDisplay { Code = "return;", ReadOnly = true };
        var refused = 0;
        cd.EditRefused += () => refused++;

        cd.TypeAtForTest(0, 0, 'x');

        Assert.Equal(1, refused);
        Assert.Equal("return;", cd.Code);
        cd.HandleKey(Left, ctrl: false, shift: false);
        Assert.Equal(1, refused);
        cd.HandleKey(Backspace, ctrl: false, shift: false);
        Assert.Equal(2, refused);
        Assert.Equal("return;", cd.Code);
        Assert.False(cd.IsReadOnlyVisual);
        cd.ReadOnlyCue = true;
        Assert.True(cd.IsReadOnlyVisual);
    }

    // A5: in a read-only editor, the Paste and Cut chords and the modified editing keys are refused edits.
    [Theory]
    [InlineData(0x56, true, false, false)] // Ctrl+V
    [InlineData(0x58, true, false, false)] // Ctrl+X
    [InlineData(0x08, true, false, false)] // Ctrl+Backspace
    [InlineData(0x2E, true, false, false)] // Ctrl+Delete
    [InlineData(0x2E, false, true, false)] // Shift+Delete
    [InlineData(0x0D, true, false, false)] // Ctrl+Enter
    [InlineData(0x08, false, false, true)] // Alt+Backspace
    public void ReadOnly_RefusesEditCommandsAndModifiedEditingKeys_Once(int key, bool ctrl, bool shift, bool alt)
    {
        var cd = new CodeDisplay
        {
            Code = "return;",
            ReadOnly = true,
            ClipboardSet = _ => true,
        };
        var refused = 0;
        cd.EditRefused += () => refused++;

        cd.HandleKey(key, ctrl, shift, alt);

        Assert.Equal(1, refused);
        Assert.Equal("return;", cd.Code);
    }

    // A5: a chord that would run no Paste or Cut is not a refused edit.
    [Theory]
    [InlineData(0x43, false)] // Ctrl+C
    [InlineData(0x41, false)] // Ctrl+A
    [InlineData(0x43, true)] // Ctrl+Shift+C
    public void ReadOnly_CopyAndSelectAll_AreNotRefused(int key, bool shift)
    {
        var cd = new CodeDisplay
        {
            Code = "return;",
            ReadOnly = true,
            ClipboardSet = _ => true,
        };
        var refused = 0;
        cd.EditRefused += () => refused++;

        cd.HandleKey(key, ctrl: true, shift);

        Assert.Equal(0, refused);
    }

    // A5: the installed keymap decides which chord pastes; a rebound Paste refuses on its new chord, not its old one.
    [Fact]
    public void ReadOnly_AReboundPaste_RefusesOnItsNewChordOnly()
    {
        var cd = new CodeDisplay
        {
            Code = "return;",
            ReadOnly = true,
            ClipboardSet = _ => true,
        };
        cd.ApplyBindings(
            CodeEditorPreset.Current,
            [new CodeEditorBinding(CodeEditorCommand.Paste, new KeySequence(KeyChord.Parse("Ctrl+Shift+P")))],
            new HashSet<CodeEditorCommand> { CodeEditorCommand.Paste }
        );
        var refused = 0;
        cd.EditRefused += () => refused++;

        cd.HandleKey(0x56, ctrl: true, shift: false); // Ctrl+V
        Assert.Equal(0, refused);
        cd.HandleKey(0x50, ctrl: true, shift: true); // Ctrl+Shift+P
        Assert.Equal(1, refused);
    }

    // A6: Tab moves focus in a read-only editor; it is not an edit.
    [Fact]
    public void ReadOnly_Tab_IsNotRefused_AndIsNotClaimed()
    {
        var cd = new CodeDisplay { Code = "return;", ReadOnly = true };
        var refused = 0;
        cd.EditRefused += () => refused++;

        Assert.False(cd.HandleKey(0x09, ctrl: false, shift: false));
        Assert.Equal(0, refused);
    }

    // A9: the editor reports the colour it paints, so its children pre-fill from it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CodeDisplay_PaintedBackground_IsSurfaceSunken(bool dark)
    {
        ThemeManager.SetTheme(dark ? AppTheme.Dark : AppTheme.Light);
        try
        {
            Assert.Equal(ThemeManager.Current.SurfaceSunken, new CodeDisplay().GetPaintedBackground());
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }
}

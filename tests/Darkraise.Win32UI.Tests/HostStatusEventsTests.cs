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
}

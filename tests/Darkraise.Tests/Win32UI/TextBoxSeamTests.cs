namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class TextBoxSeamTests
{
    public TextBoxSeamTests() => ThemeManager.Initialize();

    private sealed class ProbeBox : TextBox
    {
        public uint Style => BuildEditStyle();
        public bool Multi => IsMultiline;
    }

    private const uint ES_MULTILINE = 0x0004;
    private const uint ES_AUTOHSCROLL = 0x0080;

    [Fact]
    public void TextBox_default_is_single_line_autohscroll()
    {
        var box = new ProbeBox();
        Assert.False(box.Multi);
        Assert.Equal(0u, box.Style & ES_MULTILINE);
        Assert.Equal(ES_AUTOHSCROLL, box.Style & ES_AUTOHSCROLL);
    }

    [Theory]
    // single-line: Enter always submits, regardless of modifiers
    [InlineData(false, false, false, false, true)]
    [InlineData(false, true, true, false, true)]
    // default multi-line (SubmitOnEnter=false): only Ctrl+Enter submits
    [InlineData(true, false, false, false, false)]
    [InlineData(true, false, false, true, true)]
    [InlineData(true, false, true, false, false)]
    // chat multi-line (SubmitOnEnter=true): Enter submits, Shift+Enter does not
    [InlineData(true, true, false, false, true)]
    [InlineData(true, true, true, false, false)]
    public void EnterSubmits_truth_table(bool multiline, bool submitOnEnter, bool shift, bool ctrl, bool expected) =>
        Assert.Equal(expected, TextBox.EnterSubmits(multiline, submitOnEnter, shift, ctrl));

    [Fact]
    public void ShowClearButton_defaults_off() => Assert.False(new TextBox().ShowClearButton);

    [Theory]
    [InlineData(true, "hi", false, true)] // shown: enabled, has text, editable
    [InlineData(false, "hi", false, false)] // off
    [InlineData(true, "", false, false)] // empty
    [InlineData(true, "hi", true, false)] // read-only
    public void ClearButtonVisible_reflects_state(bool show, string text, bool readOnly, bool expected)
    {
        var box = new TextBox
        {
            ShowClearButton = show,
            Text = text,
            IsReadOnly = readOnly,
        };
        Assert.Equal(expected, box.ClearButtonVisible);
    }

    [Fact]
    public void Clicking_clear_empties_text_and_fires_TextChanged()
    {
        var box = new TextBox { ShowClearButton = true, Text = "hello" };
        string? fired = null;
        box.TextChanged += t => fired = t;
        box.ClickClearForTest();
        Assert.Equal("", box.Text);
        Assert.Equal("", fired);
    }
}

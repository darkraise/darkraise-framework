namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls.Editing;

public class InlineTextEditorTests
{
    [Fact]
    public void Ctor_SeedsTextAndCaretAtEnd()
    {
        var e = new InlineTextEditor("Ada");
        Assert.Equal("Ada", e.Text);
        Assert.Equal(3, e.Caret);
    }

    [Fact]
    public void TypeChar_InsertsAtCaret()
    {
        var e = new InlineTextEditor("Ad");
        e.TypeChar('a');
        Assert.Equal("Ada", e.Text);
        Assert.Equal(3, e.Caret);
    }

    [Fact]
    public void TypeChar_InsertsInMiddle()
    {
        var e = new InlineTextEditor("Aa");
        e.HandleKey(0x25); // VK_LEFT → caret at 1
        e.TypeChar('d');
        Assert.Equal("Ada", e.Text);
        Assert.Equal(2, e.Caret);
    }

    [Fact]
    public void Backspace_DeletesBeforeCaret()
    {
        var e = new InlineTextEditor("Adaa");
        Assert.True(e.HandleKey(0x08)); // VK_BACK
        Assert.Equal("Ada", e.Text);
        Assert.Equal(3, e.Caret);
    }

    [Fact]
    public void Delete_DeletesAfterCaret()
    {
        var e = new InlineTextEditor("Adaa");
        e.HandleKey(0x24); // VK_HOME → caret 0
        Assert.True(e.HandleKey(0x2E)); // VK_DELETE
        Assert.Equal("daa", e.Text);
        Assert.Equal(0, e.Caret);
    }

    [Fact]
    public void CaretKeys_MoveAndClamp()
    {
        var e = new InlineTextEditor("ab");
        e.HandleKey(0x24); // HOME
        Assert.Equal(0, e.Caret);
        Assert.True(e.HandleKey(0x25)); // LEFT clamps at 0
        Assert.Equal(0, e.Caret);
        e.HandleKey(0x23); // END
        Assert.Equal(2, e.Caret);
        Assert.True(e.HandleKey(0x27)); // RIGHT clamps at end
        Assert.Equal(2, e.Caret);
    }

    [Fact]
    public void HandleKey_ReturnsFalseForUnhandledKeys()
    {
        var e = new InlineTextEditor("ab");
        Assert.False(e.HandleKey(0x0D)); // VK_RETURN is the grid's, not the editor's
        Assert.False(e.HandleKey(0x09)); // VK_TAB likewise
    }
}

using Darkraise.Win32UI.Automation.Dialog;

namespace Darkraise.Win32UI.Tests.Automation.Os;

public class DialogEnumTests
{
    [Fact]
    public void DialogResult_HasExpectedValues()
    {
        Assert.Equal(0, (int)DialogResult.None);
        Assert.Equal(1, (int)DialogResult.Ok);
        Assert.Equal(2, (int)DialogResult.Cancel);
        Assert.Equal(3, (int)DialogResult.Yes);
        Assert.Equal(4, (int)DialogResult.No);
        Assert.Equal(5, (int)DialogResult.Retry);
        Assert.Equal(6, (int)DialogResult.Abort);
        Assert.Equal(7, (int)DialogResult.Ignore);
    }

    [Fact]
    public void DialogButtons_HasExpectedValues()
    {
        Assert.Equal(0, (int)DialogButtons.Ok);
        Assert.Equal(1, (int)DialogButtons.OkCancel);
        Assert.Equal(2, (int)DialogButtons.YesNo);
        Assert.Equal(3, (int)DialogButtons.YesNoCancel);
        Assert.Equal(4, (int)DialogButtons.RetryCancel);
        Assert.Equal(5, (int)DialogButtons.AbortRetryIgnore);
    }

    [Fact]
    public void DialogIcon_HasExpectedValues()
    {
        Assert.Equal(0, (int)DialogIcon.None);
        Assert.Equal(1, (int)DialogIcon.Info);
        Assert.Equal(2, (int)DialogIcon.Warning);
        Assert.Equal(3, (int)DialogIcon.Error);
        Assert.Equal(4, (int)DialogIcon.Question);
    }

    [Fact]
    public void FontInfo_RecordProperties()
    {
        var font = new FontInfo("Arial", 12, true, false, 0x000000);
        Assert.Equal("Arial", font.Name);
        Assert.Equal(12, font.Size);
        Assert.True(font.Bold);
        Assert.False(font.Italic);
        Assert.Equal(0u, font.Color);
    }

    [Fact]
    public void FontInfo_Equality()
    {
        var a = new FontInfo("Consolas", 10, false, true, 0xFF0000);
        var b = new FontInfo("Consolas", 10, false, true, 0xFF0000);
        Assert.Equal(a, b);
    }

    [Fact]
    public void FontInfo_Inequality()
    {
        var a = new FontInfo("Arial", 12, true, false, 0);
        var b = new FontInfo("Arial", 14, true, false, 0);
        Assert.NotEqual(a, b);
    }
}

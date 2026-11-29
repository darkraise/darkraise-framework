namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>A Mono field paints its text in the mono family and hit-tests by that family's advances.</summary>
[Collection("ThemeManager")]
public class TextBoxMonoTests
{
    public TextBoxMonoTests() => ThemeManager.Initialize();

    private static TextBox Box(string text, bool mono) =>
        new()
        {
            Width = 600,
            Height = 36,
            Text = text,
            Mono = mono,
        };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheText_PaintsInTheMonoFamily_OnlyWhenMono(bool mono)
    {
        var box = Box("Ctrl+S Enter", mono);
        var ctx = new RecordingDrawingContext();

        box.OnPaint(new PaintEventArgs(ctx, new Rectangle(0, 0, box.Width, box.Height)));

        var text = Assert.Single(ctx.Texts, t => t.Text == "Ctrl+S Enter");
        Assert.Equal(mono ? ThemeTokens.FontFamilyMono : ThemeManager.Current.FontFamily, text.FontFamily);
    }

    // Every character of a mono face advances alike, so narrow and wide letters reach the same index at the same x.
    [Fact]
    public void APress_FindsTheCharacterByMonoAdvances()
    {
        int x = 1 + TextBox.InnerTextPadding + 60;

        var narrow = Box("iiiiiiiiiiiiiiiiiiii", mono: true).CharIndexFromPointForTest(x, 18);
        var wide = Box("WWWWWWWWWWWWWWWWWWWW", mono: true).CharIndexFromPointForTest(x, 18);

        Assert.Equal(narrow, wide);
        Assert.InRange(narrow, 1, 19);
    }
}

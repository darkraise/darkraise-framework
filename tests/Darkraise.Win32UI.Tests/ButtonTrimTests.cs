namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public sealed class ButtonTrimTests
{
    public ButtonTrimTests() => ThemeManager.Initialize();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_long_caption_stays_inside_the_button_only_when_trimming_is_on(bool trim)
    {
        var button = new Button { Text = "Commit 1 file to " + new string('x', 80), TrimText = trim };
        var ctx = new RecordingDrawingContext();
        var content = new Rectangle(0, 0, 200, 28);

        button.PaintContentForTest(ctx, content);

        var text = ctx.Texts.Single(recorded => recorded.Text.StartsWith("Commit", StringComparison.Ordinal));
        Assert.Equal(trim, text.Trim);
        Assert.Equal(trim, text.X >= content.X && text.X + text.W <= content.X + content.Width + 1);
    }
}

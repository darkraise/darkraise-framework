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

    [Theory]
    [InlineData(ButtonSize.Sm)]
    [InlineData(ButtonSize.Md)]
    [InlineData(ButtonSize.Lg)]
    public void A_trimmed_caption_keeps_the_buttons_horizontal_padding_on_both_sides(ButtonSize size)
    {
        var button = new Button
        {
            Text = "Commit 1 file to " + new string('x', 80),
            TrimText = true,
            Size = size,
        };
        var tokens = ThemeManager.Current;
        int padX = size switch
        {
            ButtonSize.Sm => tokens.ButtonPaddingXSm,
            ButtonSize.Lg => tokens.ButtonPaddingXLg,
            _ => tokens.ButtonPaddingX,
        };
        var ctx = new RecordingDrawingContext();
        var content = new Rectangle(0, 0, 200, 28);

        button.PaintContentForTest(ctx, content);

        var text = ctx.Texts.Single(recorded => recorded.Text.StartsWith("Commit", StringComparison.Ordinal));
        Assert.True(text.X >= content.X + padX, $"text starts at {text.X}, padding {padX}");
        Assert.True(text.X + text.W <= content.X + content.Width - padX + 1, $"text ends at {text.X + text.W}, padding {padX}");
    }
}

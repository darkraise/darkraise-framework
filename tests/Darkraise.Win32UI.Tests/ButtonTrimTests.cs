namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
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
            // No border, so the content area painted into is the whole button.
            Variant = ButtonVariant.Primary,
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

    // A trimming label has no pixel to spare: the fraction of its width is rounded up, not dropped.
    [Fact]
    public void A_trimming_button_is_wide_enough_for_its_whole_caption_and_padding()
    {
        foreach (var caption in new[] { "Commit merge", "Commit 1 file", "Amend last commit" })
        {
            var button = new Button { Text = caption, TrimText = true };
            var tokens = ThemeManager.Current;
            float text = Graphics.ThemeRenderer.MeasureText(caption, tokens.FontSizeBody, tokens.FontWeightBold).Width;

            int width = button.Measure(new Size(1000, 100)).Width;

            Assert.True(width >= text + (tokens.ButtonPaddingX * 2), $"{width} px for '{caption}' of {text} px");
        }
    }

    // A border narrows the content area but is no part of the measured width, so it must not cost the label room: the
    // neutral disabled look gives a Primary button a border it has at no other time.
    [Theory]
    [InlineData(ButtonVariant.Primary, true)]
    [InlineData(ButtonVariant.Primary, false)]
    [InlineData(ButtonVariant.Secondary, true)]
    public void A_caption_the_button_was_measured_for_is_not_trimmed(ButtonVariant variant, bool enabled)
    {
        ThemeManager.Initialize(disabledPrimaryLook: DisabledPrimaryLook.Neutral);
        try
        {
            var button = new Button
            {
                Text = "Commit 3 files",
                TrimText = true,
                Variant = variant,
                Enabled = enabled,
            };
            var size = button.Measure(new Size(1000, 100));
            var ctx = new RecordingDrawingContext();
            button.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));

            VisualTreeRenderer.Render(button, ctx, size.Width, size.Height);

            var caption = ctx.Texts.Single(recorded => recorded.Text == "Commit 3 files");
            int padX = ThemeManager.Current.ButtonPaddingX;
            Assert.True(caption.W >= size.Width - (padX * 2), $"{caption.W} px for a caption of {size.Width - (padX * 2)} px");
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }
}

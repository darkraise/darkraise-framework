namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ButtonTextColorTests
{
    public ButtonTextColorTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext Render(Button button)
    {
        button.IsVisualNode = true;
        var size = button.Measure(new Size(2000, 2000));
        button.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(button, ctx, button.Width, button.Height);
        return ctx;
    }

    private static Color LabelColor(Button button) => Render(button).Texts.Single(t => t.Text == button.Text).Color;

    [Fact]
    public void NoTextColor_KeepsTheVariantForeground()
    {
        var button = new Button { Text = "12", Variant = ButtonVariant.Ghost };
        Assert.Equal(ThemeManager.Current.Foreground, LabelColor(button));
    }

    [Fact]
    public void TextColor_PaintsTheLabelInThatThemeColor()
    {
        var button = new Button
        {
            Text = "12",
            Variant = ButtonVariant.Ghost,
            TextColor = ThemeColor.Primary,
        };
        Assert.Equal(ThemeManager.Current.Primary.Base, LabelColor(button));
    }

    [Fact]
    public void TextColor_LeavesTheIconOnTheVariantForeground()
    {
        var button = new Button
        {
            Text = "Add",
            Variant = ButtonVariant.Ghost,
            TextColor = ThemeColor.Primary,
        };
        Color seen = default;
        button.CustomIcon = (_, _, _, _, foreground) => seen = foreground;
        Render(button);
        Assert.Equal(ThemeManager.Current.Foreground, seen);
    }
}

namespace Darkraise.Win32UI.Tests;

using System.Reflection;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TextBoxPlaceholderTests
{
    public TextBoxPlaceholderTests() => ThemeManager.Initialize();

    private static TextBox Field(bool whileFocused = false) =>
        new()
        {
            Placeholder = "Search",
            PlaceholderWhileFocused = whileFocused,
            Width = 200,
            Height = 32,
        };

    private static bool PaintsPlaceholder(TextBox field)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(field, ctx, field.Width, field.Height);
        return ctx.Texts.Any(text => text.Text == "Search");
    }

    [Fact]
    public void PlaceholderWhileFocused_is_public()
    {
        var property = typeof(TextBox).GetProperty("PlaceholderWhileFocused", BindingFlags.Public | BindingFlags.Instance);

        Assert.NotNull(property);
        Assert.NotNull(property.GetSetMethod());
    }

    [Fact]
    public void By_default_focus_hides_the_placeholder()
    {
        using var field = Field();

        Assert.False(new TextBox().PlaceholderWhileFocused);
        Assert.True(PaintsPlaceholder(field));
        field.OnGotFocus();
        Assert.False(PaintsPlaceholder(field));
    }

    [Fact]
    public void When_asked_it_stays_under_focus_until_there_is_text()
    {
        using var field = Field(whileFocused: true);

        field.OnGotFocus();
        Assert.True(PaintsPlaceholder(field));
        field.TypeTextForHostTest("a");
        Assert.False(PaintsPlaceholder(field));
        field.TypeTextForHostTest("");
        Assert.True(PaintsPlaceholder(field));
    }

    [Fact]
    public void Setting_it_repaints_the_field_without_a_layout_and_the_same_value_does_nothing()
    {
        var window = WindowTreeFixture.Create();
        var field = Field();
        window.Add(field);
        window.TakePendingInvalidation();
        int layouts = window.InvalidateVisualCountForTest;

        field.PlaceholderWhileFocused = true;

        Assert.NotNull(window.PendingDirtyForTest);
        Assert.Equal(layouts, window.InvalidateVisualCountForTest);
        window.TakePendingInvalidation();
        field.PlaceholderWhileFocused = true;
        Assert.Null(window.PendingDirtyForTest);
    }
}

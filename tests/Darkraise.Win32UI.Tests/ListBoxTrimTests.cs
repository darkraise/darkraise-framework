namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public sealed class ListBoxTrimTests
{
    public ListBoxTrimTests() => ThemeManager.Initialize();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Default_rows_trim_their_text_only_when_opted_in(bool trim)
    {
        var lb = new ListBox
        {
            Width = 200,
            Height = 100,
            ItemHeight = 24,
            TrimItemText = trim,
        };
        lb.Items.Add(new string('x', 120));
        var ctx = new RecordingDrawingContext();

        lb.PaintContentForTest(ctx, new Rectangle(1, 1, 198, 98));

        Assert.Equal(trim, ctx.Texts.Single(text => text.Text.StartsWith("xxx", StringComparison.Ordinal)).Trim);
    }
}

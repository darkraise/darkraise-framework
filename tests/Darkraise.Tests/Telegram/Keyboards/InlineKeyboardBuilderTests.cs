using Darkraise.Telegram.Keyboards;

namespace Darkraise.Tests.Telegram.Keyboards;

public class InlineKeyboardBuilderTests
{
    [Fact]
    public void Build_SingleRow_CreatesCorrectMarkup()
    {
        var markup = new InlineKeyboardBuilder()
            .AddButton("Button 1", "cb1")
            .AddButton("Button 2", "cb2")
            .Build();

        Assert.Single(markup.InlineKeyboard);
        Assert.Equal(2, markup.InlineKeyboard[0].Length);
        Assert.Equal("Button 1", markup.InlineKeyboard[0][0].Text);
        Assert.Equal("cb1", markup.InlineKeyboard[0][0].CallbackData);
    }

    [Fact]
    public void Build_MultipleRows_CreatesCorrectMarkup()
    {
        var markup = new InlineKeyboardBuilder()
            .AddButton("Row1 Btn1", "r1b1")
            .AddButton("Row1 Btn2", "r1b2")
            .NewRow()
            .AddButton("Row2 Btn1", "r2b1")
            .Build();

        Assert.Equal(2, markup.InlineKeyboard.Length);
        Assert.Equal(2, markup.InlineKeyboard[0].Length);
        Assert.Single(markup.InlineKeyboard[1]);
    }

    [Fact]
    public void Build_WithUrlButton_SetsUrl()
    {
        var markup = new InlineKeyboardBuilder()
            .AddUrlButton("Visit", "https://example.com")
            .Build();

        Assert.Single(markup.InlineKeyboard);
        Assert.Equal("Visit", markup.InlineKeyboard[0][0].Text);
        Assert.Equal("https://example.com", markup.InlineKeyboard[0][0].Url);
        Assert.Null(markup.InlineKeyboard[0][0].CallbackData);
    }

    [Fact]
    public void Build_EmptyRowsAreFiltered()
    {
        var markup = new InlineKeyboardBuilder()
            .AddButton("Only", "only")
            .NewRow()
            .NewRow()
            .Build();

        Assert.Single(markup.InlineKeyboard);
    }

    [Fact]
    public void WithCallbackData_CreatesButton()
    {
        var button = InlineKeyboardButton.WithCallbackData("Click", "data");

        Assert.Equal("Click", button.Text);
        Assert.Equal("data", button.CallbackData);
        Assert.Null(button.Url);
    }

    [Fact]
    public void WithUrl_CreatesButton()
    {
        var button = InlineKeyboardButton.WithUrl("Link", "https://example.com");

        Assert.Equal("Link", button.Text);
        Assert.Equal("https://example.com", button.Url);
        Assert.Null(button.CallbackData);
    }
}

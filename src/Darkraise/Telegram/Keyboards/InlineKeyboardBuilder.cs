namespace Darkraise.Telegram.Keyboards;

public sealed class InlineKeyboardBuilder
{
    private readonly List<List<InlineKeyboardButton>> _rows = [];
    private List<InlineKeyboardButton> _currentRow = [];

    public InlineKeyboardBuilder()
    {
        _rows.Add(_currentRow);
    }

    public InlineKeyboardBuilder AddButton(string text, string callbackData)
    {
        _currentRow.Add(InlineKeyboardButton.WithCallbackData(text, callbackData));
        return this;
    }

    public InlineKeyboardBuilder AddUrlButton(string text, string url)
    {
        _currentRow.Add(InlineKeyboardButton.WithUrl(text, url));
        return this;
    }

    public InlineKeyboardBuilder AddButton(InlineKeyboardButton button)
    {
        _currentRow.Add(button);
        return this;
    }

    public InlineKeyboardBuilder NewRow()
    {
        _currentRow = [];
        _rows.Add(_currentRow);
        return this;
    }

    public InlineKeyboardMarkup Build()
    {
        var keyboard = _rows
            .Where(r => r.Count > 0)
            .Select(r => r.ToArray())
            .ToArray();
        return new InlineKeyboardMarkup(keyboard);
    }
}

using System.Text.Json.Serialization;

namespace Darkraise.Telegram.Keyboards;

public sealed class InlineKeyboardMarkup : IReplyMarkup
{
    [JsonPropertyName("inline_keyboard")]
    public InlineKeyboardButton[][] InlineKeyboard { get; set; } = [];

    public InlineKeyboardMarkup() { }

    public InlineKeyboardMarkup(InlineKeyboardButton[][] keyboard)
    {
        InlineKeyboard = keyboard;
    }
}

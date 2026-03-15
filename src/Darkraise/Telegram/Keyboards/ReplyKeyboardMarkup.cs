using System.Text.Json.Serialization;

namespace Darkraise.Telegram.Keyboards;

public sealed class ReplyKeyboardMarkup : IReplyMarkup
{
    [JsonPropertyName("keyboard")]
    public KeyboardButton[][] Keyboard { get; set; } = [];

    [JsonPropertyName("resize_keyboard")]
    public bool? ResizeKeyboard { get; set; }

    [JsonPropertyName("one_time_keyboard")]
    public bool? OneTimeKeyboard { get; set; }

    [JsonPropertyName("selective")]
    public bool? Selective { get; set; }
}

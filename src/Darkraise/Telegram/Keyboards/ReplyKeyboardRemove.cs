using System.Text.Json.Serialization;

namespace Darkraise.Telegram.Keyboards;

public sealed class ReplyKeyboardRemove : IReplyMarkup
{
    [JsonPropertyName("remove_keyboard")]
    public bool RemoveKeyboard { get; set; } = true;

    [JsonPropertyName("selective")]
    public bool? Selective { get; set; }
}

using System.Text.Json.Serialization;

namespace Darkraise.Telegram.Keyboards;

public sealed class KeyboardButton
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = "";

    [JsonPropertyName("request_contact")]
    public bool? RequestContact { get; set; }

    [JsonPropertyName("request_location")]
    public bool? RequestLocation { get; set; }
}

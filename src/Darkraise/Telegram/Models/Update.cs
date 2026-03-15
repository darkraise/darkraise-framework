using System.Text.Json.Serialization;

namespace Darkraise.Telegram.Models;

public sealed class Update
{
    [JsonPropertyName("update_id")]
    public int UpdateId { get; set; }

    [JsonPropertyName("message")]
    public Message? Message { get; set; }

    [JsonPropertyName("edited_message")]
    public Message? EditedMessage { get; set; }

    [JsonPropertyName("callback_query")]
    public CallbackQuery? CallbackQuery { get; set; }

    [JsonPropertyName("channel_post")]
    public Message? ChannelPost { get; set; }
}

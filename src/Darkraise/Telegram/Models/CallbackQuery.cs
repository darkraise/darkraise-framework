using System.Text.Json.Serialization;

namespace Darkraise.Telegram.Models;

public sealed class CallbackQuery
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("from")]
    public User From { get; set; } = new();

    [JsonPropertyName("message")]
    public Message? Message { get; set; }

    [JsonPropertyName("data")]
    public string? Data { get; set; }
}

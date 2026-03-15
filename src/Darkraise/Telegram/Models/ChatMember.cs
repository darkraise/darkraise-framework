using System.Text.Json.Serialization;

namespace Darkraise.Telegram.Models;

public sealed class ChatMember
{
    [JsonPropertyName("user")]
    public User User { get; set; } = new();

    [JsonPropertyName("status")]
    public string Status { get; set; } = "";
}

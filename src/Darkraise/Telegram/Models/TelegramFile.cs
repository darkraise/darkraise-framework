using System.Text.Json.Serialization;

namespace Darkraise.Telegram.Models;

public sealed class TelegramFile
{
    [JsonPropertyName("file_id")]
    public string FileId { get; set; } = "";

    [JsonPropertyName("file_unique_id")]
    public string FileUniqueId { get; set; } = "";

    [JsonPropertyName("file_size")]
    public long? FileSize { get; set; }

    [JsonPropertyName("file_path")]
    public string? FilePath { get; set; }
}

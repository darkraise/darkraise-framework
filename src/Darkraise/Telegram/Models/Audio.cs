using System.Text.Json.Serialization;

namespace Darkraise.Telegram.Models;

public sealed class Audio
{
    [JsonPropertyName("file_id")]
    public string FileId { get; set; } = "";

    [JsonPropertyName("file_unique_id")]
    public string FileUniqueId { get; set; } = "";

    [JsonPropertyName("duration")]
    public int Duration { get; set; }

    [JsonPropertyName("performer")]
    public string? Performer { get; set; }

    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("file_size")]
    public long? FileSize { get; set; }
}

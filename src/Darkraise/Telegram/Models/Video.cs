using System.Text.Json.Serialization;

namespace Darkraise.Telegram.Models;

public sealed class Video
{
    [JsonPropertyName("file_id")]
    public string FileId { get; set; } = "";

    [JsonPropertyName("file_unique_id")]
    public string FileUniqueId { get; set; } = "";

    [JsonPropertyName("width")]
    public int Width { get; set; }

    [JsonPropertyName("height")]
    public int Height { get; set; }

    [JsonPropertyName("duration")]
    public int Duration { get; set; }

    [JsonPropertyName("file_size")]
    public long? FileSize { get; set; }
}

using System.Text.Json.Serialization;

namespace Darkraise.Telegram.Keyboards;

public sealed class ForceReply : IReplyMarkup
{
    [JsonPropertyName("force_reply")]
    public bool ForceReplyFlag { get; set; } = true;

    [JsonPropertyName("selective")]
    public bool? Selective { get; set; }
}

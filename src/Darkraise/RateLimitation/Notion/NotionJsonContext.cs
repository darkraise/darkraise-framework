using System.Text.Json.Serialization;
using Darkraise.RateLimitation.Notion.Models;

namespace Darkraise.RateLimitation.Notion;

internal sealed record DatabaseQueryRequest
{
    public NotionQueryFilter? Filter { get; init; }
}

internal sealed record NotionQueryFilter
{
    public string Property { get; init; } = string.Empty;
    public TitleEqualsFilter? Title { get; init; }
}

internal sealed record TitleEqualsFilter
{
    [JsonPropertyName("equals")]
    public string EqualsValue { get; init; } = string.Empty;
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
)]
[JsonSerializable(typeof(DatabaseQueryRequest))]
[JsonSerializable(typeof(NotionQueryFilter))]
[JsonSerializable(typeof(TitleEqualsFilter))]
[JsonSerializable(typeof(QueryResult))]
[JsonSerializable(typeof(Page))]
[JsonSerializable(typeof(Parent))]
[JsonSerializable(typeof(Property))]
[JsonSerializable(typeof(IdNameProperty))]
[JsonSerializable(typeof(TitleProperty))]
[JsonSerializable(typeof(Models.Text))]
[JsonSerializable(typeof(DateProperty))]
internal sealed partial class NotionJsonContext : JsonSerializerContext;

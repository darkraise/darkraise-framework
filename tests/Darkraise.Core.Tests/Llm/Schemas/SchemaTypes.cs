using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Darkraise.Tests.Llm.Schemas;

internal enum FindingKind
{
    Spelling,
    Grammar,
}

internal sealed record Finding(
    [Description("The wrong words, exactly as in the text")] string Wrong,
    string Right,
    FindingKind Kind
);

internal struct Place
{
    public int Line { get; set; }
}

internal sealed record Everything(
    int Count,
    long? Total,
    double Share,
    float? Weight,
    decimal Price,
    bool IsNew,
    string Text,
    string? Note,
    DateTimeOffset At,
    DateOnly? Day,
    TimeOnly Time,
    Guid Id,
    Uri Link,
    TimeSpan Length,
    byte[] Data,
    FindingKind Kind,
    FindingKind? OtherKind,
    Finding First,
    Finding? Second,
    IReadOnlyList<int> Numbers,
    List<Finding>? Findings,
    Place Place,
    Place? OtherPlace,
    string Style = "plain"
)
{
    [Description("One of en, ru")]
    public required string Language { get; init; }
}

internal sealed class WithComputed
{
    public string First { get; set; } = "";

    public string Whole => First;

    public Dictionary<string, WithComputed> Index => new() { [First] = this };

    [JsonIgnore]
    public string Secret { get; set; } = "";

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Others { get; set; }
}

internal sealed class WithRequired
{
    public required string Text { get; init; }

    public required string? Note { get; init; }

    public required List<WithRequired.Item> Items { get; init; }

    internal sealed class Item
    {
        public required int? Number { get; init; }
    }
}

internal sealed class Percentage
{
    public Percentage(int value)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 100);
        Value = value;
    }

    public int Value { get; }
}

internal sealed record Tree(string Name, List<Tree> Children);

internal sealed record WithDictionary(Dictionary<string, string> Terms);

internal sealed record WithAnything(JsonElement Value);

internal sealed record WithObject(JsonObject Value);

internal sealed record WithUntyped(List<object> Values);

[JsonPolymorphic]
[JsonDerivedType(typeof(Circle), "circle")]
internal abstract class Shape;

internal sealed class Circle : Shape
{
    public int Radius { get; set; }
}

internal sealed record Drawing(Shape Shape);

internal interface INamed
{
    string Name { get; set; }
}

internal sealed record WithInterface(INamed Owner);

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(Everything))]
[JsonSerializable(typeof(List<Finding>))]
[JsonSerializable(typeof(Place?))]
[JsonSerializable(typeof(WithComputed))]
[JsonSerializable(typeof(WithRequired))]
[JsonSerializable(typeof(Percentage))]
[JsonSerializable(typeof(Tree))]
[JsonSerializable(typeof(WithDictionary))]
[JsonSerializable(typeof(WithAnything))]
[JsonSerializable(typeof(WithObject))]
[JsonSerializable(typeof(WithUntyped))]
[JsonSerializable(typeof(Drawing))]
[JsonSerializable(typeof(WithInterface))]
internal sealed partial class SchemaJson : JsonSerializerContext;

[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals,
    UseStringEnumConverter = true
)]
[JsonSerializable(typeof(Everything))]
[JsonSerializable(typeof(WithRequired))]
internal sealed partial class WebSchemaJson : JsonSerializerContext;

[JsonSerializable(typeof(Finding))]
internal sealed partial class NumberedEnumJson : JsonSerializerContext;

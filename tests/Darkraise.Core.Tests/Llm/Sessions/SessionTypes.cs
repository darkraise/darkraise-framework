using System.ComponentModel;
using System.Text.Json.Serialization;

namespace Darkraise.Tests.Llm.Sessions;

internal enum TemperatureUnit
{
    [JsonStringEnumMemberName("celsius")]
    Celsius,

    [JsonStringEnumMemberName("fahrenheit")]
    Fahrenheit,
}

// The arguments of get_current_weather in the function calling guide.
internal sealed record WeatherQuery(
    [Description("The city and state, e.g. San Francisco, CA")] string Location,
    TemperatureUnit? Unit = null
);

internal sealed record Weather(string Summary, int Degrees);

internal sealed record Correction(string Wrong, string Right, string? Note);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, UseStringEnumConverter = true)]
[JsonSerializable(typeof(WeatherQuery))]
[JsonSerializable(typeof(Weather))]
[JsonSerializable(typeof(Correction))]
[JsonSerializable(typeof(List<Correction>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class SessionJson : JsonSerializerContext;

using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Darkraise.Web.Networking;

namespace Darkraise.Browser.Model;

/// <summary>What <c>settings.json</c> holds. A name that is not known any more is no reason to lose the rest, so names are texts.</summary>
internal sealed record SettingsFile(
    string? Search = null,
    string? SearchAddress = null,
    bool? OpensLastTabs = null,
    string? DownloadFolder = null,
    bool? AsksWhereToSave = null,
    bool? RunsScripts = null,
    bool? SendsDoNotTrack = null,
    bool? ChecksRevocation = null,
    bool? ClearsOnExit = null,
    string? Theme = null,
    Dictionary<string, double>? Zooms = null
);

/// <summary>A download in <c>downloads.json</c>.</summary>
internal sealed record DownloadEntry(
    string Id,
    string Address,
    string Path,
    DateTimeOffset Started,
    DateTimeOffset? Ended,
    string State,
    string? Reason,
    long Received,
    long? Expected
);

/// <summary>Reads and writes the files of the profile.</summary>
[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(SettingsFile))]
[JsonSerializable(typeof(List<Bookmark>))]
[JsonSerializable(typeof(List<Visit>))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(List<DownloadEntry>))]
[JsonSerializable(typeof(List<WebCookie>))]
[JsonSerializable(typeof(List<StrictHost>))]
[JsonSerializable(typeof(Session))]
internal sealed partial class ProfileJson : JsonSerializerContext
{
    /// <summary>Gets the reader and writer. The files are read by nothing that takes a quote or a bracket for markup.</summary>
    public static ProfileJson Files { get; } =
        new(
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            }
        );

    /// <summary>Reads a value; null when the bytes are none.</summary>
    public static T? Read<T>(ReadOnlySpan<byte> bytes, JsonTypeInfo<T> type)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize(bytes, type);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Makes the bytes of a value.</summary>
    public static byte[] Write<T>(T value, JsonTypeInfo<T> type) => JsonSerializer.SerializeToUtf8Bytes(value, type);
}

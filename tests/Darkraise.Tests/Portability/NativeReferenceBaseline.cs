using System.Text;
using System.Text.Json;

namespace Darkraise.Tests.Portability;

internal static class NativeReferenceBaseline
{
    private const int SchemaVersion = 1;

    internal static IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        if (
            !root.TryGetProperty("schemaVersion", out JsonElement version)
            || version.ValueKind != JsonValueKind.Number
            || !version.TryGetInt32(out int number)
            || number != SchemaVersion
        )
            throw new InvalidDataException($"The native-reference baseline is not schema version {SchemaVersion}.");

        Dictionary<string, IReadOnlyDictionary<string, int>> files = new(StringComparer.Ordinal);
        foreach (JsonProperty file in root.GetProperty("files").EnumerateObject())
        {
            Dictionary<string, int> counts = new(StringComparer.Ordinal);
            foreach (JsonProperty category in file.Value.EnumerateObject())
                counts[category.Name] = category.Value.GetInt32();
            files[file.Name] = counts;
        }
        return files;
    }

    internal static string Serialize(IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> files)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = true, NewLine = "\n" }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", SchemaVersion);
            writer.WriteStartObject("files");
            foreach (
                KeyValuePair<string, IReadOnlyDictionary<string, int>> file in files.OrderBy(f => f.Key, StringComparer.Ordinal)
            )
            {
                KeyValuePair<string, int>[] counts = file
                    .Value.Where(category => category.Value != 0)
                    .OrderBy(category => category.Key, StringComparer.Ordinal)
                    .ToArray();
                if (counts.Length == 0)
                    continue;
                writer.WriteStartObject(file.Key);
                foreach (KeyValuePair<string, int> category in counts)
                    writer.WriteNumber(category.Key, category.Value);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n") + "\n";
    }

    internal static IReadOnlyList<string> Compare(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> baseline,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> measured
    )
    {
        List<string> lines = [];
        foreach (string file in baseline.Keys.Union(measured.Keys).Order(StringComparer.Ordinal))
        {
            IReadOnlyDictionary<string, int> before = baseline.GetValueOrDefault(file) ?? new Dictionary<string, int>();
            IReadOnlyDictionary<string, int> after = measured.GetValueOrDefault(file) ?? new Dictionary<string, int>();
            foreach (string category in before.Keys.Union(after.Keys).Order(StringComparer.Ordinal))
            {
                int b = before.GetValueOrDefault(category);
                int m = after.GetValueOrDefault(category);
                if (b != m)
                    lines.Add(
                        $"{file} {category}: baseline {b}, measured {m} ({(m > b ? "added native reference" : "lower the baseline")})"
                    );
            }
        }
        return lines;
    }
}

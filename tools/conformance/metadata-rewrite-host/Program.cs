using System.Globalization;
using System.Text.Json;
using Darkraise.Imaging.Metadata;
using Darkraise.IO;

// metadata-rewrite-host --rewrite SRC OUT EDIT.json [--replace-unreadable]: rewrites SRC's metadata into OUT through
// MetadataWriter.Rewrite. EDIT.json is {"ops": [{"op": "<MetadataEdit member name>", "args": [...]}]}: strings,
// numbers and arrays as JSON, byte[] as a hex string, ExifIfdKind and MetadataKinds by name, XmpProperty as
// {"simple": "..."}, {"uri": "..."}, {"langAlt": "..."} or {"bag"|"seq": [...]}, MetadataDateTime as an ISO 8601 string
// (its offset kept when it has one). Exit 0 prints the MetadataWriteResult as one JSON object; exit 1 prints
// "<exception type>: <message>" and leaves no OUT.
if (
    args is not ["--rewrite", var sourcePath, var outputPath, var editPath, .. var rest]
    || rest is not ([] or ["--replace-unreadable"])
)
{
    Console.Error.WriteLine("usage: metadata-rewrite-host --rewrite SRC OUT EDIT.json [--replace-unreadable]");
    return 2;
}

string temporary = outputPath + ".partial";
try
{
    MetadataEdit edit;
    using (var document = JsonDocument.Parse(File.ReadAllBytes(editPath)))
    {
        edit = EditParser.Parse(document.RootElement);
    }

    MetadataWriteResult result;
    using (IByteSource source = ByteSource.FromFile(sourcePath))
    using (var output = File.Create(temporary))
    {
        result = MetadataWriter.Rewrite(
            source,
            output,
            edit,
            new MetadataWriteOptions { ReplaceUnreadableBlocks = rest.Length == 1 }
        );
    }

    File.Move(temporary, outputPath, overwrite: true);
    Console.WriteLine(ResultJson.Write(result));
    return 0;
}
#pragma warning disable CA1031 // Every failure is reported as the host's exit 1.
catch (Exception e)
#pragma warning restore CA1031
{
    File.Delete(temporary);
    Console.WriteLine($"{e.GetType().FullName}: {e.Message}");
    return 1;
}

internal static class EditParser
{
    public static MetadataEdit Parse(JsonElement root)
    {
        var edit = new MetadataEdit();
        foreach (var op in root.GetProperty("ops").EnumerateArray())
        {
            string name = op.GetProperty("op").GetString()!;
            JsonElement[] a = op.TryGetProperty("args", out var list) ? [.. list.EnumerateArray()] : [];
            _ = name switch
            {
                "SetExifEntry" => edit.SetExifEntry(
                    Enum.Parse<ExifIfdKind>(a[0].GetString()!),
                    a[1].GetUInt16(),
                    a[2].GetUInt16(),
                    a[3].GetUInt32(),
                    Hex(a[4])
                ),
                "RemoveExifEntry" => edit.RemoveExifEntry(Enum.Parse<ExifIfdKind>(a[0].GetString()!), a[1].GetUInt16()),
                "SetXmpProperty" => edit.SetXmpProperty(a[0].GetString()!, a[1].GetString()!, Xmp(a[2])),
                "RemoveXmpProperty" => edit.RemoveXmpProperty(a[0].GetString()!, a[1].GetString()!),
                "SetXmpPacket" => edit.SetXmpPacket(Hex(a[0])),
                "SetIptc" => edit.SetIptc(a[0].GetByte(), a[1].GetByte(), Strings(a[2])),
                "RemoveIptc" => edit.RemoveIptc(a[0].GetByte(), a[1].GetByte()),
                "SetIccProfile" => edit.SetIccProfile(Hex(a[0])),
                "Remove" => edit.Remove(Enum.Parse<MetadataKinds>(a[0].GetString()!)),
                "RemoveThumbnail" => edit.RemoveThumbnail(),
                "SetThumbnail" => edit.SetThumbnail(Hex(a[0])),
                "SetDescription" => edit.SetDescription(a[0].GetString()!),
                "SetTitle" => edit.SetTitle(a[0].GetString()!),
                "SetCreators" => edit.SetCreators(Strings(a[0])),
                "SetCopyright" => edit.SetCopyright(a[0].GetString()!),
                "SetKeywords" => edit.SetKeywords(Strings(a[0])),
                "SetCaptureDate" => edit.SetCaptureDate(Date(a[0].GetString()!)),
                "SetLocation" => edit.SetLocation(
                    new MetadataLocation(a[0].GetString(), a[1].GetString(), a[2].GetString(), a[3].GetString())
                ),
                "SetGps" => edit.SetGps(
                    a[0].GetDouble(),
                    a[1].GetDouble(),
                    a.Length > 2 && a[2].ValueKind != JsonValueKind.Null ? a[2].GetDouble() : null
                ),
                "RemoveGps" => edit.RemoveGps(),
                "SetRating" => edit.SetRating(a[0].GetInt32()),
                "SetOrientation" => edit.SetOrientation(a[0].GetInt32()),
                _ => throw new ArgumentException($"Unknown edit operation '{name}'."),
            };
        }

        return edit;
    }

    private static byte[] Hex(JsonElement value) => Convert.FromHexString(value.GetString()!);

    private static string[] Strings(JsonElement value) => [.. value.EnumerateArray().Select(v => v.GetString()!)];

    private static XmpProperty Xmp(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String)
        {
            return XmpProperty.Simple(value.GetString()!);
        }

        var property = value.EnumerateObject().Single();
        return property.Name switch
        {
            "simple" => XmpProperty.Simple(property.Value.GetString()!),
            "uri" => XmpProperty.Uri(property.Value.GetString()!),
            "langAlt" => XmpProperty.LangAlt(property.Value.GetString()!),
            "bag" => XmpProperty.Array(XmpPropertyKind.Bag, [.. property.Value.EnumerateArray().Select(Xmp)]),
            "seq" => XmpProperty.Array(XmpPropertyKind.Seq, [.. property.Value.EnumerateArray().Select(Xmp)]),
            _ => throw new ArgumentException($"Unknown XMP property form '{property.Name}'."),
        };
    }

    // An ISO 8601 date and time; a trailing Z or offset becomes the MetadataDateTime's offset.
    private static MetadataDateTime Date(string text)
    {
        int time = text.IndexOf('T', StringComparison.Ordinal);
        bool hasOffset = text.EndsWith('Z') || (time >= 0 && text.LastIndexOfAny(['+', '-']) > time);
        if (hasOffset)
        {
            var value = DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);
            return new MetadataDateTime(value.DateTime, value.Offset);
        }

        return new MetadataDateTime(DateTime.Parse(text, CultureInfo.InvariantCulture), null);
    }
}

internal static class ResultJson
{
    public static string Write(MetadataWriteResult result)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream))
        {
            json.WriteStartObject();
            json.WriteString("blocksWritten", result.BlocksWritten.ToString());
            json.WriteString("blocksMapped", result.BlocksMapped.ToString());
            json.WriteStartArray("unplacedProperties");
            foreach (string property in result.UnplacedProperties)
            {
                json.WriteStringValue(property);
            }

            json.WriteEndArray();
            if (result.MakerNote is { } note)
            {
                json.WriteString("makerNote", note.ToString());
            }
            else
            {
                json.WriteNull("makerNote");
            }

            json.WriteString("replacedBlocks", result.ReplacedBlocks.ToString());
            json.WriteStartArray("warnings");
            foreach (var warning in result.Warnings)
            {
                json.WriteStartObject();
                json.WriteString("kind", warning.Kind.ToString());
                json.WriteNumber("offset", warning.Offset);
                json.WriteString("exceptionType", warning.ExceptionType);
                json.WriteString("message", warning.Message);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }
}

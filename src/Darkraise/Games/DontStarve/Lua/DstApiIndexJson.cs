namespace Darkraise.Games.DontStarve.Lua;

using System.Globalization;
using System.Text.Json;

/// <summary>
/// The index's cache file. Load throws on anything it cannot read — another format version or malformed content
/// (<see cref="InvalidDataException"/>), malformed JSON (<see cref="JsonException"/>), a missing property
/// (<see cref="KeyNotFoundException"/>) or a wrong value kind (<see cref="InvalidOperationException"/>) — and the
/// caller deletes the file and rebuilds. A loaded index has no Base.
/// </summary>
public static class DstApiIndexJson
{
    public static void Save(DstApiIndex index, string path)
    {
        ArgumentNullException.ThrowIfNull(index);
        using var stream = File.Create(path);
        using var writer = new Utf8JsonWriter(stream);
        writer.WriteStartObject();
        writer.WriteNumber("format", DstApiIndex.FormatVersion);
        writer.WriteNumber("files", index.FileCount);
        WriteStrings(writer, "errorFiles", index.ErrorFiles);
        writer.WriteStartObject("components");
        foreach (var (name, info) in index.Components)
        {
            writer.WritePropertyName(name);
            WriteClass(writer, info);
        }
        writer.WriteEndObject();
        writer.WriteStartObject("classes");
        foreach (var (key, info) in index.Classes)
        {
            writer.WritePropertyName(key);
            WriteClass(writer, info);
        }
        writer.WriteEndObject();
        writer.WriteStartObject("prefabs");
        foreach (var (name, shape) in index.Prefabs)
        {
            writer.WritePropertyName(name);
            WriteShape(writer, shape);
        }
        writer.WriteEndObject();
        writer.WriteStartObject("prefabLocations");
        foreach (var (name, (file, line)) in index.PrefabLocations)
        {
            writer.WriteStartArray(name);
            writer.WriteStringValue(file);
            writer.WriteNumberValue(line);
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
        if (index.Player is { } player)
        {
            writer.WritePropertyName("player");
            WriteShape(writer, player);
        }
        writer.WriteStartObject("functions");
        foreach (var (key, function) in index.Functions)
        {
            writer.WritePropertyName(key);
            WriteFunction(writer, function);
        }
        writer.WriteEndObject();
        WriteMap(writer, "exports", index.ModuleExports);
        writer.WriteStartObject("tables");
        foreach (var (key, fields) in index.Tables)
            WriteMap(writer, key, fields);
        writer.WriteEndObject();
        WriteMap(writer, "globals", index.Globals);
        writer.WritePropertyName("tuning");
        WriteTree(writer, index.Tuning);
        writer.WritePropertyName("strings");
        WriteTree(writer, index.Strings);
        writer.WriteStartObject("engine");
        foreach (var (objectName, methods) in index.EngineMethods)
        {
            writer.WriteStartObject(objectName);
            foreach (var (method, use) in methods)
            {
                writer.WriteStartObject(method);
                writer.WriteNumber("uses", use.Uses);
                writer.WriteStartArray("args");
                foreach (int count in use.ArgumentCounts)
                    writer.WriteNumberValue(count);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
        WriteStrings(writer, "parts", index.EngineParts);
        WriteStrings(writer, "tags", index.Tags);
        WriteStrings(writer, "events", index.Events);
        WriteStrings(writer, "modules", index.ModulePaths);
        writer.WriteStartObject("modenv");
        foreach (var (name, parameters) in index.ModEnvironment)
        {
            if (parameters is null)
                writer.WriteNull(name);
            else
                WriteStrings(writer, name, parameters);
        }
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    public static DstApiIndex Load(string path)
    {
        // FileShare.Delete lets another process (or a newer build) replace the cache file while this read is open.
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        try
        {
            return Read(stream);
        }
        catch (Exception ex)
            when (ex
                    is IndexOutOfRangeException
                        or ArgumentException
                        or OverflowException
                        or FormatException
                        or NullReferenceException
            )
        {
            // A short array, an out-of-range number or a null where a value belongs: the file is damaged, not code.
            throw new InvalidDataException("the index cache is malformed", ex);
        }
    }

    private static DstApiIndex Read(Stream stream)
    {
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        int format = root.GetProperty("format").GetInt32();
        if (format != DstApiIndex.FormatVersion)
            throw new InvalidDataException(
                string.Create(CultureInfo.InvariantCulture, $"index format {format}, expected {DstApiIndex.FormatVersion}")
            );
        var index = new DstApiIndex
        {
            FileCount = root.GetProperty("files").GetInt32(),
            ErrorFiles = ReadStrings(root.GetProperty("errorFiles")),
        };
        foreach (var property in root.GetProperty("components").EnumerateObject())
            index.Components[property.Name] = ReadClass(property.Value);
        foreach (var property in root.GetProperty("classes").EnumerateObject())
            index.Classes[property.Name] = ReadClass(property.Value);
        foreach (var property in root.GetProperty("prefabs").EnumerateObject())
            index.Prefabs[property.Name] = ReadShape(property.Value);
        foreach (var property in root.GetProperty("prefabLocations").EnumerateObject())
            index.PrefabLocations[property.Name] = (property.Value[0].GetString()!, property.Value[1].GetInt32());
        if (root.TryGetProperty("player", out var player))
            index.Player = ReadShape(player);
        foreach (var property in root.GetProperty("functions").EnumerateObject())
            index.Functions[property.Name] = ReadFunction(property.Value);
        ReadMap(root.GetProperty("exports"), index.ModuleExports);
        foreach (var property in root.GetProperty("tables").EnumerateObject())
        {
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            ReadMap(property.Value, fields);
            index.Tables[property.Name] = fields;
        }
        ReadMap(root.GetProperty("globals"), index.Globals);
        ReadTree(root.GetProperty("tuning"), index.Tuning);
        ReadTree(root.GetProperty("strings"), index.Strings);
        foreach (var objectProperty in root.GetProperty("engine").EnumerateObject())
        {
            var methods = new Dictionary<string, DstEngineMethod>(StringComparer.Ordinal);
            foreach (var methodProperty in objectProperty.Value.EnumerateObject())
            {
                var use = new DstEngineMethod { Uses = methodProperty.Value.GetProperty("uses").GetInt32() };
                foreach (var count in methodProperty.Value.GetProperty("args").EnumerateArray())
                    use.ArgumentCounts.Add(count.GetInt32());
                methods[methodProperty.Name] = use;
            }
            index.EngineMethods[objectProperty.Name] = methods;
        }
        index.EngineParts.UnionWith(ReadStrings(root.GetProperty("parts")));
        index.Tags.UnionWith(ReadStrings(root.GetProperty("tags")));
        index.Events.UnionWith(ReadStrings(root.GetProperty("events")));
        index.ModulePaths.UnionWith(ReadStrings(root.GetProperty("modules")));
        foreach (var property in root.GetProperty("modenv").EnumerateObject())
            index.ModEnvironment[property.Name] =
                property.Value.ValueKind == JsonValueKind.Null ? null : ReadStrings(property.Value);
        return index;
    }

    private static void WriteStrings(Utf8JsonWriter writer, string name, IEnumerable<string> values)
    {
        writer.WriteStartArray(name);
        foreach (string value in values)
            writer.WriteStringValue(value);
        writer.WriteEndArray();
    }

    private static List<string> ReadStrings(JsonElement array)
    {
        var values = new List<string>();
        foreach (var item in array.EnumerateArray())
            values.Add(item.GetString()!);
        return values;
    }

    private static void WriteMap(Utf8JsonWriter writer, string name, Dictionary<string, string> map)
    {
        writer.WriteStartObject(name);
        foreach (var (key, value) in map)
            writer.WriteString(key, value);
        writer.WriteEndObject();
    }

    private static void ReadMap(JsonElement element, Dictionary<string, string> into)
    {
        foreach (var property in element.EnumerateObject())
            into[property.Name] = property.Value.GetString()!;
    }

    private static void WriteOptionalString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
            writer.WriteNull(name);
        else
            writer.WriteString(name, value);
    }

    private static string? ReadOptionalString(JsonElement element, string name) =>
        element.GetProperty(name).ValueKind == JsonValueKind.Null ? null : element.GetProperty(name).GetString();

    private static void WriteShape(Utf8JsonWriter writer, EntityShape shape)
    {
        writer.WriteStartObject();
        writer.WriteStartArray("c");
        foreach (var (name, origin) in shape.Components)
        {
            writer.WriteStartArray();
            writer.WriteStringValue(name);
            writer.WriteStringValue(origin.Origin);
            writer.WriteBooleanValue(origin.ServerOnly);
            writer.WriteEndArray();
        }
        writer.WriteEndArray();
        WriteStrings(writer, "p", shape.Parts);
        WriteStrings(writer, "f", shape.Fields);
        writer.WriteEndObject();
    }

    private static EntityShape ReadShape(JsonElement element)
    {
        var shape = new EntityShape();
        foreach (var component in element.GetProperty("c").EnumerateArray())
            shape.AddComponent(component[0].GetString()!, component[1].GetString()!, component[2].GetBoolean());
        foreach (string part in ReadStrings(element.GetProperty("p")))
            shape.AddPart(part);
        foreach (string field in ReadStrings(element.GetProperty("f")))
            shape.AddField(field);
        return shape;
    }

    private static void WriteMethod(Utf8JsonWriter writer, DstMethodInfo method)
    {
        writer.WriteStartObject();
        WriteStrings(writer, "params", method.Parameters);
        writer.WriteString("file", method.File);
        writer.WriteNumber("line", method.Line);
        WriteOptionalString(writer, "doc", method.Doc);
        writer.WriteEndObject();
    }

    private static DstMethodInfo ReadMethod(string name, JsonElement element) =>
        new(
            name,
            ReadStrings(element.GetProperty("params")),
            element.GetProperty("file").GetString()!,
            element.GetProperty("line").GetInt32(),
            ReadOptionalString(element, "doc")
        );

    private static void WriteClass(Utf8JsonWriter writer, DstClassInfo info)
    {
        writer.WriteStartObject();
        writer.WriteString("name", info.Name);
        writer.WriteString("file", info.File);
        writer.WriteNumber("line", info.Line);
        WriteOptionalString(writer, "doc", info.Doc);
        WriteOptionalString(writer, "base", info.BaseKey);
        WriteStrings(writer, "fields", info.Fields);
        writer.WriteStartObject("methods");
        foreach (var (name, method) in info.Methods)
        {
            writer.WritePropertyName(name);
            WriteMethod(writer, method);
        }
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    private static DstClassInfo ReadClass(JsonElement element)
    {
        var info = new DstClassInfo
        {
            Name = element.GetProperty("name").GetString()!,
            File = element.GetProperty("file").GetString()!,
            Line = element.GetProperty("line").GetInt32(),
            Doc = ReadOptionalString(element, "doc"),
            BaseKey = ReadOptionalString(element, "base"),
        };
        info.Fields.AddRange(ReadStrings(element.GetProperty("fields")));
        foreach (var property in element.GetProperty("methods").EnumerateObject())
            info.Methods[property.Name] = ReadMethod(property.Name, property.Value);
        return info;
    }

    private static void WriteFunction(Utf8JsonWriter writer, DstFunctionInfo function)
    {
        writer.WriteStartObject();
        writer.WriteString("name", function.Name);
        WriteStrings(writer, "params", function.Parameters);
        writer.WriteString("file", function.File);
        writer.WriteNumber("line", function.Line);
        WriteOptionalString(writer, "doc", function.Doc);
        WriteShapes(writer, "adds", function.ParamAdds);
        WriteShapes(writer, "calls", function.ParamCalls);
        writer.WriteStartArray("prefabs");
        foreach (var template in function.Prefabs)
        {
            writer.WriteStartObject();
            writer.WriteNumber("param", template.NameParameter);
            writer.WritePropertyName("shape");
            WriteShape(writer, template.Shape);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteShapes(Utf8JsonWriter writer, string name, Dictionary<int, EntityShape> shapes)
    {
        writer.WriteStartObject(name);
        foreach (var (parameter, shape) in shapes)
        {
            writer.WritePropertyName(parameter.ToString(CultureInfo.InvariantCulture));
            WriteShape(writer, shape);
        }
        writer.WriteEndObject();
    }

    private static DstFunctionInfo ReadFunction(JsonElement element)
    {
        var function = new DstFunctionInfo
        {
            Name = element.GetProperty("name").GetString()!,
            Parameters = ReadStrings(element.GetProperty("params")),
            File = element.GetProperty("file").GetString()!,
            Line = element.GetProperty("line").GetInt32(),
            Doc = ReadOptionalString(element, "doc"),
        };
        foreach (var property in element.GetProperty("adds").EnumerateObject())
            function.ParamAdds[int.Parse(property.Name, CultureInfo.InvariantCulture)] = ReadShape(property.Value);
        foreach (var property in element.GetProperty("calls").EnumerateObject())
            function.ParamCalls[int.Parse(property.Name, CultureInfo.InvariantCulture)] = ReadShape(property.Value);
        foreach (var template in element.GetProperty("prefabs").EnumerateArray())
            function.Prefabs.Add(
                new DstPrefabTemplate(template.GetProperty("param").GetInt32(), ReadShape(template.GetProperty("shape")))
            );
        return function;
    }

    private static void WriteTree(Utf8JsonWriter writer, DstKeyTree tree)
    {
        writer.WriteStartObject();
        foreach (var (key, child) in tree.Children)
        {
            writer.WritePropertyName(key);
            WriteTree(writer, child);
        }
        writer.WriteEndObject();
    }

    private static void ReadTree(JsonElement element, DstKeyTree into)
    {
        foreach (var property in element.EnumerateObject())
            ReadTree(property.Value, into.Child(property.Name));
    }
}

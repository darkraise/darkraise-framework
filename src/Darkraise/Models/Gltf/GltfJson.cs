using System.Numerics;
using System.Text.Json;
using Darkraise.Imaging;

namespace Darkraise.Models.Gltf;

/// <summary>Typed reads of a glTF document's JSON that refuse a wrong kind or range with <see cref="MalformedFileException"/>.</summary>
internal static class GltfJson
{
    public static MalformedFileException Malformed(string message) => new($"Malformed glTF: {message}");

    public static bool TryMember(JsonElement owner, string name, out JsonElement value)
    {
        if (owner.ValueKind != JsonValueKind.Object)
            throw Malformed($"expected an object where '{name}' is read.");
        try
        {
            return owner.TryGetProperty(name, out value);
        }
        catch (InvalidOperationException)
        {
            // The search reads the escapes of the keys it passes, and a lone surrogate is no text.
            throw Malformed($"a key beside '{name}' is not valid Unicode text.");
        }
    }

    public static JsonElement Object(JsonElement owner, string name)
    {
        if (!TryMember(owner, name, out JsonElement value))
            throw Malformed($"'{name}' is missing.");
        if (value.ValueKind != JsonValueKind.Object)
            throw Malformed($"'{name}' is not an object.");
        return value;
    }

    public static JsonElement? OptionalObject(JsonElement owner, string name)
    {
        if (!TryMember(owner, name, out JsonElement value))
            return null;
        if (value.ValueKind != JsonValueKind.Object)
            throw Malformed($"'{name}' is not an object.");
        return value;
    }

    /// <summary>The elements of the array <paramref name="name"/>, or none when it is absent.</summary>
    public static JsonElement.ArrayEnumerator Array(JsonElement owner, string name)
    {
        if (!TryMember(owner, name, out JsonElement value))
            return default;
        if (value.ValueKind != JsonValueKind.Array)
            throw Malformed($"'{name}' is not an array.");
        return value.EnumerateArray();
    }

    public static int Length(JsonElement owner, string name)
    {
        if (!TryMember(owner, name, out JsonElement value))
            return 0;
        if (value.ValueKind != JsonValueKind.Array)
            throw Malformed($"'{name}' is not an array.");
        return value.GetArrayLength();
    }

    public static string? String(JsonElement owner, string name)
    {
        if (!TryMember(owner, name, out JsonElement value))
            return null;
        if (value.ValueKind != JsonValueKind.String)
            throw Malformed($"'{name}' is not a string.");
        return StringValue(value, name);
    }

    /// <summary>The text of a string value; an escape that is no Unicode text (a lone surrogate) is refused.</summary>
    public static string StringValue(JsonElement value, string name)
    {
        try
        {
            return value.GetString()!;
        }
        catch (InvalidOperationException)
        {
            throw Malformed($"'{name}' is not valid Unicode text.");
        }
    }

    public static bool Bool(JsonElement owner, string name, bool fallback)
    {
        if (!TryMember(owner, name, out JsonElement value))
            return fallback;
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw Malformed($"'{name}' is not a boolean."),
        };
    }

    public static long Integer(JsonElement owner, string name, long fallback, long minimum, long maximum)
    {
        if (!TryMember(owner, name, out JsonElement value))
            return fallback;
        return Integer(value, name, minimum, maximum);
    }

    public static long RequiredInteger(JsonElement owner, string name, long minimum, long maximum)
    {
        if (!TryMember(owner, name, out JsonElement value))
            throw Malformed($"'{name}' is missing.");
        return Integer(value, name, minimum, maximum);
    }

    public static long Integer(JsonElement value, string name, long minimum, long maximum)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out long number))
            throw Malformed($"'{name}' is not an integer.");
        if (number < minimum || number > maximum)
            throw Malformed($"'{name}' is {number}, outside {minimum} to {maximum}.");
        return number;
    }

    /// <summary>The index <paramref name="name"/> into a list of <paramref name="count"/> items, or null when absent.</summary>
    public static int? Index(JsonElement owner, string name, int count)
    {
        if (!TryMember(owner, name, out JsonElement value))
            return null;
        return IndexValue(value, name, count);
    }

    public static int RequiredIndex(JsonElement owner, string name, int count) =>
        Index(owner, name, count) ?? throw Malformed($"'{name}' is missing.");

    public static int IndexValue(JsonElement value, string name, int count)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out long index))
            throw Malformed($"'{name}' is not an index.");
        if (index < 0 || index >= count)
            throw Malformed($"'{name}' is {index}, but there are {count}.");
        return (int)index;
    }

    public static float Float(JsonElement owner, string name, float fallback)
    {
        if (!TryMember(owner, name, out JsonElement value))
            return fallback;
        return FloatValue(value, name);
    }

    public static float[]? Floats(JsonElement owner, string name, int length)
    {
        if (!TryMember(owner, name, out JsonElement value))
            return null;
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != length)
            throw Malformed($"'{name}' is not an array of {length} numbers.");
        var result = new float[length];
        int i = 0;
        foreach (JsonElement item in value.EnumerateArray())
            result[i++] = FloatValue(item, name);
        return result;
    }

    /// <summary>The numbers of the array <paramref name="name"/>, however many, or null when it is absent.</summary>
    public static float[]? FloatList(JsonElement owner, string name)
    {
        if (!TryMember(owner, name, out JsonElement value))
            return null;
        if (value.ValueKind != JsonValueKind.Array)
            throw Malformed($"'{name}' is not an array of numbers.");
        var result = new float[value.GetArrayLength()];
        int i = 0;
        foreach (JsonElement item in value.EnumerateArray())
            result[i++] = FloatValue(item, name);
        return result;
    }

    public static Vector3 Vector3(JsonElement owner, string name, Vector3 fallback) =>
        Floats(owner, name, 3) is { } f ? new Vector3(f[0], f[1], f[2]) : fallback;

    public static Vector4 Vector4(JsonElement owner, string name, Vector4 fallback) =>
        Floats(owner, name, 4) is { } f ? new Vector4(f[0], f[1], f[2], f[3]) : fallback;

    private static float FloatValue(JsonElement value, string name)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out double number))
            throw Malformed($"'{name}' is not a number.");
        return (float)number;
    }
}

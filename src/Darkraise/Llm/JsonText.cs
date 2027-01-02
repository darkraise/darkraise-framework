using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Unicode;

namespace Darkraise.Llm;

/// <summary>Parses JSON that comes from outside and reads its members. <see cref="JsonException"/> is all it throws.</summary>
/// <remarks>
/// System.Text.Json decodes text only when it is asked for, so a lone surrogate, broken UTF-8 or a member that stands twice would
/// otherwise come up later, as an exception of another kind and wherever the element is read or written.
/// </remarks>
internal static class JsonText
{
    private const int EscapeLength = 6;

    private static readonly JsonDocumentOptions Options = new() { AllowDuplicateProperties = false };
    private static readonly JsonDocumentOptions LenientOptions = new() { AllowDuplicateProperties = true };
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Parses one JSON value.</summary>
    /// <param name="json">The text.</param>
    /// <param name="allowDuplicates">Whether a member may stand twice.</param>
    /// <returns>The value, whose texts can all be read.</returns>
    /// <exception cref="JsonException">
    /// The text is no JSON, is nested deeper than 64 levels, or holds a lone surrogate or a member twice that may not.
    /// </exception>
    internal static JsonElement Parse(string json, bool allowDuplicates = false)
    {
        byte[] utf8;
        try
        {
            utf8 = StrictUtf8.GetBytes(json);
        }
        catch (EncoderFallbackException exception)
        {
            throw new JsonException("The JSON text holds a lone surrogate.", exception);
        }
        return Parse(utf8, allowDuplicates);
    }

    /// <summary>Parses one JSON value.</summary>
    /// <param name="utf8Json">The text in UTF-8, without a byte order mark. It is not referenced afterwards.</param>
    /// <param name="allowDuplicates">Whether a member may stand twice.</param>
    /// <returns>The value, whose texts can all be read.</returns>
    /// <exception cref="JsonException">
    /// The text is no JSON or no UTF-8, is nested deeper than 64 levels, or holds a lone surrogate or a member twice that may not.
    /// </exception>
    internal static JsonElement Parse(ReadOnlySpan<byte> utf8Json, bool allowDuplicates = false)
    {
        if (!Utf8.IsValid(utf8Json))
            throw new JsonException("The JSON text is not valid UTF-8.");
        if (HasLoneSurrogate(utf8Json))
            throw new JsonException("The JSON text holds a lone surrogate.");
        return JsonElement.Parse(utf8Json, allowDuplicates ? LenientOptions : Options);
    }

    /// <summary>Reads a member of any kind.</summary>
    /// <param name="element">The object.</param>
    /// <param name="name">The name of the member.</param>
    /// <returns>The member, or null when it is missing or JSON's <c>null</c>, or when the element is no object.</returns>
    internal static JsonElement? Member(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var member)
        && member.ValueKind != JsonValueKind.Null
            ? member
            : null;

    /// <summary>Reads a member of one kind.</summary>
    /// <param name="element">The object.</param>
    /// <param name="name">The name of the member.</param>
    /// <param name="kind">The kind it has to be.</param>
    /// <returns>The member, or null when it is missing or of another kind, or when the element is no object.</returns>
    internal static JsonElement? Member(JsonElement element, string name, JsonValueKind kind) =>
        Member(element, name) is { } member && member.ValueKind == kind ? member : null;

    /// <summary>Reads a text.</summary>
    /// <param name="element">The object, from <see cref="Parse(string, bool)"/>.</param>
    /// <param name="name">The name of the member.</param>
    /// <returns>The text, or null when the member is missing or no text.</returns>
    internal static string? String(JsonElement element, string name) => Member(element, name, JsonValueKind.String)?.GetString();

    /// <summary>Reads a whole number.</summary>
    /// <param name="element">The object.</param>
    /// <param name="name">The name of the member.</param>
    /// <returns>The number, or null when the member is missing, no number, has a fraction or does not fit.</returns>
    internal static long? Long(JsonElement element, string name) =>
        Member(element, name, JsonValueKind.Number) is { } member && member.TryGetInt64(out var value) ? value : null;

    // In valid JSON a backslash stands only inside a text; whatever else holds one is refused by the parser afterwards.
    private static bool HasLoneSurrogate(ReadOnlySpan<byte> json)
    {
        while (json.IndexOf((byte)'\\') is >= 0 and var at)
        {
            json = json[at..];
            if (!TryReadEscape(json, out var unit))
            {
                json = json[Math.Min(2, json.Length)..];
                continue;
            }
            json = json[EscapeLength..];
            if (!char.IsSurrogate(unit))
                continue;
            if (!char.IsHighSurrogate(unit) || !TryReadEscape(json, out var next) || !char.IsLowSurrogate(next))
                return true;
            json = json[EscapeLength..];
        }
        return false;
    }

    private static bool TryReadEscape(ReadOnlySpan<byte> json, out char unit)
    {
        unit = default;
        if (json.Length < EscapeLength || !json.StartsWith(@"\u"u8))
            return false;
        var isHex = ushort.TryParse(
            json[2..EscapeLength],
            NumberStyles.AllowHexSpecifier,
            CultureInfo.InvariantCulture,
            out var value
        );
        unit = (char)value;
        return isHex;
    }
}

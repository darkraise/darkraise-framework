using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// A hand-edited or newer settings.json can carry an enum name this build does not recognise —
/// FR-UI-12's "never a crash" clause. A source-generated context's <c>UseStringEnumConverter</c>
/// throws <see cref="JsonException"/> on an unmapped name by default, and a store that treats that as
/// whole-file corruption resets every section, not just the one field. Applied to a property via
/// <c>[JsonConverter]</c>, this converter instead falls back for that field alone, leaving the rest of the file
/// untouched: to <c>default(TEnum)</c>, or to the fallback a subclass passes for a member whose first value would be
/// the wrong choice.
/// </summary>
public class LenientEnumConverter<TEnum> : JsonConverter<TEnum>
    where TEnum : struct, Enum
{
    private readonly TEnum _fallback;

    public LenientEnumConverter()
        : this(default) { }

    /// <summary>
    /// <c>[JsonConverter]</c> takes only a type, so a member that needs another fallback names a sealed subclass that
    /// passes it here.
    /// </summary>
    public LenientEnumConverter(TEnum fallback) => _fallback = fallback;

    public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.TokenType switch
        {
            JsonTokenType.String => reader.GetString(),
            // The built-in converter UseStringEnumConverter installs for every other enum in the file
            // accepts the numeric form too, so these three properties must not be the only ones that
            // lose a hand-edited or migration-script value. Enum.TryParse reads a digit string as the
            // underlying value and returns false when it overflows, so no cast can invent a member.
            JsonTokenType.Number when reader.TryGetInt64(out long numeric) => numeric.ToString(CultureInfo.InvariantCulture),
            _ => null,
        };
        return text is not null && Enum.TryParse<TEnum>(text, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : _fallback;
    }

    public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}

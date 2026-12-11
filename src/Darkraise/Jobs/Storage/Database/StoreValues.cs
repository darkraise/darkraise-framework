namespace Darkraise.Jobs.Storage.Database;

/// <summary>The forms in which the database job store writes a time and a text that PostgreSQL may refuse.</summary>
internal static class StoreValues
{
    private const char Replacement = '�';

    /// <summary>
    /// The UTC instant of <paramref name="value"/> truncated to the microsecond, with <see cref="DateTimeKind.Utc"/>:
    /// a local time is converted and an unspecified one is taken as UTC.
    /// </summary>
    public static DateTime ToStored(DateTime value)
    {
        DateTime utc = value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : value;
        return new DateTime(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerMicrosecond), DateTimeKind.Utc);
    }

    /// <summary><see cref="ToStored(DateTime)"/> of a value; null for null.</summary>
    public static DateTime? ToStored(DateTime? value) => value is { } time ? ToStored(time) : null;

    /// <summary>
    /// <paramref name="text"/> with U+FFFD in place of each U+0000 and each lone surrogate: PostgreSQL text
    /// cannot store either, and MySQL's utf8mb4 cannot store a lone surrogate; the same instance when it holds neither.
    /// </summary>
    /// <param name="text">The text; null gives null.</param>
    /// <param name="replaced">Raised by the number of characters replaced.</param>
    public static string? Clean(string? text, ref int replaced)
    {
        if (text is null)
            return null;
        int index = IndexOfUnstorable(text, 0);
        if (index < 0)
            return text;
        char[] cleaned = text.ToCharArray();
        do
        {
            cleaned[index] = Replacement;
            replaced++;
            index = IndexOfUnstorable(text, index + 1);
        } while (index >= 0);
        return new string(cleaned);
    }

    private static int IndexOfUnstorable(string text, int start)
    {
        for (int index = start; index < text.Length; index++)
        {
            char current = text[index];
            if (current == '\0' || char.IsLowSurrogate(current))
                return index;
            if (!char.IsHighSurrogate(current))
                continue;
            if (index + 1 == text.Length || !char.IsLowSurrogate(text[index + 1]))
                return index;
            index++;
        }
        return -1;
    }
}

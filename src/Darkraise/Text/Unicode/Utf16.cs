namespace Darkraise.Text.Unicode;

internal static class Utf16
{
    /// <summary>
    /// The code point that starts at <paramref name="index"/>: a surrogate pair's, or a lone surrogate's own value,
    /// which the tables give the properties of an unpaired surrogate.
    /// </summary>
    internal static int Read(ReadOnlySpan<char> text, int index, out int width)
    {
        char unit = text[index];
        if (char.IsHighSurrogate(unit) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
        {
            width = 2;
            return 0x10000 + ((unit - 0xD800) << 10) + (text[index + 1] - 0xDC00);
        }
        width = 1;
        return unit;
    }
}

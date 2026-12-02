using System.Collections;
using System.Globalization;
using System.Text;

namespace Darkraise.Testing.Internal;

internal static class ValueFormatter
{
    private const int MaxSequenceElements = 5;

    public static string Format(object? value) =>
        value switch
        {
            null => "null",
            string text => Quote(text),
            char character => "'" + Escape(character) + "'",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            IEnumerable sequence => Sequence(sequence, MaxSequenceElements),
            _ => value.ToString() ?? "null",
        };

    public static string Quote(string text)
    {
        StringBuilder builder = new(text.Length + 2);
        builder.Append('"');
        foreach (char character in text)
            builder.Append(Escape(character));
        return builder.Append('"').ToString();
    }

    public static string Sequence(IEnumerable sequence, int count, bool more = false)
    {
        StringBuilder builder = new("[");
        int written = 0;
        IEnumerator enumerator = sequence.GetEnumerator();
        try
        {
            while (enumerator.MoveNext())
            {
                if (written == count)
                {
                    more = true;
                    break;
                }
                if (written > 0)
                    builder.Append(", ");
                builder.Append(Format(enumerator.Current));
                written++;
            }
        }
        finally
        {
            (enumerator as IDisposable)?.Dispose();
        }
        if (more)
            builder.Append(written > 0 ? ", ..." : "...");
        return builder.Append(']').ToString();
    }

    private static string Escape(char character) =>
        character switch
        {
            '"' => "\\\"",
            '\\' => "\\\\",
            '\n' => "\\n",
            '\r' => "\\r",
            '\t' => "\\t",
            _ => character.ToString(),
        };
}

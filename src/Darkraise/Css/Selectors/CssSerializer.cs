using System.Globalization;
using System.Text;

namespace Darkraise.Css.Selectors;

// CSSOM §2.1's identifier and string serialization, for selectors written back as text.
internal static class CssSerializer
{
    internal static void WriteIdentifier(StringBuilder builder, string name)
    {
        if (name == "-")
        {
            builder.Append("\\-");
            return;
        }
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (c == '\0')
                builder.Append('\uFFFD');
            else if (c is >= '\u0001' and <= '\u001F' or '\u007F' || char.IsAsciiDigit(c) && (i == 0 || i == 1 && name[0] == '-'))
                builder.Append('\\').Append(((int)c).ToString("x", CultureInfo.InvariantCulture)).Append(' ');
            else if (c >= '\u0080' || c is '-' or '_' || char.IsAsciiLetterOrDigit(c))
                builder.Append(c);
            else
                builder.Append('\\').Append(c);
        }
    }

    internal static void WriteString(StringBuilder builder, string value)
    {
        builder.Append('"');
        foreach (char c in value)
        {
            if (c == '\0')
                builder.Append('\uFFFD');
            else if (c is >= '\u0001' and <= '\u001F' or '\u007F')
                builder.Append('\\').Append(((int)c).ToString("x", CultureInfo.InvariantCulture)).Append(' ');
            else if (c is '"' or '\\')
                builder.Append('\\').Append(c);
            else
                builder.Append(c);
        }
        builder.Append('"');
    }

    internal static void WriteList(StringBuilder builder, IReadOnlyList<ComplexSelector> selectors)
    {
        for (int i = 0; i < selectors.Count; i++)
        {
            if (i > 0)
                builder.Append(", ");
            selectors[i].Write(builder);
        }
    }
}

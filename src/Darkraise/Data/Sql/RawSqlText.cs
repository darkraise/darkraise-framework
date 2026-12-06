using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Darkraise.Data.Sql;

/// <summary>A piece of a raw SQL text: literal text or a reference to an argument.</summary>
[Experimental("DRDATA001")]
internal abstract record RawSegment;

/// <summary>Literal text, sent as written; <c>{{</c> and <c>}}</c> are already single braces.</summary>
/// <param name="Text">The text.</param>
[Experimental("DRDATA001")]
internal sealed record RawText(string Text) : RawSegment;

/// <summary>A hole: the argument at <see cref="Index"/>, sent as a parameter.</summary>
/// <param name="Index">The argument's index.</param>
[Experimental("DRDATA001")]
internal sealed record RawHole(int Index) : RawSegment;

/// <summary>A raw SQL text split into literal pieces and holes.</summary>
/// <param name="Segments">The pieces in text order; a hole may appear more than once.</param>
[Experimental("DRDATA001")]
internal sealed record RawSqlText(IReadOnlyList<RawSegment> Segments)
{
    /// <summary>
    /// Splits a composite format into text and <c>{n}</c> holes. Only braces are read: quotes, comments,
    /// dollar quoting and <c>$n</c> pass through as text.
    /// </summary>
    /// <param name="format">The text, with <c>{n}</c> holes and <c>{{</c>/<c>}}</c> for literal braces.</param>
    /// <param name="argumentCount">How many arguments were given.</param>
    /// <exception cref="ArgumentException">
    /// A hole has an alignment or format, refers past the arguments, a brace is unmatched, or an argument is used by no hole.
    /// </exception>
    public static RawSqlText Parse(string format, int argumentCount)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentOutOfRangeException.ThrowIfNegative(argumentCount);

        List<RawSegment> segments = [];
        StringBuilder text = new();
        bool[] used = new bool[argumentCount];
        int i = 0;
        while (i < format.Length)
        {
            char c = format[i];
            if (c == '}')
            {
                if (i + 1 < format.Length && format[i + 1] == '}')
                {
                    text.Append('}');
                    i += 2;
                    continue;
                }

                throw new ArgumentException(
                    $"The SQL text has an unmatched '}}' at position {i}; write }}}} for a literal brace."
                );
            }

            if (c != '{')
            {
                text.Append(c);
                i++;
                continue;
            }

            if (i + 1 < format.Length && format[i + 1] == '{')
            {
                text.Append('{');
                i += 2;
                continue;
            }

            int start = i;
            int digits = i + 1;
            while (digits < format.Length && char.IsAsciiDigit(format[digits]))
            {
                digits++;
            }

            char after = digits < format.Length ? format[digits] : '\0';
            if (digits == start + 1 || (after != '}' && after != ',' && after != ':'))
            {
                throw new ArgumentException(
                    $"The SQL text has an unmatched '{{' at position {start}; write {{{{ for a literal brace."
                );
            }

            string number = format[(start + 1)..digits];
            if (after != '}')
            {
                throw new ArgumentException(
                    $"The SQL text has a hole with an alignment or format at position {start}; write {{{number}}} only."
                );
            }

            if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index >= argumentCount)
            {
                throw new ArgumentException(
                    $"The SQL text refers to argument {number} at position {start}, but {argumentCount} were given."
                );
            }

            if (text.Length > 0)
            {
                segments.Add(new RawText(text.ToString()));
                text.Clear();
            }

            segments.Add(new RawHole(index));
            used[index] = true;
            i = digits + 1;
        }

        if (text.Length > 0)
        {
            segments.Add(new RawText(text.ToString()));
        }

        int unused = Array.IndexOf(used, false);
        if (unused >= 0)
        {
            throw new ArgumentException(
                $"Argument {unused} is used by no hole of the SQL text; remove it. A string[] passed alone is spread over the holes by C#: pass (object)tags to send it as one array."
            );
        }

        return new RawSqlText(segments);
    }
}

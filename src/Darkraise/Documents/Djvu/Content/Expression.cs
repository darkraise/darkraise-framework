using System.Buffers;
using System.Text;
using Darkraise.Imaging;

namespace Darkraise.Documents.Djvu.Content;

/// <summary>A word, a text in quotes or a list of the language that notes on a page are written in.</summary>
/// <param name="Text">The word or the text; null for a list.</param>
/// <param name="Items">What a list has in it.</param>
internal sealed record Expression(string? Text, IReadOnlyList<Expression> Items)
{
    private const int MaxDepth = 32;
    private const int MaxExpressions = 1 << 20;

    // What a word ends at.
    private static readonly SearchValues<byte> s_ends = SearchValues.Create(" ()\"\t\r\n"u8);

    /// <summary>The first word of a list; null when it is not one.</summary>
    internal string? Head => Items.Count > 0 ? Items[0].Text : null;

    /// <summary>Reads all there is. What is not closed at the end is closed there.</summary>
    /// <param name="data">The letters.</param>
    /// <param name="count">How many expressions the page has by now.</param>
    internal static IReadOnlyList<Expression> Read(ReadOnlySpan<byte> data, ref int count)
    {
        var open = new Stack<List<Expression>>();
        var items = new List<Expression>();
        for (int i = 0; i < data.Length; )
        {
            byte letter = data[i];
            if (letter <= ' ')
            {
                i++;
                continue;
            }

            if (letter == ';')
            {
                int end = data[i..].IndexOf((byte)'\n');
                i = end < 0 ? data.Length : i + end;
                continue;
            }

            if (++count > MaxExpressions || open.Count > MaxDepth)
                throw new ImageLimitExceededException("The notes on a page of the DjVu file are too long.");
            if (letter == '(')
            {
                open.Push(items);
                items = [];
                i++;
            }
            else if (letter == ')')
            {
                i++;
                if (open.TryPop(out List<Expression>? around))
                    Close(around);
            }
            else if (letter == '"')
            {
                items.Add(new Expression(ReadQuoted(data, ref i), []));
            }
            else
            {
                int length = data[i..].IndexOfAny(s_ends);
                length = length < 0 ? data.Length - i : length;
                items.Add(new Expression(Encoding.UTF8.GetString(data.Slice(i, length)), []));
                i += length;
            }
        }

        while (open.TryPop(out List<Expression>? around))
            Close(around);
        return items;

        void Close(List<Expression> around)
        {
            around.Add(new Expression(null, items));
            items = around;
        }
    }

    private static string ReadQuoted(ReadOnlySpan<byte> data, ref int at)
    {
        var text = new List<byte>();
        for (at++; at < data.Length && data[at] != '"'; at++)
        {
            if (data[at] != '\\' || at + 1 == data.Length)
            {
                text.Add(data[at]);
                continue;
            }

            byte letter = data[++at];
            if (letter is >= (byte)'0' and <= (byte)'7')
            {
                int value = letter - '0';
                for (int i = 0; i < 2 && at + 1 < data.Length && data[at + 1] is >= (byte)'0' and <= (byte)'7'; i++)
                    value = (value * 8) + data[++at] - '0';
                text.Add((byte)value);
                continue;
            }

            if (letter == '\n')
                continue;
            text.Add(
                letter switch
                {
                    (byte)'a' => 7,
                    (byte)'b' => 8,
                    (byte)'t' => 9,
                    (byte)'n' => 10,
                    (byte)'v' => 11,
                    (byte)'f' => 12,
                    (byte)'r' => 13,
                    _ => letter,
                }
            );
        }

        at++;
        return Encoding.UTF8.GetString(text.ToArray());
    }
}

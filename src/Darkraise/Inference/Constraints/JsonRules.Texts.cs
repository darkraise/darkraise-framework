using System.Globalization;
using System.Text;

namespace Darkraise.Inference.Constraints;

internal sealed partial class JsonRules
{
    private const string HexDigit = "[0-9A-Fa-f]";

    private static readonly int[] UuidGroups = [8, 4, 4, 4, 12];

    // The code points beyond ASCII whose forms in UTF-8 have one length. Surrogates are none.
    private static readonly (int First, int Last)[] Lengths =
    [
        (0x80, 0x7FF),
        (0x800, 0xD7FF),
        (0xE000, 0xFFFF),
        (0x10000, 0x10FFFF),
    ];

    // What stands for itself between quotes: no control character, quote or backslash.
    private static readonly ByteSet PlainAscii = ByteSet.Between((byte)' ', 127).Without((byte)'"').Without((byte)'\\');

    /// <summary>One character, as it is or as an escape. The two escapes of a pair of surrogates count as one.</summary>
    private int Character => Shared("character", rule =>
        {
            Add(rule, Of(PlainCharacter));
            Add(rule, Pattern("\\[\"\\/bfnrt]"));
            Add(rule, Pattern(@"\u[0-9A-CE-Fa-ce-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f]"));
            Add(rule, Pattern(@"\u[Dd][0-7][0-9A-Fa-f][0-9A-Fa-f]"));
            Add(rule, Pattern(@"\u[Dd][89ABab][0-9A-Fa-f][0-9A-Fa-f]\u[Dd][C-Fc-f][0-9A-Fa-f][0-9A-Fa-f]"));
        });

    private int PlainCharacter => Shared("plain character", rule =>
        {
            Add(rule, GrammarElement.OneOf(PlainAscii));
            Add(rule, Of(BeyondAscii));
        });

    private int BeyondAscii => Shared("beyond ASCII", rule => AddCodePoints(rule, 0x80, 0x10FFFF));

    /// <summary>A day of the calendar from the year 1 on.</summary>
    private int Date => Shared("date", rule =>
        {
            int year = OneOf("[1-9][0-9][0-9][0-9]", "0[1-9][0-9][0-9]", "00[1-9][0-9]", "000[1-9]");
            AddDays(rule, year, OneOf("0[1-9]", "1[0-2]"), OneOf("0[1-9]", "1[0-9]", "2[0-8]"));
            AddDays(rule, year, OneOf("0[13-9]", "1[0-2]"), OneOf("29", "30"));
            AddDays(rule, year, OneOf("0[13578]", "1[02]"), OneOf("31"));
            Add(rule, [Of(LeapYear), .. Pattern("-02-29")]);
        });

    private int LeapYear => Shared("leap year", rule =>
        {
            Add(rule, Pattern("[0-9][0-9]0[48]"));
            Add(rule, Pattern("[0-9][0-9][2468][048]"));
            Add(rule, Pattern("[0-9][0-9][13579][26]"));
            Add(rule, Pattern("0[48]00"));
            Add(rule, Pattern("[2468][048]00"));
            Add(rule, Pattern("[13579][26]00"));
        });

    /// <summary>
    /// A moment that .NET can read, which has to lie within its years in UTC too. So the first day has no offset ahead of UTC,
    /// and the last day none behind it.
    /// </summary>
    private int Moment => Shared("moment", rule =>
        {
            int day = AddRule();
            int month = OneOf("0[1-9]", "1[0-2]");
            int anyYear = Between("0001", "9999");
            AddDays(day, anyYear, month, OneOf("0[2-9]", "1[0-9]", "2[0-8]"));
            AddDays(day, anyYear, OneOf("0[13-9]", "1[0-2]"), OneOf("29", "30"));
            AddDays(day, Between("0002", "9999"), month, OneOf("01"));
            AddDays(day, OneOf("0001"), OneOf("0[2-9]", "1[0-2]"), OneOf("01"));
            AddDays(day, Between("0001", "9998"), OneOf("0[13578]", "1[02]"), OneOf("31"));
            AddDays(day, OneOf("9999"), OneOf("0[13578]", "10"), OneOf("31"));
            Add(day, [Of(LeapYear), .. Pattern("-02-29")]);

            int offset = OneOf("0[0-9]:[0-5][0-9]", "1[0-3]:[0-5][0-9]", "14:00");
            int ahead = OneOf("Z", "-00:00");
            Add(ahead, [.. Pattern("+"), Of(offset)]);
            int behind = OneOf("Z", "+00:00");
            Add(behind, [.. Pattern("-"), Of(offset)]);
            int any = AddRule();
            Add(any, Pattern("Z"));
            Add(any, [.. Pattern("[-+]"), Of(offset)]);

            Add(rule, [Of(day), .. Pattern("T"), Of(Time), Of(any)]);
            Add(rule, [.. Pattern("0001-01-01T"), Of(Time), Of(behind)]);
            Add(rule, [.. Pattern("9999-12-31T"), Of(Time), Of(ahead)]);
        });

    private int Time => Shared("time", rule =>
        {
            int fraction = AddRule();
            Add(fraction);
            // .NET reads no more than seven digits.
            Add(fraction, [.. Pattern("."), Of(Repeat(Digit, 1, 7))]);
            Add(rule, [Of(OneOf("[01][0-9]", "2[0-3]")), .. Pattern(":[0-5][0-9]:[0-5][0-9]"), Of(fraction)]);
        });

    private void AddDays(int rule, int year, int month, int day) =>
        Add(rule, [Of(year), .. Pattern("-"), Of(month), .. Pattern("-"), Of(day)]);

    /// <summary>A text as it is written in JSON, with the quotes.</summary>
    internal static GrammarElement[] Quote(string text)
    {
        StringBuilder quoted = new("\"");
        foreach (char unit in text)
        {
            _ = unit switch
            {
                '"' or '\\' => quoted.Append('\\').Append(unit),
                '\n' => quoted.Append("\\n"),
                '\r' => quoted.Append("\\r"),
                '\t' => quoted.Append("\\t"),
                < ' ' => quoted.Append(CultureInfo.InvariantCulture, $"\\u{(int)unit:x4}"),
                _ => quoted.Append(unit),
            };
        }

        return Literal(quoted.Append('"').ToString());
    }

    /// <summary>A text exactly as it stands.</summary>
    internal static GrammarElement[] Literal(string text) =>
        [.. Encoding.UTF8.GetBytes(text).Select(value => GrammarElement.OneOf(default(ByteSet).With(value)))];

    /// <summary>A text with a number of characters within limits.</summary>
    internal int Text(int min = 0, int? max = null) =>
        Shared(string.Create(CultureInfo.InvariantCulture, $"text {min} {max}"), rule =>
            Add(rule, [.. Pattern("\""), Of(Repeat(Of(Character), min, max)), .. Pattern("\"")])
        );

    /// <summary>A text of a form that the keyword <c>format</c> can name, or null for a name that is not known.</summary>
    internal int? Format(string name)
    {
        if (PlainFormat(name) is not { } form)
            return null;
        int rule = AddRule();
        Add(rule, [.. Pattern("\""), .. form, .. Pattern("\"")]);
        return rule;
    }

    /// <summary>The same without the quotes.</summary>
    internal GrammarElement[]? PlainFormat(string name) =>
        name switch
        {
            "date" => [Of(Date)],
            // Without an offset, as .NET writes and reads a time of the day.
            "time" => [Of(Time)],
            "date-time" => [Of(Moment)],
            "uuid" => Pattern(string.Join('-', UuidGroups.Select(count => string.Concat(Enumerable.Repeat(HexDigit, count))))),
            _ => null,
        };

    /// <summary>Any text in UTF-8 up to the first place of an end, and that end.</summary>
    /// <param name="end">Signs of ASCII.</param>
    /// <param name="known">How many signs of the end already stand before the text.</param>
    internal int TextUpTo(string end, int known) =>
        Shared(string.Create(CultureInfo.InvariantCulture, $"text up to {known} {end}"), rule =>
            Add(rule, Of(WriteTextUpTo(end, known)))
        );

    private int WriteTextUpTo(string end, int known)
    {
        // A rule for each beginning of the end that the text can have as its last signs.
        int[] rules = [.. end.Select(_ => AddRule())];
        for (int length = 0; length < end.Length; length++)
        {
            ByteSet others = ByteSet.Between(0, 127);
            foreach (char sign in end.Distinct())
            {
                string last = end[..length] + sign;
                int next = last.Length;
                while (!last.EndsWith(end[..next], StringComparison.Ordinal))
                    next--;
                if (next == 0)
                    continue;
                others = others.Without((byte)sign);
                Add(rules[length], [.. Literal(sign.ToString()), .. next == end.Length ? [] : new[] { Of(rules[next]) }]);
            }

            Add(rules[length], GrammarElement.OneOf(others), Of(rules[0]));
            Add(rules[length], Of(BeyondAscii), Of(rules[0]));
        }

        return rules[known];
    }

    /// <summary>
    /// A name that none of the members has. It is written without an escape, because that would be another way to write one of
    /// their names.
    /// </summary>
    private int NameOtherThan(IReadOnlyList<JsonMember> members)
    {
        NamePart start = new(AddRule());
        foreach (JsonMember member in members)
        {
            Rune[] name = [.. member.Name.EnumerateRunes()];
            if (!Array.TrueForAll(name, rune => !rune.IsAscii || PlainAscii.Contains((byte)rune.Value)))
                continue;
            NamePart part = start;
            foreach (Rune rune in name)
            {
                if (!part.Next.TryGetValue(rune.Value, out NamePart? next))
                    part.Next.Add(rune.Value, next = new NamePart(AddRule()));
                part = next;
            }

            part.IsName = true;
        }

        int rest = Shared("rest of a name", self =>
        {
            Add(self, Pattern("\""));
            Add(self, Of(PlainCharacter), Of(self));
        });
        Stack<NamePart> open = new([start]);
        while (open.TryPop(out NamePart? part))
        {
            if (!part.IsName)
                Add(part.Rule, Pattern("\""));
            Add(part.Rule, Of(PlainCharacterBut(part.Next.Keys)), Of(rest));
            foreach ((int codePoint, NamePart next) in part.Next)
            {
                Add(part.Rule, [.. Literal(new Rune(codePoint).ToString()), Of(next.Rule)]);
                open.Push(next);
            }
        }

        int rule = AddRule();
        Add(rule, [.. Pattern("\""), Of(start.Rule)]);
        return rule;
    }

    private int PlainCharacterBut(IReadOnlyCollection<int> codePoints)
    {
        if (codePoints.Count == 0)
            return PlainCharacter;
        int rule = AddRule();
        ByteSet ascii = PlainAscii;
        foreach (int codePoint in codePoints.Where(codePoint => codePoint < 0x80))
            ascii = ascii.Without((byte)codePoint);
        Add(rule, GrammarElement.OneOf(ascii));
        int first = 0x80;
        foreach (int codePoint in codePoints.Where(codePoint => codePoint >= 0x80).Order())
        {
            AddCodePoints(rule, first, codePoint - 1);
            first = codePoint + 1;
        }

        if (first == 0x80)
            Add(rule, Of(BeyondAscii));
        else
            AddCodePoints(rule, first, 0x10FFFF);
        return rule;
    }

    /// <summary>Adds the forms of code points beyond ASCII in UTF-8.</summary>
    private void AddCodePoints(int rule, int first, int last)
    {
        foreach ((int shortest, int longest) in Lengths)
        {
            if (first <= longest && last >= shortest)
                AddSameLength(rule, Math.Max(first, shortest), Math.Min(last, longest));
        }
    }

    private void AddSameLength(int rule, int first, int last)
    {
        // A range is one row of byte sets only when each byte behind the first different one runs through all its values.
        for (int bits = 6; bits <= 18; bits += 6)
        {
            int low = (1 << bits) - 1;
            if ((first | low) == (last | low))
                continue;
            int split =
                (first & low) != 0 ? first | low
                : (last & low) != low ? (last & ~low) - 1
                : last;
            if (split == last)
                continue;
            AddSameLength(rule, first, split);
            AddSameLength(rule, split + 1, last);
            return;
        }

        Span<byte> from = stackalloc byte[4];
        Span<byte> to = stackalloc byte[4];
        GrammarElement[] elements = new GrammarElement[new Rune(first).EncodeToUtf8(from)];
        new Rune(last).EncodeToUtf8(to);
        for (int i = 0; i < elements.Length; i++)
            elements[i] = GrammarElement.OneOf(ByteSet.Between(from[i], to[i]));
        Add(rule, elements);
    }

    /// <summary>What the names of members have in common up to a character.</summary>
    private sealed class NamePart(int rule)
    {
        internal int Rule => rule;

        internal Dictionary<int, NamePart> Next { get; } = [];

        internal bool IsName { get; set; }
    }
}

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Darkraise.Remote.Testing;

// The notation in which tests write what a Telnet client and its server send each other. Commas separate the items:
//
//   DO NAWS, WONT 99       a verb and an option, by its name or its number
//   NOP                    a command that has no option
//   SB TTYPE IS 'VT100'    a sub-negotiation: an option and its content, made of numbers, IS (0), SEND (1) and quoted text
//   'login: \r\n'          data in printable US-ASCII, with \r, \n, \0, \' and \\
//   #FF0D                  bytes as they stand, in hexadecimal digits
//
// Its numbers are those of the RFCs, written down here a second time, so that a wrong one in the module shows.
[Experimental("DRREMOTE001")]
internal static class TelnetScript
{
    private const byte Se = 240;
    private const byte Sb = 250;
    private const byte Iac = 255;
    private const byte Naws = 31;

    private static readonly (string Name, byte Number)[] Verbs = [("WILL", 251), ("WONT", 252), ("DO", 253), ("DONT", 254)];

    private static readonly (string Name, byte Number)[] Commands =
    [
        ("SE", Se),
        ("NOP", 241),
        ("DM", 242),
        ("BRK", 243),
        ("IP", 244),
        ("AO", 245),
        ("AYT", 246),
        ("EC", 247),
        ("EL", 248),
        ("GA", 249),
    ];

    private static readonly (string Name, byte Number)[] Options =
    [
        ("BINARY", 0),
        ("ECHO", 1),
        ("SGA", 3),
        ("STATUS", 5),
        ("TM", 6),
        ("TTYPE", 24),
        ("NAWS", Naws),
        ("TSPEED", 32),
        ("LFLOW", 33),
        ("LINEMODE", 34),
        ("XDISPLOC", 35),
        ("OLD-ENVIRON", 36),
        ("AUTHENTICATION", 37),
        ("ENCRYPT", 38),
        ("NEW-ENVIRON", 39),
    ];

    // The bytes a script stands for; none for an empty one. A 255 in a content is doubled. What the notation does not have is a
    // FormatException.
    public static byte[] Parse(string script)
    {
        ArgumentNullException.ThrowIfNull(script);
        List<byte> bytes = [];
        foreach (List<string> words in ItemsOf(script))
        {
            string first = words[0];
            if (words.Count == 1 && first[0] == '\'')
            {
                bytes.AddRange(ParseText(first));
            }
            else if (words.Count == 1 && first[0] == '#')
            {
                bytes.AddRange(Convert.FromHexString(first.AsSpan(1)));
            }
            else if (words.Count == 1 && NumberOf(Commands, first) is { } command)
            {
                bytes.AddRange([Iac, command]);
            }
            else if (words.Count == 2 && NumberOf(Verbs, first) is { } verb)
            {
                bytes.AddRange([Iac, verb, ParseOption(words[1])]);
            }
            else if (words.Count > 1 && first == "SB")
            {
                bytes.Add(Iac);
                bytes.Add(Sb);
                foreach (byte value in ParseContent(words))
                {
                    bytes.Add(value);
                    if (value == Iac)
                    {
                        bytes.Add(Iac);
                    }
                }

                bytes.Add(Iac);
                bytes.Add(Se);
            }
            else
            {
                throw new FormatException($"A Telnet script has no item like \"{string.Join(' ', words)}\".");
            }
        }

        return [.. bytes];
    }

    // The script of any bytes. Parse makes the same bytes of it again.
    public static string Format(ReadOnlySpan<byte> bytes)
    {
        List<string> items = [];
        while (!bytes.IsEmpty)
        {
            (string item, int length) = FormatItem(bytes);
            if (item[0] == '#' && items.Count > 0 && items[^1][0] == '#')
            {
                // One item for a whole run of bytes that fit nothing else.
                items[^1] += item[1..];
            }
            else
            {
                items.Add(item);
            }

            bytes = bytes[length..];
        }

        return string.Join(", ", items);
    }

    // The items of a script, each as its words. A quoted text is one word, with its quotes.
    private static List<List<string>> ItemsOf(string script)
    {
        List<List<string>> items = [];
        List<string> words = [];
        int position = 0;
        while (position < script.Length)
        {
            if (char.IsWhiteSpace(script[position]))
            {
                position++;
            }
            else if (script[position] == ',')
            {
                items.Add(words);
                words = [];
                position++;
            }
            else
            {
                int end = EndOfWord(script, position);
                words.Add(script[position..end]);
                position = end;
            }
        }

        if (items.Count > 0 || words.Count > 0)
        {
            items.Add(words);
        }

        return items.TrueForAll(item => item.Count > 0)
            ? items
            : throw new FormatException($"The Telnet script \"{script}\" has nothing on one side of a comma.");
    }

    private static int EndOfWord(string script, int start)
    {
        bool isText = script[start] == '\'';
        for (int i = start + 1; i < script.Length; i++)
        {
            char c = script[i];
            if (!isText)
            {
                if (c == ',' || char.IsWhiteSpace(c))
                {
                    return i;
                }
            }
            else if (c == '\'')
            {
                return i + 1;
            }
            else if (c == '\\')
            {
                i++;
            }
        }

        return isText ? throw new FormatException($"The text {script[start..]} has no closing quote.") : script.Length;
    }

    private static List<byte> ParseText(string word)
    {
        List<byte> bytes = [];
        for (int i = 1; i < word.Length - 1; i++)
        {
            char c = word[i];
            if (c == '\\')
            {
                i++;
                c = word[i] switch
                {
                    'r' => '\r',
                    'n' => '\n',
                    '0' => '\0',
                    '\'' or '\\' => word[i],
                    _ => throw new FormatException($"The text {word} has an escape that the notation does not know."),
                };
            }
            else if (c is < ' ' or > '~')
            {
                throw new FormatException($"The text {word} is not printable US-ASCII.");
            }

            bytes.Add((byte)c);
        }

        return bytes;
    }

    // The option and the data behind the word SB.
    private static List<byte> ParseContent(List<string> words)
    {
        List<byte> content = [ParseOption(words[1])];
        foreach (string word in words.Skip(2))
        {
            switch (word)
            {
                case ['\'', ..]:
                    content.AddRange(ParseText(word));
                    break;
                case "IS":
                    content.Add(0);
                    break;
                case "SEND":
                    content.Add(1);
                    break;
                default:
                    content.Add(ParseNumber(word));
                    break;
            }
        }

        return content;
    }

    private static byte ParseOption(string word) => NumberOf(Options, word) ?? ParseNumber(word);

    private static byte ParseNumber(string word) =>
        byte.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out byte number)
            ? number
            : throw new FormatException($"\"{word}\" is neither a name nor a number up to 255.");

    // What the bytes begin with, and how many of them it is.
    private static (string Item, int Length) FormatItem(ReadOnlySpan<byte> bytes)
    {
        int text = 0;
        while (text < bytes.Length && bytes[text] is (>= (byte)' ' and <= (byte)'~') or (byte)'\r' or (byte)'\n' or 0)
        {
            text++;
        }

        if (text > 0)
        {
            return (FormatText(bytes[..text]), text);
        }

        if (bytes[0] != Iac || bytes.Length == 1)
        {
            return (FormatRaw(bytes[..1]), 1);
        }

        if (NameOf(Commands, bytes[1]) is { } command)
        {
            return (command, 2);
        }

        if (bytes.Length > 2 && NameOf(Verbs, bytes[1]) is { } verb)
        {
            return ($"{verb} {FormatOption(bytes[2])}", 3);
        }

        // Both bytes at once, so that the second of a doubled 255 does not begin a command. A sub-negotiation that is not whole
        // goes on as text and digits.
        return bytes[1] == Sb && FormatSubnegotiation(bytes) is { } whole ? whole : (FormatRaw(bytes[..2]), 2);
    }

    // Null when its end is missing or another command stands there, when it is empty, and when a 255 in it is not doubled.
    private static (string Item, int Length)? FormatSubnegotiation(ReadOnlySpan<byte> bytes)
    {
        List<byte> content = [];
        for (int i = 2; i + 1 < bytes.Length; i++)
        {
            if (bytes[i] == Iac)
            {
                i++;
                if (bytes[i] == Se && content.Count > 0)
                {
                    return (FormatContent([.. content]), i + 1);
                }

                if (bytes[i] != Iac)
                {
                    return null;
                }
            }

            content.Add(bytes[i]);
        }

        return null;
    }

    private static string FormatContent(ReadOnlySpan<byte> content)
    {
        byte option = content[0];
        List<string> words = ["SB", FormatOption(option)];
        ReadOnlySpan<byte> data = content[1..];
        // STATUS, TTYPE, TSPEED, XDISPLOC, OLD-ENVIRON, AUTHENTICATION and NEW-ENVIRON ask with SEND and answer with IS.
        if (!data.IsEmpty && data[0] <= 1 && option is 5 or 24 or 32 or 35 or 36 or 37 or 39)
        {
            words.Add(data[0] == 0 ? "IS" : "SEND");
            data = data[1..];
        }

        while (!data.IsEmpty)
        {
            // The numbers of a size may look like letters.
            int text = option == Naws ? 0 : data.IndexOfAnyExceptInRange((byte)' ', (byte)'~');
            int length = text < 0 ? data.Length : Math.Max(text, 1);
            words.Add(text == 0 ? data[0].ToString(CultureInfo.InvariantCulture) : FormatText(data[..length]));
            data = data[length..];
        }

        return string.Join(' ', words);
    }

    private static string FormatText(ReadOnlySpan<byte> text)
    {
        var quoted = new StringBuilder("'");
        foreach (byte value in text)
        {
            char c = (char)value;
            _ = c switch
            {
                '\r' => quoted.Append(@"\r"),
                '\n' => quoted.Append(@"\n"),
                '\0' => quoted.Append(@"\0"),
                '\'' or '\\' => quoted.Append('\\').Append(c),
                _ => quoted.Append(c),
            };
        }

        return quoted.Append('\'').ToString();
    }

    private static string FormatRaw(ReadOnlySpan<byte> bytes) => "#" + Convert.ToHexString(bytes);

    private static string FormatOption(byte option) => NameOf(Options, option) ?? option.ToString(CultureInfo.InvariantCulture);

    private static byte? NumberOf((string Name, byte Number)[] table, string name)
    {
        int index = Array.FindIndex(table, entry => entry.Name == name);
        return index < 0 ? null : table[index].Number;
    }

    private static string? NameOf((string Name, byte Number)[] table, byte number)
    {
        int index = Array.FindIndex(table, entry => entry.Number == number);
        return index < 0 ? null : table[index].Name;
    }
}

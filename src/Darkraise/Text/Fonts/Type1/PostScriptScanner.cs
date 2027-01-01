// Origin: https://github.com/fonttools/fonttools/blob/4.69.1/Lib/fontTools/misc/psLib.py
// Version: fontTools 4.69.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers;
using System.Globalization;
using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Text.Fonts.Type1;

internal enum PostScriptToken : byte
{
    End,

    // A word to run, a number included.
    Word,

    // A name after a slash.
    Name,

    // A string in parentheses, its escapes not yet replaced.
    String,

    HexString,
    OpenProcedure,
    CloseProcedure,
    OpenArray,
    CloseArray,

    // << or >>.
    DictionaryMark,
}

// Cuts PostScript text into tokens without running it. A copy taken before Next looks ahead.
internal ref struct PostScriptScanner(ReadOnlySpan<byte> data, LoadContext context)
{
    private const int TokensPerTokenCheck = 4_096;

    // Names and strings are far shorter, but one may be as long as the file.
    private const int MaxStringBytes = 1_024;

    private static readonly SearchValues<byte> Blanks = SearchValues.Create("\0\t\n\f\r "u8);
    private static readonly SearchValues<byte> WordEnds = SearchValues.Create("\0\t\n\f\r ()<>[]{}/%"u8);

    private readonly ReadOnlySpan<byte> _data = data;
    private int _tokens;

    public int Position { get; private set; }

    public PostScriptToken Kind { get; private set; }

    // The token without its slash or brackets.
    public ReadOnlySpan<byte> Text { get; private set; }

    private readonly ReadOnlySpan<byte> Rest => _data[Position..];

    public static bool IsBlank(byte value) => Blanks.Contains(value);

    // The value of a digit in a base of up to 36, or -1.
    public static int DigitOf(byte character) =>
        (char)character switch
        {
            >= '0' and <= '9' => character - '0',
            >= 'A' and <= 'Z' => character - 'A' + 10,
            >= 'a' and <= 'z' => character - 'a' + 10,
            _ => -1,
        };

    // False at the end of the text.
    public bool Next()
    {
        if (_tokens++ % TokensPerTokenCheck == 0)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
        }

        SkipBlanks();
        Text = default;
        if (Position == _data.Length)
        {
            Kind = PostScriptToken.End;
            return false;
        }

        switch (_data[Position])
        {
            case (byte)'/':
                Position++;
                Kind = PostScriptToken.Name;
                Text = TakeWord();
                break;
            case (byte)'(':
                Kind = PostScriptToken.String;
                Text = TakeString();
                break;
            case (byte)'<' when Rest is not [_, (byte)'<', ..]:
                int end = Rest.IndexOf((byte)'>');
                if (end < 0)
                {
                    throw Unended("string");
                }

                Kind = PostScriptToken.HexString;
                Text = Rest[1..end];
                Position += end + 1;
                break;
            case (byte)'<':
                Take(PostScriptToken.DictionaryMark, 2);
                break;
            case (byte)'>' when Rest is [_, (byte)'>', ..]:
                Take(PostScriptToken.DictionaryMark, 2);
                break;
            case (byte)'{':
                Take(PostScriptToken.OpenProcedure, 1);
                break;
            case (byte)'}':
                Take(PostScriptToken.CloseProcedure, 1);
                break;
            case (byte)'[':
                Take(PostScriptToken.OpenArray, 1);
                break;
            case (byte)']':
                Take(PostScriptToken.CloseArray, 1);
                break;
            case (byte)')' or (byte)'>':
                throw new MalformedFileException($"The Type1 font has an unexpected bracket at {Position}.");
            default:
                Kind = PostScriptToken.Word;
                Text = TakeWord();
                break;
        }

        return true;
    }

    public readonly bool IsWord(ReadOnlySpan<byte> word) => Kind == PostScriptToken.Word && Text.SequenceEqual(word);

    // Goes to the end of the procedure or array that was just opened; does nothing after any other token.
    public void SkipNested()
    {
        if (Kind is not (PostScriptToken.OpenProcedure or PostScriptToken.OpenArray))
        {
            return;
        }

        int depth = 1;
        while (depth > 0)
        {
            if (!Next())
            {
                throw Unended("procedure or array");
            }

            depth += Kind switch
            {
                PostScriptToken.OpenProcedure or PostScriptToken.OpenArray => 1,
                PostScriptToken.CloseProcedure or PostScriptToken.CloseArray => -1,
                _ => 0,
            };
            if (depth > context.Limits.MaxPostScriptNesting)
            {
                throw new LimitExceededException(
                    $"The Type1 font nests procedures and arrays more than {context.Limits.MaxPostScriptNesting} levels deep."
                );
            }
        }
    }

    // A whole or real number, or one in another base, such as 8#101.
    public readonly bool TryGetNumber(out double value)
    {
        value = 0;
        if (Kind != PostScriptToken.Word)
        {
            return false;
        }

        int mark = Text.IndexOf((byte)'#');
        if (mark < 0)
        {
            return double.TryParse(Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
        }

        if (!int.TryParse(Text[..mark], NumberStyles.None, CultureInfo.InvariantCulture, out int radix) || radix is < 2 or > 36)
        {
            return false;
        }

        foreach (byte character in Text[(mark + 1)..])
        {
            int digit = DigitOf(character);
            value = (value * radix) + digit;
            if (digit < 0 || digit >= radix || value > int.MaxValue)
            {
                return false;
            }
        }

        return mark + 1 < Text.Length;
    }

    // The next token as a whole number from 0.
    public int ReadCount(string structure) =>
        Next() && TryGetNumber(out double value) && value is >= 0 and <= int.MaxValue && double.IsInteger(value)
            ? (int)value
            : throw new MalformedFileException($"The {structure} of the Type1 font has no valid number at {Position}.");

    // The text of a name or a string; null for one too long to be a name.
    public readonly string? Decode()
    {
        if (Text.Length > MaxStringBytes)
        {
            return null;
        }

        return Kind == PostScriptToken.String ? Unescape(Text) : Encoding.Latin1.GetString(Text);
    }

    // Where `length` bytes of binary data lie that follow the operator just read and one blank, and goes past them.
    public Range TakeBinary(int length)
    {
        if (length > _data.Length - Position - 1)
        {
            throw new MalformedFileException(
                $"A program of the Type1 font at {Position} needs {length} bytes, past the font's end."
            );
        }

        int start = Position + 1;
        Position = start + length;
        return start..Position;
    }

    private static string Unescape(ReadOnlySpan<byte> raw)
    {
        var text = new StringBuilder(raw.Length);
        while (raw.Length > 0)
        {
            int taken;
            switch (raw)
            {
                // A line end is one line feed however it is written, and nothing after a backslash.
                case [(byte)'\r', ..]:
                    taken = raw is [_, (byte)'\n', ..] ? 2 : 1;
                    text.Append('\n');
                    break;
                case [(byte)'\\', (byte)'\r' or (byte)'\n', ..]:
                    taken = raw is [_, (byte)'\r', (byte)'\n', ..] ? 3 : 2;
                    break;
                case [(byte)'\\', >= (byte)'0' and <= (byte)'7', ..]:
                    int code = 0;
                    for (taken = 1; taken < Math.Min(4, raw.Length) && raw[taken] is >= (byte)'0' and <= (byte)'7'; taken++)
                    {
                        code = (code * 8) + DigitOf(raw[taken]);
                    }

                    text.Append((char)(byte)code);
                    break;
                case [(byte)'\\', var escaped, ..]:
                    taken = 2;
                    text.Append(
                        (char)escaped switch
                        {
                            'n' => '\n',
                            'r' => '\r',
                            't' => '\t',
                            'b' => '\b',
                            'f' => '\f',
                            var other => other,
                        }
                    );
                    break;
                default:
                    taken = 1;
                    text.Append((char)raw[0]);
                    break;
            }

            raw = raw[taken..];
        }

        return text.ToString();
    }

    private void Take(PostScriptToken kind, int length)
    {
        Kind = kind;
        Position += length;
    }

    private ReadOnlySpan<byte> TakeWord()
    {
        int length = Rest.IndexOfAny(WordEnds);
        ReadOnlySpan<byte> word = length < 0 ? Rest : Rest[..length];
        Position += word.Length;
        return word;
    }

    private ReadOnlySpan<byte> TakeString()
    {
        int start = ++Position;
        for (int depth = 1; depth > 0; Position++)
        {
            int skipped = Rest.IndexOfAny((byte)'(', (byte)')', (byte)'\\');
            if (skipped < 0)
            {
                throw Unended("string");
            }

            Position += skipped;
            switch (_data[Position])
            {
                case (byte)'(':
                    depth++;
                    break;
                case (byte)')':
                    depth--;
                    break;
                default:
                    Position = Math.Min(Position + 1, _data.Length - 1);
                    break;
            }
        }

        return _data[start..(Position - 1)];
    }

    private void SkipBlanks()
    {
        while (true)
        {
            int blanks = Rest.IndexOfAnyExcept(Blanks);
            Position = blanks < 0 ? _data.Length : Position + blanks;
            if (Rest is not [(byte)'%', ..])
            {
                return;
            }

            int comment = Rest.IndexOfAny((byte)'\r', (byte)'\n');
            Position = comment < 0 ? _data.Length : Position + comment;
        }
    }

    private static MalformedFileException Unended(string structure) => new($"The Type1 font ends inside a {structure}.");
}

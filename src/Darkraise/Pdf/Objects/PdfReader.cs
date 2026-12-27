// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/parser/cpdf_syntax_parser.cpp)
// Version: 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers;
using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Pdf.Objects;

internal enum PdfToken
{
    End,
    Number,
    Keyword,
    Name,
    LiteralString,
    HexString,
    ArrayStart,
    ArrayEnd,
    DictionaryStart,
    DictionaryEnd,
}

/// <summary>Reads the words and values of a PDF file from any place in it.</summary>
/// <remarks>
/// It takes what PDFium takes: an array or a dictionary without its end stops at the object's, words that do not belong are
/// passed over, and a stream whose length is wrong ends at <c>endstream</c> or <c>endobj</c>.
/// </remarks>
/// <param name="source">The file, or an unpacked object stream.</param>
/// <param name="file">What references belong to.</param>
/// <param name="work">What the reading is charged to; the file's structure unless given.</param>
internal sealed class PdfReader(IByteSource source, PdfFile file, PdfWork? work = null) : IDisposable
{
    private const int WindowSize = 4096;
    private const int MaxDepth = 128;
    private const int BytesPerObject = 16;

    private readonly PdfWork _work = work ?? file.Structure;
    private byte[] _window = ArrayPool<byte>.Shared.Rent(WindowSize);
    private long _windowStart;
    private int _windowLength;
    private byte[] _text = new byte[64];
    private int _length;
    private double _number;
    private bool _isInteger;

    internal long Position { get; set; }

    /// <summary>Where the last word begins.</summary>
    internal long TokenStart { get; private set; }

    /// <summary>The bytes of the last word, name or string.</summary>
    internal ReadOnlySpan<byte> Text => _text.AsSpan(0, _length);

    public void Dispose()
    {
        ArrayPool<byte>.Shared.Return(_window);
        _window = [];
    }

    internal static bool IsBlank(int value) => value is 0 or 9 or 10 or 12 or 13 or 32;

    /// <summary>Whether a byte belongs to a word: neither blank nor a delimiter, nor the end of the file.</summary>
    internal static bool IsRegular(int value) =>
        value >= 0 && !IsBlank(value) && value is not ('(' or ')' or '<' or '>' or '[' or ']' or '{' or '}' or '/' or '%');

    internal bool IsKeyword(ReadOnlySpan<byte> keyword) => Text.SequenceEqual(keyword);

    /// <summary>The last word as a number.</summary>
    internal double Number => _number;

    /// <summary>The last word as a whole number that is not negative.</summary>
    internal bool TryGetInteger(out long value)
    {
        value = _isInteger && _number is >= 0 and < 1L << 53 ? (long)_number : -1;
        return value >= 0;
    }

    /// <summary>The next word as a whole number that is not negative.</summary>
    internal bool TryReadInteger(out long value)
    {
        value = -1;
        return Next() == PdfToken.Number && TryGetInteger(out value);
    }

    internal PdfToken Next()
    {
        SkipBlanksAndComments();
        TokenStart = Position;
        _length = 0;
        int first = Read();
        switch (first)
        {
            case -1:
                return PdfToken.End;
            case '/':
                ReadName();
                return PdfToken.Name;
            case '(':
                ReadString();
                return PdfToken.LiteralString;
            case '[':
                return PdfToken.ArrayStart;
            case ']':
                return PdfToken.ArrayEnd;
            case '<' when Peek() == '<':
                Position++;
                return PdfToken.DictionaryStart;
            case '<':
                ReadHexString();
                return PdfToken.HexString;
            case '>' when Peek() == '>':
                Position++;
                return PdfToken.DictionaryEnd;
            case ')' or '>' or '{' or '}':
                Append((byte)first);
                return PdfToken.Keyword;
        }

        bool isNumber = true;
        for (int value = first; ; value = Read())
        {
            isNumber &= value is >= '0' and <= '9' or '+' or '-' or '.';
            Append((byte)value);
            if (!IsRegular(Peek()))
                break;
        }

        if (!isNumber)
            return PdfToken.Keyword;
        ParseNumber();
        return PdfToken.Number;
    }

    /// <summary>The next value; null when what follows is none, which is passed over unless it ends something.</summary>
    /// <param name="cipher">What the strings are encrypted with.</param>
    /// <param name="depth">How many values the value lies in.</param>
    internal PdfObject? ReadObject(Security.PdfCipher? cipher, int depth = 0)
    {
        PdfToken token = Next();
        if (token != PdfToken.Number || !TryGetInteger(out long number))
            return ReadObject(token, cipher, depth);

        PdfObject written = CreateNumber();
        long after = Position;
        if (TryReadInteger(out long generation) && Next() == PdfToken.Keyword && IsKeyword("R"u8))
            return CreateReference(number, generation);
        Position = after;
        return written;
    }

    /// <summary>An indirect object with its number, or null when there is none at the position.</summary>
    internal PdfIndirectObject? ReadIndirect(bool mayUseObjectStreams)
    {
        long start = Position;
        if (
            !TryReadInteger(out long number)
            || number > int.MaxValue
            || !TryReadInteger(out long generation)
            || Next() != PdfToken.Keyword
            || !IsKeyword("obj"u8)
        )
        {
            Position = start;
            return null;
        }

        return ReadBody((int)number, (int)Math.Min(generation, int.MaxValue), mayUseObjectStreams);
    }

    /// <summary>What follows the word <c>obj</c>.</summary>
    internal PdfIndirectObject ReadBody(int number, int generation, bool mayUseObjectStreams)
    {
        PdfObject value = ReadObject(file.Security?.ForStrings(number, generation)) ?? PdfNull.Instance;
        if (value is not PdfDictionary dictionary)
            return new PdfIndirectObject(number, generation, value);
        long after = Position;
        if (Next() == PdfToken.Keyword && IsKeyword("stream"u8))
            value = ReadStream(dictionary, number, generation, mayUseObjectStreams);
        else
            Position = after;
        return new PdfIndirectObject(number, generation, value);
    }

    private PdfObject? ReadObject(PdfToken token, Security.PdfCipher? cipher, int depth)
    {
        if (depth > MaxDepth)
            throw new MalformedFileException($"The PDF file nests values more than {MaxDepth} deep.");
        _work.Charge(BytesPerObject);
        switch (token)
        {
            case PdfToken.Number:
                return CreateNumber();
            case PdfToken.Name:
                return new PdfName(Encoding.Latin1.GetString(Text));
            case PdfToken.LiteralString or PdfToken.HexString:
                byte[] bytes = Text.ToArray();
                return new PdfString(cipher?.Decrypt(bytes) ?? bytes, token == PdfToken.HexString);
            case PdfToken.ArrayStart:
                return ReadArray(cipher, depth);
            case PdfToken.DictionaryStart:
                return ReadDictionary(cipher, depth);
            case PdfToken.Keyword when IsKeyword("true"u8):
                return PdfBoolean.True;
            case PdfToken.Keyword when IsKeyword("false"u8):
                return PdfBoolean.False;
            case PdfToken.Keyword when IsKeyword("null"u8):
                return PdfNull.Instance;
            case PdfToken.ArrayEnd or PdfToken.DictionaryEnd:
            case PdfToken.Keyword when EndsObject():
                Position = TokenStart;
                return null;
            default:
                return null;
        }
    }

    private PdfArray ReadArray(Security.PdfCipher? cipher, int depth)
    {
        var items = new List<PdfObject>();
        while (true)
        {
            PdfToken token = Next();
            if (token is PdfToken.End or PdfToken.ArrayEnd)
                break;
            if (token == PdfToken.DictionaryEnd || (token == PdfToken.Keyword && EndsObject()))
            {
                Position = TokenStart;
                break;
            }

            bool isReference =
                token == PdfToken.Keyword
                && IsKeyword("R"u8)
                && items is [.., PdfNumber { IsInteger: true, Value: >= 0 }, PdfNumber { IsInteger: true, Value: >= 0 }];
            if (isReference)
            {
                PdfObject reference = CreateReference(((PdfNumber)items[^2]).ToInt64(), ((PdfNumber)items[^1]).ToInt64());
                items.RemoveRange(items.Count - 2, 2);
                items.Add(reference);
            }
            else if (ReadObject(token, cipher, depth + 1) is { } item)
            {
                items.Add(item);
            }
        }

        return new PdfArray(items);
    }

    private PdfDictionary ReadDictionary(Security.PdfCipher? cipher, int depth)
    {
        var entries = new Dictionary<string, PdfObject>();
        long contents = 0;
        while (true)
        {
            PdfToken token = Next();
            if (token is PdfToken.End or PdfToken.DictionaryEnd)
                break;
            if (token == PdfToken.Keyword && EndsObject())
            {
                Position = TokenStart;
                break;
            }

            if (token != PdfToken.Name || _length == 0)
                continue;
            string key = Encoding.Latin1.GetString(Text);
            if (key == "Contents")
                contents = Position;
            if (ReadObject(cipher, depth + 1) is { } value)
                entries[key] = value;
        }

        // The message of a signature is never encrypted.
        if (cipher is not null && entries.ContainsKey("ByteRange") && entries.GetValueOrDefault("Contents") is PdfString)
        {
            long after = Position;
            Position = contents;
            entries["Contents"] = ReadObject(null, depth + 1) ?? PdfNull.Instance;
            Position = after;
        }

        return new PdfDictionary(entries);
    }

    private bool EndsObject() => IsKeyword("endobj"u8) || IsKeyword("stream"u8) || IsKeyword("endstream"u8) || IsKeyword("obj"u8);

    private PdfObject CreateReference(long number, long generation)
    {
        if (number is 0 or > int.MaxValue)
            return PdfNull.Instance;
        file?.NoteReference((int)number);
        return new PdfReference(file, (int)number, (int)Math.Min(generation, int.MaxValue));
    }

    /// <summary>The last word, which is a number, and finite, because it is calculated with and written again.</summary>
    internal PdfNumber CreateNumber() => PdfNumber.Create(Math.Clamp(_number, float.MinValue, float.MaxValue), _isInteger);

    private PdfStream ReadStream(PdfDictionary dictionary, int number, int generation, bool mayUseObjectStreams)
    {
        long afterKeyword = Position;
        while (Peek() is ' ' or '\t')
            Position++;
        int end = Peek();
        if (end is not ('\r' or '\n'))
            Position = afterKeyword;
        else
            Position++;
        if (end == '\r' && Peek() == '\n')
            Position++;

        long start = Position;
        long length = file.GetLength(dictionary.GetWritten("Length"), mayUseObjectStreams);
        if (length < 0 || length > source.Length - start || !IsEndOfStream(start + length))
        {
            (long dataEnd, Position) = FindEndOfStream(start);
            length = dataEnd - start;
        }

        return new PdfStream(dictionary, source, start, length, file.Security?.ForStream(number, generation, dictionary));
    }

    private bool IsEndOfStream(long at)
    {
        Position = at;
        while (IsBlank(Peek()))
            Position++;
        return Next() == PdfToken.Keyword && Text.StartsWith("endstream"u8);
    }

    // The end of the data, without the line break before the word that ends it, and the place after that word.
    private (long DataEnd, long Next) FindEndOfStream(long start)
    {
        long at = start;
        while (true)
        {
            if (!Fill(at))
                return (source.Length, source.Length);
            ReadOnlySpan<byte> window = _window.AsSpan(0, _windowLength);
            int found = window.IndexOf("end"u8);
            if (found < 0)
            {
                at += Math.Max(_windowLength - 2, 1);
                continue;
            }

            at += found;
            if (_windowLength - found < 10 && _windowStart + _windowLength < source.Length)
                Fill(at);
            ReadOnlySpan<byte> rest = _window.AsSpan((int)(at - _windowStart)..(int)_windowLength);
            int word =
                rest.StartsWith("endstream"u8) ? 9
                : rest.StartsWith("endobj"u8) ? 6
                : 0;
            // Texts and names hold these words too, so white space has to be on both sides.
            bool isAlone = word > 0 && (rest.Length == word || IsBlank(rest[word]));
            if (isAlone && at > 0)
            {
                Position = at - 1;
                isAlone = IsBlank(Read());
            }

            if (!isAlone)
            {
                at += 3;
                continue;
            }

            long end = at;
            Position = Math.Max(at - 2, start);
            int before = at - start >= 2 ? Read() : -1,
                last = at > start ? Read() : -1;
            if (last == '\n')
                end -= before == '\r' ? 2 : 1;
            else if (last == '\r')
                end--;
            // An object without the word that ends its stream still has its own end.
            return (end, word == 6 ? at : at + word);
        }
    }

    private void SkipBlanksAndComments()
    {
        while (true)
        {
            int next = Peek();
            if (IsBlank(next))
            {
                Position++;
            }
            else if (next == '%')
            {
                do Position++;
                while (Peek() is not (-1 or '\r' or '\n'));
            }
            else
            {
                return;
            }
        }
    }

    private void ReadName()
    {
        while (IsRegular(Peek()))
        {
            int value = Read();
            if (value == '#')
            {
                long after = Position;
                int high = HexValue(Read()),
                    low = high < 0 ? -1 : HexValue(Read());
                if (low >= 0)
                    value = (high << 4) | low;
                else
                    Position = after;
            }

            Append((byte)value);
        }
    }

    private void ReadString()
    {
        int open = 0;
        while (true)
        {
            int value = Read();
            switch (value)
            {
                case -1:
                case ')' when open == 0:
                    return;
                case '(':
                    open++;
                    break;
                case ')':
                    open--;
                    break;
                case '\r':
                    // A line break inside a string is one line feed, however it is written.
                    if (Peek() == '\n')
                        Position++;
                    value = '\n';
                    break;
                case '\\':
                    value = ReadEscape();
                    if (value < 0)
                        continue;
                    break;
            }

            Append((byte)value);
        }
    }

    // The byte that is escaped; -1 for a line break, which joins two lines, and the end of the file.
    private int ReadEscape()
    {
        int value = Read();
        switch (value)
        {
            case 'n':
                return '\n';
            case 'r':
                return '\r';
            case 't':
                return '\t';
            case 'b':
                return '\b';
            case 'f':
                return '\f';
            case '\n':
                return -1;
            case '\r':
                if (Peek() == '\n')
                    Position++;
                return -1;
            case >= '0' and <= '7':
                int code = value - '0';
                for (int i = 0; i < 2 && Peek() is >= '0' and <= '7'; i++)
                    code = (code << 3) | (Read() - '0');
                return code & 255;
            default:
                return value;
        }
    }

    private void ReadHexString()
    {
        int high = -1;
        for (int value = Read(); value is not (-1 or '>'); value = Read())
        {
            int digit = HexValue(value);
            if (digit < 0)
                continue;
            if (high < 0)
            {
                high = digit;
                continue;
            }

            Append((byte)((high << 4) | digit));
            high = -1;
        }

        if (high >= 0)
            Append((byte)(high << 4));
    }

    internal static int HexValue(int value) =>
        value switch
        {
            >= '0' and <= '9' => value - '0',
            >= 'a' and <= 'f' => value - 'a' + 10,
            >= 'A' and <= 'F' => value - 'A' + 10,
            _ => -1,
        };

    // Reads as far as the word is a number: "1-2" is 1.
    private void ParseNumber()
    {
        const int MostDigits = 18;
        ReadOnlySpan<byte> text = Text;
        int at = 0;
        bool isNegative = text[0] == '-';
        while (at < text.Length && text[at] is (byte)'+' or (byte)'-')
            at++;
        long digits = 0;
        int kept = 0,
            scale = 0;
        _isInteger = true;
        for (; at < text.Length; at++)
        {
            byte value = text[at];
            if (value == '.' && _isInteger)
            {
                _isInteger = false;
                continue;
            }

            if (value is < (byte)'0' or > (byte)'9')
                break;
            if (kept < MostDigits)
            {
                digits = (digits * 10) + (value - '0');
                kept += digits == 0 ? 0 : 1;
                scale -= _isInteger ? 0 : 1;
            }
            else
            {
                scale += _isInteger ? 1 : 0;
            }
        }

        double number = scale < 0 ? digits / Math.Pow(10, -scale) : digits * Math.Pow(10, scale);
        _number = isNegative ? -number : number;
    }

    private void Append(byte value)
    {
        if (_length == _text.Length)
            Array.Resize(ref _text, _length * 2);
        _text[_length++] = value;
    }

    /// <summary>The next byte, or -1.</summary>
    internal int Peek()
    {
        long at = Position - _windowStart;
        if ((ulong)at < (ulong)_windowLength)
            return _window[at];
        return Fill(Position) ? _window[0] : -1;
    }

    internal int Read()
    {
        int value = Peek();
        if (value >= 0)
            Position++;
        return value;
    }

    private bool Fill(long position)
    {
        // The first window of a small object is mostly not its own.
        _work.Charge(_windowLength == 0 ? BytesPerObject * 4 : _windowLength);
        _windowStart = position;
        _windowLength = 0;
        while (_windowLength < WindowSize)
        {
            int read = source.ReadAt(position + _windowLength, _window.AsSpan(_windowLength, WindowSize - _windowLength));
            if (read == 0)
                break;
            _windowLength += read;
        }

        return _windowLength > 0;
    }
}

/// <summary>A value with the number the file gives it.</summary>
internal readonly record struct PdfIndirectObject(int Number, int Generation, PdfObject Value);

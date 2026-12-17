using System.Globalization;
using System.Text;
using Darkraise.Imaging;

namespace Darkraise.Models.Wavefront;

/// <summary>
/// The statements of an OBJ or MTL file: one per line, a trailing backslash joining the next line, <c>#</c> starting a
/// comment, CR LF or LF ends.
/// </summary>
internal ref struct ObjLines(ReadOnlySpan<byte> text)
{
    private readonly ReadOnlySpan<byte> _text = text;
    private int _at;
    private byte[]? _joined;

    public bool Next(out ReadOnlySpan<byte> statement)
    {
        while (_at < _text.Length)
        {
            ReadOnlySpan<byte> line = TakeLine();
            if (EndsWithBackslash(line))
                line = Join(line);
            int comment = line.IndexOf((byte)'#');
            if (comment >= 0)
                line = line[..comment];
            line = line.Trim(" \t\f\v"u8);
            if (!line.IsEmpty)
            {
                statement = line;
                return true;
            }
        }

        statement = default;
        return false;
    }

    private ReadOnlySpan<byte> TakeLine()
    {
        ReadOnlySpan<byte> rest = _text[_at..];
        int end = rest.IndexOf((byte)'\n');
        ReadOnlySpan<byte> line = end < 0 ? rest : rest[..end];
        _at += end < 0 ? rest.Length : end + 1;
        return line.TrimEnd((byte)'\r');
    }

    private static bool EndsWithBackslash(ReadOnlySpan<byte> line) => line.TrimEnd(" \t"u8).EndsWith((byte)'\\');

    private ReadOnlySpan<byte> Join(ReadOnlySpan<byte> first)
    {
        var joined = new List<byte>();
        ReadOnlySpan<byte> line = first;
        while (true)
        {
            ReadOnlySpan<byte> trimmed = line.TrimEnd(" \t"u8);
            if (!trimmed.EndsWith((byte)'\\') || _at >= _text.Length)
            {
                joined.AddRange(line);
                break;
            }

            joined.AddRange(trimmed[..^1]);
            joined.Add((byte)' ');
            line = TakeLine();
        }

        _joined = [.. joined];
        return _joined;
    }
}

/// <summary>The whitespace-separated words of one statement.</summary>
internal ref struct ObjWords(ReadOnlySpan<byte> statement)
{
    private ReadOnlySpan<byte> _rest = statement;

    public bool Next(out ReadOnlySpan<byte> word)
    {
        _rest = _rest.TrimStart(" \t\f\v"u8);
        if (_rest.IsEmpty)
        {
            word = default;
            return false;
        }

        int end = _rest.IndexOfAny(" \t\f\v"u8);
        word = end < 0 ? _rest : _rest[..end];
        _rest = end < 0 ? default : _rest[end..];
        return true;
    }

    /// <summary>What is left of the statement, trimmed: a name or a path that may hold spaces.</summary>
    public readonly string Rest() => Encoding.UTF8.GetString(_rest.Trim(" \t\f\v"u8));

    public float Float(string format, string what) =>
        Next(out ReadOnlySpan<byte> word) ? ParseFloat(word, format, what) : throw Malformed(format, $"{what} lacks a number.");

    public static float ParseFloat(ReadOnlySpan<byte> word, string format, string what) =>
        float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && float.IsFinite(value)
            ? value
            : throw Malformed(format, $"{what} holds '{Encoding.UTF8.GetString(word)}', not a finite number.");

    public static MalformedFileException Malformed(string format, string message) => new($"Malformed {format}: {message}");
}

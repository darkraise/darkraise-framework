using System.Runtime.InteropServices;
using System.Text;

namespace Darkraise.Git.Diff;

// git quotes a path that holds a control character, '"' or '\' as a C string, even with core.quotepath=off.
internal static class GitQuotedPath
{
    // Reads a quoted string that starts at input[0]; consumed counts the bytes through the closing quote.
    internal static bool TryUnquote(ReadOnlySpan<byte> input, out string value, out int consumed)
    {
        value = "";
        consumed = 0;
        if (input.IsEmpty || input[0] != (byte)'"')
            return false;

        var bytes = new List<byte>(input.Length);
        for (var i = 1; i < input.Length; i++)
        {
            var current = input[i];
            if (current == (byte)'"')
            {
                value = Encoding.UTF8.GetString(CollectionsMarshal.AsSpan(bytes));
                consumed = i + 1;
                return true;
            }
            if (current != (byte)'\\')
            {
                bytes.Add(current);
                continue;
            }

            if (++i >= input.Length)
                return false;
            var escaped = input[i];
            switch (escaped)
            {
                case (byte)'a':
                    bytes.Add(0x07);
                    break;
                case (byte)'b':
                    bytes.Add(0x08);
                    break;
                case (byte)'t':
                    bytes.Add(0x09);
                    break;
                case (byte)'n':
                    bytes.Add(0x0A);
                    break;
                case (byte)'v':
                    bytes.Add(0x0B);
                    break;
                case (byte)'f':
                    bytes.Add(0x0C);
                    break;
                case (byte)'r':
                    bytes.Add(0x0D);
                    break;
                case (byte)'"':
                case (byte)'\\':
                    bytes.Add(escaped);
                    break;
                case >= (byte)'0' and <= (byte)'3':
                    if (i + 2 >= input.Length || !IsOctal(input[i + 1]) || !IsOctal(input[i + 2]))
                        return false;
                    bytes.Add((byte)(((escaped - '0') << 6) | ((input[i + 1] - '0') << 3) | (input[i + 2] - '0')));
                    i += 2;
                    break;
                default:
                    return false;
            }
        }

        return false;
    }

    // A path that is either quoted or runs to the end of the text.
    internal static string Read(ReadOnlySpan<byte> text) =>
        text.Length > 0 && text[0] == (byte)'"' && TryUnquote(text, out var value, out _) ? value : Encoding.UTF8.GetString(text);

    private static bool IsOctal(byte value) => value is >= (byte)'0' and <= (byte)'7';
}

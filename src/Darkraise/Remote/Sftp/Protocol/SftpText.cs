using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Unicode;

namespace Darkraise.Remote.Sftp.Protocol;

// A name is bytes to a server, and nearly every server writes UTF-8. A byte that belongs to no valid UTF-8 becomes a lone
// surrogate, U+DC00 plus its value, so U+DC80 to U+DCFF, and that byte again on the way back. Valid UTF-8 never decodes to a
// lone surrogate, so the two cannot be taken for each other, and every name a server lists goes back to it as it came.
[Experimental("DRREMOTE001")]
internal static class SftpText
{
    private const int EscapeBase = 0xDC00;
    private const char FirstEscape = '\uDC80';
    private const char LastEscape = '\uDCFF';

    public static string Decode(ReadOnlySpan<byte> name)
    {
        if (Utf8.IsValid(name))
        {
            return Encoding.UTF8.GetString(name);
        }

        // No character of UTF-8 has more UTF-16 units than bytes.
        char[] text = new char[name.Length];
        int length = 0;
        while (true)
        {
            OperationStatus status = Utf8.ToUtf16(
                name,
                text.AsSpan(length),
                out int read,
                out int written,
                replaceInvalidSequences: false
            );
            length += written;
            if (status == OperationStatus.Done)
            {
                return new string(text, 0, length);
            }

            // One byte alone is given up each time: the next one may start a character.
            text[length++] = (char)(EscapeBase + name[read]);
            name = name[(read + 1)..];
        }
    }

    // `parameter` is the caller's name for the text, which the exception carries. OpenSSH ends the session over a NUL, and an
    // empty path would stand for the directory the session started in.
    public static byte[] Encode(string name, string parameter)
    {
        ArgumentException.ThrowIfNullOrEmpty(name, parameter);
        if (name.Contains('\0'))
        {
            throw new ArgumentException("The text holds U+0000, which no name on a server can.", parameter);
        }

        // Enough, because a lone surrogate counts as the three bytes of U+FFFD here.
        byte[] bytes = new byte[Encoding.UTF8.GetByteCount(name)];
        ReadOnlySpan<char> rest = name;
        int length = 0;
        while (true)
        {
            OperationStatus status = Utf8.FromUtf16(
                rest,
                bytes.AsSpan(length),
                out int read,
                out int written,
                replaceInvalidSequences: false
            );
            length += written;
            if (status == OperationStatus.Done)
            {
                return length == bytes.Length ? bytes : bytes[..length];
            }

            char escape = rest[read];
            if (escape is < FirstEscape or > LastEscape)
            {
                throw new ArgumentException(
                    "The text holds an unpaired surrogate that stands for no byte, so it cannot be sent as UTF-8.",
                    parameter
                );
            }

            bytes[length++] = (byte)(escape - EscapeBase);
            rest = rest[(read + 1)..];
        }
    }
}

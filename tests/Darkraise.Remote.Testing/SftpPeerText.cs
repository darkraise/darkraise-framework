using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Darkraise.Remote.Testing;

// A name between its bytes and the text that the module makes of them: UTF-8, where a byte that is not becomes a lone
// surrogate, U+DC80 to U+DCFF. The peer has its own copy, so that a mistake of the module does not cancel itself out.
[Experimental("DRREMOTE001")]
internal static class SftpPeerText
{
    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        var text = new StringBuilder(bytes.Length);
        while (!bytes.IsEmpty)
        {
            if (Rune.DecodeFromUtf8(bytes, out Rune rune, out int count) == OperationStatus.Done)
            {
                text.Append(rune.ToString());
                bytes = bytes[count..];
            }
            else
            {
                text.Append((char)(0xDC00 + bytes[0]));
                bytes = bytes[1..];
            }
        }

        return text.ToString();
    }

    public static byte[] Encode(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var bytes = new ArrayBufferWriter<byte>(text.Length + 1);
        int i = 0;
        while (i < text.Length)
        {
            if (Rune.TryGetRuneAt(text, i, out Rune rune))
            {
                bytes.Advance(rune.EncodeToUtf8(bytes.GetSpan(4)));
                i += rune.Utf16SequenceLength;
            }
            else if (text[i] is >= '\uDC80' and <= '\uDCFF')
            {
                bytes.Write([(byte)(text[i] - 0xDC00)]);
                i++;
            }
            else
            {
                throw new ArgumentException("The text holds a lone surrogate that stands for no byte.", nameof(text));
            }
        }

        return bytes.WrittenSpan.ToArray();
    }
}

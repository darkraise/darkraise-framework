using System.Text;

namespace Darkraise.Inference.Tokenization;

/// <summary>
/// Turns tokens into text as they come. The bytes of a character that is not complete yet are kept back until its other tokens
/// are there. Not thread-safe.
/// </summary>
internal sealed class TokenTextWriter(TextTokenizer tokenizer, bool skipsControl)
{
    private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
    private bool _hasWritten;

    /// <summary>The text that is complete with this token, which can be empty.</summary>
    internal string Write(int token)
    {
        if (tokenizer.BytesOf(token) is not { } bytes || (skipsControl && tokenizer.IsControl(token)))
            return "";
        ReadOnlySpan<byte> text = bytes;
        if (!_hasWritten && text.Length > 0)
        {
            _hasWritten = true;
            text = tokenizer.LeadingSpaces switch
            {
                LeadingSpaces.OneIsDropped when text[0] == ' ' => text[1..],
                LeadingSpaces.AllOfFirstTokenAreDropped => text.TrimStart((byte)' '),
                _ => text,
            };
        }

        return Decode(text, isLast: false);
    }

    /// <summary>What was kept back, as U+FFFD, because no other token follows.</summary>
    internal string End() => Decode([], isLast: true);

    private string Decode(ReadOnlySpan<byte> bytes, bool isLast)
    {
        int length = _decoder.GetCharCount(bytes, isLast);
        if (length == 0 && !isLast)
        {
            // The bytes of a part of a character still have to reach the decoder.
            _decoder.GetChars(bytes, [], isLast);
            return "";
        }

        char[] text = new char[length];
        _decoder.GetChars(bytes, text, isLast);
        return new string(text);
    }
}

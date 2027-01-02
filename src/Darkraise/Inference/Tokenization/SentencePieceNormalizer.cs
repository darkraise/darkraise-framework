using System.Buffers;
using System.Numerics;
using System.Text;

namespace Darkraise.Inference.Tokenization;

/// <summary>Brings a text into the form that the pieces of a SentencePiece model were made from. Thread-safe.</summary>
internal sealed class SentencePieceNormalizer
{
    private readonly CharacterMap? _characters;
    private readonly ByteTrie? _keptWhole;
    private readonly bool _addsLeadingSpace;
    private readonly bool _removesExtraSpaces;

    internal SentencePieceNormalizer(SentencePieceModel model, CancellationToken cancellationToken = default)
    {
        _characters = model.CharacterMap;
        _addsLeadingSpace = model.AddsLeadingSpace;
        _removesExtraSpaces = model.RemovesExtraSpaces;
        List<(byte[] Key, int Value)> kept = [];
        for (int i = 0; i < model.Pieces.Count; i++)
        {
            if (model.Pieces[i] is { Type: SentencePieceType.UserDefined, Text: string text })
                kept.Add((Encoding.UTF8.GetBytes(text), i));
        }

        if (kept.Count > 0)
            _keptWhole = ByteTrie.Create(kept, cancellationToken);
    }

    private static ReadOnlySpan<byte> SpaceSign => "▁"u8;

    /// <summary>The text in UTF-8, with <c>▁</c> for each space.</summary>
    internal ReadOnlySpan<byte> Normalize(string text, CancellationToken cancellationToken = default)
    {
        ReadOnlySpan<byte> rest = Encoding.UTF8.GetBytes(text);
        if (_removesExtraSpaces)
        {
            while (!rest.IsEmpty)
            {
                int taken = Next(rest, out ReadOnlySpan<byte> written);
                if (!written.SequenceEqual(" "u8))
                    break;
                rest = rest[taken..];
            }
        }

        if (rest.IsEmpty)
            return default;

        ArrayBufferWriter<byte> output = new(rest.Length + rest.Length / 2 + SpaceSign.Length);
        if (_addsLeadingSpace)
            output.Write(SpaceSign);
        bool afterSpace = _removesExtraSpaces;
        for (int step = 1; !rest.IsEmpty; step++)
        {
            if (step % 4096 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            int taken = Next(rest, out ReadOnlySpan<byte> written);
            rest = rest[taken..];
            if (afterSpace)
                written = written.TrimStart((byte)' ');
            if (written.IsEmpty)
                continue;
            afterSpace = _removesExtraSpaces && written[^1] == ' ';
            for (int space; (space = written.IndexOf((byte)' ')) >= 0; written = written[(space + 1)..])
            {
                output.Write(written[..space]);
                output.Write(SpaceSign);
            }

            output.Write(written);
        }

        ReadOnlySpan<byte> normalized = output.WrittenSpan;
        if (_removesExtraSpaces)
        {
            while (normalized.EndsWith(SpaceSign))
                normalized = normalized[..^SpaceSign.Length];
        }

        return normalized;
    }

    /// <summary>The bytes that the next step takes from the text, and what it writes for them.</summary>
    private int Next(ReadOnlySpan<byte> text, out ReadOnlySpan<byte> written)
    {
        int length = _keptWhole?.LongestPrefix(text) ?? 0;
        if (length == 0 && _characters is not null)
        {
            length = _characters.LongestPrefix(text, out written);
            if (length > 0)
                return length;
        }

        if (length == 0)
            length = CharacterLength(text);
        written = text[..length];
        return length;
    }

    /// <summary>The bytes of the character that the text begins with, by its first byte; at most those that are left.</summary>
    internal static int CharacterLength(ReadOnlySpan<byte> text) =>
        text[0] < 0xC0 ? 1 : Math.Min(Math.Min(BitOperations.LeadingZeroCount(~((uint)text[0] << 24)), 4), text.Length);
}

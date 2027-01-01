using System.Buffers;
using System.Text;

namespace Darkraise.Inference.NGrams;

/// <summary>
/// The units of a text, one after the other: words between white space, or characters, where each white space is the word U+2581.
/// </summary>
/// <param name="text">The text.</param>
/// <param name="unit">What a unit is.</param>
internal ref struct NgramWords(ReadOnlySpan<char> text, NgramUnit unit)
{
    private const int ShortWord = 128;

    /// <summary>The hashes of the words that a model has for the start and the end of a sentence. No text can mean them.</summary>
    internal static readonly ulong StartHash = MurmurHash.Compute("<s>"u8);
    internal static readonly ulong EndHash = MurmurHash.Compute("</s>"u8);
    private static readonly ulong UnknownHash = MurmurHash.Compute("<unk>"u8);

    private readonly ReadOnlySpan<char> _text = text;

    internal int Start { get; private set; }

    internal int Length { get; private set; }

    /// <summary>What a character model has for white space.</summary>
    internal static ReadOnlySpan<byte> Space => "\u2581"u8;

    /// <summary>Goes to the next unit; false after the last.</summary>
    internal bool Read()
    {
        Start += Length;
        Length = 0;
        if (unit == NgramUnit.Character)
        {
            if (Start == _text.Length)
                return false;
            Rune.DecodeFromUtf16(_text[Start..], out _, out int length);
            Length = length;
            return true;
        }

        while (Start < _text.Length && IsSpace(_text[Start]))
            Start++;
        while (Start + Length < _text.Length && !IsSpace(_text[Start + Length]))
            Length++;
        return Length > 0;
    }

    /// <summary>The hash of the unit and, when a list is given, its UTF-8 form with a zero byte at the end of the list.</summary>
    internal readonly ulong Hash(ArrayBufferWriter<byte>? copy = null)
    {
        ReadOnlySpan<char> word = _text.Slice(Start, Length);
        if (unit == NgramUnit.Character && IsSpace(word[0]))
            return Finish(Space, copy);
        int most = Encoding.UTF8.GetMaxByteCount(word.Length);
        byte[]? rented = most > ShortWord ? ArrayPool<byte>.Shared.Rent(most) : null;
        Span<byte> bytes = rented ?? stackalloc byte[ShortWord];
        ulong hash = Finish(bytes[..Encoding.UTF8.GetBytes(word, bytes)], copy);
        if (rented is not null)
            ArrayPool<byte>.Shared.Return(rented);
        return hash;
    }

    /// <summary>Whether a hash is that of <c>&lt;s&gt;</c>, <c>&lt;/s&gt;</c> or <c>&lt;unk&gt;</c>.</summary>
    internal static bool IsSpecial(ulong hash) => hash == StartHash || hash == EndHash || hash == UnknownHash;

    /// <summary>Whether a word of a file stands for all words that the model does not have.</summary>
    internal static bool IsUnknown(ReadOnlySpan<byte> word) => word.SequenceEqual("<unk>"u8) || word.SequenceEqual("<UNK>"u8);

    /// <summary>What a model with these words counts: characters when each word is one, the special words aside.</summary>
    /// <param name="words">The words, a zero byte after each.</param>
    internal static NgramUnit UnitOf(ReadOnlySpan<byte> words)
    {
        bool hasCharacter = false;
        while (!words.IsEmpty)
        {
            int end = words.IndexOf((byte)0);
            ReadOnlySpan<byte> word = words[..end];
            words = words[(end + 1)..];
            if (IsSpecial(MurmurHash.Compute(word)))
                continue;
            if (Rune.DecodeFromUtf8(word, out _, out int length) != OperationStatus.Done || length != word.Length)
                return NgramUnit.Word;
            hasCharacter = true;
        }

        return hasCharacter ? NgramUnit.Character : NgramUnit.Word;
    }

    private static ulong Finish(ReadOnlySpan<byte> word, ArrayBufferWriter<byte>? copy)
    {
        copy?.Write(word);
        copy?.Write("\0"u8);
        return MurmurHash.Compute(word);
    }

    // A zero byte separates the words of a file, so no word can have one.
    private static bool IsSpace(char c) => c == '\0' || char.IsWhiteSpace(c);
}

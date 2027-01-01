using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Text.Unicode;

namespace Darkraise.Inference.Tokenization;

/// <summary>A character on its way from a text to a model, with the place in the text that it stands for.</summary>
/// <param name="CodePoint">The character, never a surrogate.</param>
/// <param name="Start">The first of the UTF-16 units that it stands for.</param>
/// <param name="End">The place behind the last one; equal to <paramref name="Start"/> for a character that was added.</param>
internal readonly record struct PlacedCharacter(int CodePoint, int Start, int End) : INormalizable<PlacedCharacter>
{
    /// <summary>Reads a part of a text. Half of a surrogate pair is read as U+FFFD.</summary>
    internal static List<PlacedCharacter> Read(string text, int start, int end)
    {
        List<PlacedCharacter> characters = new(end - start);
        while (start < end)
        {
            Rune.DecodeFromUtf16(text.AsSpan(start, end - start), out Rune rune, out int length);
            characters.Add(new PlacedCharacter(rune.Value, start, start + length));
            start += length;
        }

        return characters;
    }

    /// <summary>The text of characters.</summary>
    internal static string Write(List<PlacedCharacter> characters)
    {
        StringBuilder text = new(characters.Count);
        Span<char> units = stackalloc char[2];
        foreach (PlacedCharacter character in characters)
            text.Append(units[..new Rune(character.CodePoint).EncodeToUtf16(units)]);
        return text.ToString();
    }

    public PlacedCharacter Part(int codePoint) => this with { CodePoint = codePoint };

    public PlacedCharacter Join(PlacedCharacter mark, int composed) =>
        new(composed, Math.Min(Start, mark.Start), Math.Max(End, mark.End));
}

/// <summary>Parts of a text one after the other, which a model cuts each for itself.</summary>
internal sealed class WordList
{
    private readonly List<PlacedCharacter> _characters = [];
    private readonly List<int> _ends = [];

    internal int Count => _ends.Count;

    internal ReadOnlySpan<PlacedCharacter> this[int word]
    {
        get
        {
            int start = word == 0 ? 0 : _ends[word - 1];
            return CollectionsMarshal.AsSpan(_characters)[start.._ends[word]];
        }
    }

    internal void Add(ReadOnlySpan<PlacedCharacter> word)
    {
        if (word.IsEmpty)
            return;
        _characters.AddRange(word);
        _ends.Add(_characters.Count);
    }
}

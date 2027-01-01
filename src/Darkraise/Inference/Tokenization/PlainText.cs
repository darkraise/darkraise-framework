using System.Text;

namespace Darkraise.Inference.Tokenization;

/// <summary>
/// A text as a model reads its words: without the marks that nobody sees, and with letters and their accents as one character
/// where there is one for both. Every place in it is known in the text as it was given.
/// </summary>
internal sealed class PlainText
{
    // A soft hyphen, a unit separator, a zero width space, a word joiner and a byte order mark. Pasted text has them in words.
    private const string Hidden = "\u00AD\u001F\u200B\u2060\uFEFF";

    private static readonly CanonicalNormalizer Composed = new(composes: true);

    // For each UTF-16 unit the part of the original that its character stands for.
    private readonly (int Start, int End)[] _places;
    private readonly int _length;

    private PlainText(string text, (int Start, int End)[] places, int length)
    {
        Text = text;
        _places = places;
        _length = length;
    }

    internal string Text { get; }

    internal static PlainText Read(string original, CancellationToken cancellationToken)
    {
        List<PlacedCharacter> characters = PlacedCharacter.Read(original, 0, original.Length);
        characters.RemoveAll(character => character.CodePoint <= char.MaxValue && Hidden.Contains((char)character.CodePoint));
        characters = Composed.Apply(characters, cancellationToken);
        StringBuilder text = new(characters.Count);
        List<(int, int)> places = new(characters.Count);
        foreach (PlacedCharacter character in characters)
        {
            text.Append(new Rune(character.CodePoint).ToString());
            while (places.Count < text.Length)
                places.Add((character.Start, character.End));
        }

        return new PlainText(text.ToString(), [.. places], original.Length);
    }

    /// <summary>The part of the original that a part of this text stands for.</summary>
    internal (int Start, int Length) Find(int start, int length)
    {
        if (length == 0)
            return (start < _places.Length ? _places[start].Start : _length, 0);
        // The canonical order of marks can be another than that of the original, so their places do not always rise.
        (int first, int end) = _places[start];
        foreach ((int from, int to) in _places.AsSpan(start, length))
            (first, end) = (Math.Min(first, from), Math.Max(end, to));
        return (first, end - first);
    }
}

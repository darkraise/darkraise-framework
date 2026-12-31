using Darkraise.Text.Fonts;

namespace Darkraise.Text.FontCollections;

// The characters a font has, kept without the font.
internal sealed class CharacterRanges
{
    public static readonly CharacterRanges None = new([]);

    // The first and the last character of each range, in order.
    private readonly int[] _bounds;

    private CharacterRanges(int[] bounds) => _bounds = bounds;

    public static CharacterRanges Of(FontFace face, CancellationToken cancellationToken)
    {
        if (face.CharacterMap is not { } map)
        {
            return None;
        }

        var bounds = new List<int>();
        foreach (CharacterMapping mapping in map.EnumerateMappings(cancellationToken))
        {
            if (bounds.Count > 0 && mapping.Code == bounds[^1] + 1)
            {
                bounds[^1]++;
            }
            else
            {
                bounds.Add(mapping.Code);
                bounds.Add(mapping.Code);
            }
        }

        return new CharacterRanges([.. bounds]);
    }

    public bool Contains(int codePoint)
    {
        int at = Array.BinarySearch(_bounds, codePoint);
        // A place not found lies inside a range when it comes before a range's last character.
        return at >= 0 || (~at & 1) == 1;
    }
}

using System.Collections.Frozen;
using System.Text;
using Darkraise.Text.Unicode;

namespace Darkraise.Scripting.Runtime;

/// <summary>
/// The characters that match each other under a pattern's `i` flag: those with the same one-character uppercase, where
/// a character past ASCII never becomes an ASCII one; under `iu`, those with the same simple case folding.
/// </summary>
internal static class RegExpCase
{
    private static readonly Lazy<Table> s_upper = new(() =>
        new Table(UpperKey, [(0, 0x2FFF), (0xA640, 0xABFF), (0xFF00, 0xFFFF)])
    );
    private static readonly Lazy<Table> s_folded = new(() =>
        new Table(FoldedKey, [(0, 0x2FFF), (0xA640, 0xABFF), (0xFB00, 0xFB0F), (0xFF00, 0xFFFF), (0x10000, 0x1FFFF)])
    );

    // Every character that has another it matches, ascending, and all it matches, itself among them.
    private sealed class Table
    {
        public int[] CodePoints { get; }
        public FrozenDictionary<int, int[]> Matching { get; }

        public Table(Func<int, int> key, (int Low, int High)[] blocks)
        {
            var groups = new Dictionary<int, List<int>>();
            foreach ((int low, int high) in blocks)
            {
                for (int codePoint = low; codePoint <= high; codePoint++)
                {
                    int k = key(codePoint);
                    if (!groups.TryGetValue(k, out List<int>? group))
                        groups[k] = group = [];
                    group.Add(codePoint);
                }
            }
            var matching = new Dictionary<int, int[]>();
            foreach (List<int> group in groups.Values)
            {
                if (group.Count < 2)
                    continue;
                int[] members = [.. group];
                foreach (int member in members)
                    matching[member] = members;
            }
            Matching = matching.ToFrozenDictionary();
            CodePoints = [.. matching.Keys.Order()];
        }
    }

    /// <summary>The characters that match one, itself among them, or null when no other does.</summary>
    public static int[]? Matching(int codePoint, bool unicode) =>
        (unicode ? s_folded : s_upper).Value.Matching.GetValueOrDefault(codePoint);

    public static bool Matches(int a, int b, bool unicode) => a == b || Matching(a, unicode)?.Contains(b) == true;

    /// <summary>The ranges, sorted and apart, and after them the characters that match one of theirs.</summary>
    public static List<(int Low, int High)> WithMatching(List<(int Low, int High)> ranges, bool unicode)
    {
        Table table = (unicode ? s_folded : s_upper).Value;
        var result = new List<(int Low, int High)>(ranges);
        foreach ((int low, int high) in ranges)
        {
            int index = Array.BinarySearch(table.CodePoints, low);
            for (index = index < 0 ? ~index : index; index < table.CodePoints.Length && table.CodePoints[index] <= high; index++)
            {
                foreach (int member in table.Matching[table.CodePoints[index]])
                {
                    if (member < low || member > high)
                        result.Add((member, member));
                }
            }
        }
        return result;
    }

    private static int UpperKey(int codePoint)
    {
        // More than one character in uppercase: matches only itself.
        if (SpecialCasing.UpperCodePoints.BinarySearch(codePoint) >= 0)
            return codePoint;
        int upper = Upper(codePoint);
        return codePoint >= 0x80 && upper < 0x80 ? codePoint : upper;
    }

    private static int FoldedKey(int codePoint) =>
        codePoint switch
        {
            // Folded by the standard's table alone, not through a simple mapping.
            0x17F => 'S',
            0x1FD3 => 0x390,
            0x1FE3 => 0x3B0,
            0xFB05 => 0xFB06,
            // The dotted and the dotless i fold to nothing else.
            0x130 or 0x131 => codePoint,
            _ => Upper(Lower(codePoint)),
        };

    private static int Upper(int codePoint) =>
        Rune.TryCreate(codePoint, out Rune rune) ? Rune.ToUpperInvariant(rune).Value : codePoint;

    private static int Lower(int codePoint) =>
        codePoint == 0x212A ? 'k'
        : Rune.TryCreate(codePoint, out Rune rune) ? Rune.ToLowerInvariant(rune).Value
        : codePoint;
}

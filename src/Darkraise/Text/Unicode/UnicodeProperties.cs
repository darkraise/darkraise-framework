using Darkraise.Text.Unicode.Data;

namespace Darkraise.Text.Unicode;

/// <summary>
/// The Unicode 16.0 character properties the bidi, segmentation and shaping algorithms read, from the tables
/// tools/unicode/generate.py writes. A code point outside U+0000..U+10FFFF has the values of an unassigned one.
/// </summary>
internal static class UnicodeProperties
{
    private const int HangulBase = 0xAC00;
    private const int LeadBase = 0x1100;
    private const int VowelBase = 0x1161;
    private const int TrailBase = 0x11A7;
    private const int LeadCount = 19;
    private const int VowelCount = 21;
    private const int TrailCount = 28;
    private const int BlockCount = VowelCount * TrailCount;
    private const int HangulCount = LeadCount * BlockCount;

    /// <summary>The bytes the tables take, every stage and list included.</summary>
    internal static int TableBytes =>
        GeneralCategoryTable.Bytes
        + CombiningClassTable.Bytes
        + BidiTable.Bytes
        + LineBreakTable.Bytes
        + GraphemeTable.Bytes
        + ScriptTable.Bytes
        + ScriptExtensionTable.Bytes
        + UseCategoryTable.Bytes
        + IndicCategoryTable.Bytes
        + ArabicJoiningTable.Bytes
        + ScriptData.Bytes
        + DecompositionData.Bytes
        + BidiData.Bytes
        + IndicCategories.Bytes
        + VowelConstraintTable.Bytes
        + ArabicShapingData.Bytes
        + VerticalOrientationTable.Bytes
        + BinaryPropertyData.Bytes;

    internal static GeneralCategory GetGeneralCategory(int codePoint) => (GeneralCategory)GeneralCategoryTable.Get(codePoint);

    internal static byte GetCombiningClass(int codePoint) => CombiningClassTable.Get(codePoint);

    internal static BidiClass GetBidiClass(int codePoint) => (BidiClass)(BidiTable.Get(codePoint) & 0x1F);

    internal static BidiBracketType GetBracketType(int codePoint) => (BidiBracketType)((BidiTable.Get(codePoint) >> 5) & 0x3);

    internal static bool IsBidiMirrored(int codePoint) => BidiTable.Get(codePoint) >= 0x80;

    /// <summary>Bidi_Mirroring_Glyph: the character whose glyph mirrors this one's, where BidiMirroring.txt names one.</summary>
    internal static bool TryGetMirror(int codePoint, out int mirror) =>
        TryMap(BidiData.MirrorCodePoints, BidiData.MirrorTargets, codePoint, out mirror);

    /// <summary>Bidi_Paired_Bracket: the bracket that pairs with this one.</summary>
    internal static bool TryGetPairedBracket(int codePoint, out int pair) =>
        TryMap(BidiData.BracketCodePoints, BidiData.BracketPairs, codePoint, out pair);

    internal static LineBreakClass GetLineBreakClass(int codePoint) => (LineBreakClass)(LineBreakTable.Get(codePoint) & 0x3F);

    /// <summary>How the character stands in vertical text (UAX #50).</summary>
    internal static VerticalOrientation GetVerticalOrientation(int codePoint) =>
        (VerticalOrientation)VerticalOrientationTable.Get(codePoint);

    /// <summary>Whether East_Asian_Width is F, W or H, as LB30 asks.</summary>
    internal static bool IsEastAsianWide(int codePoint) => (LineBreakTable.Get(codePoint) & 0x40) != 0;

    /// <summary>Whether the code point is Extended_Pictographic and unassigned, as LB30b asks.</summary>
    internal static bool IsUnassignedPictographic(int codePoint) => LineBreakTable.Get(codePoint) >= 0x80;

    internal static GraphemeClusterBreak GetGraphemeClusterBreak(int codePoint) =>
        (GraphemeClusterBreak)(GraphemeTable.Get(codePoint) & 0xF);

    internal static IndicConjunctBreak GetIndicConjunctBreak(int codePoint) =>
        (IndicConjunctBreak)((GraphemeTable.Get(codePoint) >> 4) & 0x3);

    internal static bool IsExtendedPictographic(int codePoint) => (GraphemeTable.Get(codePoint) & 0x40) != 0;

    /// <summary>The Script property: <see cref="UnicodeScript.Unknown"/> for an unassigned code point.</summary>
    internal static UnicodeScript GetScript(int codePoint) => (UnicodeScript)ScriptData.ScriptTags[ScriptTable.Get(codePoint)];

    /// <summary>Script_Extensions: the code point's Script alone where ScriptExtensions.txt lists nothing for it.</summary>
    internal static ScriptExtensions GetScriptExtensions(int codePoint)
    {
        int set = ScriptExtensionTable.Get(codePoint);
        return set == 0
            ? new ScriptExtensions(ScriptTable.Get(codePoint))
            : new ScriptExtensions(ScriptData.ExtensionOffsets[set], ScriptData.ExtensionOffsets[set + 1]);
    }

    /// <summary>
    /// The canonical decomposition one step deep, as HarfBuzz's normalizer asks: two code points, or one and a
    /// <paramref name="second"/> of 0; a Hangul syllable gives its leading consonant and vowel, or its LV syllable and
    /// trailing consonant (Unicode 16.0, section 3.12).
    /// </summary>
    internal static bool TryDecompose(int codePoint, out int first, out int second)
    {
        int syllable = codePoint - HangulBase;
        if ((uint)syllable < HangulCount)
        {
            int trail = syllable % TrailCount;
            if (trail != 0)
            {
                first = codePoint - trail;
                second = TrailBase + trail;
            }
            else
            {
                first = LeadBase + (syllable / BlockCount);
                second = VowelBase + (syllable % BlockCount / TrailCount);
            }
            return true;
        }

        int index = DecompositionData.CodePoints.BinarySearch(codePoint);
        if (index < 0)
        {
            first = second = 0;
            return false;
        }
        first = DecompositionData.Pairs[2 * index];
        second = DecompositionData.Pairs[(2 * index) + 1];
        return true;
    }

    /// <summary>
    /// The primary composite of two code points: a pair whose canonical decomposition it is, where the composite is a
    /// starter and not Full_Composition_Exclusion, and Hangul's L + V and LV + T.
    /// </summary>
    internal static bool TryCompose(int first, int second, out int composed)
    {
        int syllable = first - HangulBase;
        int trail = second - TrailBase;
        if ((uint)syllable < HangulCount && syllable % TrailCount == 0 && trail > 0 && trail < TrailCount)
        {
            composed = first + trail;
            return true;
        }
        int lead = first - LeadBase;
        int vowel = second - VowelBase;
        if ((uint)lead < LeadCount && (uint)vowel < VowelCount)
        {
            composed = HangulBase + (lead * BlockCount) + (vowel * TrailCount);
            return true;
        }

        ReadOnlySpan<ushort> compositions = DecompositionData.Compositions;
        ReadOnlySpan<int> pairs = DecompositionData.Pairs;
        int low = 0;
        int high = compositions.Length - 1;
        while (low <= high)
        {
            int middle = low + ((high - low) >> 1);
            int entry = compositions[middle];
            int order = pairs[2 * entry].CompareTo(first);
            if (order == 0)
                order = pairs[(2 * entry) + 1].CompareTo(second);
            if (order == 0)
            {
                composed = DecompositionData.CodePoints[entry];
                return true;
            }
            if (order < 0)
                low = middle + 1;
            else
                high = middle - 1;
        }
        composed = 0;
        return false;
    }

    /// <summary>HarfBuzz's USE category, by the numbers of <c>hb-ot-shaper-use-machine.rl</c>.</summary>
    internal static byte GetUseCategory(int codePoint) => UseCategoryTable.Get(codePoint);

    /// <summary>HarfBuzz's <c>hb_indic_get_categories</c>: the category in the low byte, the position in the high.</summary>
    internal static ushort GetIndicCategories(int codePoint) => IndicCategories.Values[IndicCategoryTable.Get(codePoint)];

    /// <summary>
    /// HarfBuzz's Arabic joining type: U 0, L 1, R 2, D and C 3, the ALAPH group 4, the DALATH RISH group 5, T 7, and 8
    /// for a code point <c>ArabicShaping.txt</c> does not list.
    /// </summary>
    internal static byte GetArabicJoiningType(int codePoint) => ArabicJoiningTable.Get(codePoint);

    /// <summary>Whether a character lets the letters on both sides of it join each other: a mark, or one that shows nothing.</summary>
    internal static bool IsTransparentToJoining(int codePoint) =>
        GetArabicJoiningType(codePoint) switch
        {
            JoiningTransparent => true,
            JoiningUnlisted => GetGeneralCategory(codePoint) is GeneralCategory.Mn or GeneralCategory.Me or GeneralCategory.Cf,
            _ => false,
        };

    /// <summary>Whether a character that is not transparent joins the one before it or after it, as an Arabic letter does.</summary>
    internal static bool MayJoin(int codePoint) => GetArabicJoiningType(codePoint) is not (JoiningNone or JoiningUnlisted);

    private const byte JoiningNone = 0;
    private const byte JoiningTransparent = 7;
    private const byte JoiningUnlisted = 8;

    /// <summary>
    /// The prohibited vowel sequences of a script (HarfBuzz's vowel constraints): each sequence's length, then its code
    /// points; empty for a script with none.
    /// </summary>
    internal static ReadOnlySpan<int> GetVowelConstraints(UnicodeScript script)
    {
        ReadOnlySpan<int> entries = VowelConstraintTable.Entries;
        int at = 0;
        while (at < entries.Length)
        {
            int start = at + 2;
            int end = start;
            for (int sequence = 0; sequence < entries[at + 1]; sequence++)
                end += 1 + entries[end];
            if (entries[at] == (int)script)
                return entries[start..end];
            at = end;
        }
        return [];
    }

    private static bool TryMap(ReadOnlySpan<int> keys, ReadOnlySpan<int> values, int codePoint, out int value)
    {
        int index = keys.BinarySearch(codePoint);
        value = index >= 0 ? values[index] : 0;
        return index >= 0;
    }
}
